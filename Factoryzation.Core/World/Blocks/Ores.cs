using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class IronOre : BlockDefinition
{
    public override BlockData Data => new(BlockId.IronOre, "Iron Ore", true, false, 4.0f, new Vector3(0.6f, 0.5f, 0.4f), 0, 0, 0);
}

public sealed class CoalOre : BlockDefinition
{
    public override BlockData Data => new(BlockId.CoalOre, "Coal Ore", true, false, 3.5f, new Vector3(0.2f, 0.2f, 0.2f), 12, 12, 12);
}

public sealed class CopperOre : BlockDefinition
{
    public override BlockData Data => new(BlockId.CopperOre, "Copper Ore", true, false, 3.8f, new Vector3(0.7f, 0.5f, 0.35f), 13, 13, 13);
}
