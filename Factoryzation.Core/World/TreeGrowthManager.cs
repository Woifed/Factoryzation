using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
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
    private struct BranchTip
    {
        public Vector3Int Position;
        public int RemainingLength;
        public int ThicknessIndex;
        public int Dx;
        public int Dz;
        public int Dy;
    }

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
        public List<Vector3Int> BranchPositions;
        public List<BranchTip> ActiveBranchTips;
        public int LeavesGrown;
        public Random Rng;
    }

    private readonly List<SaplingData> _saplings = new();
    private readonly HashSet<Vector3Int> _dirtyChunks = new();
    private readonly Random _rng;
    private readonly ThreadLocal<Random> _threadRng;

    private const float TrunkGrowInterval = 0.3f;
    private const float BranchGrowInterval = 0.5f;
    private const float LeafGrowInterval = 0.05f;
    private const int LeavesPerTick = 2;
    private const int MinTrunkHeight = 4;
    private const int MaxTrunkHeight = 7;
    private const int DefaultBranchCount = 3;
    private const int DefaultBranchLength = 3;
    private const int LeafRadius = 2;

    private static readonly int[][] BranchDirections =
    [
        [1, 0], [-1, 0], [0, 1], [0, -1]
    ];

    private const float ForkChance = 0.35f;
    private const int MinForkLength = 2;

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
        _threadRng = new ThreadLocal<Random>(() => new Random(Interlocked.Increment(ref _rngSeedCounter)));
    }

    private static int _rngSeedCounter;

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
            BranchPositions = new List<Vector3Int>(),
            ActiveBranchTips = new List<BranchTip>(),
            LeavesGrown = 0,
            Rng = new Random(_rng.Next())
        });
    }

    public void InstantGrowTree(int wx, int wy, int wz, Chunk chunk)
    {
        var rng = _threadRng.Value!;
        int targetHeight = rng.Next(MinTrunkHeight, MaxTrunkHeight + 1);
        int targetBranches = rng.Next(2, DefaultBranchCount + 1);
        int maxBranchLength = rng.Next(2, DefaultBranchLength + 1);

        GrowRootsInstant(wx, wy, wz, chunk, rng);
        GrowTrunkInstant(wx, wy, wz, targetHeight, chunk);
        GrowBranchesInstant(wx, wy, wz, targetHeight, targetBranches, maxBranchLength, chunk, rng);
    }

    private void GrowRootsInstant(int wx, int wy, int wz, Chunk chunk, Random rng)
    {
        int rootLen = rng.Next(2, 4);
        int[][] rootDirs = [[1, 0], [-1, 0], [0, 1], [0, -1]];
        int rootCount = WeightedRootCount(rng);

        for (int i = 0; i < rootCount; i++)
        {
            int j = rng.Next(i, rootDirs.Length);
            (rootDirs[i], rootDirs[j]) = (rootDirs[j], rootDirs[i]);
        }

        for (int i = 0; i < rootCount; i++)
        {
            int[] dir = rootDirs[i];
            int rx = wx;
            int ry = wy;
            int rz = wz;

            for (int s = 0; s < rootLen; s++)
            {
                rx += dir[0];
                rz += dir[1];

                if (GetChunkBlock(chunk, rx, ry, wz) == BlockId.Air)
                {
                    BlockId rootBlock = GetRootBlock(s + 1);
                    SetChunkBlock(chunk, rx, ry, rz, rootBlock);

                    while (GetChunkBlock(chunk, rx, ry - 1, rz) == BlockId.Air)
                    {
                        ry--;
                        SetChunkBlock(chunk, rx, ry, rz, rootBlock);
                    }
                }
            }
        }
    }

    private void GrowTrunkInstant(int wx, int wy, int wz, int targetHeight, Chunk chunk)
    {
        for (int h = 1; h <= targetHeight; h++)
        {
            int y = wy + h - 1;
            if (GetChunkBlock(chunk, wx, y, wz) == BlockId.Air)
            {
                SetChunkBlock(chunk, wx, y, wz, GetTrunkBlock(h));
            }
        }
    }

    private void GrowBranchesInstant(int wx, int wy, int wz, int targetHeight, int targetBranches,
        int maxBranchLength, Chunk chunk, Random rng)
    {
        var branchPositions = new List<Vector3Int>();
        var activeTips = new List<BranchTip>();
        int topY = wy + targetHeight - 1;

        for (int i = 0; i < targetBranches; i++)
        {
            int[] dir = BranchDirections[rng.Next(BranchDirections.Length)];
            int branchY = System.Math.Max(wy + 3, topY - rng.Next(0, 3));
            int branchLen = rng.Next(2, maxBranchLength + 2);

            activeTips.Add(new BranchTip
            {
                Position = new Vector3Int(wx, branchY, wz),
                RemainingLength = branchLen,
                ThicknessIndex = 0,
                Dx = dir[0],
                Dz = dir[1],
                Dy = 0
            });
        }

        while (activeTips.Count > 0)
        {
            int tipIdx = rng.Next(activeTips.Count);
            var tip = activeTips[tipIdx];

            int nx = tip.Position.X + tip.Dx;
            int ny = tip.Position.Y + tip.Dy;
            int nz = tip.Position.Z + tip.Dz;

            BlockId existing = GetChunkBlock(chunk, nx, ny, nz);
            if (existing == BlockId.Air || existing == BlockId.DynamicLeaves)
            {
                BlockId branchBlock = GetBranchBlock(tip.ThicknessIndex + 1);
                SetChunkBlock(chunk, nx, ny, nz, branchBlock);
                branchPositions.Add(new Vector3Int(nx, ny, nz));
            }

            tip.Position = new Vector3Int(nx, ny, nz);
            tip.RemainingLength--;
            tip.ThicknessIndex = System.Math.Min(tip.ThicknessIndex + 1, BranchBlocksByThickness.Length - 1);

            if (tip.RemainingLength > 0 && rng.NextDouble() < ForkChance
                && tip.RemainingLength >= MinForkLength)
            {
                int[] newDir = PickForkDirection(tip.Dx, tip.Dz, rng);
                int forkLen = tip.RemainingLength / 2;
                tip.RemainingLength -= forkLen;

                activeTips.Add(new BranchTip
                {
                    Position = tip.Position,
                    RemainingLength = forkLen,
                    ThicknessIndex = tip.ThicknessIndex,
                    Dx = newDir[0],
                    Dz = newDir[1],
                    Dy = tip.Dy
                });
            }

            if (tip.RemainingLength <= 0)
                activeTips.RemoveAt(tipIdx);
            else
                activeTips[tipIdx] = tip;
        }

        GrowLeavesInstant(wx, wy, wz, targetHeight, branchPositions, chunk);
    }

    private void GrowLeavesInstant(int wx, int wy, int wz, int targetHeight,
        List<Vector3Int> branchPositions, Chunk chunk)
    {
        int topY = wy + targetHeight - 1;

        foreach (var bp in branchPositions)
        {
            for (int dy = -LeafRadius; dy <= LeafRadius; dy++)
            for (int dx = -LeafRadius; dx <= LeafRadius; dx++)
            for (int dz = -LeafRadius; dz <= LeafRadius; dz++)
            {
                if (dx * dx + dy * dy + dz * dz > (LeafRadius + 0.5f) * (LeafRadius + 0.5f)) continue;

                int lx = bp.X + dx;
                int ly = bp.Y + dy;
                int lz = bp.Z + dz;

                if (GetChunkBlock(chunk, lx, ly, lz) == BlockId.Air)
                {
                    if (IsNearTreeWoodInstant(chunk, lx, ly, lz))
                    {
                        SetChunkBlock(chunk, lx, ly, lz, BlockId.DynamicLeaves);
                    }
                }
            }
        }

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

                if (GetChunkBlock(chunk, lx, y, lz) == BlockId.Air)
                {
                    if (IsNearTreeWoodInstant(chunk, lx, y, lz))
                    {
                        SetChunkBlock(chunk, lx, y, lz, BlockId.DynamicLeaves);
                    }
                }
            }
        }
    }

    private static bool IsNearTreeWoodInstant(Chunk chunk, int x, int y, int z)
    {
        for (int bx = -1; bx <= 1; bx++)
        for (int by = -1; by <= 1; by++)
        for (int bz = -1; bz <= 1; bz++)
        {
            if (bx == 0 && by == 0 && bz == 0) continue;
            BlockId nb = GetChunkBlock(chunk, x + bx, y + by, z + bz);
            if (BlockClassifier.IsTreeWood(nb))
                return true;
        }
        return false;
    }

    private static BlockId GetChunkBlock(Chunk chunk, int wx, int wy, int wz)
    {
        int lx = wx - chunk.ChunkCoord.X * Chunk.Size;
        int ly = wy - chunk.ChunkCoord.Y * Chunk.Size;
        int lz = wz - chunk.ChunkCoord.Z * Chunk.Size;

        if (lx < 0 || lx >= Chunk.Size || ly < 0 || ly >= Chunk.Size || lz < 0 || lz >= Chunk.Size)
            return BlockId.Air;

        return chunk.GetVoxel(lx, ly, lz);
    }

    private static void SetChunkBlock(Chunk chunk, int wx, int wy, int wz, BlockId block)
    {
        int lx = wx - chunk.ChunkCoord.X * Chunk.Size;
        int ly = wy - chunk.ChunkCoord.Y * Chunk.Size;
        int lz = wz - chunk.ChunkCoord.Z * Chunk.Size;

        if (lx < 0 || lx >= Chunk.Size || ly < 0 || ly >= Chunk.Size || lz < 0 || lz >= Chunk.Size)
            return;

        chunk.SetVoxel(lx, ly, lz, block);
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

        int rootCount = WeightedRootCount(_rng);

        for (int i = 0; i < rootCount; i++)
        {
            int j = _rng.Next(i, rootDirs.Length);
            (rootDirs[i], rootDirs[j]) = (rootDirs[j], rootDirs[i]);
        }

        for (int i = 0; i < rootCount; i++)
        {
            int[] dir = rootDirs[i];
            int rx = wx;
            int ry = wy;
            int rz = wz;

            for (int s = 0; s < rootLen; s++)
            {
                rx += dir[0];
                rz += dir[1];

                if (getBlock(rx, ry, rz) == BlockId.Air)
                {
                    BlockId rootBlock = GetRootBlock(s + 1);
                    setBlock(rx, ry, rz, rootBlock);
                    MarkChunkDirty(rx, ry, rz);

                    while (getBlock(rx, ry - 1, rz) == BlockId.Air)
                    {
                        ry--;
                        setBlock(rx, ry, rz, rootBlock);
                        MarkChunkDirty(rx, ry, rz);
                    }
                }
            }
        }
    }

    private static int WeightedRootCount(Random rng)
    {
        int roll = rng.Next(31);
        if (roll < 16) return 0;
        if (roll < 24) return 1;
        if (roll < 28) return 2;
        if (roll < 30) return 3;
        return 4;
    }

    private void UpdateBranches(ref SaplingData sapling, Func<int, int, int, BlockId> getBlock, Action<int, int, int, BlockId> setBlock)
    {
        if (sapling.GrowTimer < BranchGrowInterval) return;
        sapling.GrowTimer = 0f;

        int wx = sapling.Position.X;
        int wy = sapling.Position.Y;
        int wz = sapling.Position.Z;
        int topY = wy + sapling.TargetHeight - 1;

        if (sapling.ActiveBranchTips.Count == 0)
        {
            for (int i = 0; i < sapling.TargetBranches; i++)
            {
                int[] dir = BranchDirections[sapling.Rng.Next(BranchDirections.Length)];
                int branchY = System.Math.Max(wy + 3, topY - sapling.Rng.Next(0, 3));
                int branchLen = sapling.Rng.Next(2, sapling.MaxBranchLength + 2);

                sapling.ActiveBranchTips.Add(new BranchTip
                {
                    Position = new Vector3Int(wx, branchY, wz),
                    RemainingLength = branchLen,
                    ThicknessIndex = 0,
                    Dx = dir[0],
                    Dz = dir[1],
                    Dy = 0
                });
            }
        }

        int tipIdx = sapling.Rng.Next(sapling.ActiveBranchTips.Count);
        var tip = sapling.ActiveBranchTips[tipIdx];

        int nx = tip.Position.X + tip.Dx;
        int ny = tip.Position.Y + tip.Dy;
        int nz = tip.Position.Z + tip.Dz;

        BlockId existing = getBlock(nx, ny, nz);
        if (existing == BlockId.Air || existing == BlockId.DynamicLeaves)
        {
            BlockId branchBlock = GetBranchBlock(tip.ThicknessIndex + 1);
            setBlock(nx, ny, nz, branchBlock);
            MarkChunkDirty(nx, ny, nz);
            sapling.BranchPositions.Add(new Vector3Int(nx, ny, nz));
        }

        tip.Position = new Vector3Int(nx, ny, nz);
        tip.RemainingLength--;
        tip.ThicknessIndex = System.Math.Min(tip.ThicknessIndex + 1, BranchBlocksByThickness.Length - 1);

        if (tip.RemainingLength > 0 && sapling.Rng.NextDouble() < ForkChance
            && tip.RemainingLength >= MinForkLength)
        {
            int[] newDir = PickForkDirection(tip.Dx, tip.Dz, sapling.Rng);
            int forkLen = tip.RemainingLength / 2;
            tip.RemainingLength -= forkLen;

            sapling.ActiveBranchTips.Add(new BranchTip
            {
                Position = tip.Position,
                RemainingLength = forkLen,
                ThicknessIndex = tip.ThicknessIndex,
                Dx = newDir[0],
                Dz = newDir[1],
                Dy = tip.Dy
            });
        }

        if (tip.RemainingLength <= 0)
            sapling.ActiveBranchTips.RemoveAt(tipIdx);
        else
            sapling.ActiveBranchTips[tipIdx] = tip;

        if (sapling.ActiveBranchTips.Count == 0)
        {
            sapling.LeafPositions = ComputeLeafPositions(sapling, getBlock);
            sapling.LeavesGrown = 0;
            sapling.Stage = GrowthStage.GrowingLeaves;
            sapling.GrowTimer = 0f;
        }
    }

    private static int[] PickForkDirection(int curDx, int curDz, Random rng)
    {
        var candidates = new List<int[]>(BranchDirections.Length);
        foreach (var dir in BranchDirections)
        {
            if (dir[0] != curDx || dir[1] != curDz)
                candidates.Add(dir);
        }
        return candidates[rng.Next(candidates.Count)];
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

        foreach (var bp in sapling.BranchPositions)
        {
            for (int dy = -LeafRadius; dy <= LeafRadius; dy++)
            for (int dx = -LeafRadius; dx <= LeafRadius; dx++)
            for (int dz = -LeafRadius; dz <= LeafRadius; dz++)
            {
                if (dx * dx + dy * dy + dz * dz > (LeafRadius + 0.5f) * (LeafRadius + 0.5f)) continue;

                int lx = bp.X + dx;
                int ly = bp.Y + dy;
                int lz = bp.Z + dz;

                if (getBlock(lx, ly, lz) == BlockId.Air)
                {
                    if (IsNearTreeWood(getBlock, lx, ly, lz))
                    {
                        positions.Add(new Vector3Int(lx, ly, lz));
                    }
                }
            }
        }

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
            if (BlockClassifier.IsTreeWood(nb))
                return true;
        }
        return false;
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
                if (BlockClassifier.IsBranchOrRoot(nb) || nb == BlockId.Wood)
                    nearBranch = true;
            }

            if (nearBranch)
            {
                world.SetBlock(nx, ny, nz, BlockId.DynamicLeaves);
            }
        }
    }
}
