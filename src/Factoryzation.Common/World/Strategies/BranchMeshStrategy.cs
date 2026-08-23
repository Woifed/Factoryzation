using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Strategies;

public class BranchMeshStrategy : BlockMeshStrategy
{
    protected override bool IsSolidNeighbor(BlockId id)
        => id != BlockId.Air && BlockRegistry.IsSolid(id) && !BlockClassifier.IsBranchOrRoot(id);

    public override void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0,
        HashSet<(int X, int Y, int Z)>? exposedLogTops = null)
    {
        Vector4 uvRect = uvRects[0];
        float blockSize = BlockRegistry.GetSize(blockId);
        bool[] conn = MeshBuilder.GetBranchConnections(getWorldBlock, wx, wy, wz);
        ChunkMesher.GetBranchOffset(wx, wy, wz, blockSize, out float offsetX, out float offsetZ);

        float hw = blockSize * 0.5f;
        float cx = 0.5f - hw + offsetX;
        float cz = 0.5f - hw + offsetZ;

        Vector3 centerOrigin = new(cx, 0, cz);
        Vector3 centerSize = new(blockSize, blockSize, blockSize);
        Faces centerFaces = ComputeVisibleFaces(getWorldBlock, wx, wy, wz, centerOrigin, centerSize);
        if (centerFaces != Faces.None)
            MeshBuilder.AddBoxCulled(verts, inds, worldPos + centerOrigin, centerSize,
                worldPos, color, ao, uvRects, centerFaces);

        (Vector3 origin, Vector3 size, bool active)[] bridges =
        [
            (new(cx + blockSize, 0, cz), new(1.0f - cx - blockSize, blockSize, blockSize), conn[0]),
            (new(0, 0, cz), new(cx, blockSize, blockSize), conn[1]),
            (new(cx, blockSize, cz), new(blockSize, 1.0f - blockSize, blockSize), conn[2]),
            (new(cx, 0, cz), new(blockSize, 0.5f - hw, blockSize), conn[3]),
            (new(cx, 0, cz + blockSize), new(blockSize, blockSize, 1.0f - cz - blockSize), conn[4]),
            (new(cx, 0, 0), new(blockSize, blockSize, cz), conn[5])
        ];

        foreach (var (origin, size, active) in bridges)
        {
            if (!active) continue;
            Faces faces = ComputeVisibleFaces(getWorldBlock, wx, wy, wz, origin, size);
            if (faces != Faces.None)
                MeshBuilder.AddBoxCulled(verts, inds, worldPos + origin, size,
                    worldPos, color, ao, uvRects, faces);
        }
    }
}
