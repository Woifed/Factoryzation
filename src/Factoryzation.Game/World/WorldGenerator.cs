using System;
using System.Numerics;
using Vector3Int = Factoryzation.Common.Math.Vector3Int;

namespace Factoryzation.Game.World;

using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;

public class WorldGeneratorSettings
{
    public int Seed { get; set; } = 42;
    public double TerrainFrequency { get; set; } = 0.005;
    public double TerrainHeight { get; set; } = 64;
    public int SeaLevel { get; set; } = 32;
    public int Octaves { get; set; } = 6;
    public double Persistence { get; set; } = 0.5;
    public double Lacunarity { get; set; } = 2.0;
    public double CaveScale { get; set; } = 1.0;
}

public class WorldGenerator
{
    private readonly int _seed;
    private readonly Random _rng;

    private readonly double _terrainFrequency;
    private readonly double _terrainHeight;
    private readonly int _seaLevel;
    private readonly int _octaves;
    private readonly double _persistence;
    private readonly double _lacunarity;

    private readonly CaveGenerator _caveGenerator;
    private readonly OreGenerator _oreGenerator;

    public WorldGeneratorSettings Settings { get; }

    public WorldGenerator(int seed) : this(new WorldGeneratorSettings { Seed = seed })
    {
    }

    public WorldGenerator(WorldGeneratorSettings settings)
    {
        Settings = settings;
        _seed = settings.Seed;
        _rng = new Random(settings.Seed);
        _terrainFrequency = settings.TerrainFrequency;
        _terrainHeight = settings.TerrainHeight;
        _seaLevel = settings.SeaLevel;
        _octaves = settings.Octaves;
        _persistence = settings.Persistence;
        _lacunarity = settings.Lacunarity;

        _caveGenerator = new CaveGenerator(settings.Seed, settings.SeaLevel, (float)settings.CaveScale);
        _oreGenerator = new OreGenerator(settings.Seed);
    }

    public int GetSurfaceHeight(int x, int z)
    {
        double nx = (x + _seed) * _terrainFrequency;
        double nz = (z + _seed) * _terrainFrequency;

        double height = Noise.OctaveNoise(nx, 0, nz, _octaves, _persistence, _lacunarity);
        height = (height + 1.0) * 0.5;

        return (int)(height * _terrainHeight) + 8;
    }

    /// <summary>
    /// Генерация чанка: ландшафт (камень/земля/трава) + вода на уровне моря.
    /// </summary>
    public Chunk GenerateChunk(Vector3Int coord, out List<(int x, int y, int z)> saplings)
    {
        var chunk = new Chunk(coord);

        // Фаза 1: ландшафт + камень.
        for (int z = 0; z < Chunk.Size; z++)
        for (int x = 0; x < Chunk.Size; x++)
        {
            int worldX = coord.X * Chunk.Size + x;
            int worldZ = coord.Z * Chunk.Size + z;

            int surfaceHeight = GetSurfaceHeight(worldX, worldZ);
            double depthJitter = _caveGenerator.GetDepthJitter(worldX, worldZ);

            for (int y = 0; y < Chunk.Size; y++)
            {
                int worldY = coord.Y * Chunk.Size + y;
                BlockId block = GenerateBaseBlock(worldX, worldY, worldZ, surfaceHeight);

                if (block == BlockId.Dustone)
                {
                    if (_caveGenerator.IsCaveCarved(worldX, worldY, worldZ, surfaceHeight, depthJitter))
                    {
                        block = BlockId.Air;
                    }
                    else
                    {
                        block = _oreGenerator.GetOre(worldX, worldY, worldZ);
                    }
                }

                chunk.SetVoxel(x, y, z, block);
            }
        }

        saplings = GenerateTrees(chunk, coord);

        chunk.RecalculateEmpty();
        chunk.IsDirty = true;
        return chunk;
    }

    public Chunk GenerateChunk(Vector3Int coord)
        => GenerateChunk(coord, out _);

    private BlockId GenerateBaseBlock(int x, int y, int z, int surfaceHeight)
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

        if (y <= -64) return BlockId.Air;

        return BlockId.Dustone;
    }

    /// <summary>
    /// Упрощённая генерация чанка для удалённых LOD-уровней.
    /// Ландшафт по хайтмапу (камень/земля/трава/вода) без пещер и руд,
    /// но С деревьями — чтобы деревья были видны на LOD-уровнях.
    /// Каждая супер-ячейка (step×step×step) заполняется одним блоком.
    /// </summary>
    public Chunk GenerateLodChunk(Vector3Int coord, int lodLevel, out List<(int x, int y, int z)> saplings)
    {
        int step = 1 << lodLevel;
        var chunk = new Chunk(coord);

        for (int cz = 0; cz < Chunk.Size; cz += step)
        for (int cy = 0; cy < Chunk.Size; cy += step)
        for (int cx = 0; cx < Chunk.Size; cx += step)
        {
            int worldX = coord.X * Chunk.Size + cx + step / 2;
            int worldY = coord.Y * Chunk.Size + cy + step / 2;
            int worldZ = coord.Z * Chunk.Size + cz + step / 2;

            int surfaceHeight = GetSurfaceHeight(worldX, worldZ);
            BlockId block = GenerateBaseBlock(worldX, worldY, worldZ, surfaceHeight);

            for (int lz = 0; lz < step && cz + lz < Chunk.Size; lz++)
            for (int ly = 0; ly < step && cy + ly < Chunk.Size; ly++)
            for (int lx = 0; lx < step && cx + lx < Chunk.Size; lx++)
                chunk.SetVoxel(cx + lx, cy + ly, cz + lz, block);
        }

        saplings = GenerateTrees(chunk, coord);

        chunk.RecalculateEmpty();
        chunk.IsDirty = true;
        return chunk;
    }

    public Chunk GenerateLodChunk(Vector3Int coord, int lodLevel)
        => GenerateLodChunk(coord, lodLevel, out _);

    public List<(int x, int y, int z)> GenerateTrees(Chunk chunk, Vector3Int chunkCoord)
    {
        var saplings = new List<(int, int, int)>();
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
            saplings.Add((worldX, localY + 1 + chunkCoord.Y * Chunk.Size, worldZ));
        }
        return saplings;
    }
}
