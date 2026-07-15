using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Branch : BlockDefinition
{
    public override BlockData Data => new(BlockId.Branch, "Branch", true, false, 2.0f, Vector3.One, 2, 2, 2, true, 0.5f, true);

    public override BlockHitbox Hitbox => BranchHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new BranchMeshStrategy();
}
