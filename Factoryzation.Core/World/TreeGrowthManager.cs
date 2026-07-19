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
    private readonly int _worldSeed;

    private const float TrunkGrowInterval = 0.3f;
    private const float BranchGrowInterval = 0.5f;
    private const float LeafGrowInterval = 0.05f;
    private const int LeavesPerTick = 2;
    private const int MinTrunkHeight = 8;
    private const int MaxTrunkHeight = 14;
    private const int DefaultBranchCount = 5;
    private const int DefaultBranchLength = 4;
    private const int LeafRadius = 2;

    private static readonly float[] TrunkThicknessByIndex =
    [
        1.0f,   // Trunk16
        0.875f, // Trunk14
        0.75f,  // Trunk12
        0.625f, // Trunk10
        0.5f,   // Trunk8
        0.25f   // Trunk4
    ];

    private static readonly float[] BranchThicknessByIndex =
    [
        0.5f,  // Branch
        0.4f,  // Branch8
        0.3f,  // Branch6
        0.2f   // Branch4
    ];

    private static readonly int[][] BranchDirections =
    [
        [1, 0], [-1, 0], [0, 1], [0, -1]
    ];

    private const float ForkChance = 0.35f;
    private const int MinForkLength = 2;
    private const double LeafNoiseScale = 0.35;
    private const double LeafDensityThreshold = 0.05;
    private const double CrownNoiseScale = 0.25;
    private const double CrownDensityThreshold = 0.08;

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
        _worldSeed = seed;
    }

    public void AddSapling(int wx, int wy, int wz)
    {
        _saplings.Add(new SaplingData
        {
            Position = new Vector3Int(wx, wy, wz),
            Stage = GrowthStage.GrowingTrunk,
            TargetHeight = Random.Shared.Next(MinTrunkHeight, MaxTrunkHeight + 1),
            CurrentHeight = 0,
            GrowTimer = 0f,
            BranchesGrown = 0,
            TargetBranches = Random.Shared.Next(2, DefaultBranchCount + 1),
            MaxBranchLength = Random.Shared.Next(2, DefaultBranchLength + 1),
            LeafPositions = new List<Vector3Int>(),
            BranchPositions = new List<Vector3Int>(),
            ActiveBranchTips = new List<BranchTip>(),
            LeavesGrown = 0,
            Rng = new Random(Random.Shared.Next())
        });
    }

    public void InstantGrowTree(int wx, int wy, int wz, Chunk chunk)
    {
        int treeSeed = _worldSeed ^ (wx * 73856093) ^ (wy * 19349669) ^ (wz * 83492791);
        var rng = new Random(treeSeed);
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

            bool lastDropped = false;

            for (int s = 0; s < rootLen; s++)
            {
                rx += dir[0];
                rz += dir[1];
                lastDropped = false;

                if (GetChunkBlock(chunk, rx, ry, wz) == BlockId.Air)
                {
                    BlockId rootBlock = GetRootBlock(s + 1);
                    SetChunkBlock(chunk, rx, ry, rz, rootBlock);

                    while (GetChunkBlock(chunk, rx, ry - 1, rz) == BlockId.Air)
                    {
                        ry--;
                        lastDropped = true;
                        SetChunkBlock(chunk, rx, ry, rz, rootBlock);
                    }
                }
            }

            if (lastDropped)
            {
                rx += dir[0];
                rz += dir[1];

                if (GetChunkBlock(chunk, rx, ry, rz) == BlockId.Air)
                {
                    BlockId rootBlock = GetRootBlock(rootLen + 1);
                    SetChunkBlock(chunk, rx, ry, rz, rootBlock);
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
                SetChunkBlock(chunk, wx, y, wz, GetTrunkBlock(h, targetHeight));
            }
        }
    }

    private void GrowBranchesInstant(int wx, int wy, int wz, int targetHeight, int targetBranches,
        int maxBranchLength, Chunk chunk, Random rng)
    {
        var branchPositions = new List<Vector3Int>();
        var activeTips = new List<BranchTip>();
        int topY = wy + targetHeight - 1;
        int lowestBranchY = topY;

        int branchZoneBottom = wy + 3;
        int branchZoneTop = topY - 1;
        int totalRange = branchZoneTop - branchZoneBottom + 1;
        int maxFitBranches = System.Math.Max(1, (totalRange + 1) / 2);
        int actualBranches = System.Math.Min(targetBranches, maxFitBranches);
        int segmentSize = totalRange / System.Math.Max(1, actualBranches);

        var branchYs = new int[actualBranches];
        for (int i = 0; i < actualBranches; i++)
        {
            int segStart = System.Math.Min(branchZoneBottom + i * segmentSize, branchZoneTop);
            int segEnd = System.Math.Min(segStart + segmentSize, branchZoneTop + 1);
            if (segEnd <= segStart) segEnd = segStart + 1;

            int branchY = rng.Next(segStart, segEnd);

            int minGap = 2;
            for (int j = 0; j < i; j++)
            {
                if (System.Math.Abs(branchY - branchYs[j]) < minGap)
                {
                    int needAbove = branchYs[j] + minGap;
                    int needBelow = branchYs[j] - minGap;
                    int pushUp = (needAbove >= segStart && needAbove <= branchZoneTop) ? needAbove : int.MaxValue;
                    int pushDown = (needBelow >= segStart && needBelow <= branchZoneTop) ? needBelow : int.MinValue;

                    if (pushUp != int.MaxValue && pushDown != int.MinValue)
                        branchY = rng.Next(0, 2) == 0 ? pushUp : pushDown;
                    else if (pushUp != int.MaxValue)
                        branchY = pushUp;
                    else if (pushDown != int.MinValue)
                        branchY = pushDown;
                    break;
                }
            }

            branchYs[i] = branchY;
        }
        targetBranches = actualBranches;

        for (int i = 0; i < targetBranches; i++)
        {
            int[] dir = BranchDirections[rng.Next(BranchDirections.Length)];
            int branchY = branchYs[i];
            int heightFromBase = branchY - wy + 1;
            int maxThickIdx = GetMaxBranchThicknessIndex(heightFromBase, targetHeight);

            float heightRatio = (float)(branchY - wy) / targetHeight;
            int scaledLen = System.Math.Max(1, (int)(maxBranchLength * (1.5f - heightRatio)));
            int branchLen = rng.Next(1, scaledLen + 2);

            if (branchY < lowestBranchY)
                lowestBranchY = branchY;

            activeTips.Add(new BranchTip
            {
                Position = new Vector3Int(wx, branchY, wz),
                RemainingLength = branchLen,
                ThicknessIndex = maxThickIdx,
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
            if (existing == BlockId.Air || existing == BlockId.Leaves)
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

    private static bool ShouldPlaceLeaf(int x, int y, int z, int seed, double densityThreshold)
    {
        double n = Noise.OctaveNoise(x * LeafNoiseScale, y * LeafNoiseScale, z * LeafNoiseScale, 2, 0.5, 2.0);
        return System.Math.Abs(n) > densityThreshold;
    }

    private void GrowLeavesInstant(int wx, int wy, int wz, int targetHeight,
        List<Vector3Int> branchPositions, Chunk chunk)
    {
        int topY = wy + targetHeight - 1;
        int seedX = unchecked(wx * 73856093);
        int seedZ = unchecked(wz * 19349663);

        foreach (var bp in branchPositions)
        {
            int branchSeed = unchecked(seedX ^ bp.X * 83492791 ^ bp.Z * unchecked((int)2654435761));
            var branchRng = new Random(branchSeed);
            int radius = branchRng.Next(LeafRadius - 1, LeafRadius + 2);
            double radiusF = radius + 0.5;
            double rSq = radiusF * radiusF;

            for (int dy = -radius; dy <= radius + 1; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            for (int dz = -radius; dz <= radius; dz++)
            {
                double distSq = dx * dx + dy * dy * 1.2 + dz * dz;
                if (distSq > rSq) continue;

                int lx = bp.X + dx;
                int ly = bp.Y + dy;
                int lz = bp.Z + dz;

                if (GetChunkBlock(chunk, lx, ly, lz) != BlockId.Air) continue;

                if (IsNearTreeWoodInstant(chunk, lx, ly, lz))
                {
                    SetChunkBlock(chunk, lx, ly, lz, BlockId.Leaves);
                }
                else
                {
                    double edgeFactor = distSq / rSq;
                    double threshold = LeafDensityThreshold + edgeFactor * 0.1;
                    if (ShouldPlaceLeaf(lx, ly, lz, _worldSeed, threshold))
                        SetChunkBlock(chunk, lx, ly, lz, BlockId.Leaves);
                }
            }
        }

        for (int dy = -1; dy <= LeafRadius + 2; dy++)
        {
            int y = topY + dy;
            int radius;
            if (dy <= 0)
                radius = LeafRadius + 2;
            else if (dy == 1)
                radius = LeafRadius + 1;
            else
                radius = LeafRadius;

            double radiusF = radius + 0.5;
            double rSq = radiusF * radiusF;

            for (int dx = -radius; dx <= radius; dx++)
            for (int dz = -radius; dz <= radius; dz++)
            {
                double distSq = dx * dx + dz * dz;
                if (distSq > rSq) continue;

                int lx = wx + dx;
                int lz = wz + dz;

                if (GetChunkBlock(chunk, lx, y, lz) != BlockId.Air) continue;

                if (IsNearTreeWoodInstant(chunk, lx, y, lz))
                {
                    SetChunkBlock(chunk, lx, y, lz, BlockId.Leaves);
                }
                else
                {
                    double edgeFactor = distSq / rSq;
                    double threshold = CrownDensityThreshold + edgeFactor * 0.12;
                    if (ShouldPlaceLeaf(lx, y, lz, _worldSeed, threshold))
                        SetChunkBlock(chunk, lx, y, lz, BlockId.Leaves);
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

    public bool Update(float deltaTime, Func<int, int, int, BlockId> getBlock, Action<int, int, int, BlockId> setBlock, Vector3 playerPos, int simulationDistance)
    {
        _dirtyChunks.Clear();

        int simSq = simulationDistance * simulationDistance;
        Vector3Int playerChunk = playerPos.ToChunkCoords(Chunk.Size);

        for (int i = _saplings.Count - 1; i >= 0; i--)
        {
            var sapling = _saplings[i];

            if (sapling.CurrentHeight == 0 &&
                getBlock(sapling.Position.X, sapling.Position.Y, sapling.Position.Z) != BlockId.Sapling)
            {
                _saplings.RemoveAt(i);
                continue;
            }

            Vector3Int saplingChunk = new Vector3Int(
                (int)MathF.Floor((float)sapling.Position.X / Chunk.Size),
                (int)MathF.Floor((float)sapling.Position.Y / Chunk.Size),
                (int)MathF.Floor((float)sapling.Position.Z / Chunk.Size));

            int dx = saplingChunk.X - playerChunk.X;
            int dz = saplingChunk.Z - playerChunk.Z;
            if (dx * dx + dz * dz > simSq)
                continue;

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

            setBlock(wx, wy, wz, GetTrunkBlock(1, sapling.TargetHeight));
            MarkChunkDirty(wx, wy, wz);

            sapling.CurrentHeight = 1;
        }
        else
        {
            int nextHeight = sapling.CurrentHeight + 1;
            int y = wy + nextHeight - 1;

            if (getBlock(wx, y, wz) == BlockId.Air)
            {
                setBlock(wx, y, wz, GetTrunkBlock(nextHeight, sapling.TargetHeight));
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
        int rootLen = Random.Shared.Next(2, 4);
        int[][] rootDirs = [[1, 0], [-1, 0], [0, 1], [0, -1]];

        int rootCount = WeightedRootCount(Random.Shared);

        for (int i = 0; i < rootCount; i++)
        {
            int j = Random.Shared.Next(i, rootDirs.Length);
            (rootDirs[i], rootDirs[j]) = (rootDirs[j], rootDirs[i]);
        }

        for (int i = 0; i < rootCount; i++)
        {
            int[] dir = rootDirs[i];
            int rx = wx;
            int ry = wy;
            int rz = wz;

            bool lastDropped = false;

            for (int s = 0; s < rootLen; s++)
            {
                rx += dir[0];
                rz += dir[1];
                lastDropped = false;

                if (getBlock(rx, ry, rz) == BlockId.Air)
                {
                    BlockId rootBlock = GetRootBlock(s + 1);
                    setBlock(rx, ry, rz, rootBlock);
                    MarkChunkDirty(rx, ry, rz);

                    while (getBlock(rx, ry - 1, rz) == BlockId.Air)
                    {
                        ry--;
                        lastDropped = true;
                        setBlock(rx, ry, rz, rootBlock);
                        MarkChunkDirty(rx, ry, rz);
                    }
                }
            }

            if (lastDropped)
            {
                rx += dir[0];
                rz += dir[1];

                if (getBlock(rx, ry, rz) == BlockId.Air)
                {
                    BlockId rootBlock = GetRootBlock(rootLen + 1);
                    setBlock(rx, ry, rz, rootBlock);
                    MarkChunkDirty(rx, ry, rz);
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
            int branchZoneBottom = wy + 3;
            int branchZoneTop = topY - 1;
            int totalRange = branchZoneTop - branchZoneBottom + 1;
            int maxFitBranches = System.Math.Max(1, (totalRange + 1) / 2);
            int actualBranches = System.Math.Min(sapling.TargetBranches, maxFitBranches);
            int segmentSize = totalRange / System.Math.Max(1, actualBranches);

            var branchYs = new int[actualBranches];
            for (int i = 0; i < actualBranches; i++)
            {
                int segStart = System.Math.Min(branchZoneBottom + i * segmentSize, branchZoneTop);
                int segEnd = System.Math.Min(segStart + segmentSize, branchZoneTop + 1);
                if (segEnd <= segStart) segEnd = segStart + 1;

                int branchY = sapling.Rng.Next(segStart, segEnd);

                int minGap = 2;
                for (int j = 0; j < i; j++)
                {
                    if (System.Math.Abs(branchY - branchYs[j]) < minGap)
                    {
                        int needAbove = branchYs[j] + minGap;
                        int needBelow = branchYs[j] - minGap;
                        int pushUp = (needAbove >= segStart && needAbove <= branchZoneTop) ? needAbove : int.MaxValue;
                        int pushDown = (needBelow >= segStart && needBelow <= branchZoneTop) ? needBelow : int.MinValue;

                        if (pushUp != int.MaxValue && pushDown != int.MinValue)
                            branchY = sapling.Rng.Next(0, 2) == 0 ? pushUp : pushDown;
                        else if (pushUp != int.MaxValue)
                            branchY = pushUp;
                        else if (pushDown != int.MinValue)
                            branchY = pushDown;
                        break;
                    }
                }

                branchYs[i] = branchY;

                int[] dir = BranchDirections[sapling.Rng.Next(BranchDirections.Length)];
                int heightFromBase = branchY - wy + 1;
                int maxThickIdx = GetMaxBranchThicknessIndex(heightFromBase, sapling.TargetHeight);

                float heightRatio = (float)(branchY - wy) / sapling.TargetHeight;
                int scaledLen = System.Math.Max(1, (int)(sapling.MaxBranchLength * (1.5f - heightRatio)));
                int branchLen = sapling.Rng.Next(1, scaledLen + 2);

                sapling.ActiveBranchTips.Add(new BranchTip
                {
                    Position = new Vector3Int(wx, branchY, wz),
                    RemainingLength = branchLen,
                    ThicknessIndex = maxThickIdx,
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
        if (existing == BlockId.Air || existing == BlockId.Leaves)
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
                setBlock(pos.X, pos.Y, pos.Z, BlockId.Leaves);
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
        int seedX = unchecked(wx * 73856093);
        int seedZ = unchecked(wz * 19349663);

        foreach (var bp in sapling.BranchPositions)
        {
            int branchSeed = unchecked(seedX ^ bp.X * 83492791 ^ bp.Z * unchecked((int)2654435761));
            var branchRng = new Random(branchSeed);
            int radius = branchRng.Next(LeafRadius - 1, LeafRadius + 2);
            double radiusF = radius + 0.5;
            double rSq = radiusF * radiusF;

            for (int dy = -radius; dy <= radius + 1; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            for (int dz = -radius; dz <= radius; dz++)
            {
                double distSq = dx * dx + dy * dy * 1.2 + dz * dz;
                if (distSq > rSq) continue;

                int lx = bp.X + dx;
                int ly = bp.Y + dy;
                int lz = bp.Z + dz;

                if (getBlock(lx, ly, lz) != BlockId.Air) continue;

                if (IsNearTreeWood(getBlock, lx, ly, lz))
                {
                    positions.Add(new Vector3Int(lx, ly, lz));
                }
                else
                {
                    double edgeFactor = distSq / rSq;
                    double threshold = LeafDensityThreshold + edgeFactor * 0.1;
                    if (ShouldPlaceLeaf(lx, ly, lz, _worldSeed, threshold))
                        positions.Add(new Vector3Int(lx, ly, lz));
                }
            }
        }

        int topY = wy + sapling.TargetHeight - 1;

        for (int dy = -1; dy <= LeafRadius + 2; dy++)
        {
            int y = topY + dy;
            int radius;
            if (dy <= 0)
                radius = LeafRadius + 2;
            else if (dy == 1)
                radius = LeafRadius + 1;
            else
                radius = LeafRadius;

            double radiusF = radius + 0.5;
            double rSq = radiusF * radiusF;

            for (int dx = -radius; dx <= radius; dx++)
            for (int dz = -radius; dz <= radius; dz++)
            {
                double distSq = dx * dx + dz * dz;
                if (distSq > rSq) continue;

                int lx = wx + dx;
                int lz = wz + dz;

                if (getBlock(lx, y, lz) != BlockId.Air) continue;

                if (IsNearTreeWood(getBlock, lx, y, lz))
                {
                    positions.Add(new Vector3Int(lx, y, lz));
                }
                else
                {
                    double edgeFactor = distSq / rSq;
                    double threshold = CrownDensityThreshold + edgeFactor * 0.12;
                    if (ShouldPlaceLeaf(lx, y, lz, _worldSeed, threshold))
                        positions.Add(new Vector3Int(lx, y, lz));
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

    private static int GetTrunkTaperStep(int targetHeight)
    {
        if (targetHeight <= 9) return 1;
        if (targetHeight <= 11) return 2;
        return 3;
    }

    private static BlockId GetTrunkBlock(int heightFromBase, int targetHeight)
    {
        int step = GetTrunkTaperStep(targetHeight);
        int idx = System.Math.Min((heightFromBase - 1) / step, TrunkBlocksByHeight.Length - 1);
        return TrunkBlocksByHeight[idx];
    }

    private static int GetMaxBranchThicknessIndex(int heightFromBase, int targetHeight)
    {
        int step = GetTrunkTaperStep(targetHeight);
        int trunkIdx = System.Math.Min((heightFromBase - 1) / step, TrunkThicknessByIndex.Length - 1);
        float trunkThickness = TrunkThicknessByIndex[trunkIdx];

        for (int i = 0; i < BranchThicknessByIndex.Length; i++)
        {
            if (BranchThicknessByIndex[i] <= trunkThickness)
                return i;
        }
        return BranchThicknessByIndex.Length - 1;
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
                world.SetBlock(nx, ny, nz, BlockId.Leaves);
            }
        }
    }
}
