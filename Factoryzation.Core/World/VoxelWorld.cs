using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Diagnostics;
using Factoryzation.Core.Engine;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.World;

public class VoxelWorld : IDisposable
{
    public const int ChunkSize = Chunk.Size;

    // Мир заполнен блоками только от y=0 вверх (поверхность ~8..72,
    // деревья до ~87). Ниже этой границы чанки пустые — их не генерируем.
    // Один чанк запаса вниз, чтобы дно мира корректно отрисовывалось.
    public const int MinChunkY = -2;
    public const int MaxChunkY = 3;

    private readonly ConcurrentDictionary<Vector3Int, Chunk> _chunks = new();
    private readonly HashSet<Vector3Int> _meshQueueSet = new();
    // Чанки, помеченные dirty, но не попавшие в очередь мешей из-за
    // backpressure-лимита. Доставляются RequeueDirtyChunks без полного
    // перебора _chunks каждый кадр.
    private readonly HashSet<Vector3Int> _dirtyPending = new();
    private readonly HashSet<Vector3Int> _genQueueSet = new();
    private readonly HashSet<(int X, int Y, int Z)> _exposedLogTops = new();
    private readonly object _exposedLogTopsLock = new();

    private readonly WorldGenerator _generator;
    private readonly TreeGrowthManager _treeGrowth;
    private readonly BlockUpdateManager _blockUpdates;
    private readonly object _meshLock = new();
    private readonly Dictionary<Vector3Int, ChunkMeshData> _chunkMeshes = new();

    private readonly Thread[] _meshThreads;
    private readonly Channel<Chunk> _meshChannel = Channel.CreateUnbounded<Chunk>();
    private readonly Thread[] _genThreads;
    private readonly Channel<Vector3Int> _genChannel = Channel.CreateUnbounded<Vector3Int>();
    private readonly CancellationTokenSource _cts = new();
    private volatile bool _meshesUpdated;
    private readonly ConcurrentQueue<(Vector3Int Coord, ChunkMeshData Mesh)> _updatedMeshes = new();
    private readonly Profiler? _profiler;

    public int RenderDistance
    {
        get => _renderDistance;
        set
        {
            if (_renderDistance != value)
            {
                _renderDistance = value;
                _ringCache = null;
                _ringCacheMaxR = -1;
                _fullyLoadedR = -1;
            }
        }
    }
    private int _renderDistance = 8;
    public int LoadedChunkCount => _chunks.Count;

    public int PendingGenCount
    {
        get
        {
            int inSet;
            int inChannel;
            int inChunksCount;
            string? sample = null;
            lock (_genQueueSet)
            {
                inSet = _genQueueSet.Count;
                // Split pending into two groups to pinpoint the stall:
                //  - NOT in _chunks -> worker never picked it up (channel bug?)
                //  - already in _chunks -> worker read it but failed to remove from set
                int taken = 0, takenIn = 0;
                var sbOut = new System.Text.StringBuilder();
                var sbIn = new System.Text.StringBuilder();
                foreach (var c in _genQueueSet)
                {
                    bool inChunks = _chunks.ContainsKey(c);
                    if (!inChunks && taken < 8)
                    {
                        sbOut.Append($"({c.X},{c.Y},{c.Z}) ");
                        taken++;
                    }
                    else if (inChunks && takenIn < 8)
                    {
                        sbIn.Append($"({c.X},{c.Y},{c.Z}) ");
                        takenIn++;
                    }
                }
                sample = "NOT-in-_chunks: " + (taken == 0 ? "(none)" : sbOut.ToString())
                      + " | ALREADY-in-_chunks: " + (takenIn == 0 ? "(none)" : sbIn.ToString());
            }
            inChunksCount = _chunks.Count;
            try { inChannel = _genChannel.Reader.Count; }
            catch { inChannel = -1; }
            _profiler?.SetGenQueueStats(inSet, inChannel, sample, inChunksCount);
            return inSet;
        }
    }

