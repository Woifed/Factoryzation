using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
namespace Factoryzation.Common.World;

public static class ChunkMesher
{

    [ThreadStatic] private static List<Vertex>? _vertBuf;
    [ThreadStatic] private static List<uint>? _idxBuf;

    internal static readonly Vector3[] FaceNormals =
    [
        new(1, 0, 0),   // Right +X
        new(-1, 0, 0),  // Left  -X
        new(0, 1, 0),   // Top   +Y
        new(0, -1, 0),  // Bot   -Y
        new(0, 0, 1),   // Front +Z
        new(0, 0, -1)   // Back  -Z
    ];

    internal static readonly Vector3[][] FaceVertices =
    [
        [new(1,0,0), new(1,1,0), new(1,1,1), new(1,0,1)],
        [new(0,0,1), new(0,1,1), new(0,1,0), new(0,0,0)],
        [new(0,1,0), new(0,1,1), new(1,1,1), new(1,1,0)],
        [new(0,0,1), new(0,0,0), new(1,0,0), new(1,0,1)],
        [new(1,0,1), new(1,1,1), new(0,1,1), new(0,0,1)],
        [new(0,0,0), new(0,1,0), new(1,1,0), new(1,0,0)]
    ];

    internal static readonly (int x, int y, int z)[] NeighborOffsets =
    [
        (1, 0, 0), (-1, 0, 0),
        (0, 1, 0), (0, -1, 0),
        (0, 0, 1), (0, 0, -1)
    ];

    // For each face: which world axis (0=X,1=Y,2=Z) and sign the texture U/V
    // coordinates map to. Used for connected-glass texture edge insetting.
    internal static readonly (int uAxis, int uSign, int vAxis, int vSign)[] FaceUvAxis =
    [
        (2, -1, 1, -1), // 0 +X
        (2, +1, 1, -1), // 1 -X
        (0, -1, 2, -1), // 2 +Y
        (0, -1, 2, +1), // 3 -Y
        (0, +1, 1, -1), // 4 +Z
        (0, -1, 1, -1)  // 5 -Z
    ];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static (int dx, int dy, int dz) AxisOffset(int axis, int sign)
        => axis switch
        {
            0 => (sign, 0, 0),
            1 => (0, sign, 0),
            _ => (0, 0, sign)
        };

    internal static readonly (float u, float v)[][] FaceUVs =
    [
        [(1,1), (1,0), (0,0), (0,1)],
        [(1,1), (1,0), (0,0), (0,1)],
        [(1,1), (1,0), (0,0), (0,1)],
        [(1,1), (1,0), (0,0), (0,1)],
        [(1,1), (1,0), (0,0), (0,1)],
        [(1,1), (1,0), (0,0), (0,1)]
    ];

    internal static readonly (int dx, int dy, int dz)[, ,] AOOffsets =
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

    internal static uint HashCell(int x, int y, int z)
    {
        uint h = (uint)(x * 73856093 ^ y * 19349663 ^ z * 83492791);
        h ^= h >> 13;
        h *= 0x5bd1e995u;
        h ^= h >> 15;
        return h;
    }

    internal static float Smoothstep(float t) => t * t * (3.0f - 2.0f * t);

    internal static float SnapToPixel(float size)
        => System.MathF.Round(size * 16f) / 16f;

    internal static float ValueNoise3D(float fx, float fy, float fz, uint channel)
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

    internal static void GetBranchOffset(int wx, int wy, int wz, float blockSize, out float offsetX, out float offsetZ)
    {
        float noiseScale = 0.35f;
        float fx = wx * noiseScale;
        float fy = wy * noiseScale;
        float fz = wz * noiseScale;

        float maxShift = (1.0f - blockSize) * 0.45f;
        offsetX = ValueNoise3D(fx, fy, fz, 0) * maxShift;
        offsetZ = ValueNoise3D(fx, fy, fz, 8) * maxShift;
    }

