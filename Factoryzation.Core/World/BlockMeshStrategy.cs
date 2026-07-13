using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Factoryzation.Core.World;

/// <summary>
/// Generates mesh geometry for a specific block type with face culling against neighbors.
/// Each block type implements its own sub-box layout and visibility logic.
/// </summary>
public abstract class BlockMeshStrategy
{
    protected const float Epsilon = 0.001f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected virtual bool IsSolidNeighbor(BlockId id)
        => id != BlockId.Air && BlockRegistry.IsSolid(id);

    /// <summary>
    /// Determines if a sub-box face should be hidden because
    /// a solid neighbor covers it at the block boundary.
    /// </summary>
    protected bool ShouldCullFace(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        int face, float facePos)
    {
        return face switch
        {
            0 => facePos >= 1.0f - Epsilon && IsSolidNeighbor(getWorldBlock(wx + 1, wy, wz)),
            1 => facePos <= Epsilon && IsSolidNeighbor(getWorldBlock(wx - 1, wy, wz)),
            2 => facePos >= 1.0f - Epsilon && IsSolidNeighbor(getWorldBlock(wx, wy + 1, wz)),
            3 => facePos <= Epsilon && IsSolidNeighbor(getWorldBlock(wx, wy - 1, wz)),
            4 => facePos >= 1.0f - Epsilon && IsSolidNeighbor(getWorldBlock(wx, wy, wz + 1)),
            5 => facePos <= Epsilon && IsSolidNeighbor(getWorldBlock(wx, wy, wz - 1)),
            _ => false
        };
    }

    /// <summary>
    /// Computes which faces of a sub-box should be rendered (not culled by neighbors).
    /// </summary>
    protected Faces ComputeVisibleFaces(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 subOrigin, Vector3 subSize)
    {
        Faces result = Faces.None;

        if (!ShouldCullFace(getWorldBlock, wx, wy, wz, 0, subOrigin.X + subSize.X))
            result |= Faces.Right;
        if (!ShouldCullFace(getWorldBlock, wx, wy, wz, 1, subOrigin.X))
            result |= Faces.Left;
        if (!ShouldCullFace(getWorldBlock, wx, wy, wz, 2, subOrigin.Y + subSize.Y))
            result |= Faces.Top;
        if (!ShouldCullFace(getWorldBlock, wx, wy, wz, 3, subOrigin.Y))
            result |= Faces.Bottom;
        if (!ShouldCullFace(getWorldBlock, wx, wy, wz, 4, subOrigin.Z + subSize.Z))
            result |= Faces.Front;
        if (!ShouldCullFace(getWorldBlock, wx, wy, wz, 5, subOrigin.Z))
            result |= Faces.Back;

        return result;
    }

    public abstract void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0);
}

// ────────────────────────────────────────────────────────────────

