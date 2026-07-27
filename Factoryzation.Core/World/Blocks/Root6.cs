using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Root6 : BlockDefinition
{
    public override BlockData Data => new(BlockId.Root6, "Root 6px", false, false, 2.0f, Vector3.One, AtlasConfig.WoodTex, AtlasConfig.WoodTex, AtlasConfig.WoodTex, true, 0.3f, true);

    public override BlockHitbox Hitbox => RootHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new RootMeshStrategy();
}