    internal static void GetRockOffset(int wx, int wy, int wz, float blockSize,
        out float offsetX, out float offsetZ, out float sizeX, out float sizeY, out float sizeZ)
    {
        float noiseScale = 1.8f;
        float fx = wx * noiseScale;
        float fy = wy * noiseScale;
        float fz = wz * noiseScale;

        float maxShift = (1.0f - blockSize) * 0.45f;
        float rawX = ValueNoise3D(fx, fy, fz, 3);
        float rawZ = ValueNoise3D(fx, fy, fz, 11);

        float steps = 4.0f;
        rawX = System.MathF.Floor(rawX * steps) / steps;
        rawZ = System.MathF.Floor(rawZ * steps) / steps;

        offsetX = rawX * maxShift;
        offsetZ = rawZ * maxShift;

        float rawT = ValueNoise3D(fx, fy, fz, 5);
        float aspectSteps = 5.0f;
        rawT = (System.MathF.Floor(rawT * aspectSteps) + 0.5f) / aspectSteps;
        float aspect = 1.0f + 0.4f * rawT;
        sizeX = SnapToPixel(blockSize * aspect);
        sizeZ = SnapToPixel(blockSize * blockSize / sizeX);

        float rawY = ValueNoise3D(fx, fy, fz, 9);
        float ySteps = 5.0f;
        rawY = System.MathF.Floor(rawY * ySteps) / ySteps;
        float minSide = System.MathF.Min(sizeX, sizeZ);
        sizeY = SnapToPixel(blockSize * (0.6f + 0.4f * rawY));
        if (sizeY > minSide) sizeY = minSide;
    }

