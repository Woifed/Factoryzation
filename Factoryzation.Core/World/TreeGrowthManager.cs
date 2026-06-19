using System;
using System.Collections.Generic;
using System.Numerics;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.World;

public enum GrowthStage
{
    GrowingTrunk,
    GrowingBranches,
    GrowingLeaves,
    Complete
}

public class TreeGrowthManager
{
    private struct SaplingData
    {
        public Vector3Int Position;
        public GrowthStage Stage;
        public int TargetHeight;
        public int CurrentHeight;
        public float GrowTimer;
        public int BranchesGrown;
        public int TargetBranches;
        public int MaxBranchLength;
        public List<Vector3Int> LeafPositions;
        public int LeavesGrown;
        public Random Rng;
    }

    private readonly List<SaplingData> _saplings = new();
    private readonly HashSet<Vector3Int> _dirtyChunks = new();
    private readonly Random _rng;

    private const float TrunkGrowInterval = 0.3f;
    private const float BranchGrowInterval = 0.5f;
    private const float LeafGrowInterval = 0.05f;
    private const int LeavesPerTick = 2;
    private const int MinTrunkHeight = 4;
    private const int MaxTrunkHeight = 7;
    private const int DefaultBranchCount = 3;
    private const int DefaultBranchLength = 3;
    private const int LeafRadius = 2;

    private static readonly BlockId[] TrunkBlocksByHeight =
    [
        BlockId.Trunk16,
        BlockId.Trunk14,
        BlockId.Trunk12,
        BlockId.Trunk10,
        BlockId.Trunk8,
        BlockId.Trunk4
    ];

    private static readonly BlockId[] BranchBlocksByThickness =
    [
        BlockId.Branch,
        BlockId.Branch8,
        BlockId.Branch6,
        BlockId.Branch4
    ];

    private static readonly BlockId[] RootBlocksByThickness =
    [
        BlockId.Root,
        BlockId.Root8,
        BlockId.Root6,
        BlockId.Root4
    ];

    public int PendingSaplingCount => _saplings.Count;
    public bool HasPendingGrowth => _saplings.Count > 0;

    public TreeGrowthManager(int seed = 42)
    {
        _rng = new Random(seed);
    }

    public void AddSapling(int wx, int wy, int wz)
    {
        _saplings.Add(new SaplingData
        {
            Position = new Vector3Int(wx, wy, wz),
            Stage = GrowthStage.GrowingTrunk,
            TargetHeight = _rng.Next(MinTrunkHeight, MaxTrunkHeight + 1),
            CurrentHeight = 0,
            GrowTimer = 0f,
            BranchesGrown = 0,
            TargetBranches = _rng.Next(2, DefaultBranchCount + 1),
            MaxBranchLength = _rng.Next(2, DefaultBranchLength + 1),
            LeafPositions = new List<Vector3Int>(),
            LeavesGrown = 0,
            Rng = new Random(_rng.Next())
        });
    }

    public bool Update(float deltaTime, Func<int, int, int, BlockId> getBlock, Action<int, int, int, BlockId> setBlock)
    {
        _dirtyChunks.Clear();

        for (int i = _saplings.Count - 1; i >= 0; i--)
        {
            var sapling = _saplings[i];

            if (sapling.CurrentHeight == 0 &&
                getBlock(sapling.Position.X, sapling.Position.Y, sapling.Position.Z) != BlockId.Sapling)
            {
                _saplings.RemoveAt(i);
                continue;
            }

            sapling.GrowTimer += deltaTime;

            switch (sapling.Stage)
            {
                case GrowthStage.GrowingTrunk:
                    UpdateTrunk(ref sapling, getBlock, setBlock);
                    break;
                case GrowthStage.GrowingBranches:
                    UpdateBranches(ref sapling, getBlock, setBlock);
                    break;
                case GrowthStage.GrowingLeaves:
                    UpdateLeaves(ref sapling, getBlock, setBlock);
                    break;
                case GrowthStage.Complete:
                    _saplings.RemoveAt(i);
                    continue;
            }

            if (sapling.Stage == GrowthStage.Complete)
                _saplings.RemoveAt(i);
            else
                _saplings[i] = sapling;
        }

        return _dirtyChunks.Count > 0;
    }

    public HashSet<Vector3Int> GetDirtyChunks()
    {
        return _dirtyChunks;
    }

