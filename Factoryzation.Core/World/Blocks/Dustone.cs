using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Dustone : BlockDefinition
{
    public override BlockData Data => new(BlockId.Dustone, "Dustone", true, false, 3.0f, Vector3.One, 0, 0, 0);
}
