using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class HorizontalPlate : BlockDefinition
{
    public override BlockData Data => new(BlockId.HorizontalPlate, "Horiz. Plate", true, false, 1.0f, Vector3.One, 11, 11, 11);

    public override BlockHitbox Hitbox => HorizontalPlateHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new PlateMeshStrategy(PlateAxis.Horizontal, 0.5f);
}
