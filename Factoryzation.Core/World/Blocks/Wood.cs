using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Wood : BlockDefinition
{
    public override BlockData Data => new(BlockId.Wood, "Wood", true, false, 2.0f, Vector3.One, 2, 2, 2);
}