public class StairMeshStrategy : BlockMeshStrategy
{
    public override void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0)
    {
        StairDirection direction = (StairDirection)(variant & 0x0F);
        bool upsideDown = (variant & 0x10) != 0;

        float slabY = upsideDown ? 0.5f : 0f;
        float riserY = upsideDown ? 0f : 0.5f;

        Vector3 slabOrigin = new(0, slabY, 0);
        Vector3 slabSize = new(1, 0.5f, 1);
        Faces slabFaces = ComputeVisibleFaces(getWorldBlock, wx, wy, wz, slabOrigin, slabSize);
        if (slabFaces != Faces.None)
            MeshBuilder.AddBoxCulled(verts, inds, worldPos + slabOrigin, slabSize,
                worldPos, color, uvRects, slabFaces, getWorldBlock, wx, wy, wz);

        List<(Vector3 min, Vector3 max)> risers = direction switch
        {
            StairDirection.North         => [(new(0, riserY, 0.5f), new(1, riserY + 0.5f, 1))],
            StairDirection.South         => [(new(0, riserY, 0), new(1, riserY + 0.5f, 0.5f))],
            StairDirection.East          => [(new(0, riserY, 0), new(0.5f, riserY + 0.5f, 1))],
            StairDirection.West          => [(new(0.5f, riserY, 0), new(1, riserY + 0.5f, 1))],
            StairDirection.NorthEast     => [(new(0.5f, riserY, 0), new(1, riserY + 0.5f, 0.5f))],
            StairDirection.NorthWest     => [(new(0, riserY, 0), new(0.5f, riserY + 0.5f, 0.5f))],
            StairDirection.SouthEast     => [(new(0.5f, riserY, 0.5f), new(1, riserY + 0.5f, 1))],
            StairDirection.SouthWest     => [(new(0, riserY, 0.5f), new(0.5f, riserY + 0.5f, 1))],
            StairDirection.InnerNorthEast => [(new(0, riserY, 0.5f), new(1, riserY + 0.5f, 1)),
                                              (new(0, riserY, 0), new(0.5f, riserY + 0.5f, 1))],
            StairDirection.InnerNorthWest => [(new(0, riserY, 0.5f), new(1, riserY + 0.5f, 1)),
                                              (new(0.5f, riserY, 0), new(1, riserY + 0.5f, 1))],
            StairDirection.InnerSouthEast => [(new(0, riserY, 0), new(1, riserY + 0.5f, 0.5f)),
                                              (new(0, riserY, 0), new(0.5f, riserY + 0.5f, 1))],
            StairDirection.InnerSouthWest => [(new(0, riserY, 0), new(1, riserY + 0.5f, 0.5f)),
                                              (new(0.5f, riserY, 0), new(1, riserY + 0.5f, 1))],
            _ => [(new(0, riserY, 0.5f), new(1, riserY + 0.5f, 1))]
        };

        foreach (var riser in risers)
        {
            Vector3 riserOrigin = riser.min;
            Vector3 riserSize = riser.max - riser.min;
            Faces riserFaces = ComputeVisibleFaces(getWorldBlock, wx, wy, wz, riserOrigin, riserSize);
            if (riserFaces != Faces.None)
                MeshBuilder.AddBoxCulled(verts, inds, worldPos + riserOrigin, riserSize,
                    worldPos, color, uvRects, riserFaces, getWorldBlock, wx, wy, wz);
        }
    }
}

// ────────────────────────────────────────────────────────────────

public class PlateMeshStrategy : BlockMeshStrategy
{
    private readonly PlateAxis _axis;
    private readonly float _thickness;

    public PlateMeshStrategy(PlateAxis axis, float thickness)
    {
        _axis = axis;
        _thickness = thickness;
    }

    protected override bool IsSolidNeighbor(BlockId id)
    {
        if (id == BlockId.Air) return false;
        if (!BlockRegistry.IsSolid(id)) return false;
        return BlockMeshStrategyRegistry.Get(id) == null;
    }

    public override void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0)
    {
        Vector3 origin;
        Vector3 size;

        if (_axis == PlateAxis.Horizontal)
        {
            float offsetY = variant != 0 ? 0.5f : 0f;
            origin = new(0, offsetY, 0);
            size = new(1, _thickness, 1);
        }
        else
        {
            switch (variant)
            {
                case 0:
                    origin = new(0, 0, 0);
                    size = new(_thickness, 1, 1);
                    break;
                case 1:
                    origin = new(1.0f - _thickness, 0, 0);
                    size = new(_thickness, 1, 1);
                    break;
                case 2:
                    origin = new(0, 0, 0);
                    size = new(1, 1, _thickness);
                    break;
                case 3:
                    origin = new(0, 0, 1.0f - _thickness);
                    size = new(1, 1, _thickness);
                    break;
                default:
                    origin = new(0, 0, 0);
                    size = new(_thickness, 1, 1);
                    break;
            }
        }

        Faces faces = ComputeVisibleFaces(getWorldBlock, wx, wy, wz, origin, size);
        if (faces != Faces.None)
            MeshBuilder.AddBoxCulled(verts, inds, worldPos + origin, size,
                worldPos, color, uvRects, faces, getWorldBlock, wx, wy, wz);
    }
}

// ────────────────────────────────────────────────────────────────

