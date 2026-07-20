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

    /// <summary>Atlas texture index used for the top of an exposed log/trunk.</summary>
    internal const int LogTopTexIndex = 6;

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
        Faces visibleFaces = Faces.None;

        if (!ShouldCullFace(getWorldBlock, wx, wy, wz, 0, subOrigin.X + subSize.X))
            visibleFaces |= Faces.Right;
        if (!ShouldCullFace(getWorldBlock, wx, wy, wz, 1, subOrigin.X))
            visibleFaces |= Faces.Left;
        if (!ShouldCullFace(getWorldBlock, wx, wy, wz, 2, subOrigin.Y + subSize.Y))
            visibleFaces |= Faces.Top;
        if (!ShouldCullFace(getWorldBlock, wx, wy, wz, 3, subOrigin.Y))
            visibleFaces |= Faces.Bottom;
        if (!ShouldCullFace(getWorldBlock, wx, wy, wz, 4, subOrigin.Z + subSize.Z))
            visibleFaces |= Faces.Front;
        if (!ShouldCullFace(getWorldBlock, wx, wy, wz, 5, subOrigin.Z))
            visibleFaces |= Faces.Back;

        return visibleFaces;
    }

    public abstract void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0,
        HashSet<(int X, int Y, int Z)>? exposedLogTops = null);

    // ────────────────────────────────────────────────────────────────
    // Shared full-cube rendering with overridable hooks.
    // ────────────────────────────────────────────────────────────────

    /// <summary>Render size (in block units) of a full cube block before face culling.</summary>
    protected virtual (float sx, float sy, float sz) GetRenderSize(
        BlockId blockId, Func<int, int, int, BlockId> getWorldBlock, int wx, int wy, int wz)
    {
        float blockSize = BlockRegistry.GetSize(blockId);
        bool widthOnly = BlockRegistry.GetScaleWidthOnly(blockId);
        float sizeXZ = blockSize;
        float sizeY = widthOnly ? 1.0f : blockSize;
        return (sizeXZ, sizeY, sizeXZ);
    }

    /// <summary>Render offset so a sub-sized cube stays centred in its cell.</summary>
    protected virtual (float ox, float oy, float oz) GetRenderOffset(float sizeX, float sizeY, float sizeZ)
        => ((1.0f - sizeX) * 0.5f, (1.0f - sizeY) * 0.5f, (1.0f - sizeZ) * 0.5f);

    /// <summary>Whether the face towards <paramref name="neighbor"/> should be culled.</summary>
    protected virtual bool ShouldSkipNeighborFace(
        BlockId neighbor, int face, float currentAxisSize, float neighborAxisSize,
        bool fillsPerpendicular, float sizeX, float sizeY, float sizeZ)
    {
        return !BlockClassifier.IsTransparent(neighbor)
            && neighborAxisSize >= currentAxisSize
            && fillsPerpendicular
            && BlockClassifier.NeighborFillsPerpendicular(neighbor, face);
    }

    /// <summary>Ambient occlusion value for a cube vertex. Blocks may override (e.g. fluids).</summary>
    protected virtual float GetVertexAO(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, int face, int vertex, BlockId blockId)
        => ChunkMesher.ComputeVertexAO(getWorldBlock, wx, wy, wz, face, vertex);

    /// <summary>Texture coordinates for a cube vertex. Blocks may override (e.g. glass, fluids).</summary>
    protected virtual (float u, float v) GetVertexUV(
        BlockId blockId, int face, int vertex,
        float uMin, float uMax, float vMin, float vMax,
        float sizeX, float sizeY,
        Func<int, int, int, BlockId> getWorldBlock, int wx, int wy, int wz)
    {
        float uvCropX = (1.0f - sizeX) * 0.5f;
        float uvCropY = (1.0f - sizeY) * 0.5f;
        (float u, float v) uv = ChunkMesher.FaceUVs[face][vertex];
        float uvU = uMin + (uvCropX + uv.u * sizeX) * (uMax - uMin);
        float uvV = vMin + (uvCropY + uv.v * sizeY) * (vMax - vMin);
        return (uvU, uvV);
    }

    /// <summary>
    /// Renders a full cube (possibly sub-sized) with neighbour face culling,
    /// AO and texture cropping. Used as the default for most solid blocks and
    /// subclassed by blocks with special cube behaviour (glass, fluids).
    /// </summary>
    protected void GenerateFullCube(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, Vector4[] uvRects,
        HashSet<(int X, int Y, int Z)>? exposedLogTops)
    {
        (float sizeX, float sizeY, float sizeZ) = GetRenderSize(blockId, getWorldBlock, wx, wy, wz);
        (float offsetX, float offsetY, float offsetZ) = GetRenderOffset(sizeX, sizeY, sizeZ);

        Vector4[] rects = (Vector4[])uvRects.Clone();
        if (exposedLogTops != null && exposedLogTops.Contains((wx, wy, wz)))
            rects[2] = MeshBuilder.GetUVRect(LogTopTexIndex);

        for (int face = 0; face < 6; face++)
        {
            var (nx, ny, nz) = ChunkMesher.NeighborOffsets[face];
            BlockId neighbor = getWorldBlock(wx + nx, wy + ny, wz + nz);

            float currentAxisSize = face switch
            {
                0 or 1 => sizeX,
                2 or 3 => sizeY,
                4 or 5 => sizeZ,
                _ => sizeX
            };
            float neighborAxisSize = BlockClassifier.GetAxisSize(neighbor, face);
            bool fillsPerpendicular = (face is 0 or 1) ? (sizeY >= 1.0f && sizeZ >= 1.0f)
                                          : (face is 2 or 3) ? (sizeX >= 1.0f && sizeZ >= 1.0f)
                                          : (sizeX >= 1.0f && sizeY >= 1.0f);

            if (ShouldSkipNeighborFace(neighbor, face, currentAxisSize, neighborAxisSize, fillsPerpendicular, sizeX, sizeY, sizeZ))
                continue;

            uint baseIndex = (uint)verts.Count;
            Vector3[] faceVerts = ChunkMesher.FaceVertices[face];
            Vector3 normal = ChunkMesher.FaceNormals[face];
            Vector4 rect = rects[face];

            for (int v = 0; v < 4; v++)
            {
                float ao = GetVertexAO(getWorldBlock, wx, wy, wz, face, v, blockId);
                (float uvU, float uvV) = GetVertexUV(blockId, face, v,
                    rect.X, rect.Z, rect.Y, rect.W, sizeX, sizeY, getWorldBlock, wx, wy, wz);

                Vector3 scaledVert = new Vector3(
                    offsetX + faceVerts[v].X * sizeX,
                    offsetY + faceVerts[v].Y * sizeY,
                    offsetZ + faceVerts[v].Z * sizeZ);

                verts.Add(new Vertex(worldPos + scaledVert, normal, color, ao, new Vector2(uvU, uvV)));
            }

            inds.Add(baseIndex);
            inds.Add(baseIndex + 1);
            inds.Add(baseIndex + 3);
            inds.Add(baseIndex + 1);
            inds.Add(baseIndex + 2);
            inds.Add(baseIndex + 3);
        }
    }
}

