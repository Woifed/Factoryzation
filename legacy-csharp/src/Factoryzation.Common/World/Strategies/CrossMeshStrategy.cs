using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Strategies;

/// <summary>
/// Renders a block as two intersecting diagonal planes (cross/plus shape),
/// similar to Minecraft torches, flowers, and saplings.
/// </summary>
public class CrossMeshStrategy : BlockMeshStrategy
{
    private readonly float _size;

    public CrossMeshStrategy(float size)
    {
        _size = size;
    }

    public override void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0,
        HashSet<(int X, int Y, int Z)>? exposedLogTops = null)
    {
        Vector4 uvRect = uvRects[0];
        float half = _size * 0.5f;
        float y0 = 0f;
        float y1 = _size;

        float uMin = uvRect.X, vMin = uvRect.Y;
        float uMax = uvRect.Z, vMax = uvRect.W;

        Vector3 o = worldPos;

        // Plane 1: diagonal from (-X,-Z) to (+X,+Z)
        AddQuad(verts, inds,
            o + new Vector3(0.5f - half, y0, 0.5f - half),
            o + new Vector3(0.5f - half, y1, 0.5f - half),
            o + new Vector3(0.5f + half, y1, 0.5f + half),
            o + new Vector3(0.5f + half, y0, 0.5f + half),
            new Vector3(1, 0, -1), color, ao, uMin, vMin, uMax, vMax);

        // Plane 1 back face
        AddQuad(verts, inds,
            o + new Vector3(0.5f + half, y0, 0.5f + half),
            o + new Vector3(0.5f + half, y1, 0.5f + half),
            o + new Vector3(0.5f - half, y1, 0.5f - half),
            o + new Vector3(0.5f - half, y0, 0.5f - half),
            new Vector3(-1, 0, 1), color, ao, uMin, vMin, uMax, vMax);

        // Plane 2: diagonal from (+X,-Z) to (-X,+Z)
        AddQuad(verts, inds,
            o + new Vector3(0.5f + half, y0, 0.5f - half),
            o + new Vector3(0.5f + half, y1, 0.5f - half),
            o + new Vector3(0.5f - half, y1, 0.5f + half),
            o + new Vector3(0.5f - half, y0, 0.5f + half),
            new Vector3(-1, 0, -1), color, ao, uMin, vMin, uMax, vMax);

        // Plane 2 back face
        AddQuad(verts, inds,
            o + new Vector3(0.5f - half, y0, 0.5f + half),
            o + new Vector3(0.5f - half, y1, 0.5f + half),
            o + new Vector3(0.5f + half, y1, 0.5f - half),
            o + new Vector3(0.5f + half, y0, 0.5f - half),
            new Vector3(1, 0, 1), color, ao, uMin, vMin, uMax, vMax);
    }

    private static void AddQuad(
        List<Vertex> verts, List<uint> inds,
        Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3,
        Vector3 normal, Vector3 color, float ao,
        float uMin, float vMin, float uMax, float vMax)
    {
        uint b = (uint)verts.Count;
        verts.Add(new Vertex(v0, normal, color, ao, new Vector2(uMin, vMax)));
        verts.Add(new Vertex(v1, normal, color, ao, new Vector2(uMin, vMin)));
        verts.Add(new Vertex(v2, normal, color, ao, new Vector2(uMax, vMin)));
        verts.Add(new Vertex(v3, normal, color, ao, new Vector2(uMax, vMax)));
        inds.Add(b); inds.Add(b + 1); inds.Add(b + 3);
        inds.Add(b + 1); inds.Add(b + 2); inds.Add(b + 3);
    }
}
