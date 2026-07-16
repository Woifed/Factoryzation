using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.World;

public class VoxelWorld : IDisposable
{
    public const int ChunkSize = Chunk.Size;

    private readonly ConcurrentDictionary<Vector3Int, Chunk> _chunks = new();
    private readonly HashSet<Vector3Int> _meshQueueSet = new();
    private readonly HashSet<Vector3Int> _genQueueSet = new();
    private readonly HashSet<(int X, int Y, int Z)> _exposedLogTops = new();
    private readonly object _exposedLogTopsLock = new();

    private readonly WorldGenerator _generator;
    private readonly TreeGrowthManager _treeGrowth;
    private readonly object _meshLock = new();
    private readonly Dictionary<Vector3Int, ChunkMeshData> _chunkMeshes = new();

    private readonly Thread[] _meshThreads;
    private readonly Channel<Chunk> _meshChannel = Channel.CreateUnbounded<Chunk>();
    private readonly Thread[] _genThreads;
    private readonly Channel<Vector3Int> _genChannel = Channel.CreateUnbounded<Vector3Int>();
    private readonly CancellationTokenSource _cts = new();
    private volatile bool _meshesUpdated;
    private readonly ConcurrentQueue<(Vector3Int Coord, ChunkMeshData Mesh)> _updatedMeshes = new();

    public int RenderDistance { get; set; } = 4;
    public int LoadedChunkCount => _chunks.Count;

    public event Action<int, int, int, BlockId, ushort, bool>? BlockChanged;

    public bool ConsumeMeshesUpdated()
    {
        if (_meshesUpdated)
        {
            _meshesUpdated = false;
            return true;
        }
        return false;
    }

    public VoxelWorld(int seed = 42) : this(new WorldGeneratorSettings { Seed = seed })
    {
    }

    public VoxelWorld(WorldGeneratorSettings settings)
    {
        _generator = new WorldGenerator(settings);
        _treeGrowth = new TreeGrowthManager(settings.Seed);

        int meshThreadCount = System.Math.Min(System.Environment.ProcessorCount, 4);
        _meshThreads = new Thread[meshThreadCount];
        for (int i = 0; i < meshThreadCount; i++)
        {
            int idx = i;
            _meshThreads[i] = new Thread(() => MeshWorkerLoop().GetAwaiter().GetResult())
            {
                IsBackground = true,
                Name = $"ChunkMeshWorker{idx}"
            };
            _meshThreads[i].Start();
        }

        int genThreadCount = System.Math.Min(System.Environment.ProcessorCount, 4);
        _genThreads = new Thread[genThreadCount];
        for (int i = 0; i < genThreadCount; i++)
        {
            int idx = i;
            _genThreads[i] = new Thread(() => GenWorkerLoop().GetAwaiter().GetResult())
            {
                IsBackground = true,
                Name = $"ChunkGenWorker{idx}"
            };
            _genThreads[i].Start();
        }
    }

