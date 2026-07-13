using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class VerticalPlate : BlockDefinition
{
    public override BlockData Data => new(BlockId.VerticalPlate, "Vert. Plate", true, false, 1.0f, Vector3.One, 11, 11, 11);
}
