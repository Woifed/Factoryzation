using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Root4 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Root4, "Root 4px", true, false, 2.0f, Vector3.One, 2, 2, 2, true, 0.2f, true);

    public override BlockHitbox Hitbox => RootHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new RootMeshStrategy();
}
