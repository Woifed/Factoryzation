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
    private const float WallRunKickForce = -12f;
    private const float WallJumpPushForce = 3.5f;
    private const float SameWallDotThreshold = 0.9f;

    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CMoveInput, CVelocity, CPhysics, CParkour, CArmor, CPosition>();

    public static void Update(ArchWorld world, float dt, VoxelWorld voxelWorld)
    {
        world.Query(in PlayerQuery, (ref CPosition pos, ref CMoveInput input, ref CVelocity vel, ref CPhysics phys, ref CParkour parkour, ref CArmor armor) =>
        {
            HandleWallRun(ref pos, ref vel, ref phys, ref parkour, input, voxelWorld);

            Vector3 horizontalVelocity = CalculateMovement(ref input, ref phys, ref parkour, ref vel, dt);

            vel.Value = new Vector3(horizontalVelocity.X, vel.Value.Y, horizontalVelocity.Z);

            HandleJump(ref pos, ref input, ref vel, ref phys, ref parkour, voxelWorld);
        });
    }

    private static void HandleWallRun(ref CPosition pos, ref CVelocity vel, ref CPhysics phys,
        ref CParkour parkour, CMoveInput input, VoxelWorld voxelWorld)
    {
        if (parkour.IsWallRunning)
        {
            vel.Value = new Vector3(vel.Value.X, 0, vel.Value.Z);

            bool wallGone = !HasWallOfHeight(pos.Value, parkour.WallNormal, voxelWorld, WallRunMinHeight);
            if (parkour.WallRunTimer <= 0 || phys.IsGrounded || wallGone)
            {
                parkour.IsWallRunning = false;
                parkour.WallRunTimer = 0;
            }
            return;
        }

        if (!input.SprintHeld && !parkour.IsSprinting) return;
        if (phys.IsGrounded) return;
        if (vel.Value.Y > WallRunJumpForce * 0.6f) return;
        if (parkour.TimeSinceGrounded < 0.1f || parkour.TimeSinceGrounded > 2.0f) return;
        if (input.MoveDirection.LengthSquared() < 0.01f) return;

        float yawRad = input.Yaw * MathHelper.Deg2Rad;
        Vector3 forward = new(MathF.Cos(yawRad), 0, MathF.Sin(yawRad));
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));

        Vector3 wallDir = -right;
        if (!HasWallOfHeight(pos.Value, wallDir, voxelWorld, WallRunMinHeight))
        {
            wallDir = right;
            if (!HasWallOfHeight(pos.Value, wallDir, voxelWorld, WallRunMinHeight))
                return;
        }

        if (parkour.LastWallNormal.LengthSquared() > 0.001f)
        {
            float dot = Vector3.Dot(Vector3.Normalize(wallDir), Vector3.Normalize(parkour.LastWallNormal));
            if (dot > SameWallDotThreshold)
                return;
        }

        bool switchingWalls = parkour.WallNormal.LengthSquared() > 0.001f &&
            Vector3.Dot(Vector3.Normalize(wallDir), Vector3.Normalize(parkour.WallNormal)) < 0.5f;

        parkour.WallNormal = wallDir;
        parkour.IsWallRunning = true;
        parkour.WallRunTimer = switchingWalls ? WallRunDuration : parkour.WallRunTimer;
        vel.Value = new Vector3(vel.Value.X, 0, vel.Value.Z);
    }

    private static bool HasWallOfHeight(Vector3 position, Vector3 direction, VoxelWorld voxelWorld, float minHeight)
    {
        Vector3 checkPos = position + direction * WallDetectRadius;
        int bx = (int)MathF.Floor(checkPos.X);
        int by = (int)MathF.Floor(checkPos.Y);
        int bz = (int)MathF.Floor(checkPos.Z);

        int consecutive = 0;
        for (int dy = 0; dy <= 3; dy++)
        {
            BlockId block = voxelWorld.GetBlock(bx, by + dy, bz);
            if (BlockRegistry.IsSolid(block))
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

    private static Vector3 CalculateMovement(ref CMoveInput input, ref CPhysics phys, ref CParkour parkour, ref CVelocity vel, float dt)
    {
        bool wantSprint = input.SprintHeld && !input.CrouchHeld && input.MoveDirection.Z > 0;

        if (wantSprint)
        {
            parkour.IsSprinting = true;
        }

        if (parkour.IsSprinting && !wantSprint && phys.IsGrounded)
        {
            float hSpeed = new Vector2(vel.Value.X, vel.Value.Z).Length();
            if (hSpeed <= WalkSpeed + 0.1f)
            {
                parkour.IsSprinting = false;
            }
        }

        if (parkour.WallSprintActive)
        {
            float hSpeed = new Vector2(vel.Value.X, vel.Value.Z).Length();
            if (phys.IsGrounded || hSpeed <= WalkSpeed)
            {
                parkour.WallSprintActive = false;
                parkour.IsSprinting = false;
            }
        }

        bool isSprinting = parkour.IsSprinting || parkour.WallSprintActive;
        bool isCrouching = input.CrouchHeld;

        float speed = phys.IsFlying ? FlySpeed : (isSprinting ? SprintSpeed : (isCrouching ? CrouchSpeed : WalkSpeed));

        if (parkour.IsWallRunning)
        {
            float yawRad = input.Yaw * MathHelper.Deg2Rad;
            Vector3 forward = new(MathF.Cos(yawRad), 0, MathF.Sin(yawRad));

            Vector3 wallParallel = Vector3.Normalize(Vector3.Cross(parkour.WallNormal, Vector3.UnitY));
            if (Vector3.Dot(wallParallel, forward) < 0)
                wallParallel = -wallParallel;

            return new Vector3(wallParallel.X * WallRunSpeed, 0, wallParallel.Z * WallRunSpeed);
        }

        float yawRad2 = input.Yaw * MathHelper.Deg2Rad;
        Vector3 forward2 = new(MathF.Cos(yawRad2), 0, MathF.Sin(yawRad2));
        Vector3 right2 = Vector3.Normalize(Vector3.Cross(forward2, Vector3.UnitY));

        Vector3 moveDir2 = forward2 * input.MoveDirection.Z + right2 * input.MoveDirection.X;
        if (moveDir2.LengthSquared() > 0.001f)
            moveDir2 = Vector3.Normalize(moveDir2);

        return moveDir2 * speed;
    }

    private static void HandleJump(ref CPosition pos, ref CMoveInput input, ref CVelocity vel, ref CPhysics phys, ref CParkour parkour, VoxelWorld voxelWorld)
    {
        if (phys.IsFlying)
        {
            if (input.CrouchHeld && phys.IsGrounded)
            {
                phys.IsFlying = false;
            }
            else if (input.FlyUpHeld)
            {
                vel.Value = new Vector3(vel.Value.X, FlySpeed, vel.Value.Z);
            }
            else if (input.FlyDownHeld)
            {
                vel.Value = new Vector3(vel.Value.X, -FlySpeed, vel.Value.Z);
            }
            return;
        }

        if (!input.JumpPressed) return;

        if (parkour.IsWallRunning)
        {
            Vector3 surfaceNormal = -parkour.WallNormal;
            Vector3 forwardDir = new Vector3(vel.Value.X, 0, vel.Value.Z);
            if (forwardDir.LengthSquared() > 0.001f)
                forwardDir = Vector3.Normalize(forwardDir);

            vel.Value = new Vector3(
                forwardDir.X * WallRunSpeed * 0.4f + surfaceNormal.X * WallRunKickForce,
                WallRunJumpForce,
                forwardDir.Z * WallRunSpeed * 0.4f + surfaceNormal.Z * WallRunKickForce);
            parkour.LastWallNormal = parkour.WallNormal;
            parkour.IsWallRunning = false;
            parkour.WallRunTimer = 0;
            parkour.JumpCount = 1;
            parkour.WallSprintActive = true;
            return;
        }

        if (!phys.IsGrounded)
        {
            Vector3 pushDir = GetWallPushDirection(pos.Value, voxelWorld);
            if (pushDir.LengthSquared() > 0.001f)
            {
                vel.Value = new Vector3(
                    vel.Value.X + pushDir.X * WallJumpPushForce,
                    vel.Value.Y,
                    vel.Value.Z + pushDir.Z * WallJumpPushForce);
            }
        }

        if (parkour.JumpCount < parkour.MaxJumps)
        {
            vel.Value = new Vector3(vel.Value.X, JumpForce, vel.Value.Z);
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

            if (BlockRegistry.IsSolid(voxelWorld.GetBlock(bx, by, bz)) ||
                BlockRegistry.IsSolid(voxelWorld.GetBlock(bx, by + 1, bz)))
            {
                push += dir;
            }
        }

        if (push.LengthSquared() > 0.001f)
            push = Vector3.Normalize(push);

        return push;
    }
}
