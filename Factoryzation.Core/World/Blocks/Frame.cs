using System.Numerics;

namespace Factoryzation.Core.World.Blocks;

public sealed class Frame : BlockDefinition
{
    public override BlockData Data => new(BlockId.Frame, "Frame", true, true, 1.0f, Vector3.One, 11, 11, 11);

    public override BlockMeshStrategy? MeshStrategy => new FrameMeshStrategy();
}
