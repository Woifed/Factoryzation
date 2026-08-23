using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class Glass : BlockDefinition
{
    public override BlockData Data => new(BlockId.Glass, "Glass", false, true, 0.5f, Vector3.One, AtlasConfig.GlassTex, AtlasConfig.GlassTex, AtlasConfig.GlassTex);

    public override BlockMeshStrategy? MeshStrategy => GlassMeshStrategy.Instance;
}
