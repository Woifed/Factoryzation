using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Root : BlockDefinition
{
    public override BlockData Data => new(BlockId.Root, "Root", true, false, 2.0f, Vector3.One, 2, 2, 2, true, 0.5f, true);

    public override BlockHitbox Hitbox => RootHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new RootMeshStrategy();
}
