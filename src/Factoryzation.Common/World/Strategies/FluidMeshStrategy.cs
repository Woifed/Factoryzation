using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Strategies;

/// <summary>Fluid block (water/lava): single-layer, depth-based AO, foam UVs.</summary>
public class FluidMeshStrategy : CubeMeshStrategy
{
    public new static readonly FluidMeshStrategy Instance = new();

    protected override (float sx, float sy, float sz) GetRenderSize(
        BlockId blockId, Func<int, int, int, BlockId> getWorldBlock, int wx, int wy, int wz)
    {
        float blockSize = BlockRegistry.GetSize(blockId);
        return (1.0f, blockSize, 1.0f);
    }

    protected override (float ox, float oy, float oz) GetRenderOffset(float sizeX, float sizeY, float sizeZ)
        => (0f, 0f, 0f);

    protected override bool ShouldSkipNeighborFace(
        BlockId neighbor, int face, float currentAxisSize, float neighborAxisSize,
        bool fillsPerpendicular, float sizeX, float sizeY, float sizeZ)
    {
        if (BlockClassifier.IsFluid(neighbor)) return true;
        return base.ShouldSkipNeighborFace(neighbor, face, currentAxisSize, neighborAxisSize, fillsPerpendicular, sizeX, sizeY, sizeZ);
    }

    protected override float GetVertexAO(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, int face, int vertex, BlockId blockId)
        => ChunkMesher.ComputeFluidDepth(getWorldBlock, wx, wy, wz);

    protected override (float u, float v) GetVertexUV(
        BlockId blockId, int face, int vertex,
        float uMin, float uMax, float vMin, float vMax,
        float sizeX, float sizeY,
        Func<int, int, int, BlockId> getWorldBlock, int wx, int wy, int wz)
    {
        if (face == 2)
        {
            var edgeUV = ChunkMesher.ComputeFluidTopFaceEdgeUV(getWorldBlock, wx, wy, wz, vertex);
            return (edgeUV.u, edgeUV.v);
        }

        // Side faces use a zeroed UV so the foam shader (which multiplies by
        // fragUV^2) produces no foam here.
        return (0f, 0f);
    }
}
