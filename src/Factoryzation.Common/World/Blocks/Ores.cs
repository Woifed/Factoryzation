using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class IronOre : BlockDefinition
{
    public override BlockData Data => new(BlockId.IronOre, "Iron Ore", true, false, 4.0f, Vector3.One, AtlasConfig.IronOreTex, AtlasConfig.IronOreTex, AtlasConfig.IronOreTex);
}

public sealed class CoalOre : BlockDefinition
{
    public override BlockData Data => new(BlockId.CoalOre, "Coal Ore", true, false, 3.5f, Vector3.One, AtlasConfig.CoalOreTex, AtlasConfig.CoalOreTex, AtlasConfig.CoalOreTex);
}

public sealed class CopperOre : BlockDefinition
{
    public override BlockData Data => new(BlockId.CopperOre, "Copper Ore", true, false, 3.8f, Vector3.One, AtlasConfig.CopperOreTex, AtlasConfig.CopperOreTex, AtlasConfig.CopperOreTex);
}