public class WireMeshStrategy : BlockMeshStrategy
{
    public override void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0)
    {
        Vector4 uvRect = uvRects[0];
        const float w = 0.25f;
        const float h = 0.125f;
        float hw = w * 0.5f;

        bool[] conn = MeshBuilder.GetWireConnections(getWorldBlock, wx, wy, wz);

        Vector3 centerOrigin = new(0.5f - hw, 0, 0.5f - hw);
        Vector3 centerSize = new(w, h, w);
        Faces centerFaces = ComputeVisibleFaces(getWorldBlock, wx, wy, wz, centerOrigin, centerSize);
        if (centerFaces != Faces.None)
            MeshBuilder.AddBoxCulled(verts, inds, worldPos + centerOrigin, centerSize,
                worldPos, color, ao, uvRects, centerFaces);

        (Vector3 origin, Vector3 size, bool active)[] bridges =
        [
            (new(0.5f + hw, 0, 0.5f - hw), new(0.5f - hw, h, w), conn[0]),
            (new(0, 0, 0.5f - hw), new(0.5f - hw, h, w), conn[1]),
            (new(0.5f - hw, 0.5f + hw, 0.5f - hw), new(w, 0.5f - hw, w), conn[2]),
            (new(0.5f - hw, 0, 0.5f - hw), new(w, 0.5f - hw, w), conn[3]),
            (new(0.5f - hw, 0, 0.5f + hw), new(w, h, 0.5f - hw), conn[4]),
            (new(0.5f - hw, 0, 0), new(w, h, 0.5f - hw), conn[5])
        ];

        foreach (var (origin, size, active) in bridges)
        {
            if (!active) continue;
            Faces faces = ComputeVisibleFaces(getWorldBlock, wx, wy, wz, origin, size);
            if (faces != Faces.None)
                MeshBuilder.AddBoxCulled(verts, inds, worldPos + origin, size,
                    worldPos, color, ao, uvRects, faces);
        }
    }
}

// ────────────────────────────────────────────────────────────────

public class BranchMeshStrategy : BlockMeshStrategy
{
    protected override bool IsSolidNeighbor(BlockId id)
        => id != BlockId.Air && BlockRegistry.IsSolid(id) && !BlockClassifier.IsBranchOrRoot(id);

    public override void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0)
    {
        Vector4 uvRect = uvRects[0];
        float blockSize = BlockRegistry.GetSize(blockId);
        bool[] conn = MeshBuilder.GetBranchConnections(getWorldBlock, wx, wy, wz);
        ChunkMesher.GetBranchOffset(wx, wy, wz, blockSize, out float offsetX, out float offsetZ);

        float hw = blockSize * 0.5f;
        float cx = 0.5f - hw + offsetX;
        float cz = 0.5f - hw + offsetZ;

        Vector3 centerOrigin = new(cx, 0, cz);
        Vector3 centerSize = new(blockSize, blockSize, blockSize);
        Faces centerFaces = ComputeVisibleFaces(getWorldBlock, wx, wy, wz, centerOrigin, centerSize);
        if (centerFaces != Faces.None)
            MeshBuilder.AddBoxCulled(verts, inds, worldPos + centerOrigin, centerSize,
                worldPos, color, ao, uvRects, centerFaces);

        (Vector3 origin, Vector3 size, bool active)[] bridges =
        [
            (new(cx + blockSize, 0, cz), new(1.0f - cx - blockSize, blockSize, blockSize), conn[0]),
            (new(0, 0, cz), new(cx, blockSize, blockSize), conn[1]),
            (new(cx, blockSize, cz), new(blockSize, 1.0f - blockSize, blockSize), conn[2]),
            (new(cx, 0, cz), new(blockSize, 0.5f - hw, blockSize), conn[3]),
            (new(cx, 0, cz + blockSize), new(blockSize, blockSize, 1.0f - cz - blockSize), conn[4]),
            (new(cx, 0, 0), new(blockSize, blockSize, cz), conn[5])
        ];

        foreach (var (origin, size, active) in bridges)
        {
            if (!active) continue;
            Faces faces = ComputeVisibleFaces(getWorldBlock, wx, wy, wz, origin, size);
            if (faces != Faces.None)
                MeshBuilder.AddBoxCulled(verts, inds, worldPos + origin, size,
                    worldPos, color, ao, uvRects, faces);
        }
    }
}

// ────────────────────────────────────────────────────────────────

public class RootMeshStrategy : BlockMeshStrategy
{
    protected override bool IsSolidNeighbor(BlockId id)
        => id != BlockId.Air && BlockRegistry.IsSolid(id) && !BlockClassifier.IsBranchOrRoot(id);

