using System;

namespace Factoryzation.Core.World;

/// <summary>
/// Генератор пещер на основе шума. Использует два подтипа шумовых пещер,
/// которые естественным образом соединяются между собой, так как оба
/// построены на непрерывных полях шума:
///
///   * Пещеры-спагетти — длинные узкие извилистые туннели. Реализованы через
///     пересечение двух ridged-полей шума (Perlin worms): камень удаляется там,
///     где оба поля близки к нулю, что образует непрерывные тонкие каналы.
///
///   * Сырные пещеры — обширные полости с каменными столбами. Реализованы через
///     порог 3D-шума плотности, промодулированный вторым низкочастотным полем,
///     которое разбивает объём на отдельные «карманы» — так полости не тянутся
///     бесконечно вдоль осей X/Z.
///
/// Все границы (потолок, дно, глубина сырных пещер) заданы не жёсткими
/// отсечками по Y, а плавными переходами, промодулированными шумом, поэтому
/// на конкретных координатах Y не возникает видимых ровных «полов» и «потолков».
///
/// Пещеры генерируются от поверхности вплоть до Y = -64.
/// </summary>
public sealed class CaveGenerator
{
    private readonly int _seed;
    private readonly int _seaLevel;

    // Абсолютный низ мира — глубже пещеры не генерируются.
    private const int WorldBottom = -64;

    // --- Спагетти ---
    private const double SpaghettiFrequency = 0.012;
    // Базовая (минимальная) толщина туннелей.
    private const double SpaghettiThresholdMin = 0.035;
    // Максимальная толщина туннелей (толстые ходы).
    private const double SpaghettiThresholdMax = 0.14;
    // Частота поля, задающего толщину вдоль туннеля (тонкий/средний/толстый).
    private const double SpaghettiWidthFrequency = 0.01;
    private const double SpaghettiVerticalScale = 1.4; // сжатие по Y -> более горизонтальные ходы

    // --- Сыр ---
    private const double CheeseFrequency = 0.03;
    private const double CheeseThreshold = 0.72;
    // Низкочастотное поле-«регион»: где оно высоко, там сырные пещеры разрешены,
    // где низко — запрещены. Разбивает объём на отдельные карманы.
    private const double CheeseRegionFrequency = 0.008;

    public CaveGenerator(int seed, int seaLevel)
    {
        _seed = seed;
        _seaLevel = seaLevel;
    }

    /// <summary>
    /// Возвращает true, если блок в мировых координатах должен быть вырезан
    /// (превращён в воздух) для образования пещеры.
    /// </summary>
    public bool IsCaveCarved(int x, int y, int z, int surfaceHeight)
    {
        if (y >= surfaceHeight - 1) return false;
        if (y < WorldBottom) return false;

        double depthWeight = DepthWeight(x, y, z, surfaceHeight);
        if (depthWeight <= 0.0) return false;

        if (IsSpaghetti(x, y, z, depthWeight)) return true;
        if (IsCheese(x, y, z, depthWeight)) return true;

        return false;
    }

    /// <summary>
    /// Возвращает true, если блок должен быть вырезан для пещеры.
    /// Принимает предвычисленный jitter для колонки (x,z), чтобы не
    /// пересчитывать DepthWeight для каждого Y заново.
    /// </summary>
    public bool IsCaveCarved(int x, int y, int z, int surfaceHeight, double jitter)
    {
        if (y >= surfaceHeight - 1) return false;
        if (y < WorldBottom) return false;

        double depthWeight = DepthWeightFromJitter(y, surfaceHeight, jitter);
        if (depthWeight <= 0.0) return false;

        if (IsSpaghetti(x, y, z, depthWeight)) return true;
        if (IsCheese(x, y, z, depthWeight)) return true;

        return false;
    }

    /// <summary>
    /// Предвычисляет jitter для колонки (x,z). Используется совместно
    /// с IsCaveCarved overload, принимающим jitter.
    /// </summary>
    public double GetDepthJitter(int x, int z)
    {
        double bx = (x + _seed * 3) * 0.03;
        double bz = (z + _seed * 3) * 0.03;
        return Noise.OctaveNoise(bx, 0, bz, 2, 0.5, 2.0);
    }

