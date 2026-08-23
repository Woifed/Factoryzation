using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class Trunk12 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Trunk12, "Trunk 12px", false, false, 2.0f, Vector3.One, AtlasConfig.WoodTex, AtlasConfig.WoodTex, AtlasConfig.WoodTex, true, 0.75f, true);

    public override BlockHitbox Hitbox => new CenteredColumnHitbox(0.75f, 1.0f);

    public override BlockMeshStrategy? MeshStrategy => new TrunkMeshStrategy();
}
