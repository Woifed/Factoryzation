using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Strategies;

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
