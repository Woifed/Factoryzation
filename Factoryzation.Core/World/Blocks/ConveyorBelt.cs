using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class ConveyorBelt : BlockDefinition
{
    public override BlockData Data => new(BlockId.ConveyorBelt, "Conveyor Belt", true, false, 2.5f, new Vector3(0.4f, 0.4f, 0.1f), 1, 1, 1);
}
