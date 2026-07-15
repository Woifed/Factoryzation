using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Trunk10 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Trunk10, "Trunk 10px", true, false, 2.0f, Vector3.One, 2, 2, 2, true, 0.625f, true);

    public override BlockHitbox Hitbox => new CenteredColumnHitbox(0.625f, 1.0f);
}
