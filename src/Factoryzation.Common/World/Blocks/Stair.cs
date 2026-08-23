using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class Stair : BlockDefinition
{
    public override BlockData Data => new(BlockId.Stair, "Stair", false, false, 1.5f, Vector3.One, AtlasConfig.FrameTex, AtlasConfig.FrameTex, AtlasConfig.FrameTex);

    public override BlockHitbox Hitbox => StairHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new StairMeshStrategy();
}
