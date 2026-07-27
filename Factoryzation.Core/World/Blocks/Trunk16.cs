using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Trunk16 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Trunk16, "Trunk 16px", false, false, 2.0f, Vector3.One, AtlasConfig.WoodTex, AtlasConfig.WoodTex, AtlasConfig.WoodTex, true, 1.0f, true);

    public override BlockHitbox Hitbox => new CenteredColumnHitbox(1.0f, 1.0f);

    public override BlockMeshStrategy? MeshStrategy => new TrunkMeshStrategy();
}
