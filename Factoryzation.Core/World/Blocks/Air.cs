using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Air : BlockDefinition
{
    public override BlockData Data => new(BlockId.Air, "Air", false, true, 0f, Vector3.Zero, hasCollision: false);
}
