using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Wire : BlockDefinition
{
    public override BlockData Data => new(BlockId.Wire, "Wire", false, false, 0.5f, new Vector3(0.8f, 0.2f, 0.1f), AtlasConfig.DustoneTex, AtlasConfig.DustoneTex, AtlasConfig.DustoneTex);

    public override BlockHitbox Hitbox => WireHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new WireMeshStrategy();
}