    private void UpdateTrunk(ref SaplingData sapling, Func<int, int, int, BlockId> getBlock, Action<int, int, int, BlockId> setBlock)
    {
        if (sapling.GrowTimer < TrunkGrowInterval) return;
        sapling.GrowTimer = 0f;

        int wx = sapling.Position.X;
        int wy = sapling.Position.Y;
        int wz = sapling.Position.Z;

        if (sapling.CurrentHeight == 0)
        {
            GrowRoots(wx, wy, wz, getBlock, setBlock);

            setBlock(wx, wy, wz, GetTrunkBlock(1));
            MarkChunkDirty(wx, wy, wz);

            sapling.CurrentHeight = 1;
        }
        else
        {
            int nextHeight = sapling.CurrentHeight + 1;
            int y = wy + nextHeight - 1;

            if (getBlock(wx, y, wz) == BlockId.Air)
            {
                setBlock(wx, y, wz, GetTrunkBlock(nextHeight));
                MarkChunkDirty(wx, y, wz);
            }

            sapling.CurrentHeight = nextHeight;
        }

        if (sapling.CurrentHeight >= sapling.TargetHeight)
        {
            sapling.Stage = GrowthStage.GrowingBranches;
            sapling.GrowTimer = 0f;
        }
    }

    private void GrowRoots(int wx, int wy, int wz, Func<int, int, int, BlockId> getBlock, Action<int, int, int, BlockId> setBlock)
    {
        int rootLen = _rng.Next(2, 4);
        int[][] rootDirs = [[1, 0], [-1, 0], [0, 1], [0, -1]];

        foreach (var dir in rootDirs)
        {
            int rx = wx;
            int rz = wz;

            for (int s = 0; s < rootLen; s++)
            {
                rx += dir[0];
                rz += dir[1];

                if (getBlock(rx, wy, rz) == BlockId.Air)
                {
                    BlockId rootBlock = GetRootBlock(s + 1);
                    setBlock(rx, wy, rz, rootBlock);
                    MarkChunkDirty(rx, wy, rz);
                }
            }
        }
    }

    private void UpdateBranches(ref SaplingData sapling, Func<int, int, int, BlockId> getBlock, Action<int, int, int, BlockId> setBlock)
    {
        if (sapling.GrowTimer < BranchGrowInterval) return;
        sapling.GrowTimer = 0f;

        int wx = sapling.Position.X;
        int wy = sapling.Position.Y;
        int wz = sapling.Position.Z;
        int topY = wy + sapling.TargetHeight - 1;

        int branchStartY = topY - sapling.Rng.Next(0, 2);

        int[][] horizontalDirs =
        [
            [1, 0], [-1, 0], [0, 1], [0, -1]
        ];

        int[] dir = horizontalDirs[sapling.Rng.Next(horizontalDirs.Length)];
        int dx = dir[0];
        int dz = dir[1];
        int branchLen = sapling.Rng.Next(3, sapling.MaxBranchLength + 2);

        int bx = wx;
        int bz = wz;
        int branchY = branchStartY;

        for (int step = 1; step <= branchLen; step++)
        {
            int nx = bx + dx;
            int nz = bz + dz;
            int ny = branchY;

            if (step > 1 && sapling.Rng.Next(4) == 0)
                ny--;

            BlockId existing = getBlock(nx, ny, nz);
            if (existing == BlockId.Air || existing == BlockId.DynamicLeaves)
            {
                BlockId branchBlock = GetBranchBlock(step);
                setBlock(nx, ny, nz, branchBlock);
                MarkChunkDirty(nx, ny, nz);
            }

            bx = nx;
            bz = nz;
            branchY = ny;
        }

        sapling.BranchesGrown++;

        if (sapling.BranchesGrown >= sapling.TargetBranches)
        {
            sapling.LeafPositions = ComputeLeafPositions(sapling, getBlock);
            sapling.LeavesGrown = 0;
            sapling.Stage = GrowthStage.GrowingLeaves;
            sapling.GrowTimer = 0f;
        }
    }

    private void UpdateLeaves(ref SaplingData sapling, Func<int, int, int, BlockId> getBlock, Action<int, int, int, BlockId> setBlock)
    {
        if (sapling.GrowTimer < LeafGrowInterval) return;
        sapling.GrowTimer = 0f;

        int placed = 0;
        while (sapling.LeavesGrown < sapling.LeafPositions.Count && placed < LeavesPerTick)
        {
            var pos = sapling.LeafPositions[sapling.LeavesGrown];
            if (getBlock(pos.X, pos.Y, pos.Z) == BlockId.Air)
            {
                setBlock(pos.X, pos.Y, pos.Z, BlockId.DynamicLeaves);
                MarkChunkDirty(pos.X, pos.Y, pos.Z);
            }
            sapling.LeavesGrown++;
            placed++;
        }

        if (sapling.LeavesGrown >= sapling.LeafPositions.Count)
        {
            sapling.Stage = GrowthStage.Complete;
        }
    }

