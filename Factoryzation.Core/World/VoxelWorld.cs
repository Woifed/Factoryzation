using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.World;

public class VoxelWorld
{
    public const int ChunkSize = Chunk.Size;

    private readonly ConcurrentDictionary<Vector3Int, Chunk> _chunks = new();
    private readonly ConcurrentQueue<Vector3Int> _chunksToGenerate = new();
    private readonly ConcurrentQueue<Chunk> _chunksToMesh = new();
    private readonly HashSet<Vector3Int> _meshQueueSet = new();
    private readonly HashSet<Vector3Int> _genQueueSet = new();

    private readonly WorldGenerator _generator;
    private readonly object _meshLock = new();
    private readonly Dictionary<Vector3Int, ChunkMeshData> _chunkMeshes = new();

    private readonly Thread _meshThread;
    private readonly ManualResetEventSlim _meshSignal = new(true);
    private readonly Thread _genThread;
    private readonly ManualResetEventSlim _genSignal = new(true);
    private volatile bool _running = true;
    private volatile bool _meshesUpdated;
    private readonly ConcurrentQueue<(Vector3Int Coord, ChunkMeshData Mesh)> _updatedMeshes = new();

    public int RenderDistance { get; set; } = 4;
    public int LoadedChunkCount => _chunks.Count;

    public bool ConsumeMeshesUpdated()
    {
        if (_meshesUpdated)
        {
            _meshesUpdated = false;
            return true;
        }
        return false;
    }

    public VoxelWorld(int seed = 42)
    {
        _generator = new WorldGenerator(seed);

        _meshThread = new Thread(MeshWorkerLoop)
        {
            IsBackground = true,
            Name = "ChunkMeshWorker"
        };
        _meshThread.Start();

        _genThread = new Thread(GenWorkerLoop)
        {
            IsBackground = true,
            Name = "ChunkGenWorker"
        };
        _genThread.Start();
    }

    private void MeshWorkerLoop()
    {
        while (_running)
        {
            _meshSignal.Wait();
            if (!_running) break;

            bool didWork = false;
            while (_chunksToMesh.TryDequeue(out var chunk))
            {
                lock (_meshQueueSet)
                {
                    _meshQueueSet.Remove(chunk.ChunkCoord);
                }

                if (!chunk.IsDirty) continue;

                if (chunk.IsEmpty)
                {
                    lock (_meshLock)
                    {
                        _chunkMeshes.Remove(chunk.ChunkCoord);
                    }
                    _updatedMeshes.Enqueue((chunk.ChunkCoord, default));
                    chunk.IsDirty = false;
                }
                else
                {
                    var mesh = GenerateChunkMesh(chunk);
                    lock (_meshLock)
                    {
                        _chunkMeshes[chunk.ChunkCoord] = mesh;
                    }
                    _updatedMeshes.Enqueue((chunk.ChunkCoord, mesh));
                    chunk.IsDirty = false;
                }
                didWork = true;
            }

            if (didWork)
            {
                _meshesUpdated = true;
            }

            if (!didWork)
            {
                _meshSignal.Reset();
            }
        }
    }

    private void GenWorkerLoop()
    {
        while (_running)
        {
            _genSignal.Wait();
            if (!_running) break;

            bool didWork = false;
            while (_chunksToGenerate.TryDequeue(out var coord))
            {
                lock (_genQueueSet)
                {
                    _genQueueSet.Remove(coord);
                }

                if (!_chunks.ContainsKey(coord))
                {
                    var chunk = _generator.GenerateChunk(coord);
                    _chunks[coord] = chunk;
                    EnqueueMesh(chunk);
                    didWork = true;
                }
            }

            if (!didWork)
            {
                _genSignal.Reset();
            }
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

        EnqueueMesh(chunk);

        if (lx == 0) MarkDirty(new Vector3Int(cx - 1, cy, cz));
        if (lx == ChunkSize - 1) MarkDirty(new Vector3Int(cx + 1, cy, cz));
        if (ly == 0) MarkDirty(new Vector3Int(cx, cy - 1, cz));
        if (ly == ChunkSize - 1) MarkDirty(new Vector3Int(cx, cy + 1, cz));
        if (lz == 0) MarkDirty(new Vector3Int(cx, cy, cz - 1));
        if (lz == ChunkSize - 1) MarkDirty(new Vector3Int(cx, cy, cz + 1));
    }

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
        lock (_meshQueueSet)
        {
            if (_meshQueueSet.Add(chunk.ChunkCoord))
                _chunksToMesh.Enqueue(chunk);
        }
        _meshSignal.Set();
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
        lock (_genQueueSet)
        {
            if (_genQueueSet.Add(coord))
                _chunksToGenerate.Enqueue(coord);
        }
        _genSignal.Set();
    }

    private void UnloadDistantChunks(Vector3Int playerChunk)
    {
        int unloadDistance = RenderDistance + 2;
        int unloadDistSq = unloadDistance * unloadDistance;

        var keysToRemove = new List<Vector3Int>();
        foreach (var key in _chunks.Keys)
        {
            int dx = key.X - playerChunk.X;
            int dz = key.Z - playerChunk.Z;
            if (dx * dx + dz * dz > unloadDistSq)
            {
                keysToRemove.Add(key);
            }
        }

        foreach (var key in keysToRemove)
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
        var coord = chunk.ChunkCoord;
        Chunk? xp = GetChunk(coord + Vector3Int.UnitX);
        Chunk? xn = GetChunk(coord - Vector3Int.UnitX);
        Chunk? yp = GetChunk(coord + Vector3Int.UnitY);
        Chunk? yn = GetChunk(coord - Vector3Int.UnitY);
        Chunk? zp = GetChunk(coord + Vector3Int.UnitZ);
        Chunk? zn = GetChunk(coord - Vector3Int.UnitZ);

        return ChunkMesher.GenerateMesh(chunk, xp, xn, yp, yn, zp, zn);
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
        _running = false;
        _meshSignal.Set();
        _genSignal.Set();
        _meshThread.Join(TimeSpan.FromSeconds(2));
        _genThread.Join(TimeSpan.FromSeconds(2));
        _meshSignal.Dispose();
        _genSignal.Dispose();
    }

    public bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, out Vector3Int hitBlock, out Vector3Int hitNormal)
    {
        hitBlock = Vector3Int.Zero;
        hitNormal = Vector3Int.Zero;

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

        while (distance < maxDistance)
        {
            if (GetBlock(x, y, z) != BlockId.Air)
            {
                hitBlock = new Vector3Int(x, y, z);
                return true;
            }

            if (tMaxX < tMaxY)
            {
                if (tMaxX < tMaxZ)
                {
                    x += stepX;
                    distance = tMaxX;
                    tMaxX += tDeltaX;
                    hitNormal = new Vector3Int(-stepX, 0, 0);
                }
                else
                {
                    z += stepZ;
                    distance = tMaxZ;
                    tMaxZ += tDeltaZ;
                    hitNormal = new Vector3Int(0, 0, -stepZ);
                }
            }
            else
            {
                if (tMaxY < tMaxZ)
                {
                    y += stepY;
                    distance = tMaxY;
                    tMaxY += tDeltaY;
                    hitNormal = new Vector3Int(0, -stepY, 0);
                }
                else
                {
                    z += stepZ;
                    distance = tMaxZ;
                    tMaxZ += tDeltaZ;
                    hitNormal = new Vector3Int(0, 0, -stepZ);
                }
            }
        }

        return false;
    }
}
