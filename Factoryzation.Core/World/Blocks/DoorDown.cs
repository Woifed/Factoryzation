using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class DoorDown : BlockDefinition
{
    public override BlockData Data => new(BlockId.DoorDown, "Door Down", true, true, 1.5f, Vector3.One, 8, 8, 8);

    public override BlockHitbox Hitbox => DoorHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new DoorMeshStrategy();
}
