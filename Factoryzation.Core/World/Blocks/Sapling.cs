using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Sapling : BlockDefinition
{
    public override BlockData Data => new(BlockId.Sapling, "Sapling", false, true, 0.1f, new Vector3(0.4f, 0.6f, 0.2f), 5, 5, 5, false, 0.15f);
}
