using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Grass : BlockDefinition
{
    public override BlockData Data => new(BlockId.Grass, "Grass", true, false, 0.9f, new Vector3(1.0f, 0.776f, 0.451f), AtlasConfig.GrassTopTex, AtlasConfig.GrassSideTex, AtlasConfig.DirtTex);
    public override BlockMeshStrategy? MeshStrategy => GrassMeshStrategy.Instance;
}
