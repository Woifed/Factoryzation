using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class HorizontalPlate : BlockDefinition
{
    public override BlockData Data => new(BlockId.HorizontalPlate, "Horiz. Plate", false, false, 1.0f, Vector3.One, AtlasConfig.FrameTex, AtlasConfig.FrameTex, AtlasConfig.FrameTex);

    public override BlockHitbox Hitbox => HorizontalPlateHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new PlateMeshStrategy(PlateAxis.Horizontal, 0.5f);
}
