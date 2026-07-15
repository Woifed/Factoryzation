using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Stair : BlockDefinition
{
    public override BlockData Data => new(BlockId.Stair, "Stair", true, false, 1.5f, Vector3.One, 11, 11, 11);

    public override BlockHitbox Hitbox => StairHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new StairMeshStrategy();
}
