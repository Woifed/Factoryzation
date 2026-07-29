using System.Numerics;
using Arch.Core;
using ArchWorld = Arch.Core.World;
using Factoryzation.Core.Math;
using Factoryzation.Core.World;
using VoxelWorld = Factoryzation.Core.World.VoxelWorld;
using BlockRegistry = Factoryzation.Core.World.BlockRegistry;

namespace Factoryzation.Core.Ecs;

public static class MovementSystem
{
    private const float WalkSpeed = 4.317f;
    private const float SprintSpeed = 5.612f;
    private const float CrouchSpeed = 1.3f;
    private const float FlySpeed = 10.8f;
    private const float JumpForce = 8.5f;
    private const float WallRunDuration = 2.0f;
    private const float WallRunSpeed = 8.33f;
    private const float WallRunMinHeight = 2f;
    private const float WallDetectRadius = 0.75f;
    private const float WallRunJumpForce = 9.5f;
    private const float WallRunKickForce = 7.35f;
    private const float WallJumpPushForce = 3.5f;
    private const float SameWallDotThreshold = 0.9f;
    private const float PlayerHalfWidth = 0.3f;
    private const float WallJumpBoostDuration = 0.4f;
    private const float CoyoteTime = 0.1f;

    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CMoveInput, CVelocity, CPhysics, CParkour, CArmor, CPosition, CPlayerScale, CGravity>()
        .WithNone<CRemotePlayer>();

    // How strongly the weather wind pushes the player (rain wind is in world
    // units/sec for the particle field, so it is scaled down for movement).
    private const float WindMoveFactor = 0.08f;

    public static void Update(ArchWorld world, float dt, VoxelWorld voxelWorld, Vector2 wind, float moveSpeedScale, float speedScale = 1f)
    {
        world.Query(in PlayerQuery, (ref CPosition pos, ref CMoveInput input, ref CVelocity vel, ref CPhysics phys, ref CParkour parkour, ref CArmor armor, ref CPlayerScale scale, ref CGravity gravity) =>
        {
            HandleWallRun(ref pos, ref vel, ref phys, ref parkour, input, voxelWorld, scale.Value, gravity.Dir);

            Vector3 horizontalVelocity = CalculateMovement(ref input, ref phys, ref parkour, ref vel, dt, scale.Value, gravity.Dir);
            horizontalVelocity *= moveSpeedScale;

            // Weather wind pushes the player horizontally (super rain only).
            Vector3 windPush = new Vector3(wind.X, 0, wind.Y) * WindMoveFactor;
            if (parkour.State != PlayerMovementState.Flying)
                horizontalVelocity += windPush;

            Vector3 up = Vector3.Normalize(-gravity.Dir);
            Vector3 gravityAlong = gravity.Dir * Vector3.Dot(vel.Value, gravity.Dir);
            Vector3 gravityPerp = vel.Value - gravityAlong;
            Vector3 horizPerp = horizontalVelocity - up * Vector3.Dot(horizontalVelocity, up);
            vel.Value = gravityAlong + horizPerp;

            HandleJump(ref pos, ref input, ref vel, ref phys, ref parkour, voxelWorld, scale.Value, gravity.Dir, speedScale);
        });
    }

