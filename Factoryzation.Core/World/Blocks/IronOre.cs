using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class IronOre : BlockDefinition
{
    public override BlockData Data => new(BlockId.IronOre, "Iron Ore", true, false, 4.0f, new Vector3(0.6f, 0.5f, 0.4f), 0, 0, 0);
}
