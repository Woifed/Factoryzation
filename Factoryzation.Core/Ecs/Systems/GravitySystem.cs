using System.Numerics;
using Arch.Core;
using ArchWorld = Arch.Core.World;

namespace Factoryzation.Core.Ecs;

public static class GravitySystem
{
    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CVelocity, CPhysics, CParkour, CPlayerScale>();

    public static void Update(ArchWorld world, float dt, float speedScale = 1f)
    {
        world.Query(in PlayerQuery, (ref CVelocity vel, ref CPhysics phys, ref CParkour parkour, ref CPlayerScale scale) =>
        {
            float s = scale.Value;

            if (parkour.State == PlayerMovementState.Flying)
            {
                vel.Value = new Vector3(vel.Value.X, vel.Value.Y * 0.9f, vel.Value.Z);
                return;
            }

            if (parkour.State == PlayerMovementState.WallRunning)
            {
                vel.Value = new Vector3(vel.Value.X,
                    MathF.Max(vel.Value.Y + phys.Gravity * s * 0.3f * speedScale * dt, -2f * s * speedScale),
                    vel.Value.Z);
                return;
            }

            vel.Value = new Vector3(vel.Value.X,
                MathF.Max(vel.Value.Y + phys.Gravity * s * speedScale * dt, phys.TerminalVelocity * s * speedScale),
                vel.Value.Z);
        });
    }
}
