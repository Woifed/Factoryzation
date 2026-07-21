using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Core.Engine;

namespace Factoryzation.Core.World;

/// <summary>
/// Grass block: base cube with dirt(bottom), grassblockside(sides), grassblocktop(top).
/// Side faces use a second UV (UV2) to sample the grassblocksidelayer overlay
/// texture and blend it with the base side texture in the fragment shader.
/// </summary>
public class GrassMeshStrategy : BlockMeshStrategy
{
    public static readonly GrassMeshStrategy Instance = new();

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

        Vector3 white = Vector3.One;
        Vector4 layerRect = MeshBuilder.GetUVRect(AtlasConfig.GrassSideLayerTex);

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

            Vector3[] faceVerts = ChunkMesher.FaceVertices[face];
            Vector3 normal = ChunkMesher.FaceNormals[face];
            Vector4 rect = uvRects[face];

            Vector3 faceColor = face == 3 ? white : color;
            bool isSide = face != 2 && face != 3;

            uint baseIndex = (uint)verts.Count;
            for (int v = 0; v < 4; v++)
            {
                float vAO = GetVertexAO(getWorldBlock, wx, wy, wz, face, v, blockId);
                (float uvU, float uvV) = GetVertexUV(blockId, face, v,
                    rect.X, rect.Z, rect.Y, rect.W, sizeX, sizeY, getWorldBlock, wx, wy, wz);

                Vector3 scaledVert = new Vector3(
                    offsetX + faceVerts[v].X * sizeX,
                    offsetY + faceVerts[v].Y * sizeY,
                    offsetZ + faceVerts[v].Z * sizeZ);

                Vector2 uv2 = Vector2.Zero;
                if (isSide)
                {
                    (float lu, float lv) = GetVertexUV(blockId, face, v,
                        layerRect.X, layerRect.Z, layerRect.Y, layerRect.W, sizeX, sizeY, getWorldBlock, wx, wy, wz);
                    uv2 = new Vector2(lu, lv);
                }

                verts.Add(new Vertex(worldPos + scaledVert, normal, faceColor, vAO, new Vector2(uvU, uvV), uv2));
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
