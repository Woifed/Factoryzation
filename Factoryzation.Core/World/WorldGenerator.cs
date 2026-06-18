using System;
using System.Numerics;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.World;

public class WorldGenerator
{
    private readonly int _seed;
    private readonly Random _rng;

    private const double TerrainFrequency = 0.005;
    private const double TerrainHeight = 64;
    private const double CaveFrequency = 0.02;
    private const double CaveThreshold = 0.62;
    private const int SeaLevel = 32;

    public WorldGenerator(int seed)
    {
        _seed = seed;
        _rng = new Random(seed);
    }

    public Chunk GenerateChunk(Vector3Int coord)
    {
        var chunk = new Chunk(coord);

        for (int z = 0; z < Chunk.Size; z++)
        for (int x = 0; x < Chunk.Size; x++)
        {
            int worldX = coord.X * Chunk.Size + x;
            int worldZ = coord.Z * Chunk.Size + z;

            int surfaceHeight = GetSurfaceHeight(worldX, worldZ);

            for (int y = 0; y < Chunk.Size; y++)
            {
                int worldY = coord.Y * Chunk.Size + y;

                BlockId block = GenerateBlock(worldX, worldY, worldZ, surfaceHeight);
                chunk.SetVoxel(x, y, z, block);
            }
        }

        GenerateTrees(chunk, coord);

        chunk.RecalculateEmpty();
        chunk.IsDirty = true;
        return chunk;
    }

    private int GetSurfaceHeight(int x, int z)
    {
        double nx = (x + _seed) * TerrainFrequency;
        double nz = (z + _seed) * TerrainFrequency;

        double height = Noise.OctaveNoise(nx, 0, nz, 6, 0.5, 2.0);
        height = (height + 1.0) * 0.5;

        return (int)(height * TerrainHeight) + 8;
    }

    private BlockId GenerateBlock(int x, int y, int z, int surfaceHeight)
    {
        double nx = (x + _seed) * CaveFrequency;
        double ny = (y + _seed) * CaveFrequency;
        double nz = (z + _seed) * CaveFrequency;

        double caveNoise = Noise.Simplex3D(nx, ny, nz);
        bool isCave = MathF.Abs((float)caveNoise) > CaveThreshold && y > 2 && y < surfaceHeight - 2;

        if (isCave) return BlockId.Air;

        if (y == surfaceHeight)
        {
            if (surfaceHeight <= SeaLevel + 1) return BlockId.Sand;
            return BlockId.Grass;
        }
        else if (y < surfaceHeight && y > surfaceHeight - 4)
        {
            if (surfaceHeight <= SeaLevel + 1) return BlockId.Sand;
            return BlockId.Dirt;
        }
        else if (y <= surfaceHeight - 4)
        {
            if (y < 8) return BlockId.Stone;

            double oreNoise = Noise.Simplex3D(
                x * 0.1 + 1000,
                y * 0.1 + 1000,
                z * 0.05);

            if (oreNoise > 0.7) return BlockId.IronOre;
            if (oreNoise > 0.6) return BlockId.CopperOre;
            if (oreNoise < -0.7) return BlockId.CoalOre;

            return BlockId.Stone;
        }
        else if (y <= SeaLevel && y > surfaceHeight)
        {
            return BlockId.Water;
        }

        return BlockId.Air;
    }

    private void GenerateTrees(Chunk chunk, Vector3Int chunkCoord)
    {
        var treeRng = new Random(_seed + chunkCoord.X * 1000 + chunkCoord.Z);

        int treeCount = treeRng.Next(0, 4);

        for (int i = 0; i < treeCount; i++)
        {
            int tx = treeRng.Next(2, Chunk.Size - 2);
            int tz = treeRng.Next(2, Chunk.Size - 2);
            int worldX = chunkCoord.X * Chunk.Size + tx;
            int worldZ = chunkCoord.Z * Chunk.Size + tz;

            int surfaceHeight = GetSurfaceHeight(worldX, worldZ);

            if (surfaceHeight <= SeaLevel + 2) continue;
            if (surfaceHeight >= chunkCoord.Y * Chunk.Size + Chunk.Size) continue;
            if (surfaceHeight < chunkCoord.Y * Chunk.Size) continue;

            int localY = surfaceHeight - chunkCoord.Y * Chunk.Size;
            if (localY < 1 || localY >= Chunk.Size - 6) continue;

            if (chunk.GetVoxel(tx, localY, tz) != BlockId.Grass) continue;

            int trunkHeight = treeRng.Next(4, 7);

            for (int h = 1; h <= trunkHeight; h++)
            {
                if (localY + h < Chunk.Size)
                    chunk.SetVoxel(tx, localY + h, tz, BlockId.Wood);
            }

            int leafStart = trunkHeight - 2;
            for (int ly = leafStart; ly <= trunkHeight + 1; ly++)
            {
                int radius = ly == trunkHeight + 1 ? 1 : 2;
                for (int lx = -radius; lx <= radius; lx++)
                for (int lz = -radius; lz <= radius; lz++)
                {
                    if (lx == 0 && lz == 0 && ly < trunkHeight) continue;
                    if (MathF.Abs(lx) == radius && MathF.Abs(lz) == radius && treeRng.Next(2) == 0) continue;

                    int bx = tx + lx;
                    int bz = tz + lz;
                    int by = localY + ly;

                    if ((uint)bx < Chunk.Size && (uint)bz < Chunk.Size && (uint)by < Chunk.Size)
                    {
                        if (chunk.GetVoxel(bx, by, bz) == BlockId.Air)
                            chunk.SetVoxel(bx, by, bz, BlockId.Leaves);
                    }
                }
            }
        }
    }
}
