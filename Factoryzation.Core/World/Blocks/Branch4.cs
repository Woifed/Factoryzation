using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Branch4 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Branch4, "Branch 4px", true, false, 2.0f, Vector3.One, 2, 2, 2, true, 0.2f, true);

    public override BlockHitbox Hitbox => BranchHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new BranchMeshStrategy();
}
