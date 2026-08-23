using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class Sand : BlockDefinition
{
    public override BlockData Data => new(BlockId.Sand, "Sand", true, false, 0.5f, Vector3.One, AtlasConfig.SandTex, AtlasConfig.SandTex, AtlasConfig.SandTex);
}
