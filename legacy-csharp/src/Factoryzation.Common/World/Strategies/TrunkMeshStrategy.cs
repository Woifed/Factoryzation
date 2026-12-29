using System;
using System.Collections.Generic;
using System.Numerics;

using Factoryzation.Common;

using Factoryzation.Common.Items;

using Factoryzation.Common.World;
namespace Factoryzation.Common.World.Strategies;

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
