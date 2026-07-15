using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Trunk8 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Trunk8, "Trunk 8px", true, false, 2.0f, Vector3.One, 2, 2, 2, true, 0.5f, true);

    public override BlockHitbox Hitbox => new CenteredColumnHitbox(0.5f, 1.0f);
}
