using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Strategies;

public class RootMeshStrategy : BlockMeshStrategy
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

        float offsetX = 0.5f - blockSize * 0.5f;
        float offsetZ = 0.5f - blockSize * 0.5f;

        if (conn[0]) offsetX = 0;
        else if (conn[1]) offsetX = 1.0f - blockSize;
        if (conn[4]) offsetZ = 0;
        else if (conn[5]) offsetZ = 1.0f - blockSize;

        if (conn[3])
        {
            BlockId below = getWorldBlock(wx, wy - 1, wz);
            if (BlockClassifier.IsRoot(below))
            {
                float belowSize = BlockRegistry.GetSize(below);
                float belowHW = belowSize * 0.5f;
                float belowOffsetX = 0.5f - belowHW;
                float belowOffsetZ = 0.5f - belowHW;

                bool[] belowConn =
                [
                    BlockClassifier.IsRootLike(getWorldBlock(wx + 1, wy - 1, wz)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx - 1, wy - 1, wz)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx, wy, wz)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx, wy - 2, wz)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx, wy - 1, wz + 1)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx, wy - 1, wz - 1))
                ];

                if (belowConn[0]) belowOffsetX = 0;
                else if (belowConn[1]) belowOffsetX = 1.0f - belowSize;
                if (belowConn[4]) belowOffsetZ = 0;
                else if (belowConn[5]) belowOffsetZ = 1.0f - belowSize;

                offsetX = belowOffsetX;
                offsetZ = belowOffsetZ;
            }
        }

        ChunkMesher.GetBranchOffset(wx, wy, wz, blockSize, out float extraOffX, out float extraOffZ);
        float cx = offsetX + extraOffX;
        float cz = offsetZ + extraOffZ;
        cx = System.Math.Clamp(cx, 0f, 1.0f - blockSize);
        cz = System.Math.Clamp(cz, 0f, 1.0f - blockSize);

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
            (new(cx, 0, cz), new(blockSize, 0, blockSize), conn[3]),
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
