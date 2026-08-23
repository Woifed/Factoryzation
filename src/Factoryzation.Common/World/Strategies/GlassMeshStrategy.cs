using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Strategies;

/// <summary>
/// Glass: renders as a cube but connects with neighbouring glass. The frame is
/// hidden on every edge that touches another glass block, so panes read as one
/// surface. The centre body is always sampled at constant scale (9-slice), so
/// the texture never stretches.
/// </summary>
public class GlassMeshStrategy : CubeMeshStrategy
{
    public new static readonly GlassMeshStrategy Instance = new();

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
