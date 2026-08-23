using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Strategies;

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