    private static void HandleWallRun(ref CPosition pos, ref CVelocity vel, ref CPhysics phys,
        ref CParkour parkour, CMoveInput input, VoxelWorld voxelWorld, float scale, Vector3 gravityDir)
    {
        if (parkour.State == PlayerMovementState.Flying) return;

        Vector3 up = Vector3.Normalize(-gravityDir);

        if (parkour.State == PlayerMovementState.WallRunning)
        {
            vel.Value = vel.Value - up * Vector3.Dot(vel.Value, up);

            bool wallGone = !HasWallOfHeight(pos.Value, parkour.WallNormal, voxelWorld, WallRunMinHeight, up);
            if (parkour.WallRunTimer <= 0 || wallGone)
            {
                parkour.LastWallNormal = parkour.WallNormal;
                MovementState.Exit(ref parkour);
                parkour.WallRunTimer = 0;
            }
            else
            {
                SnapToWall(ref pos, parkour.WallNormal, voxelWorld, scale, up);
            }
            return;
        }

        if (!input.SprintHeld && !parkour.IsSprinting) return;
        if (phys.IsGrounded) return;
        if (Vector3.Dot(vel.Value, up) > WallRunJumpForce * scale * 0.6f) return;
        if (parkour.TimeSinceGrounded < 0.1f || parkour.TimeSinceGrounded > 2.0f) return;
        if (input.MoveDirection.LengthSquared() < 0.01f) return;

        float yawRad = input.Yaw * MathHelper.Deg2Rad;
        Vector3 forward = CameraSyncSystem.OrientationForwardFromYawPitch(yawRad, 0, up);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, up));

        Vector3 wallDir = -right;
        if (!HasWallOfHeight(pos.Value, wallDir, voxelWorld, WallRunMinHeight, up))
        {
            wallDir = right;
            if (!HasWallOfHeight(pos.Value, wallDir, voxelWorld, WallRunMinHeight, up))
            {
                return;
            }
        }

        if (parkour.LastWallNormal.LengthSquared() > 0.001f)
        {
            float dot = Vector3.Dot(Vector3.Normalize(wallDir), Vector3.Normalize(parkour.LastWallNormal));
            if (dot > SameWallDotThreshold)
            {
                return;
            }
        }

        parkour.WallNormal = wallDir;
        MovementState.TryEnter(ref parkour, PlayerMovementState.WallRunning);
        parkour.WallRunTimer = WallRunDuration;
        vel.Value = vel.Value - up * Vector3.Dot(vel.Value, up);

        float velDot = Vector3.Dot(vel.Value, wallDir);
        if (velDot < 0)
            vel.Value -= wallDir * velDot;

        SnapToWall(ref pos, wallDir, voxelWorld, scale, up);
    }

    private static bool HasWallOfHeight(Vector3 position, Vector3 direction, VoxelWorld voxelWorld, float minHeight, Vector3 up)
    {
        int bx = (int)MathF.Floor(position.X);
        int by = (int)MathF.Floor(position.Y);
        int bz = (int)MathF.Floor(position.Z);

        Vector3 step = Vector3.Zero;
        if (MathF.Abs(direction.X) >= MathF.Abs(direction.Z))
            step = new Vector3(direction.X > 0 ? 1 : -1, 0, 0);
        else
            step = new Vector3(0, 0, direction.Z > 0 ? 1 : -1);

        int cx = bx + (int)step.X;
        int cz = bz + (int)step.Z;

        float faceDist;
        if (MathF.Abs(direction.X) >= MathF.Abs(direction.Z))
        {
            float faceX = direction.X > 0 ? cx : cx + 1;
            faceDist = MathF.Abs(faceX - position.X);
        }
        else
        {
            float faceZ = direction.Z > 0 ? cz : cz + 1;
            faceDist = MathF.Abs(faceZ - position.Z);
        }
        if (faceDist > WallDetectRadius) return false;

        int gravityAxis = up.X < -0.5f || up.X > 0.5f ? 0 : (up.Y < -0.5f || up.Y > 0.5f ? 1 : 2);
        int consecutive = 0;
        for (int dy = 0; dy <= 3; dy++)
        {
            BlockId block;
            if (gravityAxis == 1)
                block = voxelWorld.GetBlock(cx, by + dy, cz);
            else if (gravityAxis == 0)
                block = voxelWorld.GetBlock(cx + dy, by, cz);
            else
                block = voxelWorld.GetBlock(cx, by, cz + dy);
            if (BlockRegistry.HasCollision(block) && BlockRegistry.IsSolid(block))
            {
                consecutive++;
                if (consecutive >= minHeight)
                    return true;
            }
            else
            {
                consecutive = 0;
            }
        }
        return false;
    }

    private static void SnapToWall(ref CPosition pos, Vector3 wallDir, VoxelWorld voxelWorld, float scale, Vector3 up)
    {
        float desiredDist = PlayerHalfWidth * scale + 0.01f;

        for (float d = 0.1f; d <= WallDetectRadius + 0.1f; d += 0.1f)
        {
            Vector3 checkPos = pos.Value + wallDir * d;
            int bx = (int)MathF.Floor(checkPos.X);
            int by = (int)MathF.Floor(checkPos.Y);
            int bz = (int)MathF.Floor(checkPos.Z);

            if (BlockRegistry.HasCollision(voxelWorld.GetBlock(bx, by, bz)) && BlockRegistry.IsSolid(voxelWorld.GetBlock(bx, by, bz)))
            {
                if (MathF.Abs(wallDir.X) > MathF.Abs(wallDir.Z))
                {
                    float surface = wallDir.X > 0 ? bx : bx + 1;
                    pos.Value = new Vector3(surface - wallDir.X * desiredDist, pos.Value.Y, pos.Value.Z);
                }
                else
                {
                    float surface = wallDir.Z > 0 ? bz : bz + 1;
                    pos.Value = new Vector3(pos.Value.X, pos.Value.Y, surface - wallDir.Z * desiredDist);
                }
                return;
            }
        }
    }

    private static Vector3 CalculateMovement(ref CMoveInput input, ref CPhysics phys, ref CParkour parkour, ref CVelocity vel, float dt, float scale, Vector3 gravityDir)
    {
        float walkSpeed = WalkSpeed * scale;
        float sprintSpeed = SprintSpeed * scale;
        float crouchSpeed = CrouchSpeed * scale;
        float flySpeed = FlySpeed * scale;
        float wallRunSpeed = WallRunSpeed * scale;

        Vector3 up = Vector3.Normalize(-gravityDir);

        bool wantSprint = input.SprintHeld && !input.CrouchHeld && !phys.IsForceCrouching && input.MoveDirection.Z > 0;

        if (wantSprint)
        {
            parkour.IsSprinting = true;
        }

        if (parkour.IsSprinting && (input.CrouchHeld || phys.IsForceCrouching))
        {
            parkour.IsSprinting = false;
        }

        Vector2 hVel = HorizontalComponent(vel.Value, up);
        if (parkour.IsSprinting && !wantSprint && phys.IsGrounded)
        {
            if (hVel.Length() <= walkSpeed + 0.1f)
            {
                parkour.IsSprinting = false;
            }
        }

        if (parkour.WallSprintActive)
        {
            if (phys.IsGrounded || hVel.Length() <= walkSpeed)
            {
                parkour.WallSprintActive = false;
                parkour.IsSprinting = false;
            }
        }

        bool isSprinting = parkour.IsSprinting || parkour.WallSprintActive;
        bool isCrouching = input.CrouchHeld || phys.IsForceCrouching;

        float speed = parkour.State == PlayerMovementState.Flying ? flySpeed : (isSprinting ? sprintSpeed : (isCrouching ? crouchSpeed : walkSpeed));

        if (parkour.State == PlayerMovementState.WallRunning)
        {
            float yawRad = input.Yaw * MathHelper.Deg2Rad;
            Vector3 forward = CameraSyncSystem.OrientationForwardFromYawPitch(yawRad, 0, up);

            Vector3 wallParallel = Vector3.Cross(parkour.WallNormal, up);
            wallParallel -= parkour.WallNormal * Vector3.Dot(wallParallel, parkour.WallNormal);
            if (wallParallel.LengthSquared() > 0.001f)
                wallParallel = Vector3.Normalize(wallParallel);
            if (Vector3.Dot(wallParallel, forward) < 0)
                wallParallel = -wallParallel;

            return wallParallel * wallRunSpeed;
        }

		float strafeYawRad = input.Yaw * MathHelper.Deg2Rad;
		Vector3 strafeForward = CameraSyncSystem.OrientationForwardFromYawPitch(strafeYawRad, 0, up);
		Vector3 strafeRight = Vector3.Normalize(Vector3.Cross(strafeForward, up));

		Vector3 strafeMoveDir = strafeForward * input.MoveDirection.Z + strafeRight * input.MoveDirection.X;
		if (strafeMoveDir.LengthSquared() > 0.001f)
			strafeMoveDir = Vector3.Normalize(strafeMoveDir);

		Vector3 result = strafeMoveDir * speed;

        if (parkour.WallJumpBoostTimer > 0)
            result += parkour.WallJumpKickVelocity;

        return result;
    }

    private static Vector2 HorizontalComponent(Vector3 velocity, Vector3 up)
    {
        Vector3 along = up * Vector3.Dot(velocity, up);
        Vector3 perp = velocity - along;
        return new Vector2(perp.X, perp.Z);
    }

    private static void HandleJump(ref CPosition pos, ref CMoveInput input, ref CVelocity vel, ref CPhysics phys, ref CParkour parkour, VoxelWorld voxelWorld, float scale, Vector3 gravityDir, float speedScale = 1f)
    {
        float jumpForce = JumpForce * scale * speedScale;
        float wallRunJumpForce = WallRunJumpForce * scale * speedScale;
        float wallRunKickForce = WallRunKickForce * scale;
        float flySpeed = FlySpeed * scale * speedScale;
        float wallRunSpeed = WallRunSpeed * scale;

        Vector3 up = Vector3.Normalize(-gravityDir);

        if (parkour.State == PlayerMovementState.Flying)
        {
            if (input.CrouchHeld && phys.IsGrounded && !input.FlyDownHeld)
            {
                MovementState.Exit(ref parkour);
            }
            else if (input.FlyUpHeld)
            {
                vel.Value = vel.Value - gravityDir * Vector3.Dot(vel.Value, gravityDir) + (-gravityDir) * flySpeed;
            }
            else if (input.FlyDownHeld)
            {
                vel.Value = vel.Value - gravityDir * Vector3.Dot(vel.Value, gravityDir) + gravityDir * flySpeed;
            }
            return;
        }

        if (!input.JumpPressed) return;

        if (parkour.State == PlayerMovementState.WallRunning)
        {
            Vector3 surfaceNormal = -parkour.WallNormal;
            Vector3 forwardDir = vel.Value - up * Vector3.Dot(vel.Value, up);
            if (forwardDir.LengthSquared() > 0.001f)
                forwardDir = Vector3.Normalize(forwardDir);

            Vector3 kickDir = Vector3.Normalize(forwardDir + surfaceNormal);

            Vector3 gravityPlane = kickDir - up * Vector3.Dot(kickDir, up);
            if (gravityPlane.LengthSquared() > 0.001f)
                gravityPlane = Vector3.Normalize(gravityPlane);

            vel.Value = gravityPlane * (HorizontalComponent(vel.Value, up).Length() + wallRunKickForce)
                + (-gravityDir) * wallRunJumpForce;
            parkour.LastWallNormal = parkour.WallNormal;
            MovementState.Exit(ref parkour);
            parkour.WallRunTimer = 0;
            parkour.JumpCount = 1;
            parkour.WallSprintActive = true;
            parkour.TimeSinceGrounded = 0.5f;
            parkour.WallJumpKickVelocity = kickDir * wallRunKickForce;
            parkour.WallJumpBoostTimer = 0.4f;
            return;
        }

        bool isFirstJump = parkour.JumpCount == 0;
        if (parkour.JumpCount < parkour.MaxJumps && (!isFirstJump || parkour.TimeSinceGrounded <= CoyoteTime))
        {
            vel.Value = vel.Value - gravityDir * Vector3.Dot(vel.Value, gravityDir) + (-gravityDir) * jumpForce;
            parkour.JumpCount++;
        }
    }

    private static Vector3 GetWallPushDirection(Vector3 position, VoxelWorld voxelWorld)
    {
        Vector3 push = Vector3.Zero;
        Vector3[] directions = { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ };

        foreach (var dir in directions)
        {
            Vector3 checkPos = position + dir * WallDetectRadius;
            int bx = (int)MathF.Floor(checkPos.X);
            int by = (int)MathF.Floor(checkPos.Y);
            int bz = (int)MathF.Floor(checkPos.Z);

            if (BlockRegistry.HasCollision(voxelWorld.GetBlock(bx, by, bz)) && BlockRegistry.IsSolid(voxelWorld.GetBlock(bx, by, bz)) ||
                BlockRegistry.HasCollision(voxelWorld.GetBlock(bx, by + 1, bz)) && BlockRegistry.IsSolid(voxelWorld.GetBlock(bx, by + 1, bz)))
            {
                push += dir;
            }
        }

        if (push.LengthSquared() > 0.001f)
            push = Vector3.Normalize(push);

        return push;
    }
}
