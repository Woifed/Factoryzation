using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class VerticalPlate : BlockDefinition
{
    public override BlockData Data => new(BlockId.VerticalPlate, "Vert. Plate", false, false, 1.0f, Vector3.One, AtlasConfig.FrameTex, AtlasConfig.FrameTex, AtlasConfig.FrameTex);

    public override BlockHitbox Hitbox => VerticalPlateHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new PlateMeshStrategy(PlateAxis.VerticalX, 0.5f);
}
