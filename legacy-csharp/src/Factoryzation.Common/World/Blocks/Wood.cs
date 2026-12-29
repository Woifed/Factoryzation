using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class Wood : BlockDefinition
{
    public override BlockData Data => new(BlockId.Wood, "Wood", true, false, 2.0f, Vector3.One, AtlasConfig.WoodTex, AtlasConfig.WoodTex, AtlasConfig.WoodTex);

    public override BlockMeshStrategy? MeshStrategy => new TrunkMeshStrategy();
}
