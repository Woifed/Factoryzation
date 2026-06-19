using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Factoryzation.Core.World;

[Flags]
public enum Faces : byte
{
    None   = 0,
    Right  = 1 << 0,
    Left   = 1 << 1,
    Top    = 1 << 2,
    Bottom = 1 << 3,
    Front  = 1 << 4,
    Back   = 1 << 5,
    All    = 0x3F
}

public enum StairDirection : byte
{
    North = 0,
    South = 1,
    East = 2,
    West = 3,
    NorthEast = 4,
    NorthWest = 5,
    SouthEast = 6,
    SouthWest = 7
}

public enum PlateAxis : byte
{
    Horizontal = 0,
    VerticalX = 1,
    VerticalZ = 2
}

public static class MeshBuilder
{
    private const int AtlasCols = 3;
    private const int AtlasRows = 3;

    private static readonly Vector3[] _normals =
    [
        new(1, 0, 0), new(-1, 0, 0),
        new(0, 1, 0), new(0, -1, 0),
        new(0, 0, 1), new(0, 0, -1)
    ];

    private static readonly Vector3[][] _faceVerts =
    [
        [new(1, 0, 0), new(1, 1, 0), new(1, 1, 1), new(1, 0, 1)],
        [new(0, 0, 1), new(0, 1, 1), new(0, 1, 0), new(0, 0, 0)],
        [new(0, 1, 0), new(0, 1, 1), new(1, 1, 1), new(1, 1, 0)],
        [new(0, 0, 1), new(0, 0, 0), new(1, 0, 0), new(1, 0, 1)],
        [new(1, 0, 1), new(1, 1, 1), new(0, 1, 1), new(0, 0, 1)],
        [new(0, 0, 0), new(0, 1, 0), new(1, 1, 0), new(1, 0, 0)]
    ];

    private static readonly (float u, float v)[] _quadUVs =
    [
        (0, 1), (0, 0), (1, 0), (1, 1)
    ];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector4 GetUVRect(int texIdx)
    {
        int col = texIdx % AtlasCols;
        int row = texIdx / AtlasCols;
        return new Vector4(
            (float)col / AtlasCols,
            (float)row / AtlasRows,
            (float)(col + 1) / AtlasCols,
            (float)(row + 1) / AtlasRows);
    }

    public static (Vertex[] vertices, uint[] indices) Triangle(
        Vector3 v0, Vector3 v1, Vector3 v2,
        Vector3 normal, Vector3 color, float ao,
        Vector2 uv0, Vector2 uv1, Vector2 uv2)
    {
        return (
            [
                new(v0, normal, color, ao, uv0),
                new(v1, normal, color, ao, uv1),
                new(v2, normal, color, ao, uv2)
            ],
            [0, 1, 2]
        );
    }

    public static (Vertex[] vertices, uint[] indices) Quad(
        Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3,
        Vector3 normal, Vector3 color, float ao,
        Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3)
    {
        return (
            [
                new(v0, normal, color, ao, uv0),
                new(v1, normal, color, ao, uv1),
                new(v2, normal, color, ao, uv2),
                new(v3, normal, color, ao, uv3)
            ],
            [0, 1, 3, 1, 2, 3]
        );
    }

    public static (Vertex[] vertices, uint[] indices) Cube(
        Vector3 origin, Vector3 size,
        Faces faces, Vector3 color, float ao, Vector4 uvRect)
    {
        var verts = new List<Vertex>(24);
        var inds = new List<uint>(36);
        uint baseIdx = 0;

        float uMin = uvRect.X, vMin = uvRect.Y;
        float uMax = uvRect.Z, vMax = uvRect.W;

        for (int f = 0; f < 6; f++)
        {
            if (!faces.HasFlag((Faces)(1 << f))) continue;

            Vector3 n = _normals[f];
            Vector3[] fv = _faceVerts[f];

            for (int v = 0; v < 4; v++)
            {
                Vector3 pos = origin + fv[v] * size;
                float u = uMin + _quadUVs[v].u * (uMax - uMin);
                float v_ = vMin + _quadUVs[v].v * (vMax - vMin);
                verts.Add(new Vertex(pos, n, color, ao, new Vector2(u, v_)));
            }

            inds.Add(baseIdx);
            inds.Add(baseIdx + 1);
            inds.Add(baseIdx + 3);
            inds.Add(baseIdx + 1);
            inds.Add(baseIdx + 2);
            inds.Add(baseIdx + 3);
            baseIdx += 4;
        }

        return (verts.ToArray(), inds.ToArray());
    }

