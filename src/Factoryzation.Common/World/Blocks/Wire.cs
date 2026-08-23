using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class Wire : BlockDefinition
{
    public override BlockData Data => new(BlockId.Wire, "Wire", false, false, 0.5f, new Vector3(0.8f, 0.2f, 0.1f), AtlasConfig.DustoneTex, AtlasConfig.DustoneTex, AtlasConfig.DustoneTex);

    public override BlockHitbox Hitbox => WireHitbox.Instance;
    public override BlockMeshStrategy? MeshStrategy => new WireMeshStrategy();
}
