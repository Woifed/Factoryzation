using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class Root : BlockDefinition
{
    public override BlockData Data => new(BlockId.Root, "Root", false, false, 2.0f, Vector3.One, AtlasConfig.WoodTex, AtlasConfig.WoodTex, AtlasConfig.WoodTex, true, 0.5f, true);

    public override BlockHitbox Hitbox => RootHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new RootMeshStrategy();
}
