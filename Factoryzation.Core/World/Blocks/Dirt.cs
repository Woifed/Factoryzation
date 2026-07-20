using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Dirt : BlockDefinition
{
    public override BlockData Data => new(BlockId.Dirt, "Dirt", true, false, 0.75f, Vector3.One, AtlasConfig.DirtTex, AtlasConfig.DirtTex, AtlasConfig.DirtTex);
}