    public override void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0)
    {
        Vector4 uvRect = uvRects[0];
        float blockSize = BlockRegistry.GetSize(blockId);
        bool[] conn = MeshBuilder.GetBranchConnections(getWorldBlock, wx, wy, wz);

        float offsetX = 0.5f - blockSize * 0.5f;
        float offsetZ = 0.5f - blockSize * 0.5f;

        if (conn[0]) offsetX = 0;
        else if (conn[1]) offsetX = 1.0f - blockSize;
        if (conn[4]) offsetZ = 0;
        else if (conn[5]) offsetZ = 1.0f - blockSize;

        if (conn[3])
        {
            BlockId below = getWorldBlock(wx, wy - 1, wz);
            if (BlockClassifier.IsRoot(below))
            {
                float belowSize = BlockRegistry.GetSize(below);
                float belowHW = belowSize * 0.5f;
                float belowOffsetX = 0.5f - belowHW;
                float belowOffsetZ = 0.5f - belowHW;

                bool[] belowConn =
                [
                    BlockClassifier.IsRootLike(getWorldBlock(wx + 1, wy - 1, wz)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx - 1, wy - 1, wz)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx, wy, wz)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx, wy - 2, wz)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx, wy - 1, wz + 1)),
                    BlockClassifier.IsRootLike(getWorldBlock(wx, wy - 1, wz - 1))
                ];

                if (belowConn[0]) belowOffsetX = 0;
                else if (belowConn[1]) belowOffsetX = 1.0f - belowSize;
                if (belowConn[4]) belowOffsetZ = 0;
                else if (belowConn[5]) belowOffsetZ = 1.0f - belowSize;

                offsetX = belowOffsetX;
                offsetZ = belowOffsetZ;
            }
        }

        ChunkMesher.GetBranchOffset(wx, wy, wz, blockSize, out float extraOffX, out float extraOffZ);
        float cx = offsetX + extraOffX;
        float cz = offsetZ + extraOffZ;
        cx = System.Math.Clamp(cx, 0f, 1.0f - blockSize);
        cz = System.Math.Clamp(cz, 0f, 1.0f - blockSize);

        Vector3 centerOrigin = new(cx, 0, cz);
        Vector3 centerSize = new(blockSize, blockSize, blockSize);
        Faces centerFaces = ComputeVisibleFaces(getWorldBlock, wx, wy, wz, centerOrigin, centerSize);
        if (centerFaces != Faces.None)
            MeshBuilder.AddBoxCulled(verts, inds, worldPos + centerOrigin, centerSize,
                worldPos, color, ao, uvRects, centerFaces);

        (Vector3 origin, Vector3 size, bool active)[] bridges =
        [
            (new(cx + blockSize, 0, cz), new(1.0f - cx - blockSize, blockSize, blockSize), conn[0]),
            (new(0, 0, cz), new(cx, blockSize, blockSize), conn[1]),
            (new(cx, blockSize, cz), new(blockSize, 1.0f - blockSize, blockSize), conn[2]),
            (new(cx, 0, cz), new(blockSize, 0, blockSize), conn[3]),
            (new(cx, 0, cz + blockSize), new(blockSize, blockSize, 1.0f - cz - blockSize), conn[4]),
            (new(cx, 0, 0), new(blockSize, blockSize, cz), conn[5])
        ];

        foreach (var (origin, size, active) in bridges)
        {
            if (!active) continue;
            Faces faces = ComputeVisibleFaces(getWorldBlock, wx, wy, wz, origin, size);
            if (faces != Faces.None)
                MeshBuilder.AddBoxCulled(verts, inds, worldPos + origin, size,
                    worldPos, color, ao, uvRects, faces);
        }
    }
}

// ────────────────────────────────────────────────────────────────

public class DoorMeshStrategy : BlockMeshStrategy
{
    private const float Thickness = 0.25f;

