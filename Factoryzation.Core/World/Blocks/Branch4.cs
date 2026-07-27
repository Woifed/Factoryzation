using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Branch4 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Branch4, "Branch 4px", false, false, 2.0f, Vector3.One, AtlasConfig.WoodTex, AtlasConfig.WoodTex, AtlasConfig.WoodTex, true, 0.2f, true);

    public override BlockHitbox Hitbox => BranchHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new BranchMeshStrategy();
}
