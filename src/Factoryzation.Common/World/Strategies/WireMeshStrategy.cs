using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Strategies;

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
