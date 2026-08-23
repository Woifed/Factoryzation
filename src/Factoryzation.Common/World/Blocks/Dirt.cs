using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class Dirt : BlockDefinition
{
    public override BlockData Data => new(BlockId.Dirt, "Dirt", true, false, 0.75f, Vector3.One, AtlasConfig.DirtTex, AtlasConfig.DirtTex, AtlasConfig.DirtTex);
}
