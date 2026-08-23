using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class Dustone : BlockDefinition
{
    public override BlockData Data => new(BlockId.Dustone, "Dustone", true, false, 3.0f, Vector3.One, AtlasConfig.DustoneTex, AtlasConfig.DustoneTex, AtlasConfig.DustoneTex);
}
