using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Water : BlockDefinition
{
    public override BlockData Data => new(BlockId.Water, "Water", false, true, 0f, new Vector3(0.2f, 0.4f, 0.9f), AtlasConfig.WaterTex, AtlasConfig.WaterTex, AtlasConfig.WaterTex, false, 0.9f, hasCollision: false);

    public override BlockMeshStrategy? MeshStrategy => FluidMeshStrategy.Instance;
}
