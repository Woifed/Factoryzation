using System.Numerics;
using Arch.Core;
using ArchWorld = Arch.Core.World;

namespace Factoryzation.Game.Ecs;

using Factoryzation.Common.Ecs;

public static class GravitySystem
{
    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CVelocity, CPhysics, CParkour, CPlayerScale, CGravity>()
        .WithNone<CRemotePlayer>();

    public static void Update(ArchWorld world, float dt, float speedScale = 1f)
    {
        world.Query(in PlayerQuery, (ref CVelocity vel, ref CPhysics phys, ref CParkour parkour, ref CPlayerScale scale, ref CGravity gravity) =>
        {
            float s = scale.Value;
            Vector3 g = gravity.Dir;

            if (parkour.State == PlayerMovementState.Flying)
            {
                float flyAlong = Vector3.Dot(vel.Value, g);
                vel.Value = vel.Value - g * flyAlong * 0.1f;
                return;
            }

            float accel = -phys.Gravity * s * speedScale * dt;
            float terminal = -phys.TerminalVelocity * s * speedScale;

            float alongVel = Vector3.Dot(vel.Value, g);
            Vector3 perp = vel.Value - g * alongVel;

            if (parkour.State == PlayerMovementState.WallRunning)
                accel *= 0.3f;

            float newAlongVel = alongVel + accel;
            if (newAlongVel > terminal)
                newAlongVel = terminal;

            vel.Value = perp + g * newAlongVel;
        });
    }
}
