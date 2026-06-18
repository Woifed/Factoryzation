using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Factoryzation.Core.World;

public static class ChunkMesher
{
    private const int AtlasColumns = 3;

    private static readonly Vector3[] FaceNormals =
    [
        new(1, 0, 0),   // Right +X
        new(-1, 0, 0),  // Left  -X
        new(0, 1, 0),   // Top   +Y
        new(0, -1, 0),  // Bot   -Y
        new(0, 0, 1),   // Front +Z
        new(0, 0, -1)   // Back  -Z
    ];

    private static readonly Vector3[][] FaceVertices =
    [
        [new(1,0,0), new(1,1,0), new(1,1,1), new(1,0,1)],
        [new(0,0,1), new(0,1,1), new(0,1,0), new(0,0,0)],
        [new(0,1,0), new(0,1,1), new(1,1,1), new(1,1,0)],
        [new(0,0,1), new(0,0,0), new(1,0,0), new(1,0,1)],
        [new(1,0,1), new(1,1,1), new(0,1,1), new(0,0,1)],
        [new(0,0,0), new(0,1,0), new(1,1,0), new(1,0,0)]
    ];

    private static readonly (int x, int y, int z)[] NeighborOffsets =
    [
        (1, 0, 0), (-1, 0, 0),
        (0, 1, 0), (0, -1, 0),
        (0, 0, 1), (0, 0, -1)
    ];

    private static readonly (float u, float v)[][] FaceUVs =
    [
        [(0,1), (0,0), (1,0), (1,1)],
        [(0,1), (0,0), (1,0), (1,1)],
        [(0,1), (0,0), (1,0), (1,1)],
        [(0,1), (0,0), (1,0), (1,1)],
        [(0,1), (0,0), (1,0), (1,1)],
        [(0,1), (0,0), (1,0), (1,1)]
    ];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsTransparent(BlockId id)
        => id == BlockId.Air || BlockRegistry.IsTransparent(id);

    public static ChunkMeshData GenerateMesh(
        Chunk chunk,
        Chunk? neighborXP, Chunk? neighborXN,
        Chunk? neighborYP, Chunk? neighborYN,
        Chunk? neighborZP, Chunk? neighborZN)
    {
        var verts = new List<Vertex>(4096);
        var inds = new List<uint>(8192);

        Vector3 worldOrigin = chunk.WorldOrigin;

        for (int z = 0; z < Chunk.Size; z++)
        for (int y = 0; y < Chunk.Size; y++)
        for (int x = 0; x < Chunk.Size; x++)
        {
            BlockId block = chunk.GetVoxel(x, y, z);
            if (block == BlockId.Air) continue;

            Vector3 color = BlockRegistry.GetColor(block);

            for (int face = 0; face < 6; face++)
            {
                var (nx, ny, nz) = NeighborOffsets[face];
                int wx = x + nx;
                int wy = y + ny;
                int wz = z + nz;

                BlockId neighbor = GetNeighborBlock(chunk, neighborXP, neighborXN, neighborYP, neighborYN, neighborZP, neighborZN, wx, wy, wz);

                if (!IsTransparent(neighbor)) continue;

                float ao = 1.0f;
                uint baseIndex = (uint)verts.Count;

                Vector3[] faceVerts = FaceVertices[face];
                Vector3 normal = FaceNormals[face];

                int texIdx = BlockRegistry.GetTextureIndex(block, face);
                float uMin = (float)texIdx / AtlasColumns;
                float uMax = (float)(texIdx + 1) / AtlasColumns;
                (float u, float v)[] faceUV = FaceUVs[face];

                for (int v = 0; v < 4; v++)
                {
                    float uvU = uMin + faceUV[v].u * (uMax - uMin);
                    float uvV = faceUV[v].v;
                    verts.Add(new Vertex(
                        worldOrigin + new Vector3(x + faceVerts[v].X, y + faceVerts[v].Y, z + faceVerts[v].Z),
                        normal, color, ao, new Vector2(uvU, uvV)));
                }

                inds.Add(baseIndex);
                inds.Add(baseIndex + 1);
                inds.Add(baseIndex + 2);
                inds.Add(baseIndex);
                inds.Add(baseIndex + 2);
                inds.Add(baseIndex + 3);
            }
        }

        return new ChunkMeshData
        {
            Vertices = verts.Count > 0 ? verts.ToArray() : [],
            Indices = inds.Count > 0 ? inds.ToArray() : [],
            VertexCount = verts.Count,
            IndexCount = inds.Count
        };
    }

    private static BlockId GetNeighborBlock(
        Chunk chunk,
        Chunk? xp, Chunk? xn,
        Chunk? yp, Chunk? yn,
        Chunk? zp, Chunk? zn,
        int wx, int wy, int wz)
    {
        if ((uint)wx < Chunk.Size && (uint)wy < Chunk.Size && (uint)wz < Chunk.Size)
            return chunk.GetVoxel(wx, wy, wz);

        int lx = wx, ly = wy, lz = wz;
        Chunk? target = null;

        if (wx >= Chunk.Size) { lx = 0; target = xp; }
        else if (wx < 0) { lx = Chunk.Size - 1; target = xn; }
        else if (wy >= Chunk.Size) { ly = 0; target = yp; }
        else if (wy < 0) { ly = Chunk.Size - 1; target = yn; }
        else if (wz >= Chunk.Size) { lz = 0; target = zp; }
        else if (wz < 0) { lz = Chunk.Size - 1; target = zn; }

        return target?.GetVoxel(lx, ly, lz) ?? BlockId.Air;
    }
}
