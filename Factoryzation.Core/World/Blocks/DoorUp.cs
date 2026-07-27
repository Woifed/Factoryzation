using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class DoorUp : BlockDefinition
{
    public override BlockData Data => new(BlockId.DoorUp, "Door Up", false, true, 1.5f, Vector3.One, AtlasConfig.DoorUpTex, AtlasConfig.DoorUpTex, AtlasConfig.DoorUpTex);

    public override BlockHitbox Hitbox => DoorHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new DoorMeshStrategy();
}