    public int PendingMeshCount
    {
        get
        {
            lock (_meshQueueSet) return _meshQueueSet.Count;
        }
    }

    public int SimulationDistance { get; set; } = 8;

    public int MaxLodLevel { get; set; } = 2;

    private readonly Dictionary<Vector3Int, int> _chunkLod = new();

    private Vector3Int _genCursorCenter;

    // Кэш геометрии колец: для каждого радиуса r — список (ox,oz) внутри
    // RenderDistance. Строится один раз при изменении RenderDistance, чтобы
    // UpdateChunksAroundPlayer не пересчитывал SquareRingCoord каждый кадр.
    private List<(int ox, int oz)>[]? _ringCache;
    private int _ringCacheMaxR = -1;
    // Радиус, до которого все кольца уже полностью загружены (их можно
    // пропускать каждый кадр без перепроверки).
    private int _fullyLoadedR = -1;

    private int LodForDistance(int distSq)
    {
        int sim = SimulationDistance;
        int simSq = sim * sim;
        if (distSq <= simSq) return 0;
        int render = RenderDistance;
        int d = distSq - simSq;
        int span = render * render - simSq;
        if (span <= 0) return 0;
        if (d <= span / 2) return 1;
        return 2;
    }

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

    public VoxelWorld(WorldGeneratorSettings settings, Profiler? profiler = null)
    {
        _profiler = profiler;
        _generator = new WorldGenerator(settings);
        _treeGrowth = new TreeGrowthManager(settings.Seed);
        _blockUpdates = new BlockUpdateManager();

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

        int genThreadCount = System.Math.Max(2, System.Math.Min(System.Environment.ProcessorCount, 8));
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
                        var sw = Stopwatch.StartNew();
                        var mesh = GenerateChunkMesh(chunk);
                        sw.Stop();
                        _profiler?.AddBackground("Mesh", sw.Elapsed.TotalMilliseconds);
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

                    // If another path (GetOrCreateChunk for a spawn column,
                    // SetBlock, etc.) already generated this coord while it
                    // was still buffered, just drop it. Skipping this let
                    // the coord linger in _genQueueSet forever.
                    if (_chunks.ContainsKey(coord))
                        continue;

                    if (!_chunks.ContainsKey(coord))
                    {
                        try
                        {
                            var sw = Stopwatch.StartNew();
                            var chunk = _generator.GenerateChunk(coord);
                            sw.Stop();
                            _profiler?.AddBackground("Gen", sw.Elapsed.TotalMilliseconds);
                            _profiler?.AddGenTotal();
                            _chunks[coord] = chunk;
                            lock (_chunkLod)
                            {
                                _chunkLod.TryAdd(coord, 0);
                            }
                            GrowWorldTrees(chunk, coord);
                            EnqueueMesh(chunk);
                            // Помечаем уже загруженных соседей dirty, чтобы они
                            // перестроили грани на границе: иначе на стыке чанков
                            // остаются лишние грани (сосед при мешинге этого чанка
                            // ещё не был сгенерирован и вернул Air).
                            for (int i = 0; i < NeighborOffsets.Length; i++)
                            {
                                var neighbor = coord + NeighborOffsets[i];
                                if (_chunks.TryGetValue(neighbor, out var nChunk))
                                {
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

    // Мягкий backpressure для очереди мешей: при сильном превышении
    // лимита чанк не ставится в канал повторно, но Chunk.IsDirty
    // сохраняется. Перекачка пропущенных (RequeueDirtyChunks) вызывается
    // из UpdateChunksAroundPlayer каждый кадр и доставляет их, когда
    // очередь спадает ниже лимита. Так pending mesh не растёт до тысяч.
    private const int MeshQueueLimit = 1024;

    private void EnqueueMesh(Chunk chunk)
    {
        // Лимит защищает только размер _meshQueueSet (дедуп-множества),
        // но НЕ должен блокировать запись в канал: иначе чанк оказывается
        // в множестве, но не в канале, и меш-воркер его никогда не заберёт
        // ("призрачный" pending, из-за которого Thread.Mesh простаивает, а
        // миры перестают появляться). Поэтому при превышении лимита чанк
        // НЕ добавляем в множество, а кладём в _dirtyPending — он остаётся
        // dirty и будет доставлен RequeueDirtyChunks, когда очередь спадёт.
        bool added;
        lock (_meshQueueSet)
        {
            if (_meshQueueSet.Count >= MeshQueueLimit)
            {
                lock (_dirtyPending) _dirtyPending.Add(chunk.ChunkCoord);
                return;
            }
            added = _meshQueueSet.Add(chunk.ChunkCoord);
        }
        if (added)
            _meshChannel.Writer.TryWrite(chunk);
    }

    private void RequeueDirtyChunks()
    {
        int queuedMeshCount;
        lock (_meshQueueSet) queuedMeshCount = _meshQueueSet.Count;
        if (queuedMeshCount >= MeshQueueLimit) return;

        // Доставляем только пропущенные из-за backpressure dirty-чанки,
        // без полного перебора _chunks каждый кадр (O(1) по числу
        // пропущенных вместо O(всех загруженных чанков)).
        List<Vector3Int>? toRequeue = null;
        lock (_dirtyPending)
        {
            if (_dirtyPending.Count > 0)
                toRequeue = new List<Vector3Int>(_dirtyPending);
        }
        if (toRequeue == null) return;

        foreach (var coord in toRequeue)
        {
            lock (_meshQueueSet) queuedMeshCount = _meshQueueSet.Count;
            if (queuedMeshCount >= MeshQueueLimit) break;

            Chunk? chunk = null;
            if (!_chunks.TryGetValue(coord, out chunk) || !chunk.IsDirty)
            {
                lock (_dirtyPending) _dirtyPending.Remove(coord);
                continue;
            }
            bool added;
            lock (_meshQueueSet)
            {
                added = _meshQueueSet.Add(coord);
            }
            if (added)
            {
                lock (_dirtyPending) _dirtyPending.Remove(coord);
                _meshChannel.Writer.TryWrite(chunk);
            }
        }
    }

    public void UpdateChunksAroundPlayer(Vector3 playerPos)
        => UpdateChunksAroundPlayer(playerPos, Vector3.Zero);

    public void UpdateChunksAroundPlayer(Vector3 playerPos, Vector3 lookDir)
    {
        Vector3Int playerChunk = playerPos.ToChunkCoords(ChunkSize);

        bool movedChunk = _genCursorCenter != playerChunk;
        if (movedChunk)
        {
            _genCursorCenter = playerChunk;
            // Смена чанка может изменить набор валидных колец (радиус
            // ограничен RenderDistance), поэтому сбрасываем кэш признака
            // "кольцо уже загружено", чтобы оно перепроверилось.
            _fullyLoadedR = -1;
        }

        Vector2 lookFlat = new Vector2(lookDir.X, lookDir.Z);
        float lookLen = lookFlat.Length();
        if (lookLen > 1e-4f) lookFlat /= lookLen;
        bool hasLook = lookLen > 1e-4f;

        // Backpressure: ставим в очередь генерации, пока в ней не больше лимита.
        // Лимит подобран так, чтобы рабочие потоки не простаивали, но очередь
        // (и потребление памяти) не росла бесконечно.
        int genQueueLimit = 512;

        // Когда все кольца вокруг уже загружены (movedChunk сбрасывает этот
        // флаг при смене чанка) и игрок не перемещался — НЕ запускаем генерацию
        // вообще. Без этого UpdateChunksAroundPlayer каждый кадр доливал бы
        // координаты, пока очередь не заполнится, создавая бесконечную
        // "догонялку": gen-воркеры крутятся на пределе (2.5+ ядра) вечно,
        // хотя вокруг всё уже сгенерировано. Это и было причиной 80% CPU.
        if (!movedChunk && _fullyLoadedR >= RenderDistance)
        {
            // Всё ещё доставляем пропущенные из-за backpressure грязные чанки,
            // но новую генерацию не инициируем.
            RequeueDirtyChunks();
            return;
        }

        // Чанки вокруг игрока генерируются равномерно (без "пустого сектора"
        // позади): ближайшие к взгляду получают лишь небольшой бонус
        // приоритета, но не исключаются. Проход по возрастанию радиуса.
        int maxR = RenderDistance;
        EnsureRingCache(maxR);
        // Буфер приоритетного кольца переиспользуется между радиусами, чтобы
        // не делать stackalloc внутри цикла (CA2014).
        Span<(int ox, int oz, float pri)> ring = stackalloc (int, int, float)[8 * RenderDistance];
        for (int r = 1; r <= maxR; r++)
        {
            var ringCoords = _ringCache[r];
            int coordsCount = ringCoords.Count;
            if (coordsCount == 0) continue;

            // Если всё кольцо уже загружено, пропускаем построение/сортировку
            // ring и вызовы ProcessChunkColumn целиком — это убирает почти всю
            // работу UpdateChunksAroundPlayer, когда мир вокруг загружен.
            if (r <= _fullyLoadedR)
            {
                // Всё кольцо уже загружено: помечаем следующее как загруженное,
                // чтобы цепочка _fullyLoadedR росла даже если очередь заполнена
                // и мы прервёмся по лимиту ниже (раньше здесь стоял break, из-за
                // которого внешние кольца никогда не помечались и генерация
                // циклилась бесконечно).
                if (r == _fullyLoadedR + 1)
                    _fullyLoadedR = r;
                continue;
            }

            int ringEntryCount = 0;
            for (int i = 0; i < coordsCount; i++)
            {
                var rc = ringCoords[i];
                float lookBonus = hasLook ? (rc.ox * lookFlat.X + rc.oz * lookFlat.Y) * 0.5f : 0f;
                float pri = -r + lookBonus;
                ring[ringEntryCount++] = (rc.ox, rc.oz, pri);
            }
            // Сортировка по убыванию приоритета (ближайшие/перед взглядом — первые).
            ring.Slice(0, ringEntryCount).Sort(RingPriorityComparer.Instance);
            // Важно: кольцо обрабатывается ЦЕЛИКОМ (все направления радиуса r),
            // иначе при заполнении очереди в неё попадут только чанки из начала
            // отсортированного списка (перед взглядом), а позади образуется
            // стабильная "дыра", которая никогда не сгенерируется.
            bool ringTouched = false;
            for (int i = 0; i < ringEntryCount; i++)
            {
                var ringEntry = ring[i];
                if (ProcessChunkColumn(playerChunk, ringEntry.ox, ringEntry.oz))
                    ringTouched = true;
            }

            // Если кольцо целиком уже было загружено (ни одного нового
            // чанка не добавлено), запоминаем, что все кольца <= r загружены.
            if (!ringTouched && r == _fullyLoadedR + 1)
                _fullyLoadedR = r;

            // Лимит проверяем ПОСЛЕ полного кольца: так все направления радиуса r
            // попадают в очередь, и позади не образуется стабильная "дыра".
            // Break здесь НЕ мешает пометке _fullyLoadedR выше, т.к. она уже
            // выполнена для этого и всех внутренних колец.
            int queued;
            lock (_genQueueSet) queued = _genQueueSet.Count;
            if (queued >= genQueueLimit) break;
        }

        // LOD и выгрузка зависят только от позиции чанка игрока, поэтому их
        // достаточно пересчитывать только при смене чанка, а не каждый кадр.
        if (movedChunk)
        {
            UpdateChunkLod(playerChunk);
            UnloadDistantChunks(playerChunk);
        }

        // Доставляем чанки, пропущенные из-за backpressure очереди мешей.
        RequeueDirtyChunks();
    }

    private static (int, int) SquareRingCoord(int r, int i)
    {
        int side = i / (2 * r);
        int k = i % (2 * r);
        return side switch
        {
            0 => (k - r, -r),
            1 => (r, k - r),
            2 => (r - k, r),
            _ => (-r, r - k)
        };
    }

    private sealed class RingPriorityComparer : IComparer<(int ox, int oz, float pri)>
    {
        public static readonly RingPriorityComparer Instance = new();
        public int Compare((int ox, int oz, float pri) a, (int ox, int oz, float pri) b)
            => b.pri.CompareTo(a.pri);
    }

    private bool ProcessChunkColumn(Vector3Int playerChunk, int ox, int oz)
    {
        int minY = System.Math.Max(MinChunkY, playerChunk.Y - 2);
        int maxY = System.Math.Min(MaxChunkY, playerChunk.Y + 2);
        bool addedAny = false;
        for (int y = minY; y <= maxY; y++)
        {
            var coord = new Vector3Int(playerChunk.X + ox, playerChunk.Y + y, playerChunk.Z + oz);
            if (!_chunks.ContainsKey(coord))
            {
                EnqueueGeneration(coord);
                addedAny = true;
            }
        }
        return addedAny;
    }

    /// <summary>
    /// Синхронно генерирует ту же вертикальную колонну чанков, что
    /// ProcessChunkColumn для данного базового чанка (тот же диапазон Y:
    /// MinChunkY..MaxChunkY, с ограничением ±2 от playerChunk.Y). Используется
    /// спавном, чтобы столбик игрока генерировался тем же методом/набором
    /// чанков, что и остальной мир (иначе он визуально отличался бы).
    /// </summary>
    public void GenerateColumnSync(Vector3Int baseCoord)
    {
        int minY = System.Math.Max(MinChunkY, baseCoord.Y - 2);
        int maxY = System.Math.Min(MaxChunkY, baseCoord.Y + 2);
        for (int y = minY; y <= maxY; y++)
        {
            GetOrCreateChunk(new Vector3Int(baseCoord.X, y, baseCoord.Z));
        }
    }

    private void EnsureRingCache(int maxR)
    {
        if (_ringCache != null && _ringCacheMaxR == maxR) return;
        _ringCache = new List<(int ox, int oz)>[maxR + 1];
        int r2 = maxR * maxR;
        for (int r = 0; r <= maxR; r++)
        {
            var ringCoords = new List<(int ox, int oz)>();
            int circumference = 8 * r;
            for (int i = 0; i < circumference; i++)
            {
                var (ox, oz) = SquareRingCoord(r, i);
                if (ox * ox + oz * oz > r2) continue;
                ringCoords.Add((ox, oz));
            }
            _ringCache[r] = ringCoords;
        }
        _ringCacheMaxR = maxR;
    }

    private void UpdateChunkLod(Vector3Int playerChunk)
    {
        int minY = System.Math.Max(MinChunkY, playerChunk.Y - 2);
        int maxY = System.Math.Min(MaxChunkY, playerChunk.Y + 2);
        for (int x = -RenderDistance; x <= RenderDistance; x++)
        for (int y = minY; y <= maxY; y++)
        for (int z = -RenderDistance; z <= RenderDistance; z++)
        {
            if (x * x + z * z > RenderDistance * RenderDistance) continue;

            var coord = new Vector3Int(playerChunk.X + x, playerChunk.Y + y, playerChunk.Z + z);
            if (!_chunks.ContainsKey(coord)) continue;

            int distSq = x * x + z * z;
            int desiredLod = LodForDistance(distSq);
            if (desiredLod > MaxLodLevel) desiredLod = MaxLodLevel;

            int currentLod;
            lock (_chunkLod)
            {
                _chunkLod.TryGetValue(coord, out currentLod);
            }

            if (currentLod != desiredLod)
            {
                lock (_chunkLod)
                {
                    _chunkLod[coord] = desiredLod;
                }
                if (_chunks.TryGetValue(coord, out var existing))
                {
                    existing.IsDirty = true;
                    EnqueueMesh(existing);
                }
            }
        }
    }

    private void EnqueueGeneration(Vector3Int coord)
    {
        // Guard against a coord that is ALREADY generated (e.g. created
        // synchronously by GetOrCreateChunk for a spawn column). Without
        // this, ProcessChunkColumn can re-offer such a coord every frame
        // for the far ring, and the worker drops it in the "already
        // loaded" branch -> it never leaves the dedup set -> pending gen
        // never drains -> infinite gen spin at 2.5+ cores.
        if (_chunks.ContainsKey(coord))
            return;
        bool added;
        lock (_genQueueSet)
        {
            added = _genQueueSet.Add(coord);
        }
        if (added)
        {
            _profiler?.AddGenEnqueue();
            _genChannel.Writer.TryWrite(coord);
        }
    }

    private static readonly Vector3Int[] NeighborOffsets =
    [
        new(1, 0, 0), new(-1, 0, 0),
        new(0, 1, 0), new(0, -1, 0),
        new(0, 0, 1), new(0, 0, -1)
    ];

    private void RemeshNeighbors(Vector3Int coord)
    {
        // Соседи, которым нужен ремеш, помечаются dirty и ставятся в
        // очередь через EnqueueMesh (с единым лимитом/дедупом).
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
                continue;
            }

            // Выгружаем чанки вне вертикальных границ мира (под "дном" или
            // выше максимальной высоты) — они пустые и не нужны.
            if (key.Y < MinChunkY || key.Y > MaxChunkY)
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
                        lock (_dirtyPending)
                        {
                            _dirtyPending.Remove(key);
                        }
                        lock (_genQueueSet)
                        {
                            _genQueueSet.Remove(key);
                        }
                        lock (_chunkLod)
                        {
                            _chunkLod.Remove(key);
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
        int lod = GetLod(chunk.ChunkCoord);
        int ox = (int)chunk.WorldOrigin.X;
        int oy = (int)chunk.WorldOrigin.Y;
        int oz = (int)chunk.WorldOrigin.Z;
        // Быстрый резолвер: локальные соседи чанка берутся из массива
        // вокселей напрямую (O(1), без ConcurrentDictionary), межчанковые
        // границы — через GetBlock. Снижает нагрузку мешера в разы.
        BlockId LocalGet(int wx, int wy, int wz)
        {
            int lx = wx - ox, ly = wy - oy, lz = wz - oz;
            if ((uint)lx < Chunk.Size && (uint)ly < Chunk.Size && (uint)lz < Chunk.Size)
                return chunk.GetVoxel(lx, ly, lz);
            return GetBlock(wx, wy, wz);
        }
        return ChunkMesher.GenerateMesh(chunk, LocalGet, snapshot, lod);
    }

    private int GetLod(Vector3Int coord)
    {
        lock (_chunkLod)
        {
            return _chunkLod.TryGetValue(coord, out int lod) ? lod : 0;
        }
    }

    public bool ConsumeUpdatedMeshes(List<(Vector3Int Coord, ChunkMeshData Mesh)> output)
    {
        output.Clear();
        while (_updatedMeshes.TryDequeue(out var updatedMesh))
        {
            output.Add(updatedMesh);
        }
        return output.Count > 0;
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

    public ICollection<Chunk> GetLoadedChunks() => _chunks.Values;

    public void UpdateBlockUpdates(float deltaTime, Vector3 playerPos)
    {
        _blockUpdates.Update(deltaTime, this, playerPos, SimulationDistance);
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
            if (blockId != BlockId.Air && !BlockClassifier.IsFluid(blockId))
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
