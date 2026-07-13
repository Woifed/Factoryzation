using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Bed : BlockDefinition
{
    public override BlockData Data => new(BlockId.Bed, "Bed", true, false, 1.0f, new Vector3(0.7f, 0.15f, 0.15f), 1, 1, 1);
}