// ────────────────────────────────────────────────────────────────

/// <summary>Default mesh strategy for a plain full (or sub-sized) cube block.</summary>
public class CubeMeshStrategy : BlockMeshStrategy
{
    public static readonly CubeMeshStrategy Instance = new();

    public override void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0,
        HashSet<(int X, int Y, int Z)>? exposedLogTops = null)
    {
        GenerateFullCube(verts, inds, worldPos, blockId, getWorldBlock, wx, wy, wz,
            color, uvRects, exposedLogTops);
    }
}

// ────────────────────────────────────────────────────────────────

/// <summary>Fluid block (water/lava): single-layer, depth-based AO, foam UVs.</summary>
public class FluidMeshStrategy : CubeMeshStrategy
{
    public static readonly FluidMeshStrategy Instance = new();

    protected override (float sx, float sy, float sz) GetRenderSize(
        BlockId blockId, Func<int, int, int, BlockId> getWorldBlock, int wx, int wy, int wz)
    {
        float blockSize = BlockRegistry.GetSize(blockId);
        return (1.0f, blockSize, 1.0f);
    }

    protected override (float ox, float oy, float oz) GetRenderOffset(float sizeX, float sizeY, float sizeZ)
        => (0f, 0f, 0f);

    protected override bool ShouldSkipNeighborFace(
        BlockId neighbor, int face, float currentAxisSize, float neighborAxisSize,
        bool fillsPerpendicular, float sizeX, float sizeY, float sizeZ)
    {
        if (BlockClassifier.IsFluid(neighbor)) return true;
        return base.ShouldSkipNeighborFace(neighbor, face, currentAxisSize, neighborAxisSize, fillsPerpendicular, sizeX, sizeY, sizeZ);
    }

