using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Sand : BlockDefinition
{
    public override BlockData Data => new(BlockId.Sand, "Sand", true, false, 0.5f, Vector3.One, 7, 7, 7);
}
