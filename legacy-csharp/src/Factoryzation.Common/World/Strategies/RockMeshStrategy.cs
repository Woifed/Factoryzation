using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Strategies;

public class RockMeshStrategy : BlockMeshStrategy
{
    public static readonly RockMeshStrategy Instance = new();

    protected override bool IsSolidNeighbor(BlockId id)
        => id != BlockId.Air && BlockRegistry.IsSolid(id) && !BlockClassifier.IsRock(id);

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

        ChunkMesher.GetRockOffset(wx, wy, wz, blockSize,
            out float offsetX, out float offsetZ, out float sizeX, out float sizeY, out float sizeZ);
        float cx = System.Math.Clamp(0.5f - sizeX * 0.5f + offsetX, 0f, 1.0f - sizeX);
        float cz = System.Math.Clamp(0.5f - sizeZ * 0.5f + offsetZ, 0f, 1.0f - sizeZ);

        Vector3 origin = new(cx, 0, cz);
        Vector3 size = new(sizeX, sizeY, sizeZ);
        Faces faces = ComputeVisibleFaces(getWorldBlock, wx, wy, wz, origin, size);
        if (faces != Faces.None)
            MeshBuilder.AddBoxCulled(verts, inds, worldPos + origin, size,
                worldPos, color, ao, uvRects, faces);
    }
}
