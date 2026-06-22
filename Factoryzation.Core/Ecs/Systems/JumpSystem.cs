using System.Numerics;
using Arch.Core;
using ArchWorld = Arch.Core.World;

namespace Factoryzation.Core.Ecs;

public static class JumpSystem
{
    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CVelocity, CPhysics, CParkour>();

    public static void Update(ArchWorld world, float dt)
    {
        world.Query(in PlayerQuery, (ref CVelocity vel, ref CPhysics phys, ref CParkour parkour) =>
        {
            parkour.TimeSinceGrounded += dt;

            if (parkour.WallJumpBoostTimer > 0)
                parkour.WallJumpBoostTimer -= dt;

            if (phys.IsGrounded)
            {
                if (parkour.IsWallRunning)
                    Console.WriteLine("[JumpSystem] Grounded while wall running! Resetting state");
                parkour.JumpCount = 0;
                parkour.TimeSinceGrounded = 0;
                parkour.LastWallNormal = Vector3.Zero;
                parkour.WallSprintActive = false;
                parkour.WallJumpBoostTimer = 0;
                parkour.WallJumpKickVelocity = Vector3.Zero;
            }

            if (!parkour.IsWallRunning)
                return;

            parkour.WallRunTimer -= dt;
            Console.WriteLine($"[JumpSystem] WallRun tick: timer={parkour.WallRunTimer:F3} grounded={phys.IsGrounded}");
        });
    }
}
