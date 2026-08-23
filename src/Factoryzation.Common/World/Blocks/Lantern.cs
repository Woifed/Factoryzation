using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class Lantern : BlockDefinition
{
    public override BlockData Data => new(BlockId.Lantern, "Lantern", false, true, 0.2f, Vector3.One,
        AtlasConfig.GlassTex, AtlasConfig.GlassTex, AtlasConfig.GlassTex,
        breakable: true, size: 0.5f, hasCollision: false);

    public override BlockHitbox Hitbox => LanternHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => null;
}
