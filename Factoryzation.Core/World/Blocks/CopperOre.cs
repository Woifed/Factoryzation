using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class CopperOre : BlockDefinition
{
    public override BlockData Data => new(BlockId.CopperOre, "Copper Ore", true, false, 3.8f, new Vector3(0.75f, 0.45f, 0.2f), 0, 0, 0);
}
