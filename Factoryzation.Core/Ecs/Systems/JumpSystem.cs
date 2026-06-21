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

            if (phys.IsGrounded)
            {
                parkour.JumpCount = 0;
                parkour.TimeSinceGrounded = 0;
                parkour.LastWallNormal = Vector3.Zero;
                parkour.WallSprintActive = false;
            }

            if (!parkour.IsWallRunning)
                return;

            parkour.WallRunTimer -= dt;
            if (parkour.WallRunTimer <= 0 || phys.IsGrounded)
            {
                parkour.IsWallRunning = false;
                parkour.WallRunTimer = 0;
            }
        });
    }
}
