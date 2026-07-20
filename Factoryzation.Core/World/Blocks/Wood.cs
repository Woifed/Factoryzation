using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Wood : BlockDefinition
{
    public override BlockData Data => new(BlockId.Wood, "Wood", true, false, 2.0f, Vector3.One, AtlasConfig.WoodTex, AtlasConfig.WoodTex, AtlasConfig.WoodTex);

    public override BlockMeshStrategy? MeshStrategy => new TrunkMeshStrategy();
}
