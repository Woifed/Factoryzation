using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Glass : BlockDefinition
{
    public override BlockData Data => new(BlockId.Glass, "Glass", true, true, 0.5f, Vector3.One, AtlasConfig.DustoneTex, AtlasConfig.DustoneTex, AtlasConfig.DustoneTex);
}
