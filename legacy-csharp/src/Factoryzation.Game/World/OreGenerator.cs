using System;

namespace Factoryzation.Game.World;

using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;

/// <summary>
/// Генератор рудных жил на основе сетки центров.
///
/// Алгоритм:
/// 1. Мир разбит на ячейки фиксированного размера (CellSize).
/// 2. Каждая ячейка детерминированно содержит центр жлы с вероятностью VeinChance
///    (хеш координат ячейки + сид).
/// 3. Вокруг центра формируется жла:
///    - coreRadius — гарантированное ядро из руды (всегда руда, минимум ~19 блоков);
///    - outerRadius — область с шумовой модуляцией, создающей естественную форму.
/// 4. Гарантия: одиночных блоков руды быть не может — минимальный размер жлы ~19 блоков.
/// 5. Детерминированность: один и тот же сид + позиция = один и тот же результат.
/// </summary>
public sealed class OreGenerator
{
    private readonly int _seed;
    private const int WorldBottom = -64;

    private readonly struct OreVein
    {
        public readonly BlockId Block;
        public readonly int CellSize;
        public readonly int MinY;
        public readonly int MaxY;
        public readonly int SeedOffset;
        public readonly double CoreRadius;
        public readonly double OuterRadius;
        public readonly double Threshold;
        public readonly double NoiseFreq;
        public readonly double VeinChance;

        public OreVein(BlockId block, int cellSize, int minY, int maxY, int seedOffset,
            double coreRadius, double outerRadius, double threshold, double noiseFreq, double veinChance)
        {
            Block = block;
            CellSize = cellSize;
            MinY = minY;
            MaxY = maxY;
            SeedOffset = seedOffset;
            CoreRadius = coreRadius;
            OuterRadius = outerRadius;
            Threshold = threshold;
            NoiseFreq = noiseFreq;
            VeinChance = veinChance;
        }
    }

    private readonly OreVein[] _veins =
    [
        // Уголь — часто, крупные жлы ближе к поверхности.
        new OreVein(BlockId.CoalOre,   12, WorldBottom, 96,  1300, 1.5, 8.0, 0.55, 0.12, 0.15),
        // Медь — средне, средние жлы.
        new OreVein(BlockId.CopperOre, 16, WorldBottom, 64,  5700, 1.5, 7.0, 0.56, 0.13, 0.10),
        // Железо — реже, мелкие жлы на глубине.
        new OreVein(BlockId.IronOre,   20, WorldBottom, 48,  9100, 1.5, 6.0, 0.58, 0.14, 0.07),
    ];

    public OreGenerator(int seed)
    {
        _seed = seed;
    }

    /// <summary>
    /// Возвращает тип руды для данного каменного блока, либо Dustone.
    /// </summary>
    public BlockId GetOre(int x, int y, int z)
    {
        foreach (var vein in _veins)
        {
            if (y < vein.MinY || y > vein.MaxY) continue;

            int cellX = FloorDiv(x, vein.CellSize);
            int cellY = FloorDiv(y, vein.CellSize);
            int cellZ = FloorDiv(z, vein.CellSize);
            int cellRadius = (int)System.Math.Ceiling(vein.OuterRadius / vein.CellSize);

            for (int cxOff = -cellRadius; cxOff <= cellRadius; cxOff++)
            for (int cyOff = -cellRadius; cyOff <= cellRadius; cyOff++)
            for (int czOff = -cellRadius; czOff <= cellRadius; czOff++)
            {
                int cx = cellX + cxOff;
                int cy = cellY + cyOff;
                int cz = cellZ + czOff;

                int hseed = _seed + vein.SeedOffset;

                if (CellChance(cx, cy, cz, hseed) > vein.VeinChance)
                    continue;

                CellOffset(cx, cy, cz, hseed + 9999,
                    out double offX, out double offY, out double offZ);

                double centerX = cx * vein.CellSize + offX * vein.CellSize;
                double centerY = cy * vein.CellSize + offY * vein.CellSize;
                double centerZ = cz * vein.CellSize + offZ * vein.CellSize;

                double diffX = x - centerX;
                double diffY = y - centerY;
                double diffZ = z - centerZ;
                double distSq = diffX * diffX + diffY * diffY + diffZ * diffZ;

                // Ядро жлы — всегда руда.
                if (distSq < vein.CoreRadius * vein.CoreRadius)
                    return vein.Block;

                double outerRadiusSq = vein.OuterRadius * vein.OuterRadius;
                if (distSq >= outerRadiusSq) continue;

                // Внешняя область: falloff по расстоянию + шум для естественной формы.
                double dist = System.Math.Sqrt(distSq);
                double falloff = 1.0 - (dist - vein.CoreRadius) / (vein.OuterRadius - vein.CoreRadius);

                double nx = (x + _seed + vein.SeedOffset) * vein.NoiseFreq;
                double ny = (y + vein.SeedOffset) * vein.NoiseFreq;
                double nz = (z + _seed + vein.SeedOffset) * vein.NoiseFreq;
                double noise = (Noise.Simplex3D(nx, ny, nz) + 1.0) * 0.5;

                if (falloff * 0.6 + noise * 0.4 > vein.Threshold)
                    return vein.Block;
            }
        }

        return BlockId.Dustone;
    }

    private static int FloorDiv(int a, int b)
        => a >= 0 ? a / b : -1 + (a + 1) / b;

    private static int CellHash(int x, int y, int z, int seed)
    {
        unchecked
        {
            int h = seed;
            h ^= x * 374761393;
            h ^= y * 668265263;
            h ^= z * 2147483647;
            h = (h ^ (h >> 16)) * 0x45d9f3b;
            h = (h ^ (h >> 16)) * 0x45d9f3b;
            return h ^ (h >> 16);
        }
    }

    private static double CellChance(int x, int y, int z, int seed)
        => (CellHash(x, y, z, seed) & 0x7FFFFFFF) / (double)int.MaxValue;

    private static void CellOffset(int cx, int cy, int cz, int seed,
        out double ox, out double oy, out double oz)
    {
        unchecked
        {
            int h = seed;
            h ^= (int)((uint)cx * 2654435761u);
            h ^= (int)((uint)cy * 2246822519u);
            h ^= (int)((uint)cz * 3266489917u);
            h = (h ^ (h >> 13)) * 1274126177;
            h ^= h >> 16;
            ox = (h & 0xFFFF) / 65536.0;

            h = seed + 9999;
            h ^= cx * 16807;
            h ^= cy * 48271;
            h ^= cz * 69621;
            h = (h ^ (h >> 13)) * 1103515245;
            h ^= h >> 16;
            oy = (h & 0xFFFF) / 65536.0;

            h = seed + 19937;
            h ^= cx * 214013;
            h ^= cy * 2531011;
            h ^= cz * 1560077;
            h = (h ^ (h >> 13)) * 214013;
            h ^= h >> 16;
            oz = (h & 0xFFFF) / 65536.0;
        }
    }
}
