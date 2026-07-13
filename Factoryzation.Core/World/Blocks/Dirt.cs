using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Dirt : BlockDefinition
{
    public override BlockData Data => new(BlockId.Dirt, "Dirt", true, false, 0.75f, Vector3.One, 1, 1, 1);
}
