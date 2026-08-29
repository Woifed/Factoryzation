namespace Factoryzation.Common.World;

/// <summary>
/// Реестр запечённой bbmodel-геометрии для блоков со сложной формой.
/// Общий контракт: Common умеет ПОТРЕБЛЯТЬ геометрию в чанковом меше,
/// но не умеет грузить .bbmodel — клиент регистрирует варианты при старте
/// (до запуска mesh-потоков), сервер ничего не регистрирует (меш не строит).
/// </summary>
public static class BlockModelGeometry
{
    /// <summary>Геометрия одного варианта ориентации в локальных координатах
    /// ячейки блока (центр в нуле, грань контакта — по направлению крепления).</summary>
    public sealed class BakedVariant
    {
        public Vertex[] Vertices = [];
        public uint[] Indices = [];
    }

    private static readonly Dictionary<BlockId, BakedVariant[]> _variants = new();

    public static void Register(BlockId id, BakedVariant[] variants) => _variants[id] = variants;

    public static bool TryGet(BlockId id, ushort variant, out BakedVariant baked)
    {
        if (_variants.TryGetValue(id, out var arr) && arr.Length > 0)
        {
            baked = arr[variant % arr.Length];
            return true;
        }
        baked = null!;
        return false;
    }
}
