using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class CoalOre : BlockDefinition
{
    public override BlockData Data => new(BlockId.CoalOre, "Coal Ore", true, false, 3.5f, new Vector3(0.2f, 0.2f, 0.2f), 0, 0, 0);
}
