using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Dustone : BlockDefinition
{
    public override BlockData Data => new(BlockId.Dustone, "Dustone", true, false, 3.0f, Vector3.One, AtlasConfig.DustoneTex, AtlasConfig.DustoneTex, AtlasConfig.DustoneTex);
}
