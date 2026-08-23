using System.Numerics;
using Arch.Core;
using ArchWorld = Arch.Core.World;
using Factoryzation.Common.Math;
namespace Factoryzation.Game.Ecs;

using Factoryzation.Common.Ecs;

public static class PlayerInputSystem
{
    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CMoveInput, CVelocity, CPhysics, CParkour, CArmor>()
        .WithNone<CRemotePlayer>();

    public static void Update(ArchWorld world, float dt)
    {
        world.Query(in PlayerQuery, (Entity entity, ref CMoveInput input, ref CVelocity vel, ref CPhysics phys, ref CParkour parkour, ref CArmor armor) =>
        {
            armor.ToolSpeedMultiplier = armor.Type == ArmorType.Mining ? 2.0f : 1.0f;
            parkour.MaxJumps = armor.Type == ArmorType.Parkour ? 2 : 1;
        });
    }
}
