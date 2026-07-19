using System;

namespace Factoryzation.Core.World;

/// <summary>
/// Генератор рудных жил. Работает после генерации ландшафта и пещер:
/// заменяет камень (Dustone) на руду на основе 3D-шума. Каждый тип руды
/// имеет собственное шумовое поле, порог насыщенности и диапазон высот.
/// </summary>
public sealed class OreGenerator
{
    private readonly int _seed;

    private const int WorldBottom = -64;

    private readonly struct OreVein
    {
        public readonly BlockId Block;
        public readonly double Frequency;
        public readonly double Threshold;
        public readonly int MinY;
        public readonly int MaxY;
        public readonly int SeedOffset;

        public OreVein(BlockId block, double frequency, double threshold, int minY, int maxY, int seedOffset)
        {
            Block = block;
            Frequency = frequency;
            Threshold = threshold;
            MinY = minY;
            MaxY = maxY;
            SeedOffset = seedOffset;
        }
    }

    private readonly OreVein[] _veins =
    [
        // Уголь — часто, ближе к поверхности.
        new OreVein(BlockId.CoalOre, 0.09, 0.80, WorldBottom, 96, 1300),
        // Медь — средне, средние глубины.
        new OreVein(BlockId.CopperOre, 0.10, 0.82, WorldBottom, 64, 5700),
        // Железо — реже, на глубине.
        new OreVein(BlockId.IronOre, 0.11, 0.84, WorldBottom, 48, 9100),
    ];

    public OreGenerator(int seed)
    {
        _seed = seed;
    }

    /// <summary>
    /// Возвращает тип руды для данного каменного блока, либо Dustone,
    /// если руда не должна генерироваться в этой точке.
    /// </summary>
    public BlockId GetOre(int x, int y, int z)
    {
        foreach (var vein in _veins)
        {
            if (y < vein.MinY || y > vein.MaxY) continue;

            double nx = (x + _seed + vein.SeedOffset) * vein.Frequency;
            double ny = (y + vein.SeedOffset) * vein.Frequency;
            double nz = (z + _seed + vein.SeedOffset) * vein.Frequency;

            double density = Noise.OctaveNoise(nx, ny, nz, 2, 0.5, 2.0);
            density = (density + 1.0) * 0.5; // 0..1

            if (density > vein.Threshold)
                return vein.Block;
        }

        return BlockId.Dustone;
    }
}
