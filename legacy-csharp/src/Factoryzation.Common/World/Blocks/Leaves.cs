using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class Leaves : BlockDefinition
{
    public override BlockData Data => new(BlockId.Leaves, "Leaves", false, true, 0.3f, Vector3.One, AtlasConfig.LeavesTex, AtlasConfig.LeavesTex, AtlasConfig.LeavesTex);
}
