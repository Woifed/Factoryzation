using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Grass : BlockDefinition
{
    private static readonly Vector3 GrassBlockTopColor = new(1.0f, 0.776f, 0.451f);

    public override BlockData Data => new(BlockId.Grass, "Grass", true, false, 0.9f, GrassBlockTopColor, AtlasConfig.GrassTopTex, AtlasConfig.GrassSideTex, AtlasConfig.DirtTex);
    public override BlockMeshStrategy? MeshStrategy => GrassBlockMeshStrategy.Instance;
}
