using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Water : BlockDefinition
{
    public override BlockData Data => new(BlockId.Water, "Water", false, true, 0f, new Vector3(0.2f, 0.4f, 0.9f), 14, 14, 14, false, 0.9f);
}
