using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class Lava : BlockDefinition
{
    public override BlockData Data => new(BlockId.Lava, "Lava", false, true, 0f, new Vector3(0.9f, 0.35f, 0.05f), AtlasConfig.LavaTex, AtlasConfig.LavaTex, AtlasConfig.LavaTex, false, 0.9f, hasCollision: false);

    public override BlockMeshStrategy? MeshStrategy => FluidMeshStrategy.Instance;
}
