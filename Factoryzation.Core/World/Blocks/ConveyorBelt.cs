using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class ConveyorBelt : BlockDefinition
{
    public override BlockData Data => new(BlockId.ConveyorBelt, "Conveyor Belt", true, false, 2.5f, new Vector3(0.4f, 0.4f, 0.1f), AtlasConfig.DirtTex, AtlasConfig.DirtTex, AtlasConfig.DirtTex);
}
