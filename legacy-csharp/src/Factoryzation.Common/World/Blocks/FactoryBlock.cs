using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class FactoryBlock : BlockDefinition
{
    public override BlockData Data => new(BlockId.FactoryBlock, "Factory Block", true, false, 5.0f, new Vector3(0.6f, 0.6f, 0.65f), AtlasConfig.DustoneTex, AtlasConfig.DustoneTex, AtlasConfig.DustoneTex);
}
