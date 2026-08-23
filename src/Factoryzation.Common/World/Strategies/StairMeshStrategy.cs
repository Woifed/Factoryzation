using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Strategies;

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
