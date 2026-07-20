using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Grass : BlockDefinition
{
    public override BlockData Data => new(BlockId.Grass, "Grass", true, false, 0.9f, Vector3.One, AtlasConfig.GrassTopTex, AtlasConfig.GrassSideTex, AtlasConfig.DirtTex);
}
