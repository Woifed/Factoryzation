using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Leaves : BlockDefinition
{
    public override BlockData Data => new(BlockId.Leaves, "Leaves", false, true, 0.3f, Vector3.One, AtlasConfig.LeavesTex, AtlasConfig.LeavesTex, AtlasConfig.LeavesTex);
}