    public static (Vertex[] vertices, uint[] indices) FullCube(
        Vector3 origin, Vector3 size,
        Vector3 color, float ao, Vector4 uvRect)
        => Cube(origin, size, Faces.All, color, ao, uvRect);

    public static (Vertex[] vertices, uint[] indices) Stair(
        Vector3 origin, StairDirection direction, bool upsideDown,
        Vector3 color, float ao, Vector4 uvRect)
    {
        var verts = new List<Vertex>(48);
        var inds = new List<uint>(72);

        float slabY = upsideDown ? 0.5f : 0f;
        float riserY = upsideDown ? 0f : 0.5f;

        AddBox(verts, inds, origin + new Vector3(0, slabY, 0),
            new Vector3(1, 0.5f, 1), color, ao, uvRect);

        (Vector3 min, Vector3 max) riser = direction switch
        {
            StairDirection.North     => (new(0, riserY, 0.5f), new(1, riserY + 0.5f, 1)),
            StairDirection.South     => (new(0, riserY, 0), new(1, riserY + 0.5f, 0.5f)),
            StairDirection.East      => (new(0, riserY, 0), new(0.5f, riserY + 0.5f, 1)),
            StairDirection.West      => (new(0.5f, riserY, 0), new(1, riserY + 0.5f, 1)),
            StairDirection.NorthEast => (new(0, riserY, 0), new(0.5f, riserY + 0.5f, 0.5f)),
            StairDirection.NorthWest => (new(0.5f, riserY, 0), new(1, riserY + 0.5f, 0.5f)),
            StairDirection.SouthEast => (new(0, riserY, 0.5f), new(0.5f, riserY + 0.5f, 1)),
            StairDirection.SouthWest => (new(0.5f, riserY, 0.5f), new(1, riserY + 0.5f, 1)),
            _ => (new(0, riserY, 0.5f), new(1, riserY + 0.5f, 1))
        };

        AddBox(verts, inds, origin + riser.min,
            riser.max - riser.min, color, ao, uvRect);

        return (verts.ToArray(), inds.ToArray());
    }

