using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Leaves : BlockDefinition
{
    public override BlockData Data => new(BlockId.Leaves, "Leaves", true, true, 0.3f, Vector3.One, 5, 5, 5);
}
