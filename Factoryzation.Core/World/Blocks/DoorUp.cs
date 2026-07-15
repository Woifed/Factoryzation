using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class DoorUp : BlockDefinition
{
    public override BlockData Data => new(BlockId.DoorUp, "Door Up", true, true, 1.5f, Vector3.One, 9, 9, 9);

    public override BlockHitbox Hitbox => DoorHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new DoorMeshStrategy();
}
