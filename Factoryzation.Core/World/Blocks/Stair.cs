using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Stair : BlockDefinition
{
    public override BlockData Data => new(BlockId.Stair, "Stair", false, false, 1.5f, Vector3.One, AtlasConfig.FrameTex, AtlasConfig.FrameTex, AtlasConfig.FrameTex);

    public override BlockHitbox Hitbox => StairHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new StairMeshStrategy();
}
