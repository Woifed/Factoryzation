using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class SmallRock6 : BlockDefinition
{
    public override BlockData Data => new(BlockId.SmallRock6, "Small Rock 6px", false, false, 2.0f, Vector3.One, AtlasConfig.DustoneTex, AtlasConfig.DustoneTex, AtlasConfig.DustoneTex, true, 0.3f, true);

    public override BlockHitbox Hitbox => RockHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => RockMeshStrategy.Instance;
}