    protected override float GetVertexAO(
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz, int face, int vertex, BlockId blockId)
        => ChunkMesher.ComputeFluidDepth(getWorldBlock, wx, wy, wz);

    protected override (float u, float v) GetVertexUV(
        BlockId blockId, int face, int vertex,
        float uMin, float uMax, float vMin, float vMax,
        float sizeX, float sizeY,
        Func<int, int, int, BlockId> getWorldBlock, int wx, int wy, int wz)
    {
        if (face == 2)
        {
            var edgeUV = ChunkMesher.ComputeFluidTopFaceEdgeUV(getWorldBlock, wx, wy, wz, vertex);
            return (edgeUV.u, edgeUV.v);
        }

        // Side faces use a zeroed UV so the foam shader (which multiplies by
        // fragUV^2) produces no foam here.
        return (0f, 0f);
    }
}

// ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Glass: renders as a cube but connects with neighbouring glass. The frame is
    /// hidden on every edge that touches another glass block, so panes read as one
    /// surface. The centre body is always sampled at constant scale (9-slice), so
    /// the texture never stretches.
    /// </summary>
    public class GlassMeshStrategy : CubeMeshStrategy
    {
        public static readonly GlassMeshStrategy Instance = new();

        // Glass border thickness: 1px on each side of the 16px tile, so the
        // inner 14x14 body is never touched.
        private const float FrameUV = 1f / 16f;

        protected override bool ShouldSkipNeighborFace(
            BlockId neighbor, int face, float currentAxisSize, float neighborAxisSize,
            bool fillsPerpendicular, float sizeX, float sizeY, float sizeZ)
        {
            // Skip internal faces between two glass blocks so a glass region reads
            // as a single pane. Must not depend on IsTransparent (leaves are also
            // transparent but keep their internal faces).
            if (neighbor == BlockId.Glass) return true;
            return base.ShouldSkipNeighborFace(neighbor, face, currentAxisSize, neighborAxisSize, fillsPerpendicular, sizeX, sizeY, sizeZ);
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
            (float sizeX, float sizeY, float sizeZ) = GetRenderSize(blockId, getWorldBlock, wx, wy, wz);
            (float offsetX, float offsetY, float offsetZ) = GetRenderOffset(sizeX, sizeY, sizeZ);

            Vector4[] rects = (Vector4[])uvRects.Clone();

            for (int face = 0; face < 6; face++)
            {
                var (nx, ny, nz) = ChunkMesher.NeighborOffsets[face];
                BlockId neighbor = getWorldBlock(wx + nx, wy + ny, wz + nz);

                float currentAxisSize = face switch
                {
                    0 or 1 => sizeX,
                    2 or 3 => sizeY,
                    4 or 5 => sizeZ,
                    _ => sizeX
                };
                float neighborAxisSize = BlockClassifier.GetAxisSize(neighbor, face);
                bool fillsPerpendicular = (face is 0 or 1) ? (sizeY >= 1.0f && sizeZ >= 1.0f)
                                              : (face is 2 or 3) ? (sizeX >= 1.0f && sizeZ >= 1.0f)
                                              : (sizeX >= 1.0f && sizeY >= 1.0f);

                if (ShouldSkipNeighborFace(neighbor, face, currentAxisSize, neighborAxisSize, fillsPerpendicular, sizeX, sizeY, sizeZ))
                    continue;

                Vector3 normal = ChunkMesher.FaceNormals[face];
                Vector4 rect = rects[face];

                var (uAxis, uSign, vAxis, vSign) = ChunkMesher.FaceUvAxis[face];
                var lo = ChunkMesher.AxisOffset(uAxis, -uSign);
                var hi = ChunkMesher.AxisOffset(uAxis, uSign);
                var bo = ChunkMesher.AxisOffset(vAxis, -vSign);
                var to = ChunkMesher.AxisOffset(vAxis, vSign);

                bool connL = getWorldBlock(wx + lo.dx, wy + lo.dy, wz + lo.dz) == BlockId.Glass;
                bool connR = getWorldBlock(wx + hi.dx, wy + hi.dy, wz + hi.dz) == BlockId.Glass;
                bool connB = getWorldBlock(wx + bo.dx, wy + bo.dy, wz + bo.dz) == BlockId.Glass;
                bool connT = getWorldBlock(wx + to.dx, wy + to.dy, wz + to.dz) == BlockId.Glass;

                AddConnectedGlassFace(verts, inds, worldPos,
                    offsetX, offsetY, offsetZ, sizeX, sizeY, sizeZ,
                    face, normal, color, ao, rect, connL, connR, connB, connT, FrameUV);
            }
        }

        /// <summary>
        /// Builds one glass face as a 3x3 grid. The outer frame band is drawn 1:1
        /// on edges that are NOT connected to glass; on connected edges the frame
        /// band is skipped entirely so the border disappears and the pane reads as
        /// one continuous surface. The centre body keeps a constant 1:1 scale.
        /// </summary>
        private static void AddConnectedGlassFace(
            List<Vertex> verts, List<uint> inds,
            Vector3 worldPos, float ox, float oy, float oz, float sx, float sy, float sz,
            int face, Vector3 normal, Vector3 color, float ao, Vector4 rect,
            bool connL, bool connR, bool connB, bool connT, float fw)
        {
            Vector3[] fv = ChunkMesher.FaceVertices[face];
            float uMin = rect.X, uMax = rect.Z, vMin = rect.Y, vMax = rect.W;
            float uSpan = uMax - uMin, vSpan = vMax - vMin;

            Vector3 Pos(float s, float t)
            {
                Vector3 p = (1 - s) * (1 - t) * fv[2]
                          + (1 - s) * t * fv[3]
                          + s * (1 - t) * fv[1]
                          + s * t * fv[0];
                return worldPos + new Vector3(ox + p.X * sx, oy + p.Y * sy, oz + p.Z * sz);
            }

            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    // Hide a frame cell only when its edge touches another glass
                    // block. An edge-middle cell is dropped when that edge is
                    // connected; a corner cell is dropped only when BOTH adjacent
                    // edges are connected, so a non-connected frame keeps its full
                    // corners. The centre body is always drawn at a constant 1:1
                    // scale, so the texture never stretches.
                    bool skip = (i, j) switch
                    {
                        (1, 1) => false,
                        (0, 1) => connL,
                        (2, 1) => connR,
                        (1, 0) => connB,
                        (1, 2) => connT,
                        (0, 0) => connL && connB,
                        (2, 0) => connR && connB,
                        (0, 2) => connL && connT,
                        (2, 2) => connR && connT,
                        _ => false
                    };
                    if (skip) continue;

                    float s0 = i == 0 ? 0f : i == 1 ? fw : 1f - fw;
                    float s1 = i == 0 ? fw : i == 1 ? 1f - fw : 1f;
                    float t0 = j == 0 ? 0f : j == 1 ? fw : 1f - fw;
                    float t1 = j == 0 ? fw : j == 1 ? 1f - fw : 1f;

                    float u0, u1;
                    if (i == 0)
                        (u0, u1) = (uMin, uMin + fw * uSpan);
                    else if (i == 2)
                        (u0, u1) = (uMax - fw * uSpan, uMax);
                    else
                        (u0, u1) = (uMin + fw * uSpan, uMax - fw * uSpan);

                    float v0t, v1t;
                    if (j == 0)
                        (v0t, v1t) = (vMin, vMin + fw * vSpan);
                    else if (j == 2)
                        (v0t, v1t) = (vMax - fw * vSpan, vMax);
                    else
                        (v0t, v1t) = (vMin + fw * vSpan, vMax - fw * vSpan);

                    Vector3 A = Pos(s1, t1), B = Pos(s1, t0), C = Pos(s0, t0), D = Pos(s0, t1);
                    Vector2 uvA = new(u1, v1t), uvB = new(u1, v0t), uvC = new(u0, v0t), uvD = new(u0, v1t);

                    var q = MeshBuilder.Quad(A, B, C, D, normal, color, ao, uvA, uvB, uvC, uvD);
                    uint baseIdx = (uint)verts.Count;
                    verts.AddRange(q.vertices);
                    foreach (uint idx in q.indices) inds.Add(baseIdx + idx);
                }
            }
        }
    }