    public static ChunkMeshData GenerateMesh(
        Chunk chunk,
        Func<int, int, int, BlockId> getWorldBlock,
        HashSet<(int X, int Y, int Z)> exposedLogTops,
        int lodLevel = 0)
    {
        var verts = _vertBuf ??= new List<Vertex>(4096);
        var inds = _idxBuf ??= new List<uint>(8192);
        verts.Clear();
        inds.Clear();

        Vector3 worldOrigin = chunk.WorldOrigin;
        int originX = (int)worldOrigin.X;
        int originY = (int)worldOrigin.Y;
        int originZ = (int)worldOrigin.Z;

        if (lodLevel > 0)
        {
            int step = 1 << lodLevel;
            int cells = Chunk.Size / step;
            if (cells * step != Chunk.Size)
                step = 1;

            Span<uint> dominant = stackalloc uint[cells * cells * cells];
            Span<bool> anyAir = stackalloc bool[cells * cells * cells];

            int cellIndex = 0;
            for (int cz = 0; cz < cells; cz++)
            for (int cy = 0; cy < cells; cy++)
            for (int cx = 0; cx < cells; cx++)
            {
                int totalSolid = 0;
                int totalVoxels = step * step * step;
                Dictionary<BlockId, int> solidCounts = new();
                Dictionary<BlockId, int> fluidCounts = new();
                bool airFound = false;
                int treeCount = 0;
                for (int lz = 0; lz < step; lz++)
                for (int ly = 0; ly < step; ly++)
                for (int lx = 0; lx < step; lx++)
                {
                    BlockId b = chunk.GetVoxel(cx * step + lx, cy * step + ly, cz * step + lz);
                    if (b == BlockId.Air)
                    {
                        airFound = true;
                        continue;
                    }
                    if (BlockClassifier.IsFluid(b))
                    {
                        airFound = true;
                        fluidCounts.TryGetValue(b, out int fc);
                        fluidCounts[b] = fc + 1;
                        continue;
                    }
                    solidCounts.TryGetValue(b, out int sc);
                    solidCounts[b] = sc + 1;
                    totalSolid++;
                    if (BlockClassifier.IsTreeWood(b) || b == BlockId.Leaves)
                        treeCount++;
                }

                BlockId best = BlockId.Air;
                int bestCount = 0;

                if (treeCount > 0)
                {
                    foreach (var kv in solidCounts)
                    {
                        if (BlockClassifier.IsTreeWood(kv.Key) || kv.Key == BlockId.Leaves)
                        {
                            if (kv.Value > bestCount)
                            {
                                bestCount = kv.Value;
                                best = kv.Key;
                            }
                        }
                    }
                }

                if (best == BlockId.Air)
                {
                    foreach (var kv in solidCounts)
                    {
                        if (kv.Value > bestCount)
                        {
                            bestCount = kv.Value;
                            best = kv.Key;
                        }
                    }
                }

                if (best == BlockId.Air)
                {
                    foreach (var kv in fluidCounts)
                    {
                        if (kv.Value > bestCount)
                        {
                            bestCount = kv.Value;
                            best = kv.Key;
                        }
                    }
                }

                dominant[cellIndex] = (uint)best;
                anyAir[cellIndex] = airFound;
                cellIndex++;
            }

            float cellWorld = step;
            for (int cz = 0; cz < cells; cz++)
            for (int cy = 0; cy < cells; cy++)
            for (int cx = 0; cx < cells; cx++)
            {
                int idx = cx + cy * cells + cz * cells * cells;
                BlockId block = (BlockId)dominant[idx];
                if (block == BlockId.Air) continue;

                Vector3 color = Vector3.One;
                Vector3 cellOrigin = new Vector3(
                    originX + cx * step,
                    originY + cy * step,
                    originZ + cz * step);

                for (int face = 0; face < 6; face++)
                {
                    var (nx, ny, nz) = NeighborOffsets[face];
                    int lx = cx + nx, ly = cy + ny, lz = cz + nz;

                    BlockId neighbor;
                    bool neighborHasAir;
                    if (lx < 0 || ly < 0 || lz < 0 || lx >= cells || ly >= cells || lz >= cells)
                    {
                        neighbor = getWorldBlock(
                            originX + lx * step + step / 2,
                            originY + ly * step + step / 2,
                            originZ + lz * step + step / 2);
                        neighborHasAir = neighbor == BlockId.Air;
                    }
                    else
                    {
                        int nIdx = lx + ly * cells + lz * cells * cells;
                        neighbor = (BlockId)dominant[nIdx];
                        neighborHasAir = anyAir[nIdx];
                    }

                    if (neighbor != BlockId.Air && !neighborHasAir) continue;
                    if (BlockClassifier.IsFluid(block) && BlockClassifier.IsFluid(neighbor) && !neighborHasAir) continue;

                    uint baseIndex = (uint)verts.Count;
                    Vector3[] faceVerts = FaceVertices[face];
                    Vector3 normal = FaceNormals[face];

                    int texIdx = BlockRegistry.GetTextureIndex(block, face);
                    if (face == 2 && exposedLogTops.Contains((originX + cx * step, originY + cy * step, originZ + cz * step)))
                        texIdx = BlockMeshStrategy.LogTopTexIndex;
                    int texCol = texIdx % AtlasConfig.Columns;
                    int texRow = texIdx / AtlasConfig.Columns;
                    float uMin = (float)texCol / AtlasConfig.Columns;
                    float uMax = (float)(texCol + 1) / AtlasConfig.Columns;
                    float vMin = (float)texRow / AtlasConfig.Rows;
                    float vMax = (float)(texRow + 1) / AtlasConfig.Rows;
                    (float u, float v)[] faceUV = FaceUVs[face];

                    for (int v = 0; v < 4; v++)
                    {
                        float uvU = uMin + faceUV[v].u * (uMax - uMin);
                        float uvV = vMin + faceUV[v].v * (vMax - vMin);

                        Vector3 scaledVert = new Vector3(
                            faceVerts[v].X * cellWorld,
                            faceVerts[v].Y * cellWorld,
                            faceVerts[v].Z * cellWorld);

                        verts.Add(new Vertex(
                            cellOrigin + scaledVert,
                            normal, color, 1.0f, new Vector2(uvU, uvV)));
                    }

                    inds.Add(baseIndex);
                    inds.Add(baseIndex + 1);
                    inds.Add(baseIndex + 3);
                    inds.Add(baseIndex + 1);
                    inds.Add(baseIndex + 2);
                    inds.Add(baseIndex + 3);
                }
            }
        }
        else
        {
            for (int z = 0; z < Chunk.Size; z++)
            for (int y = 0; y < Chunk.Size; y++)
            for (int x = 0; x < Chunk.Size; x++)
            {
                BlockId block = chunk.GetVoxel(x, y, z);
                if (block == BlockId.Air) continue;

                var strategy = BlockRegistry.GetMeshStrategy(block) ?? CubeMeshStrategy.Instance;

                Vector3 worldPos = new Vector3(originX + x, originY + y, originZ + z);
                Vector3 color = BlockRegistry.GetColor(block);
                ushort variant = chunk.GetVariant(x, y, z);

                BlockId texSource = block;
                if (BlockClassifier.IsCoverTarget(block))
                {
                    BlockId mat = chunk.GetMaterial(x, y, z);
                    if (mat != BlockId.Air) texSource = mat;
                }

                Vector4[] faceUVs = new Vector4[6];
                for (int f = 0; f < 6; f++)
                    faceUVs[f] = MeshBuilder.GetUVRect(BlockRegistry.GetTextureIndex(texSource, f));

                strategy.GenerateMesh(verts, inds, worldPos, block,
                    getWorldBlock, originX + x, originY + y, originZ + z,
                    color, 1.0f, faceUVs, variant, exposedLogTops);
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
    internal static float ComputeVertexAO(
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

        int occluderCount = (side1 ? 1 : 0) + (side2 ? 1 : 0) + (corner ? 1 : 0);
        return occluderCount switch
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

    internal static float ComputeFluidDepth(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz)
    {
        int depth = 0;
        for (int y = wy; y < wy + 8; y++)
        {
            if (BlockClassifier.IsFluid(getWorldBlock(wx, y, wz)))
                depth++;
            else
                break;
        }
        float t = depth / 8f;
        return t < 0f ? 0f : (t > 1f ? 1f : t);
    }

    internal static (float u, float v) ComputeFluidTopFaceEdgeUV(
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