    public override void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0)
    {
        Vector4 uvRect = uvRects[0];
        bool xAxis = (variant & 1) == 0;
        bool open = (variant & 2) != 0;
        bool effectiveXAxis = xAxis != open;

        Vector3 origin;
        Vector3 size;

        if (effectiveXAxis)
        {
            origin = new(0, 0, 0);
            size = new(1, 1, Thickness);
        }
        else
        {
            origin = new(0, 0, 0);
            size = new(Thickness, 1, 1);
        }

        Faces faces = Faces.All;

        float uMin = uvRect.X, vMin = uvRect.Y;
        float uMax = uvRect.Z, vMax = uvRect.W;

        Vector4 edgeUV = MeshBuilder.GetUVRect(10);
        Vector4 edgeXFace = ScaleUV(edgeUV, size.Z, size.Y);
        Vector4 edgeYFace = ScaleUV(edgeUV, size.X, size.Z);
        Vector4 edgeZFace = ScaleUV(edgeUV, size.X, size.Y);

        Vector3 o = worldPos + origin;

        if (faces.HasFlag(Faces.Right))
        {
            if (!effectiveXAxis)
                AddQuad(verts, inds,
                    o + new Vector3(size.X, 0, 0), o + new Vector3(size.X, size.Y, 0),
                    o + new Vector3(size.X, size.Y, size.Z), o + new Vector3(size.X, 0, size.Z),
                    new Vector3(1, 0, 0), color, ao, uMin, vMin, uMax, vMax);
            else
                AddQuad(verts, inds,
                    o + new Vector3(size.X, 0, 0), o + new Vector3(size.X, size.Y, 0),
                    o + new Vector3(size.X, size.Y, size.Z), o + new Vector3(size.X, 0, size.Z),
                    new Vector3(1, 0, 0), color, ao, edgeXFace.X, edgeXFace.Y, edgeXFace.Z, edgeXFace.W);
        }

        if (faces.HasFlag(Faces.Left))
        {
            if (!effectiveXAxis)
                AddQuad(verts, inds,
                    o + new Vector3(0, 0, size.Z), o + new Vector3(0, size.Y, size.Z),
                    o + new Vector3(0, size.Y, 0), o + new Vector3(0, 0, 0),
                    new Vector3(-1, 0, 0), color, ao, uMin, vMin, uMax, vMax);
            else
                AddQuad(verts, inds,
                    o + new Vector3(0, 0, size.Z), o + new Vector3(0, size.Y, size.Z),
                    o + new Vector3(0, size.Y, 0), o + new Vector3(0, 0, 0),
                    new Vector3(-1, 0, 0), color, ao, edgeXFace.X, edgeXFace.Y, edgeXFace.Z, edgeXFace.W);
        }

        if (faces.HasFlag(Faces.Top))
            AddQuad(verts, inds,
                o + new Vector3(0, size.Y, 0), o + new Vector3(0, size.Y, size.Z),
                o + new Vector3(size.X, size.Y, size.Z), o + new Vector3(size.X, size.Y, 0),
                new Vector3(0, 1, 0), color, ao, edgeYFace.X, edgeYFace.Y, edgeYFace.Z, edgeYFace.W);

        if (faces.HasFlag(Faces.Bottom))
            AddQuad(verts, inds,
                o + new Vector3(0, 0, size.Z), o + new Vector3(0, 0, 0),
                o + new Vector3(size.X, 0, 0), o + new Vector3(size.X, 0, size.Z),
                new Vector3(0, -1, 0), color, ao, edgeYFace.X, edgeYFace.Y, edgeYFace.Z, edgeYFace.W);

        if (faces.HasFlag(Faces.Front))
        {
            if (effectiveXAxis)
                AddQuad(verts, inds,
                    o + new Vector3(size.X, 0, size.Z), o + new Vector3(size.X, size.Y, size.Z),
                    o + new Vector3(0, size.Y, size.Z), o + new Vector3(0, 0, size.Z),
                    new Vector3(0, 0, 1), color, ao, uMin, vMin, uMax, vMax);
            else
                AddQuad(verts, inds,
                    o + new Vector3(size.X, 0, size.Z), o + new Vector3(size.X, size.Y, size.Z),
                    o + new Vector3(0, size.Y, size.Z), o + new Vector3(0, 0, size.Z),
                    new Vector3(0, 0, 1), color, ao, edgeZFace.X, edgeZFace.Y, edgeZFace.Z, edgeZFace.W);
        }

        if (faces.HasFlag(Faces.Back))
        {
            if (effectiveXAxis)
                AddQuad(verts, inds,
                    o + new Vector3(0, 0, 0), o + new Vector3(0, size.Y, 0),
                    o + new Vector3(size.X, size.Y, 0), o + new Vector3(size.X, 0, 0),
                    new Vector3(0, 0, -1), color, ao, uMin, vMin, uMax, vMax);
            else
                AddQuad(verts, inds,
                    o + new Vector3(0, 0, 0), o + new Vector3(0, size.Y, 0),
                    o + new Vector3(size.X, size.Y, 0), o + new Vector3(size.X, 0, 0),
                    new Vector3(0, 0, -1), color, ao, edgeZFace.X, edgeZFace.Y, edgeZFace.Z, edgeZFace.W);
        }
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

    private static Vector4 ScaleUV(Vector4 uv, float uScale, float vScale)
    {
        float uRange = uv.Z - uv.X;
        float vRange = uv.W - uv.Y;
        return new Vector4(uv.X, uv.W - vRange * vScale, uv.X + uRange * uScale, uv.W);
    }
}

// ────────────────────────────────────────────────────────────────

