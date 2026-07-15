using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Trunk14 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Trunk14, "Trunk 14px", true, false, 2.0f, Vector3.One, 2, 2, 2, true, 0.875f, true);

    public override BlockHitbox Hitbox => new CenteredColumnHitbox(0.875f, 1.0f);
}
