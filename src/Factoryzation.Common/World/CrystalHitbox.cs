using System;
using System.Collections.Generic;
using System.Numerics;
using Factoryzation.Common.Math;
namespace Factoryzation.Common.World;

/// <summary>
/// Хитбокс кристалла: небольшой бокс в центре ячейки. Ориентация крепления
/// (вариант) на форму не влияет — прицел одинаково «цепляется» со всех сторон.
/// </summary>
public sealed class CrystalHitbox : BlockHitbox
{
    public static readonly CrystalHitbox Instance = new();

    private static readonly AABB Box = new(new Vector3(0.3f, 0.3f, 0.3f), new Vector3(0.7f, 0.7f, 0.7f));

    private static readonly Vector3[] Wireframe =
    [
        new(0.3f, 0.3f, 0.3f), new(0.7f, 0.3f, 0.3f),
        new(0.7f, 0.3f, 0.3f), new(0.7f, 0.7f, 0.3f),
        new(0.7f, 0.7f, 0.3f), new(0.3f, 0.7f, 0.3f),
        new(0.3f, 0.7f, 0.3f), new(0.3f, 0.3f, 0.3f),
        new(0.3f, 0.3f, 0.7f), new(0.7f, 0.3f, 0.7f),
        new(0.7f, 0.3f, 0.7f), new(0.7f, 0.7f, 0.7f),
        new(0.7f, 0.7f, 0.7f), new(0.3f, 0.7f, 0.7f),
        new(0.3f, 0.7f, 0.7f), new(0.3f, 0.3f, 0.7f),
        new(0.3f, 0.3f, 0.3f), new(0.3f, 0.3f, 0.7f),
        new(0.7f, 0.3f, 0.3f), new(0.7f, 0.3f, 0.7f),
        new(0.7f, 0.7f, 0.3f), new(0.7f, 0.7f, 0.7f),
        new(0.3f, 0.7f, 0.3f), new(0.3f, 0.7f, 0.7f),
    ];

    public override IReadOnlyList<AABB> GetLocalAABBs(ushort variant = 0) => [Box];

    public override ReadOnlySpan<Vector3> GetWireframeVertices(ushort variant = 0) => Wireframe;
}
