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

    private static float GetMinConnectedTrunkSize(
        Func<int, int, int, BlockId> getWorldBlock, int wx, int wy, int wz)
    {
        float minSize = float.MaxValue;
        bool found = false;

        for (int i = 0; i < 6; i++)
        {
            var (dx, dy, dz) = NeighborOffsets[i];
            BlockId neighbor = getWorldBlock(wx + dx, wy + dy, wz + dz);
            if (BlockClassifier.IsTrunk(neighbor))
            {
                float size = BlockRegistry.GetSize(neighbor);
                if (size < minSize)
                    minSize = size;
                found = true;
            }
        }

        return found ? minSize : 0;
    }

    private const int LogTopTexIndex = 6;

    private static (float sizeA, float sizeB, float sizeC) GetBranchScaling(
        BlockId block, float blockSize,
        Func<int, int, int, BlockId> getWorldBlock, int wx, int wy, int wz)
    {
        Func<BlockId, bool> connectsTo = BlockClassifier.IsRoot(block)
            ? (Func<BlockId, bool>)BlockClassifier.IsTrunkOrRoot
            : BlockClassifier.IsTrunkOrBranch;

        bool hasX = connectsTo(getWorldBlock(wx - 1, wy, wz)) || connectsTo(getWorldBlock(wx + 1, wy, wz));
        bool hasY = connectsTo(getWorldBlock(wx, wy - 1, wz)) || connectsTo(getWorldBlock(wx, wy + 1, wz));
        bool hasZ = connectsTo(getWorldBlock(wx, wy, wz - 1)) || connectsTo(getWorldBlock(wx, wy, wz + 1));

        float sizeX, sizeY, sizeZ;

        if (hasX && hasZ && !hasY)
        {
            sizeX = blockSize;
            sizeY = blockSize;
            sizeZ = blockSize;
        }
        else
        {
            sizeX = hasX ? 1.0f : blockSize;
            sizeY = hasY ? 1.0f : blockSize;
            sizeZ = hasZ ? 1.0f : blockSize;
        }

        return (sizeX, sizeY, sizeZ);
    }

    private static uint HashCell(int x, int y, int z)
    {
        uint h = (uint)(x * 73856093 ^ y * 19349663 ^ z * 83492791);
        h ^= h >> 13;
        h *= 0x5bd1e995u;
        h ^= h >> 15;
        return h;
    }

    private static float Smoothstep(float t) => t * t * (3.0f - 2.0f * t);

    private static float ValueNoise3D(float fx, float fy, float fz, uint channel)
    {
        int x0 = (int)System.Math.Floor(fx);
        int y0 = (int)System.Math.Floor(fy);
        int z0 = (int)System.Math.Floor(fz);

        float tx = Smoothstep(fx - x0);
        float ty = Smoothstep(fy - y0);
        float tz = Smoothstep(fz - z0);

        float h000 = ((HashCell(x0, y0, z0) >> (int)channel) & 0xFF) / 127.5f - 1.0f;
        float h100 = ((HashCell(x0 + 1, y0, z0) >> (int)channel) & 0xFF) / 127.5f - 1.0f;
        float h010 = ((HashCell(x0, y0 + 1, z0) >> (int)channel) & 0xFF) / 127.5f - 1.0f;
        float h110 = ((HashCell(x0 + 1, y0 + 1, z0) >> (int)channel) & 0xFF) / 127.5f - 1.0f;
        float h001 = ((HashCell(x0, y0, z0 + 1) >> (int)channel) & 0xFF) / 127.5f - 1.0f;
        float h101 = ((HashCell(x0 + 1, y0, z0 + 1) >> (int)channel) & 0xFF) / 127.5f - 1.0f;
        float h011 = ((HashCell(x0, y0 + 1, z0 + 1) >> (int)channel) & 0xFF) / 127.5f - 1.0f;
        float h111 = ((HashCell(x0 + 1, y0 + 1, z0 + 1) >> (int)channel) & 0xFF) / 127.5f - 1.0f;

        float x00 = h000 + (h100 - h000) * tx;
        float x10 = h010 + (h110 - h010) * tx;
        float x01 = h001 + (h101 - h001) * tx;
        float x11 = h011 + (h111 - h011) * tx;

        float y0n = x00 + (x10 - x00) * ty;
        float y1n = x01 + (x11 - x01) * ty;

        return y0n + (y1n - y0n) * tz;
    }

    private static void GetBranchOffset(int wx, int wy, int wz, float blockSize, out float offsetX, out float offsetZ)
    {
        float noiseScale = 0.35f;
        float fx = wx * noiseScale;
        float fy = wy * noiseScale;
        float fz = wz * noiseScale;

        float maxShift = (1.0f - blockSize) * 0.45f;
        offsetX = ValueNoise3D(fx, fy, fz, 0) * maxShift;
        offsetZ = ValueNoise3D(fx, fy, fz, 8) * maxShift;
    }

    public static ChunkMeshData GenerateMesh(
        Chunk chunk,
        Func<int, int, int, BlockId> getWorldBlock,
        HashSet<(int X, int Y, int Z)> exposedLogTops)
    {
        var verts = new List<Vertex>(4096);
        var inds = new List<uint>(8192);

        Vector3 worldOrigin = chunk.WorldOrigin;
        int originX = (int)worldOrigin.X;
        int originY = (int)worldOrigin.Y;
        int originZ = (int)worldOrigin.Z;

        for (int z = 0; z < Chunk.Size; z++)
        for (int y = 0; y < Chunk.Size; y++)
        for (int x = 0; x < Chunk.Size; x++)
        {
            BlockId block = chunk.GetVoxel(x, y, z);
            if (block == BlockId.Air) continue;

            Vector3 color = BlockRegistry.GetColor(block);
            float blockSize = BlockRegistry.GetSize(block);
            bool widthOnly = BlockRegistry.GetScaleWidthOnly(block);

            if (BlockClassifier.IsBranch(block))
            {
                float minTrunkSize = GetMinConnectedTrunkSize(getWorldBlock, originX + x, originY + y, originZ + z);
                if (minTrunkSize > 0 && blockSize > minTrunkSize)
                    blockSize = minTrunkSize;
            }

            if (BlockClassifier.IsTrunk(block))
            {
                Vector3 worldPos = new Vector3(originX + x, originY + y, originZ + z);
                float blockAO = 1.0f;
                int texIdx = BlockRegistry.GetTextureIndex(block, 0);
                Vector4 uvRect = MeshBuilder.GetUVRect(texIdx);

                bool[] bConn = MeshBuilder.GetBranchConnections(getWorldBlock, originX + x, originY + y, originZ + z);
                GetBranchOffset(originX + x, originY + y, originZ + z, blockSize, out float bOffX, out float bOffZ);
                MeshBuilder.TrunkBranch(verts, inds, worldPos, bConn, blockSize, color, blockAO, uvRect, bOffX, bOffZ);
                continue;
            }

            float sizeX, sizeY, sizeZ;
            float offsetX, offsetY, offsetZ;

            if (BlockClassifier.IsBranch(block))
            {
                var (sA, sB, sC) = GetBranchScaling(block, blockSize, getWorldBlock, originX + x, originY + y, originZ + z);
                sizeX = sA;
                sizeY = sB;
                sizeZ = sC;
                offsetX = (1.0f - sizeX) * 0.5f;
                offsetY = (1.0f - sizeY) * 0.5f;
                offsetZ = (1.0f - sizeZ) * 0.5f;
            }
            else
            {
                if (block == BlockId.Water)
                {
                    sizeX = 1.0f;
                    sizeY = blockSize;
                    sizeZ = 1.0f;
                    offsetX = 0f;
                    offsetY = 0f;
                    offsetZ = 0f;
                }
                else
                {
                    float sizeXZ = blockSize;
                    float sizeYval = widthOnly ? 1.0f : blockSize;
                    sizeX = sizeXZ;
                    sizeY = sizeYval;
                    sizeZ = sizeXZ;
                    offsetX = (1.0f - sizeXZ) * 0.5f;
                    offsetY = (1.0f - sizeYval) * 0.5f;
                    offsetZ = offsetX;
                }
            }

            if (block == BlockId.Stair || block == BlockId.HorizontalPlate ||
                block == BlockId.VerticalPlate || block == BlockId.Wire ||
                BlockClassifier.IsBranchOrRoot(block))
            {
                Vector3 worldPos = new Vector3(originX + x, originY + y, originZ + z);
                Vector3 blockColor = BlockRegistry.GetColor(block);
                float blockAO = 1.0f;
                int texIdx = BlockRegistry.GetTextureIndex(block, 0);
                Vector4 uvRect = MeshBuilder.GetUVRect(texIdx);

                switch (block)
                {
                    case BlockId.Stair:
                        MeshBuilder.Stair(verts, inds, worldPos, StairDirection.North, false, blockColor, blockAO, uvRect);
                        break;
                    case BlockId.HorizontalPlate:
                        MeshBuilder.Plate(verts, inds, worldPos, PlateAxis.Horizontal, 0.125f, blockColor, blockAO, uvRect);
                        break;
                    case BlockId.VerticalPlate:
                        MeshBuilder.Plate(verts, inds, worldPos, PlateAxis.VerticalX, 0.125f, blockColor, blockAO, uvRect);
                        break;
                    case BlockId.Wire:
                        bool[] wConn = MeshBuilder.GetWireConnections(getWorldBlock, originX + x, originY + y, originZ + z);
                        MeshBuilder.Wire(verts, inds, worldPos, wConn, blockColor, blockAO, uvRect);
                        break;
                    default:
                        if (BlockClassifier.IsRoot(block))
                        {
                            bool[] bConn = MeshBuilder.GetBranchConnections(getWorldBlock, originX + x, originY + y, originZ + z);
                            GetBranchOffset(originX + x, originY + y, originZ + z, blockSize, out float rOffX, out float rOffZ);
                            MeshBuilder.Root(verts, inds, worldPos, bConn, blockSize, blockColor, blockAO, uvRect, rOffX, rOffZ,
                                getWorldBlock, originX + x, originY + y, originZ + z);
                        }
                        else if (BlockClassifier.IsBranch(block))
                        {
                            bool[] bConn = MeshBuilder.GetBranchConnections(getWorldBlock, originX + x, originY + y, originZ + z);
                            GetBranchOffset(originX + x, originY + y, originZ + z, blockSize, out float brOffX, out float brOffZ);
                            MeshBuilder.Branch(verts, inds, worldPos, bConn, blockSize, blockColor, blockAO, uvRect, brOffX, brOffZ);
                        }
                        break;
                }
                continue;
            }

            for (int face = 0; face < 6; face++)
            {
                var (nx, ny, nz) = NeighborOffsets[face];
                int wx = originX + x + nx;
                int wy = originY + y + ny;
                int wz = originZ + z + nz;

                BlockId neighbor = getWorldBlock(wx, wy, wz);

                if (block == BlockId.Water && neighbor == BlockId.Water) continue;

                float neighborSize = BlockRegistry.GetSize(neighbor);

                float currentAxisSize = face switch
                {
                    0 or 1 => sizeX,
                    2 or 3 => sizeY,
                    4 or 5 => sizeZ,
                    _ => sizeX
                };

                if (!IsTransparent(neighbor) && neighborSize >= currentAxisSize)
                    continue;

                uint baseIndex = (uint)verts.Count;

                Vector3[] faceVerts = FaceVertices[face];
                Vector3 normal = FaceNormals[face];

                int texIdx = BlockRegistry.GetTextureIndex(block, face);
                if (face == 2 && exposedLogTops.Contains((originX + x, originY + y, originZ + z)))
                    texIdx = LogTopTexIndex;
                int texCol = texIdx % AtlasColumns;
                int texRow = texIdx / AtlasColumns;
                float uMin = (float)texCol / AtlasColumns;
                float uMax = (float)(texCol + 1) / AtlasColumns;
                float vMin = (float)texRow / AtlasRows;
                float vMax = (float)(texRow + 1) / AtlasRows;
                (float u, float v)[] faceUV = FaceUVs[face];

                for (int v = 0; v < 4; v++)
                {
                    float ao;
                    if (block == BlockId.Water)
                        ao = ComputeWaterDepth(getWorldBlock, originX + x, originY + y, originZ + z);
                    else
                        ao = ComputeVertexAO(getWorldBlock, originX + x, originY + y, originZ + z, face, v);

                    float uvU, uvV;
                    if (block == BlockId.Water && face == 2)
                    {
                        var edgeUV = ComputeWaterTopFaceEdgeUV(getWorldBlock, originX + x, originY + y, originZ + z, v);
                        uvU = edgeUV.u;
                        uvV = edgeUV.v;
                    }
                    else if (block == BlockId.Water)
                    {
                        uvU = 0f;
                        uvV = 0f;
                    }
                    else
                    {
                        float uvCropX = (1.0f - sizeX) * 0.5f;
                        float uvCropY = (1.0f - sizeY) * 0.5f;
                        uvU = uMin + (uvCropX + faceUV[v].u * sizeX) * (uMax - uMin);
                        uvV = vMin + (uvCropY + faceUV[v].v * sizeY) * (vMax - vMin);
                    }

                    Vector3 scaledVert = new Vector3(
                        offsetX + faceVerts[v].X * sizeX,
                        offsetY + faceVerts[v].Y * sizeY,
                        offsetZ + faceVerts[v].Z * sizeZ);

                    verts.Add(new Vertex(
                        worldOrigin + new Vector3(x, y, z) + scaledVert,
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
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, int face, int vertex)
    {
        var (dx1, dy1, dz1) = AOOffsets[face, vertex, 0];
        var (dx2, dy2, dz2) = AOOffsets[face, vertex, 1];
        var (dx3, dy3, dz3) = AOOffsets[face, vertex, 2];

        bool side1 = IsBlockSolid(getWorldBlock, wx + dx1, wy + dy1, wz + dz1);
        bool side2 = IsBlockSolid(getWorldBlock, wx + dx2, wy + dy2, wz + dz2);
        bool corner = IsBlockSolid(getWorldBlock, wx + dx3, wy + dy3, wz + dz3);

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
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz)
    {
        BlockId id = getWorldBlock(wx, wy, wz);
        return id != BlockId.Air && BlockRegistry.IsSolid(id);
    }

    private static float ComputeWaterDepth(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz)
    {
        int depth = 0;
        for (int y = wy; y < wy + 8; y++)
        {
            if (getWorldBlock(wx, y, wz) == BlockId.Water)
                depth++;
            else
                break;
        }
        float t = depth / 8f;
        return t < 0f ? 0f : (t > 1f ? 1f : t);
    }

    private static (float u, float v) ComputeWaterTopFaceEdgeUV(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, int vertex)
    {
        bool Has(int dx, int dz) => IsBlockSolid(getWorldBlock, wx + dx, wy, wz + dz);

        return vertex switch
        {
            0 => (MathF.Max(Has(-1, 0) ? 1f : 0f, Has(-1, -1) ? 0.5f : 0f),
                   MathF.Max(Has(0, -1) ? 1f : 0f, Has(-1, -1) ? 0.5f : 0f)),
            1 => (MathF.Max(Has(-1, 0) ? 1f : 0f, Has(-1, 1) ? 0.5f : 0f),
                   MathF.Max(Has(0, 1) ? 1f : 0f, Has(-1, 1) ? 0.5f : 0f)),
            2 => (MathF.Max(Has(1, 0) ? 1f : 0f, Has(1, 1) ? 0.5f : 0f),
                   MathF.Max(Has(0, 1) ? 1f : 0f, Has(1, 1) ? 0.5f : 0f)),
            3 => (MathF.Max(Has(1, 0) ? 1f : 0f, Has(1, -1) ? 0.5f : 0f),
                   MathF.Max(Has(0, -1) ? 1f : 0f, Has(1, -1) ? 0.5f : 0f)),
            _ => (0f, 0f)
        };
    }
}
