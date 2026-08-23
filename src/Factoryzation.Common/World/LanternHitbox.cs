using System;
using System.Collections.Generic;
using System.Numerics;
using Factoryzation.Common.Math;
namespace Factoryzation.Common.World;

public sealed class LanternHitbox : BlockHitbox
{
    public static readonly LanternHitbox Instance = new();

    private static readonly Vector3[] Wireframe =
    [
        new(0.25f, 0, 0.25f), new(0.75f, 0, 0.25f),
        new(0.75f, 0, 0.25f), new(0.75f, 0.5f, 0.25f),
        new(0.75f, 0.5f, 0.25f), new(0.25f, 0.5f, 0.25f),
        new(0.25f, 0.5f, 0.25f), new(0.25f, 0, 0.25f),
        new(0.25f, 0, 0.75f), new(0.75f, 0, 0.75f),
        new(0.75f, 0, 0.75f), new(0.75f, 0.5f, 0.75f),
        new(0.75f, 0.5f, 0.75f), new(0.25f, 0.5f, 0.75f),
        new(0.25f, 0.5f, 0.75f), new(0.25f, 0, 0.75f),
        new(0.25f, 0, 0.25f), new(0.25f, 0, 0.75f),
        new(0.75f, 0, 0.25f), new(0.75f, 0, 0.75f),
        new(0.75f, 0.5f, 0.25f), new(0.75f, 0.5f, 0.75f),
        new(0.25f, 0.5f, 0.25f), new(0.25f, 0.5f, 0.75f),
    ];

    public override IReadOnlyList<AABB> GetLocalAABBs(ushort variant = 0)
    {
        return [new AABB(new Vector3(0.25f, 0f, 0.25f), new Vector3(0.75f, 0.5f, 0.75f))];
    }

    public override ReadOnlySpan<Vector3> GetWireframeVertices(ushort variant = 0) => Wireframe;
}
