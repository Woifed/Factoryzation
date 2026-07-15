using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Trunk4 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Trunk4, "Trunk 4px", true, false, 2.0f, Vector3.One, 2, 2, 2, true, 0.25f, true);

    public override BlockHitbox Hitbox => new CenteredColumnHitbox(0.25f, 1.0f);
}