// ────────────────────────────────────────────────────────────────

/// <summary>Trunk/wood: a vertical column that connects to neighbouring trunks/branches/roots.</summary>
public class TrunkMeshStrategy : BlockMeshStrategy
{
    public static readonly TrunkMeshStrategy Instance = new();

    public override void GenerateMesh(
        List<Vertex> verts, List<uint> inds,
        Vector3 worldPos, BlockId blockId,
        Func<int, int, int, BlockId> getWorldBlock,
        int wx, int wy, int wz,
        Vector3 color, float ao, Vector4[] uvRects,
        ushort variant = 0,
        HashSet<(int X, int Y, int Z)>? exposedLogTops = null)
    {
        float blockSize = BlockRegistry.GetSize(blockId);
        int texIdx = BlockRegistry.GetTextureIndex(blockId, 0);
        Vector4 uvRect = MeshBuilder.GetUVRect(texIdx);

        bool[] conn = MeshBuilder.GetBranchConnections(getWorldBlock, wx, wy, wz);
        ChunkMesher.GetBranchOffset(wx, wy, wz, blockSize, out float offX, out float offZ);
        MeshBuilder.TrunkBranch(verts, inds, worldPos, conn, blockSize, color, ao, uvRect, offX, offZ);
    }
}

// ────────────────────────────────────────────────────────────────

    public class StairMeshStrategy : BlockMeshStrategy
    {
        protected override bool IsSolidNeighbor(BlockId id)
        {
            if (id == BlockId.Air) return false;
            if (!BlockRegistry.IsSolid(id)) return false;
            // Only full-cube blocks fully cover a face; never cull against other
            // custom-shaped blocks (stairs/plates) or you see through the gaps.
            return BlockRegistry.GetMeshStrategy(id) == null;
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
            // Only full-cube blocks fully cover a face; never cull against other
            // custom-shaped blocks (stairs/plates) or you see through the gaps.
            return BlockRegistry.GetMeshStrategy(id) == null;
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
        ushort variant = 0,
        HashSet<(int X, int Y, int Z)>? exposedLogTops = null)
    {
        Vector4 uvRect = uvRects[0];
        const float w = 0.25f;
        const float thickness = 0.25f;
        const float cy = 0.5f;
        float hw = w * 0.5f;
        float hb = thickness * 0.5f;

        bool[] conn = MeshBuilder.GetWireConnections(getWorldBlock, wx, wy, wz);

        Vector3 centerOrigin = new(0.5f - hw, cy - hb, 0.5f - hw);
        Vector3 centerSize = new(w, thickness, w);
        Faces centerFaces = ComputeVisibleFaces(getWorldBlock, wx, wy, wz, centerOrigin, centerSize);
        if (centerFaces != Faces.None)
            MeshBuilder.AddBoxCulled(verts, inds, worldPos + centerOrigin, centerSize,
                worldPos, color, ao, uvRects, centerFaces);

        (Vector3 origin, Vector3 size, bool active)[] bridges =
        [
            (new(0.5f + hw, cy - hb, 0.5f - hw), new(0.5f - hw, thickness, w), conn[0]),
            (new(0, cy - hb, 0.5f - hw), new(0.5f - hw, thickness, w), conn[1]),
            (new(0.5f - hw, cy + hb, 0.5f - hw), new(w, 1.0f - cy - hb, w), conn[2]),
            (new(0.5f - hw, 0, 0.5f - hw), new(w, cy - hb, w), conn[3]),
            (new(0.5f - hw, cy - hb, 0.5f + hw), new(w, thickness, 0.5f - hw), conn[4]),
            (new(0.5f - hw, cy - hb, 0), new(w, thickness, 0.5f - hw), conn[5])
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
        ushort variant = 0,
        HashSet<(int X, int Y, int Z)>? exposedLogTops = null)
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
        ushort variant = 0,
        HashSet<(int X, int Y, int Z)>? exposedLogTops = null)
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
        ushort variant = 0,
        HashSet<(int X, int Y, int Z)>? exposedLogTops = null)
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
        ushort variant = 0,
        HashSet<(int X, int Y, int Z)>? exposedLogTops = null)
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
