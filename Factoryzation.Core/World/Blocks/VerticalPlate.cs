using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class VerticalPlate : BlockDefinition
{
    public override BlockData Data => new(BlockId.VerticalPlate, "Vert. Plate", false, false, 1.0f, Vector3.One, AtlasConfig.FrameTex, AtlasConfig.FrameTex, AtlasConfig.FrameTex);

    public override BlockHitbox Hitbox => VerticalPlateHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new PlateMeshStrategy(PlateAxis.VerticalX, 0.5f);
}
