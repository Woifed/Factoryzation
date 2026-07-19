using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Lava : BlockDefinition
{
    public override BlockData Data => new(BlockId.Lava, "Lava", false, true, 0f, new Vector3(0.9f, 0.35f, 0.05f), 15, 15, 15, false, 0.9f);
}