    private List<Vector3Int> ComputeLeafPositions(SaplingData sapling, Func<int, int, int, BlockId> getBlock)
    {
        var positions = new List<Vector3Int>();
        int wx = sapling.Position.X;
        int wy = sapling.Position.Y;
        int wz = sapling.Position.Z;
        int topY = wy + sapling.TargetHeight - 1;

        for (int dy = -1; dy <= LeafRadius + 1; dy++)
        {
            int y = topY + dy;
            int radius = dy <= 0 ? LeafRadius + 1 : LeafRadius;

            for (int dx = -radius; dx <= radius; dx++)
            for (int dz = -radius; dz <= radius; dz++)
            {
                if (dx * dx + dz * dz > (radius + 0.5f) * (radius + 0.5f)) continue;

                int lx = wx + dx;
                int lz = wz + dz;

                if (getBlock(lx, y, lz) == BlockId.Air)
                {
                    if (IsNearTreeWood(getBlock, lx, y, lz))
                    {
                        positions.Add(new Vector3Int(lx, y, lz));
                    }
                }
            }
        }

        return positions;
    }

    private static bool IsNearTreeWood(Func<int, int, int, BlockId> getBlock, int x, int y, int z)
    {
        for (int bx = -1; bx <= 1; bx++)
        for (int by = -1; by <= 1; by++)
        for (int bz = -1; bz <= 1; bz++)
        {
            if (bx == 0 && by == 0 && bz == 0) continue;
            BlockId nb = getBlock(x + bx, y + by, z + bz);
            if (IsTreeWood(nb))
                return true;
        }
        return false;
    }

    private static bool IsTreeWood(BlockId id)
    {
        return id == BlockId.Branch || id == BlockId.Branch8 || id == BlockId.Branch6 || id == BlockId.Branch4 ||
               id == BlockId.Root || id == BlockId.Root8 || id == BlockId.Root6 || id == BlockId.Root4 ||
               id == BlockId.Wood ||
               id == BlockId.Trunk16 || id == BlockId.Trunk14 ||
               id == BlockId.Trunk12 || id == BlockId.Trunk10 ||
               id == BlockId.Trunk8 || id == BlockId.Trunk4;
    }

    private static BlockId GetTrunkBlock(int heightFromBase)
    {
        int idx = System.Math.Min(heightFromBase - 1, TrunkBlocksByHeight.Length - 1);
        return TrunkBlocksByHeight[idx];
    }

    private static BlockId GetBranchBlock(int distanceFromTrunk)
    {
        int idx = System.Math.Min(distanceFromTrunk, BranchBlocksByThickness.Length - 1);
        return BranchBlocksByThickness[idx];
    }

    private static BlockId GetRootBlock(int distanceFromTrunk)
    {
        int idx = System.Math.Min(distanceFromTrunk, RootBlocksByThickness.Length - 1);
        return RootBlocksByThickness[idx];
    }

    private void MarkChunkDirty(int wx, int wy, int wz)
    {
        int cx = (int)MathF.Floor((float)wx / Chunk.Size);
        int cy = (int)MathF.Floor((float)wy / Chunk.Size);
        int cz = (int)MathF.Floor((float)wz / Chunk.Size);
        _dirtyChunks.Add(new Vector3Int(cx, cy, cz));
    }

    public static void SpreadLeaves(VoxelWorld world, int wx, int wy, int wz)
    {
        int[][] offsets =
        [
            [1, 0, 0], [-1, 0, 0],
            [0, 1, 0], [0, -1, 0],
            [0, 0, 1], [0, 0, -1]
        ];

        foreach (var offset in offsets)
        {
            int nx = wx + offset[0];
            int ny = wy + offset[1];
            int nz = wz + offset[2];

            BlockId neighbor = world.GetBlock(nx, ny, nz);
            if (neighbor != BlockId.Air) continue;

            bool nearBranch = false;
            for (int bx = -1; bx <= 1 && !nearBranch; bx++)
            for (int by = -1; by <= 1 && !nearBranch; by++)
            for (int bz = -1; bz <= 1 && !nearBranch; bz++)
            {
                if (bx == 0 && by == 0 && bz == 0) continue;
                BlockId nb = world.GetBlock(nx + bx, ny + by, nz + bz);
                if (nb == BlockId.Branch || nb == BlockId.Branch8 || nb == BlockId.Branch6 || nb == BlockId.Branch4 ||
                    nb == BlockId.Root || nb == BlockId.Root8 || nb == BlockId.Root6 || nb == BlockId.Root4 ||
                    nb == BlockId.Wood)
                    nearBranch = true;
            }

            if (nearBranch)
            {
                world.SetBlock(nx, ny, nz, BlockId.DynamicLeaves);
            }
        }
    }
}
