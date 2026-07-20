using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Sapling : BlockDefinition
{
    public override BlockData Data => new(BlockId.Sapling, "Sapling", false, true, 0.1f, new Vector3(0.4f, 0.6f, 0.2f), AtlasConfig.LeavesTex, AtlasConfig.LeavesTex, AtlasConfig.LeavesTex, false, 0.15f);
}
