using System;
using System.Collections.Generic;
using System.Numerics;
using Factoryzation.Common.Math;

namespace Factoryzation.Common.World;

/// <summary>
/// Связь «кристалл ↔ опора». Кристалл хранит вариант 0..5 — направление
/// нормали грани, на которую его поставили (от опоры к кристаллу).
/// Значит опора кристалла — сосед в ПРОТИВОПОЛОЖНОМ направлении.
/// </summary>
public static class CrystalAttachment
{
    /// <summary>Направление ОТ кристалла К его опоре для варианта.</summary>
    public static Vector3Int SupportDirection(ushort variant) => variant switch
    {
        0 => new Vector3Int(0, -1, 0), // стоял на полу: опора снизу
        1 => new Vector3Int(0, 1, 0),  // под потолком: опора сверху
        2 => new Vector3Int(-1, 0, 0),
        3 => new Vector3Int(1, 0, 0),
        4 => new Vector3Int(0, 0, -1),
        5 => new Vector3Int(0, 0, 1),
        _ => new Vector3Int(0, -1, 0)
    };

    /// <summary>
    /// Все кристаллы, прикреплённые К УДАЛЯЕМОМУ блоку (его соседи, чья
    /// опора — этот блок). Порядок не важен; цепочки «кристалл на кристалле»
    /// раскрываются повторными вызовами после удаления найденных.
    /// </summary>
    public static List<Vector3Int> FindSupportedCrystals(
        int x, int y, int z,
        Func<int, int, int, BlockId> getBlock,
        Func<int, int, int, ushort> getVariant)
    {
        var result = new List<Vector3Int>();
        Span<(int Dx, int Dy, int Dz)> dirs =
        [
            (1, 0, 0), (-1, 0, 0),
            (0, 1, 0), (0, -1, 0),
            (0, 0, 1), (0, 0, -1)
        ];
        foreach (var (dx, dy, dz) in dirs)
        {
            int nx = x + dx, ny = y + dy, nz = z + dz;
            if (getBlock(nx, ny, nz) != BlockId.Crystal) continue;

            var support = SupportDirection(getVariant(nx, ny, nz));
            if (support.X == -dx && support.Y == -dy && support.Z == -dz)
                result.Add(new Vector3Int(nx, ny, nz));
        }
        return result;
    }
}