    public static (Vertex[] vertices, uint[] indices) Plate(
        Vector3 origin, PlateAxis axis, float thickness,
        Vector3 color, float ao, Vector4 uvRect)
    {
        Vector3 size = axis switch
        {
            PlateAxis.Horizontal => new(1, thickness, 1),
            PlateAxis.VerticalX  => new(thickness, 1, 1),
            PlateAxis.VerticalZ  => new(1, 1, thickness),
            _ => new(1, thickness, 1)
        };

        return Cube(origin, size, Faces.All, color, ao, uvRect);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsWireLike(BlockId id) => id == BlockId.Wire;

    public static bool[] GetWireConnections(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz)
    {
        return
        [
            IsWireLike(getWorldBlock(wx + 1, wy, wz)),
            IsWireLike(getWorldBlock(wx - 1, wy, wz)),
            IsWireLike(getWorldBlock(wx, wy + 1, wz)),
            IsWireLike(getWorldBlock(wx, wy - 1, wz)),
            IsWireLike(getWorldBlock(wx, wy, wz + 1)),
            IsWireLike(getWorldBlock(wx, wy, wz - 1))
        ];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsBranchLike(BlockId id)
        => id == BlockId.Branch || id == BlockId.Branch8 || id == BlockId.Branch6 || id == BlockId.Branch4 ||
           id == BlockId.Trunk16 || id == BlockId.Trunk14 || id == BlockId.Trunk12 ||
           id == BlockId.Trunk10 || id == BlockId.Trunk8 || id == BlockId.Trunk4 || id == BlockId.Wood;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsRootLike(BlockId id)
        => id == BlockId.Root || id == BlockId.Root8 || id == BlockId.Root6 || id == BlockId.Root4 ||
           id == BlockId.Trunk16 || id == BlockId.Trunk14 || id == BlockId.Trunk12 ||
           id == BlockId.Trunk10 || id == BlockId.Trunk8 || id == BlockId.Trunk4 || id == BlockId.Wood;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsBranchBlock(BlockId id)
        => id == BlockId.Branch || id == BlockId.Branch8 || id == BlockId.Branch6 || id == BlockId.Branch4;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsRootBlock(BlockId id)
        => id == BlockId.Root || id == BlockId.Root8 || id == BlockId.Root6 || id == BlockId.Root4;

    public static bool[] GetBranchConnections(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz)
    {
        BlockId self = getWorldBlock(wx, wy, wz);
        bool isRoot = IsRootBlock(self);
        Func<BlockId, bool> connectsTo = isRoot ? (Func<BlockId, bool>)IsRootLike : IsBranchLike;

        return
        [
            connectsTo(getWorldBlock(wx + 1, wy, wz)),
            connectsTo(getWorldBlock(wx - 1, wy, wz)),
            connectsTo(getWorldBlock(wx, wy + 1, wz)),
            connectsTo(getWorldBlock(wx, wy - 1, wz)),
            connectsTo(getWorldBlock(wx, wy, wz + 1)),
            connectsTo(getWorldBlock(wx, wy, wz - 1))
        ];
    }

    public static (Vertex[] vertices, uint[] indices) Branch(
        Vector3 origin, bool[] conn, float size,
        Vector3 color, float ao, Vector4 uvRect)
    {
        var verts = new List<Vertex>(48);
        var inds = new List<uint>(72);

        float hw = size * 0.5f;

        AddBoxTiled(verts, inds,
            origin + new Vector3(0.5f - hw, 0, 0.5f - hw),
            new Vector3(size, size, size), origin, color, ao, uvRect);

        if (conn[0]) AddBoxTiled(verts, inds, origin + new Vector3(0.5f + hw, 0, 0.5f - hw), new Vector3(0.5f - hw, size, size), origin, color, ao, uvRect);
        if (conn[1]) AddBoxTiled(verts, inds, origin + new Vector3(0, 0, 0.5f - hw), new Vector3(0.5f - hw, size, size), origin, color, ao, uvRect);
        if (conn[2]) AddBoxTiled(verts, inds, origin + new Vector3(0.5f - hw, size, 0.5f - hw), new Vector3(size, 0.5f - hw, size), origin, color, ao, uvRect);
        if (conn[3]) AddBoxTiled(verts, inds, origin + new Vector3(0.5f - hw, 0, 0.5f - hw), new Vector3(size, 0.5f - hw, size), origin, color, ao, uvRect);
        if (conn[4]) AddBoxTiled(verts, inds, origin + new Vector3(0.5f - hw, 0, 0.5f + hw), new Vector3(size, size, 0.5f - hw), origin, color, ao, uvRect);
        if (conn[5]) AddBoxTiled(verts, inds, origin + new Vector3(0.5f - hw, 0, 0), new Vector3(size, size, 0.5f - hw), origin, color, ao, uvRect);

        return (verts.ToArray(), inds.ToArray());
    }

    public static (Vertex[] vertices, uint[] indices) Wire(
        Vector3 origin, bool[] conn,
        Vector3 color, float ao, Vector4 uvRect)
    {
        var verts = new List<Vertex>(48);
        var inds = new List<uint>(72);

        const float w = 0.25f;
        const float h = 0.125f;
        float hw = w * 0.5f;

        AddBoxTiled(verts, inds,
            origin + new Vector3(0.5f - hw, 0, 0.5f - hw),
            new Vector3(w, h, w), origin, color, ao, uvRect);

        if (conn[0]) AddBoxTiled(verts, inds, origin + new Vector3(0.5f + hw, 0, 0.5f - hw), new Vector3(0.5f - hw, h, w), origin, color, ao, uvRect);
        if (conn[1]) AddBoxTiled(verts, inds, origin + new Vector3(0, 0, 0.5f - hw), new Vector3(0.5f - hw, h, w), origin, color, ao, uvRect);
        if (conn[2]) AddBoxTiled(verts, inds, origin + new Vector3(0.5f - hw, 0.5f + hw, 0.5f - hw), new Vector3(w, 0.5f - hw, w), origin, color, ao, uvRect);
        if (conn[3]) AddBoxTiled(verts, inds, origin + new Vector3(0.5f - hw, 0, 0.5f - hw), new Vector3(w, 0.5f - hw, w), origin, color, ao, uvRect);
        if (conn[4]) AddBoxTiled(verts, inds, origin + new Vector3(0.5f - hw, 0, 0.5f + hw), new Vector3(w, h, 0.5f - hw), origin, color, ao, uvRect);
        if (conn[5]) AddBoxTiled(verts, inds, origin + new Vector3(0.5f - hw, 0, 0), new Vector3(w, h, 0.5f - hw), origin, color, ao, uvRect);

        return (verts.ToArray(), inds.ToArray());
    }

    private static void AddBox(
        List<Vertex> verts, List<uint> inds,
        Vector3 origin, Vector3 size,
        Vector3 color, float ao, Vector4 uvRect)
    {
        float uMin = uvRect.X, vMin = uvRect.Y;
        float uMax = uvRect.Z, vMax = uvRect.W;
        uint baseIdx = (uint)verts.Count;

        for (int f = 0; f < 6; f++)
        {
            Vector3 n = _normals[f];
            Vector3[] fv = _faceVerts[f];

            for (int v = 0; v < 4; v++)
            {
                Vector3 pos = origin + fv[v] * size;
                float u = uMin + _quadUVs[v].u * (uMax - uMin);
                float v_ = vMin + _quadUVs[v].v * (vMax - vMin);
                verts.Add(new Vertex(pos, n, color, ao, new Vector2(u, v_)));
            }

            inds.Add(baseIdx);
            inds.Add(baseIdx + 1);
            inds.Add(baseIdx + 3);
            inds.Add(baseIdx + 1);
            inds.Add(baseIdx + 2);
            inds.Add(baseIdx + 3);
            baseIdx += 4;
        }
    }

    private static void AddBoxTiled(
        List<Vertex> verts, List<uint> inds,
        Vector3 segOrigin, Vector3 segSize,
        Vector3 blockOrigin, Vector3 color, float ao, Vector4 uvRect)
    {
        float uMin = uvRect.X, vMin = uvRect.Y;
        float uMax = uvRect.Z, vMax = uvRect.W;
        uint baseIdx = (uint)verts.Count;

        for (int f = 0; f < 6; f++)
        {
            Vector3 n = _normals[f];
            Vector3[] fv = _faceVerts[f];

            for (int v = 0; v < 4; v++)
            {
                Vector3 pos = segOrigin + fv[v] * segSize;
                Vector3 rel = pos - blockOrigin;

                float u, v_;
                if (f == 2 || f == 3)
                {
                    u = uMin + rel.X * (uMax - uMin);
                    v_ = vMin + rel.Z * (vMax - vMin);
                }
                else if (f == 0 || f == 1)
                {
                    u = uMin + rel.Z * (uMax - uMin);
                    v_ = vMin + rel.Y * (vMax - vMin);
                }
                else
                {
                    u = uMin + rel.X * (uMax - uMin);
                    v_ = vMin + rel.Y * (vMax - vMin);
                }

                verts.Add(new Vertex(pos, n, color, ao, new Vector2(u, v_)));
            }

            inds.Add(baseIdx);
            inds.Add(baseIdx + 1);
            inds.Add(baseIdx + 3);
            inds.Add(baseIdx + 1);
            inds.Add(baseIdx + 2);
            inds.Add(baseIdx + 3);
            baseIdx += 4;
        }
    }

    public static void AddGeometry(
        List<Vertex> verts, List<uint> inds,
        Vertex[] newVerts, uint[] newInds)
    {
        uint offset = (uint)verts.Count;
        verts.AddRange(newVerts);
        foreach (uint idx in newInds)
            inds.Add(idx + offset);
    }
}
