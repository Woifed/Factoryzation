using System.Numerics;
using Arch.Core;
using ArchWorld = Arch.Core.World;

namespace Factoryzation.Core.Ecs;

public static class GravitySystem
{
    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CVelocity, CPhysics, CParkour>();

    public static void Update(ArchWorld world, float dt)
    {
        world.Query(in PlayerQuery, (ref CVelocity vel, ref CPhysics phys, ref CParkour parkour) =>
        {
            if (phys.IsFlying)
            {
                vel.Value = new Vector3(vel.Value.X, vel.Value.Y * 0.9f, vel.Value.Z);
                return;
            }

            if (parkour.IsWallRunning)
            {
                vel.Value = new Vector3(vel.Value.X,
                    MathF.Max(vel.Value.Y + phys.Gravity * 0.3f * dt, -2f),
                    vel.Value.Z);
                return;
            }

            vel.Value = new Vector3(vel.Value.X,
                MathF.Max(vel.Value.Y + phys.Gravity * dt, phys.TerminalVelocity),
                vel.Value.Z);
        });
    }
}
