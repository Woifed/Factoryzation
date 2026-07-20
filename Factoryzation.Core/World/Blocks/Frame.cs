using System.Numerics;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World.Blocks;

public sealed class Frame : BlockDefinition
{
    public override BlockData Data => new(BlockId.Frame, "Frame", true, true, 1.0f, Vector3.One, AtlasConfig.FrameTex, AtlasConfig.FrameTex, AtlasConfig.FrameTex);

    public override BlockMeshStrategy? MeshStrategy => new FrameMeshStrategy();
}
