using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Grass : BlockDefinition
{
    public override BlockData Data => new(BlockId.Grass, "Grass", true, false, 0.9f, Vector3.One, 3, 4, 1);
}
