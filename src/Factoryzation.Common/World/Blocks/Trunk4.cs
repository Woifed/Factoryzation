using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class Trunk4 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Trunk4, "Trunk 4px", false, false, 2.0f, Vector3.One, AtlasConfig.WoodTex, AtlasConfig.WoodTex, AtlasConfig.WoodTex, true, 0.25f, true);

    public override BlockHitbox Hitbox => new CenteredColumnHitbox(0.25f, 1.0f);

    public override BlockMeshStrategy? MeshStrategy => new TrunkMeshStrategy();
}
