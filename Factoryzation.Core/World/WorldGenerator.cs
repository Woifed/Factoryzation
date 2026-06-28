using System;
using System.Numerics;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.World;

public class WorldGeneratorSettings
{
    public int Seed { get; set; } = 42;
    public double TerrainFrequency { get; set; } = 0.005;
    public double TerrainHeight { get; set; } = 64;
    public double CaveFrequency { get; set; } = 0.02;
    public double CaveThreshold { get; set; } = 0.62;
    public int _seaLevel { get; set; } = 32;
    public int Octaves { get; set; } = 6;
    public double Persistence { get; set; } = 0.5;
    public double Lacunarity { get; set; } = 2.0;
}

public class WorldGenerator
{
    private readonly int _seed;
    private readonly Random _rng;

    private readonly double _terrainFrequency;
    private readonly double _terrainHeight;
    private readonly double _caveFrequency;
    private readonly double _caveThreshold;
    private readonly int _seaLevel;
    private readonly int _octaves;
    private readonly double _persistence;
    private readonly double _lacunarity;

    public WorldGenerator(int seed) : this(new WorldGeneratorSettings { Seed = seed })
    {
    }

    public WorldGenerator(WorldGeneratorSettings settings)
    {
        _seed = settings.Seed;
        _rng = new Random(settings.Seed);
        _terrainFrequency = settings.TerrainFrequency;
        _terrainHeight = settings.TerrainHeight;
        _caveFrequency = settings.CaveFrequency;
        _caveThreshold = settings.CaveThreshold;
        _seaLevel = settings._seaLevel;
        _octaves = settings.Octaves;
        _persistence = settings.Persistence;
        _lacunarity = settings.Lacunarity;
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
        double nx = (x + _seed) * _terrainFrequency;
        double nz = (z + _seed) * _terrainFrequency;

        double height = Noise.OctaveNoise(nx, 0, nz, _octaves, _persistence, _lacunarity);
        height = (height + 1.0) * 0.5;

        return (int)(height * _terrainHeight) + 8;
    }

    private BlockId GenerateBlock(int x, int y, int z, int surfaceHeight)
    {
        // Temporary parallel stone walls for testing wall-run
        if (z >= 0 && z < 100 && y >= 1 && y <= 120)
        {
            if (x == 0) return BlockId.Dustone;
            if (x == 4) return BlockId.Dustone;
        }

        if (y > surfaceHeight)
        {
            if (y <= _seaLevel) return BlockId.Water;
            return BlockId.Air;
        }

        if (y == surfaceHeight)
        {
            if (surfaceHeight <= _seaLevel + 1) return BlockId.Sand;
            return BlockId.Grass;
        }

        if (y > surfaceHeight - 4)
        {
            if (surfaceHeight <= _seaLevel + 1) return BlockId.Sand;
            return BlockId.Dirt;
        }

        if (y <= 2) return BlockId.Dustone;

        if (y < surfaceHeight - 2)
        {
            double nx = (x + _seed) * _caveFrequency;
            double ny = (y + _seed) * _caveFrequency;
            double nz = (z + _seed) * _caveFrequency;

            double caveNoise = Noise.Simplex3D(nx, ny, nz);
            if (MathF.Abs((float)caveNoise) > _caveThreshold)
                return BlockId.Air;
        }

        double oreNoise = Noise.Simplex3D(
            x * 0.1 + 1000,
            y * 0.1 + 1000,
            z * 0.05);

        if (oreNoise > 0.7) return BlockId.IronOre;
        if (oreNoise > 0.6) return BlockId.CopperOre;
        if (oreNoise < -0.7) return BlockId.CoalOre;

        return BlockId.Dustone;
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

            if (surfaceHeight <= _seaLevel + 2) continue;
            if (surfaceHeight >= chunkCoord.Y * Chunk.Size + Chunk.Size) continue;
            if (surfaceHeight < chunkCoord.Y * Chunk.Size) continue;

            int localY = surfaceHeight - chunkCoord.Y * Chunk.Size;
            if (localY < 1 || localY >= Chunk.Size - 15) continue;

            if (chunk.GetVoxel(tx, localY, tz) != BlockId.Grass) continue;

            chunk.SetVoxel(tx, localY + 1, tz, BlockId.Sapling);
        }
    }
}