public class FrameMeshStrategy : BlockMeshStrategy
{
    private static readonly Vector3[] Normals =
    [
        new(1, 0, 0), new(-1, 0, 0),
        new(0, 1, 0), new(0, -1, 0),
        new(0, 0, 1), new(0, 0, -1)
    ];

    private static readonly Vector3[][] FaceVerts =
    [
        [new(1,0,0), new(1,1,0), new(1,1,1), new(1,0,1)],
        [new(0,0,1), new(0,1,1), new(0,1,0), new(0,0,0)],
        [new(0,1,0), new(0,1,1), new(1,1,1), new(1,1,0)],
        [new(0,0,1), new(0,0,0), new(1,0,0), new(1,0,1)],
        [new(1,0,1), new(1,1,1), new(0,1,1), new(0,0,1)],
        [new(0,0,0), new(0,1,0), new(1,1,0), new(1,0,0)]
    ];

    public override void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0)
    {
        Vector4 uvRect = uvRects[0];
        float uMin = uvRect.X, vMin = uvRect.Y;
        float uMax = uvRect.Z, vMax = uvRect.W;

        for (int f = 0; f < 6; f++)
        {
            float facePos = f switch
            {
                0 => 1.0f,
                1 => 0.0f,
                2 => 1.0f,
                3 => 0.0f,
                4 => 1.0f,
                5 => 0.0f,
                _ => 0.0f
            };

            bool cullFront = ShouldCullFace(getWorldBlock, wx, wy, wz, f, facePos);

            Vector3 n = Normals[f];
            Vector3[] fv = FaceVerts[f];

            if (!cullFront)
            {
                uint b = (uint)verts.Count;

                for (int v = 0; v < 4; v++)
                {
                    Vector3 pos = worldPos + fv[v];
                    float u = uMin + MeshBuilder.QuadUVs[v].u * (uMax - uMin);
                    float vCoord = vMin + MeshBuilder.QuadUVs[v].v * (vMax - vMin);
                    verts.Add(new Vertex(pos, n, color, ao, new Vector2(u, vCoord)));
                }

                inds.Add(b); inds.Add(b + 1); inds.Add(b + 3);
                inds.Add(b + 1); inds.Add(b + 2); inds.Add(b + 3);
            }

            {
                Vector3 nBack = -n;
                uint bBack = (uint)verts.Count;

                verts.Add(new Vertex(worldPos + fv[0], nBack, color, ao, new Vector2(uMin, vMax)));
                verts.Add(new Vertex(worldPos + fv[3], nBack, color, ao, new Vector2(uMax, vMax)));
                verts.Add(new Vertex(worldPos + fv[2], nBack, color, ao, new Vector2(uMax, vMin)));
                verts.Add(new Vertex(worldPos + fv[1], nBack, color, ao, new Vector2(uMin, vMin)));

                inds.Add(bBack); inds.Add(bBack + 1); inds.Add(bBack + 3);
                inds.Add(bBack + 1); inds.Add(bBack + 2); inds.Add(bBack + 3);
            }
        }
    }
}

// ────────────────────────────────────────────────────────────────

public static class BlockMeshStrategyRegistry
{
    private static readonly Dictionary<BlockId, BlockMeshStrategy> _strategies = new();

    static BlockMeshStrategyRegistry()
    {
        Register(BlockId.Stair, new StairMeshStrategy());
        Register(BlockId.HorizontalPlate, new PlateMeshStrategy(PlateAxis.Horizontal, 0.5f));
        Register(BlockId.VerticalPlate, new PlateMeshStrategy(PlateAxis.VerticalX, 0.5f));
        Register(BlockId.Wire, new WireMeshStrategy());
        Register(BlockId.Branch, new BranchMeshStrategy());
        Register(BlockId.Branch8, new BranchMeshStrategy());
        Register(BlockId.Branch6, new BranchMeshStrategy());
        Register(BlockId.Branch4, new BranchMeshStrategy());
        Register(BlockId.Root, new RootMeshStrategy());
        Register(BlockId.Root8, new RootMeshStrategy());
        Register(BlockId.Root6, new RootMeshStrategy());
        Register(BlockId.Root4, new RootMeshStrategy());
        Register(BlockId.DoorDown, new DoorMeshStrategy());
        Register(BlockId.DoorUp, new DoorMeshStrategy());
        Register(BlockId.Frame, new FrameMeshStrategy());
    }

    private static void Register(BlockId id, BlockMeshStrategy strategy)
        => _strategies[id] = strategy;

    public static BlockMeshStrategy? Get(BlockId id)
        => _strategies.GetValueOrDefault(id);
}
