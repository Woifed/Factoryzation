using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Diagnostics;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
using Factoryzation.Engine;
using Factoryzation.Game.Content;
using Factoryzation.Common.Math;
namespace Factoryzation.Game.World;

public partial class VoxelWorld : IDisposable
{


    // На клиенте мультиплеера (_generator == null) gen-воркеры не нужны:
    // нечего генерировать. Меш-воркеры всё равно стартуют — они обслуживают
    // серверные чанки и LOD-экстраполяции.
    private Thread[] BuildGenThreads()
    {
        if (_generator == null) return [];
        int genThreadCount = System.Math.Max(2, System.Math.Min(System.Environment.ProcessorCount, 8));
        var threads = new Thread[genThreadCount];
        for (int i = 0; i < genThreadCount; i++)
        {
            int idx = i;
            threads[i] = new Thread(() => GenWorkerLoop().GetAwaiter().GetResult())
            {
                IsBackground = true,
                Name = $"ChunkGenWorker{idx}"
            };
            threads[i].Start();
        }
        return threads;
    }

    private async Task GenWorkerLoop()
    {
        var reader = _genChannel.Reader;
        try
        {
            while (await reader.WaitToReadAsync(_cts.Token))
            {
                bool didWork = false;
                while (reader.TryRead(out var item))
                {
                    var coord = item.Coord;
                    int lodLevel = item.LodLevel;

                    lock (_genQueueSet)
                    {
                        _genQueueSet.Remove(coord);
                    }

                    bool isLodUpgrade = _pendingLodZero.ContainsKey(coord);
                    bool existsInChunks = _chunks.ContainsKey(coord);

                    if (existsInChunks && !isLodUpgrade)
                        continue;

                    if (!existsInChunks || isLodUpgrade)
                    {
                        try
                        {
                            var sw = Stopwatch.StartNew();
                            Chunk chunk;
                            List<(int x, int y, int z)>? saplings = null;
                            if (_savedChunkData.TryRemove(coord, out var voxelData))
                            {
                                chunk = new Chunk(coord);
                                chunk.SetVoxelBatch(voxelData);
                            }
                            else if (isLodUpgrade)
                                chunk = _generator!.GenerateChunk(coord, out saplings);
                            else if (lodLevel > 0)
                                chunk = _generator!.GenerateLodChunk(coord, lodLevel, out saplings);
                            else
                                chunk = _generator!.GenerateChunk(coord, out saplings);
                            sw.Stop();
                            _profiler?.AddBackground("Gen", sw.Elapsed.TotalMilliseconds);
                            _profiler?.AddGenTotal();

                            if (isLodUpgrade)
                                _pendingLodZero.TryRemove(coord, out _);

                            _chunks[coord] = chunk;
                            if (isLodUpgrade)
                                _chunkLod.TryRemove(coord, out _);
                            else if (lodLevel > 0)
                                _chunkLod[coord] = lodLevel;
                            else
                                _chunkLod.TryRemove(coord, out _);

                            if (saplings != null && saplings.Count > 0)
                                GrowWorldTrees(chunk, coord, saplings);
                            EnqueueMesh(chunk);

                            // Раньше каждый сгенерированный чанк помечал ВСЕХ 6
                            // соседей dirty — это давало каскад до 1024 dirty за
                            // одну генерацию (см. profiler.log Update.WorldChunks).
                            // Мешер смотрит на соседа только через блоки на грани,
                            // поэтому помечаем лишь тех соседей, у которых эта грань
                            // реально может измениться (в новом чанке есть не-Air
                            // блоки вдоль этой грани ИЛИ чанк вообще пуст —
                            // LOD-апгрейд может полностью сменить профиль грани).
                            bool isEmpty = chunk.IsEmpty;
                            for (int i = 0; i < NeighborOffsets.Length; i++)
                            {
                                var neighbor = coord + NeighborOffsets[i];
                                if (_pendingLodZero.ContainsKey(neighbor)) continue;
                                if (isLodUpgrade)
                                {
                                    if (_chunkLod.TryGetValue(neighbor, out var nLod) && nLod > 0) continue;
                                    if (isEmpty) continue;
                                }
                                else if (!isEmpty && !ChunkHasSolidFace(chunk, i))
                                {
                                    continue;
                                }
                                if (_chunks.TryGetValue(neighbor, out var nChunk))
                                {
                                    if (nChunk.IsDirty) continue;
                                    nChunk.IsDirty = true;
                                    EnqueueMesh(nChunk);
                                }
                            }
                            didWork = true;
                        }
                        catch (Exception ex)
                        {
                            _profiler?.AddGenFailed();
                            Console.Error.WriteLine($"[VoxelWorld] chunk gen failed {coord}: {ex}");
                        }
                    }
                    else
                    {
                        // Already loaded (e.g. requested concurrently). Drop the
                        // duplicate offer so the backpressure counter stays honest.
                        _profiler?.AddGenDuplicate();
                        lock (_genQueueSet)
                        {
                            _genQueueSet.Remove(coord);
                        }
                    }
                }

                if (didWork)
                {
                    _meshesUpdated = true;
                    _lastGenProgressTick = System.Diagnostics.Stopwatch.GetTimestamp();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void GrowWorldTrees(Chunk chunk, Vector3Int coord, List<(int x, int y, int z)>? saplings = null)
    {
        if (saplings != null)
        {
            foreach (var (wx, wy, wz) in saplings)
            {
                int lx = wx - coord.X * ChunkSize;
                int ly = wy - coord.Y * ChunkSize;
                int lz = wz - coord.Z * ChunkSize;
                if (chunk.GetVoxel(lx, ly, lz) == BlockId.Sapling)
                {
                    chunk.SetVoxel(lx, ly, lz, BlockId.Air);
                    _treeGrowth.InstantGrowTree(wx, wy, wz, chunk);
                }
            }
            return;
        }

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

    public void UpdateTreeGrowth(float deltaTime, Vector3 playerPos)
    {
        if (!_treeGrowth.HasPendingGrowth) return;

        bool changed = _treeGrowth.Update(deltaTime, GetBlock, SetBlock, playerPos, SimulationDistance);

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

    // Только хост/одиночная. На клиенте генератор отсутствует — метод вернёт
    // 0 (клиентская точка спавна приходит с сервера через Respawn).
    public int GetSurfaceHeight(int x, int z) => _generator?.GetSurfaceHeight(x, z) ?? 0;

    // Генерирует до count чанков (колонки X/Z по квадрату вокруг centerChunk,
    // все Y в [MinChunkY..MaxChunkY]) в собственном пуле потоков — параллельно
    // с обычной стриминг-генерацией, не забивая её канал. Чанки, которые мир
    // уже держит загруженными (или ждёт апгрейда LOD), пропускаются.
    // Безопасно вызывать с главного потока; повторный вызов во время работы
    // игнорируется. Останавливается через StopPregeneration().
    public void StartPregeneration(int count, Vector3Int centerChunk)
    {
        if (IsPregenerating) return;

        var coords = new List<Vector3Int>(System.Math.Min(count * 6, 1 << 20));
        for (int r = 0; coords.Count < count && r <= 2048; r++)
        {
            if (r == 0)
            {
                CollectPregenColumn(coords, centerChunk, 0, 0, count);
                continue;
            }
            // Квадратное кольцо радиуса r: чанки генерируются от центра наружу.
            for (int x = -r; x <= r && coords.Count < count; x++)
                CollectPregenColumn(coords, centerChunk, x, -r, count);
            for (int z = -r + 1; z <= r && coords.Count < count; z++)
                CollectPregenColumn(coords, centerChunk, r, z, count);
            for (int x = r - 1; x >= -r && coords.Count < count; x--)
                CollectPregenColumn(coords, centerChunk, x, r, count);
            for (int z = r - 1; z >= -r + 1 && coords.Count < count; z--)
                CollectPregenColumn(coords, centerChunk, -r, z, count);
        }

        if (coords.Count == 0) return;

        _pregenCts?.Dispose();
        _pregenCts = new CancellationTokenSource();
        var token = _pregenCts.Token;
        _pregenTotal = coords.Count;
        _pregenDone = 0;

        _pregenTask = Task.Run(() =>
        {
            var po = new ParallelOptions
            {
                MaxDegreeOfParallelism = _genThreads.Length,
                CancellationToken = token
            };
            try
            {
                Parallel.ForEach(coords, po, coord =>
                {
                    PregenerateSingleChunk(coord);
                    Interlocked.Increment(ref _pregenDone);
                });
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    public void StopPregeneration() => _pregenCts?.Cancel();

    /// <summary>
    /// Синхронно генерирует чанки вокруг указанной позиции (в блоках).
    /// Только хост/одиночная — на клиенте генератора нет, вызов no-op.
    /// Используется перед спавном игрока, чтобы GetBlock возвращал
    /// реальные блоки, а не Air из-за незагруженных чанков.
    /// Радиус задаётся в чанках (по умолчанию 2 — достаточно для спавна).
    /// </summary>
    public void PreloadChunksAround(int blockX, int blockZ, int chunkRadius = 2)
    {
        if (_generator == null) return;
        int cx = (int)MathF.Floor((float)blockX / ChunkSize);
        int cz = (int)MathF.Floor((float)blockZ / ChunkSize);

        for (int ox = -chunkRadius; ox <= chunkRadius; ox++)
        for (int oz = -chunkRadius; oz <= chunkRadius; oz++)
        {
            int coordX = cx + ox;
            int coordZ = cz + oz;
            for (int y = MinChunkY; y <= MaxChunkY; y++)
            {
                var coord = new Vector3Int(coordX, y, coordZ);
                if (_chunks.ContainsKey(coord)) continue;
                if (_pendingLodZero.ContainsKey(coord)) continue;

                try
                {
                    Chunk chunk;
                    List<(int x, int y, int z)>? saplings = null;
                    if (_savedChunkData.TryRemove(coord, out var voxelData))
                    {
                        chunk = new Chunk(coord);
                        chunk.SetVoxelBatch(voxelData);
                    }
                    else
                    {
                        chunk = _generator!.GenerateChunk(coord, out saplings);
                    }

                    _chunks[coord] = chunk;
                    _chunkLod.TryRemove(coord, out _);
                    if (saplings != null && saplings.Count > 0)
                        GrowWorldTrees(chunk, coord, saplings);
                    EnqueueMesh(chunk);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[VoxelWorld] Preload failed {coord}: {ex}");
                }
            }
        }
    }

    private void CollectPregenColumn(List<Vector3Int> coords, Vector3Int center, int ox, int oz, int limit)
    {
        for (int y = MinChunkY; y <= MaxChunkY && coords.Count < limit; y++)
        {
            var coord = new Vector3Int(center.X + ox, y, center.Z + oz);
            if (_chunks.ContainsKey(coord)) continue;
            if (_pendingLodZero.ContainsKey(coord)) continue;
            coords.Add(coord);
        }
    }

    // Зеркало логики gen-воркера (GenerateChunk + деревья + регистрация), но
    // без канала: предгенерация имеет свой приоритетный поток-пул.
    private void PregenerateSingleChunk(Vector3Int coord)
    {
        if (_pendingLodZero.ContainsKey(coord)) return;
        if (_chunks.ContainsKey(coord)) return;

        try
        {
            Chunk chunk;
            List<(int x, int y, int z)>? saplings = null;
            if (_savedChunkData.TryRemove(coord, out var voxelData))
            {
                chunk = new Chunk(coord);
                chunk.SetVoxelBatch(voxelData);
            }
            else
            {
                chunk = _generator!.GenerateChunk(coord, out saplings);
            }

            _chunks[coord] = chunk;
            _chunkLod.TryRemove(coord, out _);
            if (saplings != null && saplings.Count > 0)
                GrowWorldTrees(chunk, coord, saplings);
            EnqueueMesh(chunk);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[VoxelWorld] pregen failed {coord}: {ex}");
        }
    }
}