    /// <summary>
    /// Спагетти-туннели: пересечение двух независимых ridged-полей шума.
    /// Канал возникает там, где ОБА поля близки к нулю одновременно.
    /// Толщина туннеля варьируется вдоль его длины отдельным полем шума —
    /// получаются тонкие, средние и толстые участки. Туннели генерируются
    /// во всём объёме одинаково плотно, поэтому пронизывают и соединяют
    /// сырные полости.
    /// </summary>
    private bool IsSpaghetti(int x, int y, int z, double depthWeight)
    {
        double nx = (x + _seed) * SpaghettiFrequency;
        double ny = y * SpaghettiFrequency * SpaghettiVerticalScale;
        double nz = (z + _seed) * SpaghettiFrequency;

        double a = Noise.OctaveNoise(nx, ny, nz, 2, 0.5, 2.0);
        double b = Noise.OctaveNoise(nx + 111.7, ny + 47.3, nz - 89.1, 2, 0.5, 2.0);

        // Поле толщины: 0..1 плавно вдоль туннеля -> тонкий..толстый.
        double wx = (x - _seed * 4) * SpaghettiWidthFrequency;
        double wy = y * SpaghettiWidthFrequency * 0.5;
        double wz = (z - _seed * 4) * SpaghettiWidthFrequency;
        double widthNoise = Noise.OctaveNoise(wx, wy, wz, 2, 0.5, 2.0);
        widthNoise = (widthNoise + 1.0) * 0.5; // 0..1
        double width = SpaghettiThresholdMin +
                       (SpaghettiThresholdMax - SpaghettiThresholdMin) * widthNoise;

        double threshold = width * depthWeight;
        return System.Math.Abs(a) < threshold && System.Math.Abs(b) < threshold;
    }

    /// <summary>
    /// Сырные полости: порог плотности, ограниченный регионным полем, чтобы
    /// полости не сливались в бесконечные коридоры вдоль X/Z.
    /// </summary>
    private bool IsCheese(int x, int y, int z, double depthWeight)
    {
        // Регионное поле: сырные пещеры разрешены лишь в его «пиках».
        double rx = (x + _seed * 2) * CheeseRegionFrequency;
        double ry = y * CheeseRegionFrequency * 0.5;
        double rz = (z + _seed * 2) * CheeseRegionFrequency;
        double region = Noise.OctaveNoise(rx, ry, rz, 2, 0.5, 2.0);
        region = (region + 1.0) * 0.5; // 0..1

        // Плавный оконный вес региона: >0 только в узкой верхней части
        // диапазона — сырные пещеры возникают редкими компактными карманами.
        double regionWeight = Smoothstep(0.72, 0.88, region);
        if (regionWeight <= 0.0) return false;

        double nx = (x - _seed) * CheeseFrequency;
        double ny = y * CheeseFrequency;
        double nz = (z - _seed) * CheeseFrequency;

        double density = Noise.OctaveNoise(nx, ny, nz, 3, 0.5, 2.0);
        density = (density + 1.0) * 0.5; // 0..1

        // Чем сильнее регион и глубина, тем ниже порог (больше пустот),
        // но регион ограничивает горизонтальную протяжённость.
        double threshold = CheeseThreshold - 0.08 * regionWeight * depthWeight;
        return density > threshold;
    }

    /// <summary>
    /// Плавный вес по глубине в диапазоне 0..1. Верхняя и нижняя границы
    /// зоны пещер размыты низкочастотным шумом — поэтому нет ровных срезов
    /// на фиксированных Y.
    /// </summary>
    private double DepthWeight(int x, int y, int z, int surfaceHeight)
    {
        double jitter = GetDepthJitter(x, z);
        return DepthWeightFromJitter(y, surfaceHeight, jitter);
    }

    /// <summary>
    /// Вычисляет вес глубины по уже готовому jitter-значению для колонки.
    /// </summary>
    private double DepthWeightFromJitter(int y, int surfaceHeight, double jitter)
    {
        double topEdge = surfaceHeight - 6 + jitter * 4.0;
        double topFade = 6.0;
        double top = (topEdge - y) / topFade;

        double bottomEdge = WorldBottom + 5 + jitter * 3.0;
        double bottomFade = 6.0;
        double bottom = (y - bottomEdge) / bottomFade;

        double w = System.Math.Min(top, bottom);
        return System.Math.Clamp(w, 0.0, 1.0);
    }

    private static double Smoothstep(double edge0, double edge1, double x)
    {
        double t = System.Math.Clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }
}