    private async Task MeshWorkerLoop()
    {
        var reader = _meshChannel.Reader;
        try
        {
            while (await reader.WaitToReadAsync(_cts.Token))
            {
                bool didWork = false;
                while (reader.TryRead(out var chunk))
                {
                    lock (_meshQueueSet)
                    {
                        _meshQueueSet.Remove(chunk.ChunkCoord);
                    }

                    if (!chunk.IsDirty) continue;
                    chunk.IsDirty = false;

                    if (chunk.IsEmpty)
                    {
                        lock (_meshLock)
                        {
                            _chunkMeshes.Remove(chunk.ChunkCoord);
                        }
                        _updatedMeshes.Enqueue((chunk.ChunkCoord, default));
                    }
                    else
                    {
                        var mesh = GenerateChunkMesh(chunk);
                        lock (_meshLock)
                        {
                            _chunkMeshes[chunk.ChunkCoord] = mesh;
                        }
                        _updatedMeshes.Enqueue((chunk.ChunkCoord, mesh));
                    }
                    didWork = true;
                }

                if (didWork)
                {
                    _meshesUpdated = true;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task GenWorkerLoop()
    {
        var reader = _genChannel.Reader;
        try
        {
            while (await reader.WaitToReadAsync(_cts.Token))
            {
                bool didWork = false;
                while (reader.TryRead(out var coord))
                {
                    lock (_genQueueSet)
                    {
                        _genQueueSet.Remove(coord);
                    }

                    if (!_chunks.ContainsKey(coord))
                    {
                        var chunk = _generator.GenerateChunk(coord);
                        _chunks[coord] = chunk;
                        GrowWorldTrees(chunk, coord);
                        EnqueueMesh(chunk);
                        RemeshNeighbors(coord);
                        didWork = true;
                    }
                }

                if (didWork)
                {
                    _meshesUpdated = true;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public Chunk? GetChunk(Vector3Int coord)
        => _chunks.TryGetValue(coord, out var chunk) ? chunk : null;

    public Chunk GetOrCreateChunk(Vector3Int coord)
    {
        if (_chunks.TryGetValue(coord, out var existing))
            return existing;

        var chunk = _generator.GenerateChunk(coord);
        var added = _chunks.GetOrAdd(coord, chunk);
        if (added != chunk)
            return added;

        GrowWorldTrees(chunk, coord);
        EnqueueMesh(chunk);
        return chunk;
    }

    public BlockId GetBlock(int wx, int wy, int wz)
    {
        int cx = (int)MathF.Floor((float)wx / ChunkSize);
        int cy = (int)MathF.Floor((float)wy / ChunkSize);
        int cz = (int)MathF.Floor((float)wz / ChunkSize);

        var chunk = GetChunk(new Vector3Int(cx, cy, cz));
        if (chunk == null) return BlockId.Air;

        int lx = wx - cx * ChunkSize;
        int ly = wy - cy * ChunkSize;
        int lz = wz - cz * ChunkSize;

        return chunk.GetVoxel(lx, ly, lz);
    }

    public void SetBlock(int wx, int wy, int wz, BlockId block)
    {
        int cx = (int)MathF.Floor((float)wx / ChunkSize);
        int cy = (int)MathF.Floor((float)wy / ChunkSize);
        int cz = (int)MathF.Floor((float)wz / ChunkSize);

        var coord = new Vector3Int(cx, cy, cz);
        var chunk = GetOrCreateChunk(coord);

        int lx = wx - cx * ChunkSize;
        int ly = wy - cy * ChunkSize;
        int lz = wz - cz * ChunkSize;

        chunk.SetVoxel(lx, ly, lz, block);

        if (block == BlockId.Sapling)
            _treeGrowth.AddSapling(wx, wy, wz);

        EnqueueMesh(chunk);

        if (lx == 0) MarkDirty(new Vector3Int(cx - 1, cy, cz));
        if (lx == ChunkSize - 1) MarkDirty(new Vector3Int(cx + 1, cy, cz));
        if (ly == 0) MarkDirty(new Vector3Int(cx, cy - 1, cz));
        if (ly == ChunkSize - 1) MarkDirty(new Vector3Int(cx, cy + 1, cz));
        if (lz == 0) MarkDirty(new Vector3Int(cx, cy, cz - 1));
        if (lz == ChunkSize - 1) MarkDirty(new Vector3Int(cx, cy, cz + 1));

        BlockChanged?.Invoke(wx, wy, wz, block, 0, false);
        UpdateExposedLogTops(wx, wy, wz, block);
    }

    public void SetBlockWithVariant(int wx, int wy, int wz, BlockId block, ushort variant)
    {
        int cx = (int)MathF.Floor((float)wx / ChunkSize);
        int cy = (int)MathF.Floor((float)wy / ChunkSize);
        int cz = (int)MathF.Floor((float)wz / ChunkSize);

        var coord = new Vector3Int(cx, cy, cz);
        var chunk = GetOrCreateChunk(coord);

        int lx = wx - cx * ChunkSize;
        int ly = wy - cy * ChunkSize;
        int lz = wz - cz * ChunkSize;

        chunk.SetVoxelWithVariant(lx, ly, lz, block, variant);

        if (block == BlockId.Sapling)
            _treeGrowth.AddSapling(wx, wy, wz);

        EnqueueMesh(chunk);

        if (lx == 0) MarkDirty(new Vector3Int(cx - 1, cy, cz));
        if (lx == ChunkSize - 1) MarkDirty(new Vector3Int(cx + 1, cy, cz));
        if (ly == 0) MarkDirty(new Vector3Int(cx, cy - 1, cz));
        if (ly == ChunkSize - 1) MarkDirty(new Vector3Int(cx, cy + 1, cz));
        if (lz == 0) MarkDirty(new Vector3Int(cx, cy, cz - 1));
        if (lz == ChunkSize - 1) MarkDirty(new Vector3Int(cx, cy, cz + 1));

        BlockChanged?.Invoke(wx, wy, wz, block, variant, false);
    }

    public ushort GetVariant(int wx, int wy, int wz)
    {
        int cx = (int)MathF.Floor((float)wx / ChunkSize);
        int cy = (int)MathF.Floor((float)wy / ChunkSize);
        int cz = (int)MathF.Floor((float)wz / ChunkSize);

        var chunk = GetChunk(new Vector3Int(cx, cy, cz));
        if (chunk == null) return 0;

        int lx = wx - cx * ChunkSize;
        int ly = wy - cy * ChunkSize;
        int lz = wz - cz * ChunkSize;

        return chunk.GetVariant(lx, ly, lz);
    }

    public BlockId GetMaterial(int wx, int wy, int wz)
    {
        int cx = (int)MathF.Floor((float)wx / ChunkSize);
        int cy = (int)MathF.Floor((float)wy / ChunkSize);
        int cz = (int)MathF.Floor((float)wz / ChunkSize);

        var chunk = GetChunk(new Vector3Int(cx, cy, cz));
        if (chunk == null) return BlockId.Air;

        int lx = wx - cx * ChunkSize;
        int ly = wy - cy * ChunkSize;
        int lz = wz - cz * ChunkSize;

        return chunk.GetMaterial(lx, ly, lz);
    }

    public void SetBlockMaterial(int wx, int wy, int wz, BlockId material)
    {
        int cx = (int)MathF.Floor((float)wx / ChunkSize);
        int cy = (int)MathF.Floor((float)wy / ChunkSize);
        int cz = (int)MathF.Floor((float)wz / ChunkSize);

        var coord = new Vector3Int(cx, cy, cz);
        var chunk = GetOrCreateChunk(coord);

        int lx = wx - cx * ChunkSize;
        int ly = wy - cy * ChunkSize;
        int lz = wz - cz * ChunkSize;

        chunk.SetMaterial(lx, ly, lz, material);
        EnqueueMesh(chunk);

        if (lx == 0) MarkDirty(new Vector3Int(cx - 1, cy, cz));
        if (lx == ChunkSize - 1) MarkDirty(new Vector3Int(cx + 1, cy, cz));
        if (ly == 0) MarkDirty(new Vector3Int(cx, cy - 1, cz));
        if (ly == ChunkSize - 1) MarkDirty(new Vector3Int(cx, cy + 1, cz));
        if (lz == 0) MarkDirty(new Vector3Int(cx, cy, cz - 1));
        if (lz == ChunkSize - 1) MarkDirty(new Vector3Int(cx, cy, cz + 1));

        BlockChanged?.Invoke(wx, wy, wz, material, 0, true);
    }

    private void UpdateExposedLogTops(int wx, int wy, int wz, BlockId newBlock)
    {
        BlockId below = GetBlock(wx, wy - 1, wz);
        BlockId above = GetBlock(wx, wy + 1, wz);

        lock (_exposedLogTopsLock)
        {
            if (newBlock == BlockId.Air && IsWoodTypeStatic(below))
                _exposedLogTops.Add((wx, wy - 1, wz));
            else
                _exposedLogTops.Remove((wx, wy - 1, wz));

            if (IsWoodTypeStatic(newBlock) && above == BlockId.Air)
                _exposedLogTops.Add((wx, wy, wz));
            else
                _exposedLogTops.Remove((wx, wy, wz));
        }
    }

    private static bool IsWoodTypeStatic(BlockId id)
        => id == BlockId.Wood || id == BlockId.Branch || id == BlockId.Branch8 ||
           id == BlockId.Branch6 || id == BlockId.Branch4 ||
           id == BlockId.Trunk16 || id == BlockId.Trunk14 ||
           id == BlockId.Trunk12 || id == BlockId.Trunk10 ||
           id == BlockId.Trunk8 || id == BlockId.Trunk4;

    public float GetBlockMiningTime(int wx, int wy, int wz, float toolSpeedMultiplier = 1.0f)
    {
        BlockId block = GetBlock(wx, wy, wz);
        float baseTime = BlockRegistry.GetMiningTime(block);
        return baseTime / MathF.Max(toolSpeedMultiplier, 0.01f);
    }

    private void MarkDirty(Vector3Int coord)
    {
        if (_chunks.TryGetValue(coord, out var chunk))
        {
            chunk.IsDirty = true;
            EnqueueMesh(chunk);
        }
    }

    private void EnqueueMesh(Chunk chunk)
    {
        bool added;
        lock (_meshQueueSet)
        {
            added = _meshQueueSet.Add(chunk.ChunkCoord);
        }
        if (added)
            _meshChannel.Writer.TryWrite(chunk);
    }

    public void UpdateChunksAroundPlayer(Vector3 playerPos)
    {
        Vector3Int playerChunk = playerPos.ToChunkCoords(ChunkSize);

        for (int x = -RenderDistance; x <= RenderDistance; x++)
        for (int y = -2; y <= 2; y++)
        for (int z = -RenderDistance; z <= RenderDistance; z++)
        {
            if (x * x + z * z > RenderDistance * RenderDistance) continue;

            var coord = new Vector3Int(playerChunk.X + x, playerChunk.Y + y, playerChunk.Z + z);
            if (!_chunks.ContainsKey(coord))
            {
                EnqueueGeneration(coord);
            }
        }

        UnloadDistantChunks(playerChunk);
    }

    private void EnqueueGeneration(Vector3Int coord)
    {
        bool added;
        lock (_genQueueSet)
        {
            added = _genQueueSet.Add(coord);
        }
        if (added)
            _genChannel.Writer.TryWrite(coord);
    }

    private static readonly Vector3Int[] NeighborOffsets =
    [
        new(1, 0, 0), new(-1, 0, 0),
        new(0, 1, 0), new(0, -1, 0),
        new(0, 0, 1), new(0, 0, -1)
    ];

    private void RemeshNeighbors(Vector3Int coord)
    {
        for (int i = 0; i < NeighborOffsets.Length; i++)
        {
            var neighbor = coord + NeighborOffsets[i];
            if (_chunks.TryGetValue(neighbor, out var chunk))
            {
                chunk.IsDirty = true;
                EnqueueMesh(chunk);
            }
        }
    }

    private readonly List<Vector3Int> _unloadBuffer = new();

    private void UnloadDistantChunks(Vector3Int playerChunk)
    {
        int unloadDistance = RenderDistance + 2;
        int unloadDistSq = unloadDistance * unloadDistance;

        _unloadBuffer.Clear();
        foreach (var key in _chunks.Keys)
        {
            int dx = key.X - playerChunk.X;
            int dz = key.Z - playerChunk.Z;
            if (dx * dx + dz * dz > unloadDistSq)
            {
                _unloadBuffer.Add(key);
            }
        }

        foreach (var key in _unloadBuffer)
        {
            if (_chunks.TryRemove(key, out _))
            {
                lock (_meshLock)
                {
                    _chunkMeshes.Remove(key);
                }
                lock (_meshQueueSet)
                {
                    _meshQueueSet.Remove(key);
                }
                lock (_genQueueSet)
                {
                    _genQueueSet.Remove(key);
                }
                OnChunkUnloaded?.Invoke(key);
            }
        }
    }

    public event Action<Vector3Int>? OnChunkUnloaded;

    private ChunkMeshData GenerateChunkMesh(Chunk chunk)
    {
        HashSet<(int X, int Y, int Z)> snapshot;
        lock (_exposedLogTopsLock)
        {
            snapshot = new HashSet<(int, int, int)>(_exposedLogTops);
        }
        return ChunkMesher.GenerateMesh(chunk, GetBlock, snapshot);
    }

    public bool ConsumeUpdatedMeshes(List<(Vector3Int Coord, ChunkMeshData Mesh)> result)
    {
        result.Clear();
        while (_updatedMeshes.TryDequeue(out var item))
        {
            result.Add(item);
        }
        return result.Count > 0;
    }

    public bool HasRemovedMesh(Vector3Int coord)
    {
        return !_chunkMeshes.ContainsKey(coord);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _meshChannel.Writer.Complete();
        _genChannel.Writer.Complete();
        for (int i = 0; i < _meshThreads.Length; i++)
            _meshThreads[i].Join(TimeSpan.FromSeconds(2));
        for (int i = 0; i < _genThreads.Length; i++)
            _genThreads[i].Join(TimeSpan.FromSeconds(2));
        _cts.Dispose();
    }

    private void ScanChunkForSaplings(Chunk chunk, Vector3Int coord)
    {
        int originX = coord.X * ChunkSize;
        int originY = coord.Y * ChunkSize;
        int originZ = coord.Z * ChunkSize;

        for (int z = 0; z < ChunkSize; z++)
        for (int y = 0; y < ChunkSize; y++)
        for (int x = 0; x < ChunkSize; x++)
        {
            if (chunk.GetVoxel(x, y, z) == BlockId.Sapling)
            {
                _treeGrowth.AddSapling(originX + x, originY + y, originZ + z);
            }
        }
    }

    private void GrowWorldTrees(Chunk chunk, Vector3Int coord)
    {
        int originX = coord.X * ChunkSize;
        int originY = coord.Y * ChunkSize;
        int originZ = coord.Z * ChunkSize;

        for (int z = 0; z < ChunkSize; z++)
        for (int y = 0; y < ChunkSize; y++)
        for (int x = 0; x < ChunkSize; x++)
        {
            if (chunk.GetVoxel(x, y, z) == BlockId.Sapling)
            {
                chunk.SetVoxel(x, y, z, BlockId.Air);
                _treeGrowth.InstantGrowTree(originX + x, originY + y, originZ + z, chunk);
            }
        }
    }

    public void UpdateTreeGrowth(float deltaTime)
    {
        if (!_treeGrowth.HasPendingGrowth) return;

        bool changed = _treeGrowth.Update(deltaTime, GetBlock, SetBlock);

        if (changed)
        {
            foreach (var coord in _treeGrowth.GetDirtyChunks())
            {
                if (_chunks.TryGetValue(coord, out var chunk))
                {
                    chunk.IsDirty = true;
                    EnqueueMesh(chunk);
                }
            }
        }
    }

    public bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, out Vector3Int hitBlock, out Vector3Int hitNormal, out Vector3 hitPoint)
    {
        hitBlock = Vector3Int.Zero;
        hitNormal = Vector3Int.Zero;
        hitPoint = Vector3.Zero;

        int x = (int)MathF.Floor(origin.X);
        int y = (int)MathF.Floor(origin.Y);
        int z = (int)MathF.Floor(origin.Z);

        int stepX = direction.X > 0 ? 1 : -1;
        int stepY = direction.Y > 0 ? 1 : -1;
        int stepZ = direction.Z > 0 ? 1 : -1;

        float tDeltaX = direction.X != 0 ? MathF.Abs(1f / direction.X) : float.MaxValue;
        float tDeltaY = direction.Y != 0 ? MathF.Abs(1f / direction.Y) : float.MaxValue;
        float tDeltaZ = direction.Z != 0 ? MathF.Abs(1f / direction.Z) : float.MaxValue;

        float tMaxX = direction.X != 0
            ? ((stepX > 0 ? (x + 1 - origin.X) : (origin.X - x)) * tDeltaX)
            : float.MaxValue;
        float tMaxY = direction.Y != 0
            ? ((stepY > 0 ? (y + 1 - origin.Y) : (origin.Y - y)) * tDeltaY)
            : float.MaxValue;
        float tMaxZ = direction.Z != 0
            ? ((stepZ > 0 ? (z + 1 - origin.Z) : (origin.Z - z)) * tDeltaZ)
            : float.MaxValue;

        float distance = 0;
        float closestT = float.MaxValue;
        bool found = false;

        while (distance < maxDistance)
        {
            BlockId blockId = GetBlock(x, y, z);
            if (blockId != BlockId.Air && blockId != BlockId.Water)
            {
                var hitbox = BlockRegistry.GetHitbox(blockId);
                ushort variant = GetVariant(x, y, z);
                var aabbs = hitbox.GetLocalAABBs(GetBlock, x, y, z, variant);
                Vector3 blockPosF = new Vector3(x, y, z);

                foreach (var localAABB in aabbs)
                {
                    AABB worldAABB = new(blockPosF + localAABB.Min, blockPosF + localAABB.Max);
                    if (worldAABB.Raycast(origin, direction, maxDistance, out float t, out Vector3 normal))
                    {
                        if (t < closestT)
                        {
                            closestT = t;
                            hitBlock = new Vector3Int(x, y, z);
                            hitNormal = new Vector3Int((int)normal.X, (int)normal.Y, (int)normal.Z);
                            hitPoint = origin + direction * t;
                            found = true;
                        }
                    }
                }
            }

            float nextStep;
            if (tMaxX < tMaxY)
            {
                if (tMaxX < tMaxZ)
                {
                    nextStep = tMaxX;
                    x += stepX;
                    distance = tMaxX;
                    tMaxX += tDeltaX;
                }
                else
                {
                    nextStep = tMaxZ;
                    z += stepZ;
                    distance = tMaxZ;
                    tMaxZ += tDeltaZ;
                }
            }
            else
            {
                if (tMaxY < tMaxZ)
                {
                    nextStep = tMaxY;
                    y += stepY;
                    distance = tMaxY;
                    tMaxY += tDeltaY;
                }
                else
                {
                    nextStep = tMaxZ;
                    z += stepZ;
                    distance = tMaxZ;
                    tMaxZ += tDeltaZ;
                }
            }

            if (found && nextStep > closestT)
                break;
        }

        return found;
    }
}
