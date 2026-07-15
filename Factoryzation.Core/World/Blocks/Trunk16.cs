using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Trunk16 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Trunk16, "Trunk 16px", true, false, 2.0f, Vector3.One, 2, 2, 2, true, 1.0f, true);

    public override BlockHitbox Hitbox => new CenteredColumnHitbox(1.0f, 1.0f);
}
