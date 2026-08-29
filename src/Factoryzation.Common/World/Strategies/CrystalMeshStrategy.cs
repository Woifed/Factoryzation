using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Common;

namespace Factoryzation.Common.World.Strategies;

/// <summary>
/// Стратегия для блоков, чья геометрия запечена из .bbmodel
/// (см. <see cref="BlockModelGeometry"/>). Вариант (0..5) выбирает
/// ориентацию: модель повёрнута так, чтобы её основание прилегало к грани,
/// на которую игрок поставил блок (+Y, -Y, ±X, ±Z).
/// Если клиент не зарегистрировал геометрию (сервер) — блок просто не мешится.
/// </summary>
public sealed class CrystalMeshStrategy : BlockMeshStrategy
{
    public static readonly CrystalMeshStrategy Instance = new();

    private CrystalMeshStrategy() { }

    public override void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0,
        HashSet<(int X, int Y, int Z)>? exposedLogTops = null)
    {
        if (!BlockModelGeometry.TryGet(blockId, variant, out var baked))
            return;

        // Кристалл текстурируется СОБСТВЕННОЙ GL-текстурой (не тайлом атласа):
        // UV запечённой модели адресуют её напрямую (0..1), а маркер
        // (-1,-1) в UV2 переключает фрагментный шейдер на сэмплер uModelTex.
        Vector2 modelTexMarker = new(-1f, -1f);

        Vector3 center = worldPos + new Vector3(0.5f);
        uint basis = (uint)verts.Count;

        foreach (var v in baked.Vertices)
        {
            verts.Add(new Vertex(
                center + v.Position,
                v.Normal,
                color,
                ao,
                v.UV,
                modelTexMarker));
        }

        foreach (uint i in baked.Indices)
            inds.Add(basis + i);
    }
}
