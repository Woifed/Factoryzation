using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Trunk12 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Trunk12, "Trunk 12px", true, false, 2.0f, Vector3.One, 2, 2, 2, true, 0.75f, true);

    public override BlockHitbox Hitbox => new CenteredColumnHitbox(0.75f, 1.0f);
}
