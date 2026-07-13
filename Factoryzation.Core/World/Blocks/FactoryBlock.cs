using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class FactoryBlock : BlockDefinition
{
    public override BlockData Data => new(BlockId.FactoryBlock, "Factory Block", true, false, 5.0f, new Vector3(0.6f, 0.6f, 0.65f), 0, 0, 0);
}
