using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Branch6 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Branch6, "Branch 6px", true, false, 2.0f, Vector3.One, 2, 2, 2, true, 0.3f, true);

    public override BlockHitbox Hitbox => BranchHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new BranchMeshStrategy();
}
