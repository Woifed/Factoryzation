using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Glass : BlockDefinition
{
    public override BlockData Data => new(BlockId.Glass, "Glass", true, true, 0.5f, Vector3.One, 0, 0, 0);
}
