using System.Numerics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Blocks;

using Factoryzation.Common.World.Strategies;

public sealed class Frame : BlockDefinition
{
    public override BlockData Data => new(BlockId.Frame, "Frame", true, true, 1.0f, Vector3.One, AtlasConfig.FrameTex, AtlasConfig.FrameTex, AtlasConfig.FrameTex);

    public override BlockMeshStrategy? MeshStrategy => new FrameMeshStrategy();
}
