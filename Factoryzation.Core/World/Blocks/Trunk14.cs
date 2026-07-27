using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Trunk14 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Trunk14, "Trunk 14px", false, false, 2.0f, Vector3.One, AtlasConfig.WoodTex, AtlasConfig.WoodTex, AtlasConfig.WoodTex, true, 0.875f, true);

    public override BlockHitbox Hitbox => new CenteredColumnHitbox(0.875f, 1.0f);

    public override BlockMeshStrategy? MeshStrategy => new TrunkMeshStrategy();
}
