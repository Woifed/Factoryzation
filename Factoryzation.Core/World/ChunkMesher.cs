using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Factoryzation.Core.World;

public static class ChunkMesher
{
    private const int AtlasColumns = 3;
    private const int AtlasRows = 3;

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

    private static readonly (int dx, int dy, int dz)[, ,] AOOffsets =
    {
        // Face 0: +X  (offsets include +1 in X)
        {
            { (1, -1, 0), (1, 0, -1), (1, -1, -1) },
            { (1, 1, 0),  (1, 0, -1), (1, 1, -1) },
            { (1, 1, 0),  (1, 0, 1),  (1, 1, 1) },
            { (1, -1, 0), (1, 0, 1),  (1, -1, 1) }
        },
        // Face 1: -X  (offsets include -1 in X)
        {
            { (-1, -1, 0), (-1, 0, 1), (-1, -1, 1) },
            { (-1, 1, 0),  (-1, 0, 1), (-1, 1, 1) },
            { (-1, 1, 0),  (-1, 0, -1), (-1, 1, -1) },
            { (-1, -1, 0), (-1, 0, -1), (-1, -1, -1) }
        },
        // Face 2: +Y  (offsets include +1 in Y)
        {
            { (-1, 1, 0), (0, 1, -1), (-1, 1, -1) },
            { (-1, 1, 0), (0, 1, 1),  (-1, 1, 1) },
            { (1, 1, 0),  (0, 1, 1),  (1, 1, 1) },
            { (1, 1, 0),  (0, 1, -1), (1, 1, -1) }
        },
        // Face 3: -Y  (offsets include -1 in Y)
        {
            { (-1, -1, 0), (0, -1, 1),  (-1, -1, 1) },
            { (-1, -1, 0), (0, -1, -1), (-1, -1, -1) },
            { (1, -1, 0),  (0, -1, -1), (1, -1, -1) },
            { (1, -1, 0),  (0, -1, 1),  (1, -1, 1) }
        },
        // Face 4: +Z  (offsets include +1 in Z)
        {
            { (1, 0, 1),  (0, -1, 1), (1, -1, 1) },
            { (1, 0, 1),  (0, 1, 1),  (1, 1, 1) },
            { (-1, 0, 1), (0, 1, 1),  (-1, 1, 1) },
            { (-1, 0, 1), (0, -1, 1), (-1, -1, 1) }
        },
        // Face 5: -Z  (offsets include -1 in Z)
        {
            { (-1, 0, -1), (0, -1, -1), (-1, -1, -1) },
            { (-1, 0, -1), (0, 1, -1),  (-1, 1, -1) },
            { (1, 0, -1),  (0, 1, -1),  (1, 1, -1) },
            { (1, 0, -1),  (0, -1, -1), (1, -1, -1) }
        }
    };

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

                uint baseIndex = (uint)verts.Count;

                Vector3[] faceVerts = FaceVertices[face];
                Vector3 normal = FaceNormals[face];

                int texIdx = BlockRegistry.GetTextureIndex(block, face);
                int texCol = texIdx % AtlasColumns;
                int texRow = texIdx / AtlasColumns;
                float uMin = (float)texCol / AtlasColumns;
                float uMax = (float)(texCol + 1) / AtlasColumns;
                float vMin = (float)texRow / AtlasRows;
                float vMax = (float)(texRow + 1) / AtlasRows;
                (float u, float v)[] faceUV = FaceUVs[face];

                for (int v = 0; v < 4; v++)
                {
                    float ao = ComputeVertexAO(chunk, neighborXP, neighborXN, neighborYP, neighborYN, neighborZP, neighborZN, x, y, z, face, v);
                    float uvU = uMin + faceUV[v].u * (uMax - uMin);
                    float uvV = vMin + faceUV[v].v * (vMax - vMin);
                    verts.Add(new Vertex(
                        worldOrigin + new Vector3(x + faceVerts[v].X, y + faceVerts[v].Y, z + faceVerts[v].Z),
                        normal, color, ao, new Vector2(uvU, uvV)));
                }

                inds.Add(baseIndex);
                inds.Add(baseIndex + 1);
                inds.Add(baseIndex + 3);
                inds.Add(baseIndex + 1);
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float ComputeVertexAO(
        Chunk chunk, Chunk? xp, Chunk? xn, Chunk? yp, Chunk? yn, Chunk? zp, Chunk? zn,
        int x, int y, int z, int face, int vertex)
    {
        var (dx1, dy1, dz1) = AOOffsets[face, vertex, 0];
        var (dx2, dy2, dz2) = AOOffsets[face, vertex, 1];
        var (dx3, dy3, dz3) = AOOffsets[face, vertex, 2];

        bool side1 = IsBlockSolid(chunk, xp, xn, yp, yn, zp, zn, x + dx1, y + dy1, z + dz1);
        bool side2 = IsBlockSolid(chunk, xp, xn, yp, yn, zp, zn, x + dx2, y + dy2, z + dz2);
        bool corner = IsBlockSolid(chunk, xp, xn, yp, yn, zp, zn, x + dx3, y + dy3, z + dz3);

        if (side1 && side2) return 0.6f;

        int count = (side1 ? 1 : 0) + (side2 ? 1 : 0) + (corner ? 1 : 0);
        return count switch
        {
            0 => 1.0f,
            1 => 0.85f,
            2 => 0.7f,
            _ => 0.6f
        };
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsBlockSolid(
        Chunk chunk, Chunk? xp, Chunk? xn, Chunk? yp, Chunk? yn, Chunk? zp, Chunk? zn,
        int wx, int wy, int wz)
    {
        BlockId id = GetNeighborBlock(chunk, xp, xn, yp, yn, zp, zn, wx, wy, wz);
        return id != BlockId.Air && BlockRegistry.IsSolid(id);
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
