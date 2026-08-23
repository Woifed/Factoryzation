using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
namespace Factoryzation.Common.World;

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
