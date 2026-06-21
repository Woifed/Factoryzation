using System.Numerics;
using Arch.Core;
using ArchWorld = Arch.Core.World;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.Ecs;

public static class MovementSystem
{
    private const float WalkSpeed = 4.317f;
    private const float SprintSpeed = 5.612f;
    private const float CrouchSpeed = 1.3f;
    private const float FlySpeed = 10.8f;
    private const float JumpForce = 8.5f;
    private const float DashSpeed = 20f;
    private const float DashDuration = 0.2f;
    private const float DashCooldown = 1.0f;
    private const float WallRunDuration = 1.5f;
    private const float WallRunSpeed = 6f;

    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CMoveInput, CVelocity, CPhysics, CParkour, CArmor>();

    public static void Update(ArchWorld world, float dt)
    {
        world.Query(in PlayerQuery, (ref CMoveInput input, ref CVelocity vel, ref CPhysics phys, ref CParkour parkour, ref CArmor armor) =>
        {
            parkour.DashCooldownTimer = MathF.Max(0, parkour.DashCooldownTimer - dt);
            parkour.DashTimer = MathF.Max(0, parkour.DashTimer - dt);

            HandleDash(ref input, ref vel, ref parkour, armor);
            HandleWallRun(ref vel, ref phys, ref parkour, input, armor, dt);

            Vector3 horizontalVelocity = CalculateMovement(ref input, ref phys, ref parkour, ref vel, dt);

            vel.Value = new Vector3(horizontalVelocity.X, vel.Value.Y, horizontalVelocity.Z);

            HandleJump(ref input, ref vel, ref phys, ref parkour);

            if (parkour.DashTimer > 0)
            {
                vel.Value = new Vector3(parkour.WallNormal.X != 0 || parkour.WallNormal.Z != 0
                    ? parkour.WallNormal.X : vel.Value.X,
                    vel.Value.Y,
                    parkour.WallNormal.Z != 0 ? parkour.WallNormal.Z : vel.Value.Z);
            }
        });
    }

    private static void HandleDash(ref CMoveInput input, ref CVelocity vel, ref CParkour parkour, CArmor armor)
    {
        if (armor.Type != ArmorType.Parkour) return;

        if (input.DashPressed && parkour.DashCooldownTimer <= 0 && input.MoveDirection.LengthSquared() > 0.01f)
        {
            float yawRad = input.Yaw * MathHelper.Deg2Rad;
            Vector3 forward = new(MathF.Cos(yawRad), 0, MathF.Sin(yawRad));
            Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));

            parkour.WallNormal = Vector3.Normalize(forward * input.MoveDirection.Z + right * input.MoveDirection.X);
            parkour.DashTimer = DashDuration;
            parkour.DashCooldownTimer = DashCooldown;
        }
    }

    private static void HandleWallRun(ref CVelocity vel, ref CPhysics phys, ref CParkour parkour, CMoveInput input, CArmor armor, float dt)
    {
        if (armor.Type != ArmorType.Parkour)
        {
            parkour.IsWallRunning = false;
            return;
        }

        if (parkour.IsWallRunning)
        {
            if (parkour.WallRunTimer <= 0 || phys.IsGrounded)
            {
                parkour.IsWallRunning = false;
                parkour.WallRunTimer = 0;
            }
            return;
        }

        if (phys.IsGrounded || vel.Value.Y > 0) return;
        if (parkour.TimeSinceGrounded < 0.15f || parkour.TimeSinceGrounded > 0.8f) return;

        float yawRad = input.Yaw * MathHelper.Deg2Rad;
        Vector3 forward = new(MathF.Cos(yawRad), 0, MathF.Sin(yawRad));
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));

        parkour.WallNormal = -right;
        parkour.IsWallRunning = true;
        parkour.WallRunTimer = WallRunDuration;
        vel.Value = new Vector3(vel.Value.X, MathF.Max(vel.Value.Y, 1f), vel.Value.Z);
    }

    private static Vector3 CalculateMovement(ref CMoveInput input, ref CPhysics phys, ref CParkour parkour, ref CVelocity vel, float dt)
    {
        bool isSprinting = input.SprintHeld && !input.CrouchHeld && input.MoveDirection.Z > 0;
        bool isCrouching = input.CrouchHeld;

        float speed = phys.IsFlying ? FlySpeed : (isSprinting ? SprintSpeed : (isCrouching ? CrouchSpeed : WalkSpeed));

        if (parkour.IsWallRunning)
            speed = WallRunSpeed;

        if (parkour.DashTimer > 0)
            return parkour.WallNormal * DashSpeed;

        float yawRad = input.Yaw * MathHelper.Deg2Rad;
        Vector3 forward = new(MathF.Cos(yawRad), 0, MathF.Sin(yawRad));
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));

        Vector3 moveDir = forward * input.MoveDirection.Z + right * input.MoveDirection.X;
        if (moveDir.LengthSquared() > 0.001f)
            moveDir = Vector3.Normalize(moveDir);

        return moveDir * speed;
    }

    private static void HandleJump(ref CMoveInput input, ref CVelocity vel, ref CPhysics phys, ref CParkour parkour)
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
            vel.Value = new Vector3(
                vel.Value.X + parkour.WallNormal.X * 8f,
                JumpForce * 0.85f,
                vel.Value.Z + parkour.WallNormal.Z * 8f);
            parkour.IsWallRunning = false;
            parkour.WallRunTimer = 0;
            parkour.JumpCount = 1;
            return;
        }

        if (parkour.JumpCount < parkour.MaxJumps)
        {
            vel.Value = new Vector3(vel.Value.X, JumpForce, vel.Value.Z);
            parkour.JumpCount++;
        }
    }
}
