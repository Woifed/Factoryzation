using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Strategies;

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
