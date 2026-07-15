using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Root6 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Root6, "Root 6px", true, false, 2.0f, Vector3.One, 2, 2, 2, true, 0.3f, true);

    public override BlockHitbox Hitbox => RootHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new RootMeshStrategy();
}
