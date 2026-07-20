using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Assembler : BlockDefinition
{
    public override BlockData Data => new(BlockId.Assembler, "Assembler", true, false, 8.0f, new Vector3(0.5f, 0.5f, 0.7f), AtlasConfig.DustoneTex, AtlasConfig.DustoneTex, AtlasConfig.DustoneTex);
}
