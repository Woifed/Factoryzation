using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Root8 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Root8, "Root 8px", true, false, 2.0f, Vector3.One, 2, 2, 2, true, 0.4f, true);

    public override BlockHitbox Hitbox => RootHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new RootMeshStrategy();
}
