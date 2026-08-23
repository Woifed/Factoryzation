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

public class VoxelWorld : IDisposable
{
    public const int ChunkSize = Chunk.Size;

    // Мир заполнен блоками только от y=0 вверх (поверхность ~8..72,
    // деревья до ~87). Ниже этой границы чанки пустые — их не генерируем.
    // Один чанк запаса вниз, чтобы дно мира корректно отрисовывалось.
    public const int MinChunkY = -2;
    public const int MaxChunkY = 3;

    private readonly ConcurrentDictionary<Vector3Int, Chunk> _chunks = new();
    private readonly ConcurrentDictionary<Vector3Int, uint[]> _savedChunkData = new();
    private readonly HashSet<Vector3Int> _meshQueueSet = new();
    // Чанки, помеченные dirty, но не попавшие в очередь мешей из-за
    // backpressure-лимита. Доставляются RequeueDirtyChunks без полного
    // перебора _chunks каждый кадр.
    private readonly HashSet<Vector3Int> _dirtyPending = new();
    private readonly HashSet<Vector3Int> _genQueueSet = new();
    private readonly HashSet<(int X, int Y, int Z)> _exposedLogTops = new();
    private readonly object _exposedLogTopsLock = new();

    // Клиент мультиплеера вообще не имеет генератора: он не знает seed и не
    // умеет самостоятельно генерировать ландшафт. Все его чанки приходят с
    // сервера (ApplyServerChunk) или строятся из уже присланных данных
    // (LOD-экстраполяция из соседей).
    private WorldGenerator? _generator;
    private readonly TreeGrowthManager _treeGrowth;
    private readonly BlockUpdateManager _blockUpdates;
    private readonly object _meshLock = new();
    private readonly Dictionary<Vector3Int, ChunkMeshData> _chunkMeshes = new();

    private Thread[] _meshThreads = [];
    private readonly Channel<Chunk> _meshChannel = Channel.CreateUnbounded<Chunk>();
    private Thread[] _genThreads = [];
    private readonly Channel<(Vector3Int Coord, int LodLevel)> _genChannel = Channel.CreateUnbounded<(Vector3Int, int)>();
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

    // Диагностика PendingGenCount — раньше геттер делал O(N) итерацию по
    // _genQueueSet + _chunks.ContainsKey каждый раз при чтении
    // (например, из profiler). Считаем sample лениво — только когда очередь
    // реально не пуста, а профайлер хочет SetGenQueueStats.
    public int PendingGenCount
    {
        get
        {
            int inSet;
            lock (_genQueueSet)
            {
                inSet = _genQueueSet.Count;
            }
            if (inSet == 0)
            {
                _profiler?.SetGenQueueStats(0, TryGetGenChannelCount(), null, _chunks.Count);
                return 0;
            }
            int inChannel;
            int inChunksCount;
            string sample;
            lock (_genQueueSet)
            {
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
            inChannel = TryGetGenChannelCount();
            _profiler?.SetGenQueueStats(inSet, inChannel, sample, inChunksCount);
            return inSet;
        }
    }

    private int TryGetGenChannelCount()
    {
        try { return _genChannel.Reader.Count; }
        catch { return -1; }
    }

    public int PendingMeshCount
    {
        get
        {
            lock (_meshQueueSet) return _meshQueueSet.Count;
        }
    }

    // Сколько мешей ещё не забрано рендером из _updatedMeshes (backlog,
    // который ConsumeUpdatedMeshes не успел выкачать из-за лимита за кадр).
    public int PendingUploadCount => _updatedMeshes.Count;

    private int _simulationDistance = 8;
    public int SimulationDistance
    {
        get => _simulationDistance;
        set
        {
            if (_simulationDistance != value)
            {
                _simulationDistance = value;
                _fullyLoadedR = -1;
                _forceLodRecalc = true;
            }
        }
    }

    public int MaxLodLevel { get; set; } = 2;

    private int _lodDistance = 6;
    public int LodDistance
    {
        get => _lodDistance;
        set
        {
            if (_lodDistance != value)
            {
                _lodDistance = value;
                _fullyLoadedR = -1;
                _forceLodRecalc = true;
            }
        }
    }

    private bool _forceLodRecalc;
    // Одиночный проход UpdateChunkLod после полного исчерпания очереди
    // LodUpgrade; защищает от O(r^2) пересчёта каждый кадр, когда вокруг всё
    // уже загружено и обновлений не осталось.
    private bool _lodUpgradeDrainFrame;
    // Метка последней активности gen-очереди (только хост/одиночная).
    private long _lastGenProgressTick = System.Diagnostics.Stopwatch.GetTimestamp();

    /// <summary>
    /// true на клиенте мультиплеера: мир НЕ генерируется локально (генератора
    /// вообще нет), чанки приходят только от сервера; дальние LOD-чанки —
    /// экстраполяция из уже загруженных данных, а не из seed. В одиночной
    /// игре и на хосте false. Выставляется только через Game.StartGame.
    /// </summary>
    public bool IsClientAuthoritative { get; private set; }

    // Клиентская "мягкая" дистанция видимости: если пользователь поставил
    // SimulationDistance больше, чем шлёт сервер, клиент использует серверное
    // направление для локального меш-стриминга, пока сервер заполняет
    // полную область согласно СВОЕЙ настройке.
    private int _serverSimulationDistance = -1;
    public int ServerSimulationDistance
    {
        get => _serverSimulationDistance;
        set
        {
            if (_serverSimulationDistance != value)
            {
                _serverSimulationDistance = value;
                _fullyLoadedR = -1;
                _forceLodRecalc = true;
            }
        }
    }

    // Дистанция, которую мир реально обходит при стриминге чанков. На хосте и
    // в одиночной — просто SimulationDistance. На клиенте — bounded сверху
    // тем, что сервер реально отдаёт (иначе по краям круга клиентского
    // render'а сервер не будет знать, что чанки нужно слать).
    public int EffectiveSimulationDistance
        => IsClientAuthoritative && _serverSimulationDistance > 0
            ? System.Math.Min(SimulationDistance, _serverSimulationDistance)
            : SimulationDistance;

    private readonly ConcurrentDictionary<Vector3Int, int> _chunkLod = new();

    // Чанки, ожидающие апгрейда с LOD > 0 на LOD 0.
    // Старый LOD-чанк остаётся в _chunks и продолжает рендериться,
    // пока генератор не создаст полную версию и не подменит её.
    // ConcurrentDictionary для потокобезопасного доступа из main + gen worker threads.
    private readonly ConcurrentDictionary<Vector3Int, byte> _pendingLodZero = new();
    private const int MaxLodTransitionsPerFrame = 32;

    private Vector3Int _genCursorCenter;

    // Кэш геометрии Евклидова диска: для каждого радиуса r — список (ox,oz)
    // с евклидовым расстоянием от r до r+1. Строится один раз при изменении
    // maxR, чтобы UpdateChunksAroundPlayer не сканировал диск каждый кадр.
    private List<(int ox, int oz)>[]? _ringCache;
    private int _ringCacheMaxR = -1;
    // Радиус, до которого все кольца уже полностью загружены (их можно
    // пропускать каждый кадр без перепроверки).
    private int _fullyLoadedR = -1;

    // Принудительный сброс "всё загружено, можно пропускать" курсоров. Нужен
    // хосту мультиплеера: когда клиент респавнится в новом месте, мир хоста
    // мог ещё не иметь там чанков (его gen-стриминг крутился вокруг старой
    // позиции). Без сброса _fullyLoadedR стриминг считал бы кольца
    // «уже полными» и не стал бы генерировать их в новой точке — клиент
    // проваливался в вечную «чёрную дыру».
    public void ResetStreamingCursors()
    {
        _fullyLoadedR = -1;
        _forceLodRecalc = true;
    }

    private int LodForDistance(int distSq)
    {
        int sim = EffectiveSimulationDistance;
        int simSq = sim * sim;
        if (distSq <= simSq) return 0;
        int total = sim + LodDistance;
        int totalSq = total * total;
        int d = distSq - simSq;
        int span = totalSq - simSq;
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

    /// <summary>Хост / одиночная игра: мир с настоящим генератором.</summary>
    public VoxelWorld(WorldGeneratorSettings settings, Profiler? profiler = null)
    {
        _profiler = profiler;
        _generator = new WorldGenerator(settings);
        _treeGrowth = new TreeGrowthManager(settings.Seed);
        _blockUpdates = new BlockUpdateManager();
        StartThreads();
    }

    // Клиент мультиплеера: мира без генератора (seed неизвестен). Весь
    // ландшафт приходит от сервера (ApplyServerChunk); LOD-экстраполяция
    // строится из уже загруженных чанков, а не из seed.
    private VoxelWorld(Profiler? profiler)
    {
        _profiler = profiler;
        _treeGrowth = new TreeGrowthManager(0);
        _blockUpdates = new BlockUpdateManager();
        StartThreads();
    }

    public static VoxelWorld CreateClientWorld(Profiler? profiler = null)
    {
        var world = new VoxelWorld(profiler);
        world.IsClientAuthoritative = true;
        return world;
    }

    private void StartThreads()
    {
        _meshThreads = BuildMeshThreads();
        _genThreads = BuildGenThreads();
    }

    private Thread[] BuildMeshThreads()
    {
        int meshThreadCount = System.Math.Min(System.Environment.ProcessorCount, 4);
        var threads = new Thread[meshThreadCount];
        for (int i = 0; i < meshThreadCount; i++)
        {
            int idx = i;
            threads[i] = new Thread(() => MeshWorkerLoop().GetAwaiter().GetResult())
            {
                IsBackground = true,
                Name = $"ChunkMeshWorker{idx}"
            };
            threads[i].Start();
        }
        return threads;
    }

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
                                chunk = _generator.GenerateChunk(coord, out saplings);
                            else if (lodLevel > 0)
                                chunk = _generator.GenerateLodChunk(coord, lodLevel, out saplings);
                            else
                                chunk = _generator.GenerateChunk(coord, out saplings);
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

    /// <summary>Клиент мультиплеера: подключает дисковый кэш, в который
    /// будут сбрасываться все полученные от сервера чанки, и из которого
    /// LOD-слоты читаются до того, как рисовать угаданную плоскость.
    /// Вызывается из Game.StartMultiplayer на клиенте. Не потокобезопасно
    /// в момент attach — вызвать до реального сетевого трафика.</summary>
    public void AttachClientChunkCache(ClientChunkDiskCache cache)
    {
        _clientChunkCache = cache;
    }

    /// <summary>Клиент мультиплеера: полный сброс мирового пространства после
    /// ротации обфусцированного offset'а. Все загруженные чанки/меши/очереди
    /// описаны в СТАРЫХ координатах и должны быть выкинуты, иначе рендер будет
    /// рисовать старый мир поверх нового (моргание, двойной ландшафт).</summary>
    public void ClearClientSpace()
    {
        _chunks.Clear();
        lock (_meshLock)
        {
            _chunkMeshes.Clear();
        }
        lock (_meshQueueSet)
        {
            _meshQueueSet.Clear();
        }
        lock (_dirtyPending)
        {
            _dirtyPending.Clear();
        }
        lock (_genQueueSet)
        {
            _genQueueSet.Clear();
        }
        _chunkLod.Clear();
        _expectedServerChunks.Clear();
        _pendingLodZero.Clear();
        _savedChunkData.Clear();
        // Не читаем _updatedMeshes напрямую (это ConcurrentQueue) — просто
        // пометим, что данные изменились, и оставим старые выгрузки «в пустоту».
        _meshesUpdated = true;
        _fullyLoadedR = -1;
        _genCursorCenter = default;
        _ringCache = null;
        _ringCacheMaxR = -1;
        _lodUpgradeDrainFrame = false;
    }

    /// <summary>После ротации offset'а кэш на диске тоже в старых координатах —
    /// он больше не является истиной для текущего пространства и должен быть
    /// очищен, иначе LOD-подъём выдаст мусор из чужого мира.</summary>
    public void InvalidateClientChunkCache()
    {
        _clientChunkCache?.ClearSpace();
    }

    private ClientChunkDiskCache? _clientChunkCache;
    // Разграничитель записи в диск-кэш: ApplyServerChunk выстреливает
    // десятками/сотнями чанков в начале, без регулирования Task.Run на каждую
    // ронял бы пул потоков. Полевой интерлок-флаг делает одну запись за раз.
    private readonly SemaphoreSlim _cacheWriteGate = new(2, 2);

    private void ScheduleCacheWrite(Vector3Int coord, uint[] snapshot)
    {
        if (_clientChunkCache == null) return;
        _cacheWriteGate.Wait();
        Task.Run(() =>
        {
            try { _clientChunkCache?.WriteSync(coord, snapshot); }
            finally { _cacheWriteGate.Release(); }
        });
    }

    /// <summary>Клиент: координата чанка, который пока не получен от сервера,
    /// но нужен стримингом/рендером. Запоминается для LOD-диагонали, чтобы
    /// UpdateChunkLod мог различить «нет данных, потому что пусто» и «ещё не
    /// пришло» (дальние LOD-слоты без чанка мир не пересчитывает в LOD 0).</summary>
    public void MarkChunkExpected(Vector3Int coord) => _expectedServerChunks.TryAdd(coord, 0);

    private readonly ConcurrentDictionary<Vector3Int, byte> _expectedServerChunks = new();

    public Chunk? GetChunk(Vector3Int coord)
        => _chunks.TryGetValue(coord, out var chunk) ? chunk : null;

    public Chunk GetOrCreateChunk(Vector3Int coord)
    {
        if (_chunks.TryGetValue(coord, out var existing))
            return existing;

        // Клиент в мультиплеере НЕ имеет генератора и не создаёт чанки сам:
        // если чанка нет, он ещё в пути от сервера. Возвращаем пустышку,
        // чтобы Set* не упал; настоящие данные придут через ApplyServerChunk.
        // Пустышка помечается IsModified=false как "ожидающая серверного
        // чанка" — рендер её считает Air (она и есть Air), а стриминг через
        // IsExpectedChunk понимает, что этот слот ещё не заполнен.
        if (IsClientAuthoritative)
        {
            var empty = new Chunk(coord);
            empty.IsDirty = false;
            _expectedServerChunks.TryAdd(coord, 0);
            _chunks.TryAdd(coord, empty);
            return empty;
        }

        var chunk = _generator!.GenerateChunk(coord, out var saplings);
        var added = _chunks.GetOrAdd(coord, chunk);
        if (added != chunk)
            return added;

        if (saplings != null && saplings.Count > 0)
            GrowWorldTrees(chunk, coord, saplings);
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
        chunk.IsModified = true;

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
        chunk.IsModified = true;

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
        chunk.IsModified = true;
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

    // Сколько requeue-chanков может вернуть назад в канал RequeueDirtyChunks
    // за один кадр. Небольшой лимит разглаживает пиковую нагрузку на
    // меш-воркеры при массовой генерации: без него один кадр мог вернуть
    // сотни чанков, и Render.UploadMeshes в них упирался.
    private const int MaxRequeuesPerFrame = 32;

    private void RequeueDirtyChunks()
    {
        int queuedMeshCount;
        lock (_meshQueueSet) queuedMeshCount = _meshQueueSet.Count;
        if (queuedMeshCount >= MeshQueueLimit) return;

        // Доставляем только пропущенные из-за backpressure dirty-чанки,
        // без полного перебора _chunks каждый кадр (O(1) по числу
        // пропущенных вместо O(всех загруженных чанков)).
        // ВАЖНО: лимит на число requeue за кадр — иначе при массовой пометке
        // dirty (новый чанк -> 6 соседей) один кадр пытался влить сотни
        // мешей, и Render.UploadMeshes спайкил.
        List<Vector3Int>? toRequeue = null;
        lock (_dirtyPending)
        {
            if (_dirtyPending.Count == 0) return;
            int take = System.Math.Min(_dirtyPending.Count, MaxRequeuesPerFrame);
            toRequeue = new List<Vector3Int>(take);
            // HashSet<Vector3Int>.GetEnumerator идёт в порядке добавления —
            // FIFO, старые чанки доставляются первыми.
            foreach (var c in _dirtyPending)
            {
                toRequeue.Add(c);
                if (toRequeue.Count >= take) break;
            }
        }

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

        // Зона, которая в принципе может быть заполнена: на хосте/в одиночной
        // мир генерирует её сам, на клиенте — сервер шлёт по своему радиусу.
        int maxR = EffectiveSimulationDistance + LodDistance;

        // Когда все Евклид-кольца вокруг уже загружены (movedChunk сбрасывает
        // этот флаг при смене чанка) и игрок не перемещался — НЕ запускаем
        // генерацию вообще. Без этого UpdateChunksAroundPlayer каждый кадр доливал бы
        // координаты, пока очередь не заполнится, создавая бесконечную
        // "догонялку": gen-воркеры крутятся на пределе (2.5+ ядра) вечно,
        // хотя вокруг всё уже сгенерировано. Это и было причиной 80% CPU.
        if (!movedChunk && _fullyLoadedR >= maxR)
        {
            // Если есть чанки, ожидающие апгрейда с LOD > 0 на LOD 0,
            // продолжаем обработку даже без смены чанка — иначе они застрянут
            // навсегда. НО ограничиваем вызов одним кадром после наполнения очереди:
            // когда gen-воркеры разгребли _pendingLodZero, больше пересчитывать
            // полный радиус не нужно (иначе O(r^2 * Y) каждый кадр бесплатно).
            if (_pendingLodZero.Count > 0 && !_lodUpgradeDrainFrame)
            {
                UpdateChunkLod(playerChunk);
                _lodUpgradeDrainFrame = true;
            }
            else if (_pendingLodZero.Count == 0)
            {
                _lodUpgradeDrainFrame = false;
            }
            RequeueDirtyChunks();
            return;
        }

        EnsureRingCache(maxR);

        // Центральная колонка (ox=0, oz=0) не входит ни в одно кольцо
        // (EnsureRingCache пропускает (0,0)), поэтому генерируем её отдельно.
        ProcessChunkColumn(playerChunk, 0, 0);

        // Буфер переиспользуется между Евклид-кольцами, чтобы не делать
        // stackalloc внутри цикла (CA2014). Макс. размер Евклид-кольца ≈ 2πr,
        // что меньше 8r (старый Chebyshev-периметр), поэтому 8*maxR достаточно.
        Span<(int ox, int oz, float pri)> ring = stackalloc (int, int, float)[8 * maxR];
        for (int r = 1; r <= maxR; r++)
        {
            var ringCoords = _ringCache[r];
            int coordsCount = ringCoords.Count;
            if (coordsCount == 0) continue;

            // Если всё Евклид-кольцо уже загружено, пропускаем построение/
            // сортировку и вызовы ProcessChunkColumn целиком — это убирает
            // почти всю работу UpdateChunksAroundPlayer, когда мир вокруг загружен.
            if (r <= _fullyLoadedR)
            {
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
            // Важно: Евклид-кольцо обрабатывается ЦЕЛИКОМ (все направления
            // радиуса r), иначе при заполнении очереди в неё попадут только
            // чанки из начала отсортированного списка (перед взглядом), а
            // позади образуется стабильная "дыра", которая никогда не сгенерируется.
            bool ringTouched = false;
            for (int i = 0; i < ringEntryCount; i++)
            {
                var ringEntry = ring[i];
                if (ProcessChunkColumn(playerChunk, ringEntry.ox, ringEntry.oz))
                    ringTouched = true;
            }

            // Если Евклид-кольцо целиком уже было загружено (ни одного нового
            // чанка не добавлено), запоминаем, что все кольца <= r загружены.
            if (!ringTouched && r == _fullyLoadedR + 1)
                _fullyLoadedR = r;

            // Лимит проверяем ПОСЛЕ полного кольца: так все направления
            // радиуса r попадают в очередь, и позади не образуется "дыра".
            int queued;
            lock (_genQueueSet) queued = _genQueueSet.Count;
            if (queued >= genQueueLimit) break;
        }

        // LOD и выгрузка зависят только от позиции чанка игрока, поэтому их
        // достаточно пересчитывать только при смене чанка, а не каждый кадр.
        if (movedChunk || _forceLodRecalc)
        {
            _forceLodRecalc = false;
            UpdateChunkLod(playerChunk);
            UnloadDistantChunks(playerChunk);
        }

        // Доставляем чанки, пропущенные из-за backpressure очереди мешей.
        RequeueDirtyChunks();
    }

    private sealed class RingPriorityComparer : IComparer<(int ox, int oz, float pri)>
    {
        public static readonly RingPriorityComparer Instance = new();
        public int Compare((int ox, int oz, float pri) a, (int ox, int oz, float pri) b)
            => b.pri.CompareTo(a.pri);
    }

    // Клиент: пустышка из GetOrCreateChunk — не "загруженный чанк", а слот,
    // ждущий серверные данные. Стриминг должен видеть её как "отсутствует".
    private bool IsExpectedChunk(Vector3Int coord)
        => IsClientAuthoritative
           && _expectedServerChunks.ContainsKey(coord)
           && _chunks.TryGetValue(coord, out var c)
           && !c.IsModified
           && c.IsEmpty;

    private bool ProcessChunkColumn(Vector3Int playerChunk, int ox, int oz)
    {
        int minY = System.Math.Max(MinChunkY, playerChunk.Y - 2);
        int maxY = System.Math.Min(MaxChunkY, playerChunk.Y + 2);
        bool addedAny = false;
        int distSq = ox * ox + oz * oz;
        int lodLevel = LodForDistance(distSq);
        if (lodLevel > MaxLodLevel) lodLevel = MaxLodLevel;
        for (int y = minY; y <= maxY; y++)
        {
            var coord = new Vector3Int(playerChunk.X + ox, y, playerChunk.Z + oz);
            bool missing = !_chunks.ContainsKey(coord) || IsExpectedChunk(coord);
            if (missing)
            {
                EnqueueGeneration(coord, lodLevel);
                addedAny = true;
            }
        }
        return addedAny;
    }

    private void EnsureRingCache(int maxR)
    {
        if (_ringCache != null && _ringCacheMaxR == maxR) return;
        int maxRSq = maxR * maxR;
        _ringCache = new List<(int ox, int oz)>[maxR + 1];
        for (int r = 0; r <= maxR; r++)
            _ringCache[r] = new List<(int, int)>();

        for (int oz = -maxR; oz <= maxR; oz++)
        for (int ox = -maxR; ox <= maxR; ox++)
        {
            if (ox == 0 && oz == 0) continue;
            int distSq = ox * ox + oz * oz;
            if (distSq > maxRSq) continue;
            int r = (int)MathF.Sqrt(distSq);
            if (r > maxR) r = maxR;
            _ringCache[r].Add((ox, oz));
        }

        _ringCacheMaxR = maxR;
    }

    private void UpdateChunkLod(Vector3Int playerChunk)
    {
        int minY = System.Math.Max(MinChunkY, playerChunk.Y - 2);
        int maxY = System.Math.Min(MaxChunkY, playerChunk.Y + 2);
        int lodRadius = EffectiveSimulationDistance + LodDistance;

        Span<(Vector3Int coord, int distSq)> transitions = stackalloc (Vector3Int, int)[2048];
        int transitionCount = 0;

        for (int x = -lodRadius; x <= lodRadius; x++)
        for (int y = minY; y <= maxY; y++)
        for (int z = -lodRadius; z <= lodRadius; z++)
        {
            if (x * x + z * z > lodRadius * lodRadius) continue;

            var coord = new Vector3Int(playerChunk.X + x, playerChunk.Y + y, playerChunk.Z + z);

            int currentLod = _chunkLod.GetValueOrDefault(coord);

            int distSq = x * x + z * z;
            int desiredLod = LodForDistance(distSq);
            if (desiredLod > MaxLodLevel) desiredLod = MaxLodLevel;

            if (currentLod == desiredLod) continue;

            if (desiredLod == 0 && _pendingLodZero.ContainsKey(coord)) continue;
            if (currentLod == 0 && desiredLod > 0)
            {
                _chunkLod[coord] = desiredLod;
                if (_chunks.TryGetValue(coord, out var existing))
                {
                    // LOD меняется без изменения вокселей — хост не слал бы
                    // повтор из-за того же DataVersion, поэтому форсируем
                    // инкремент, чтобы клиент получил актуальный LOD-меш.
                    existing.BumpDataVersion();
                    existing.IsDirty = true;
                    EnqueueMesh(existing);
                }
                continue;
            }

            if (currentLod > 0 && desiredLod == 0 && !_pendingLodZero.ContainsKey(coord))
            {
                if (transitionCount < 2048)
                    transitions[transitionCount++] = (coord, distSq);
            }
            else if (currentLod == 0 && desiredLod == 0 && IsClientAuthoritative && !_chunks.ContainsKey(coord))
            {
                // Клиент и слот в радиусе сервера, но данных ещё нет — это не
                // «пусто сгенерировано», а «нет в кэше + ещё не пришло». Ставим
                // в очередь кэш-подъёма на будущее (если там что-то накопится).
                _expectedServerChunks.TryAdd(coord, 0);
            }
            else if (currentLod > 0 && desiredLod > 0 && currentLod != desiredLod)
            {
                _chunkLod[coord] = desiredLod;
                // Клиент: синтезируем чанк из кэша заново с новым step —
                // воксельные данные LOD-чанка устарели, просто перемешировать
                // старые блоки с другим шагом мало (получатся дыры).
                if (IsClientAuthoritative)
                    Task.Run(() => BuildClientLodChunk(coord, desiredLod));
                else if (_chunks.TryGetValue(coord, out var existing))
                {
                    existing.IsDirty = true;
                    EnqueueMesh(existing);
                }
            }
        }

        if (transitionCount > 1)
        {
            var span = transitions.Slice(0, transitionCount);
            span.Sort((a, b) => a.distSq.CompareTo(b.distSq));
        }

        int processed = 0;
        for (int i = 0; i < transitionCount && processed < MaxLodTransitionsPerFrame; i++)
        {
            var coord = transitions[i].coord;
            if (_pendingLodZero.ContainsKey(coord)) continue;

            if (IsClientAuthoritative)
            {
                // На клиенте сервер сам присылает LOD0, когда игрок подойдёт.
                // Кэш используется ТОЛЬКО для LOD>0 (BuildClientLodChunkCore),
                // здесь просто помечаем «ожидаем сервер» — идти дальше некуда.
                _expectedServerChunks.TryAdd(coord, 0);
                continue;
            }

            _pendingLodZero[coord] = 0;
            EnqueueGeneration(coord, 0);
            processed++;
            _lodUpgradeDrainFrame = false;
        }
    }

    private void EnqueueGeneration(Vector3Int coord, int lodLevel)
    {
        if (_chunks.ContainsKey(coord) && !_pendingLodZero.ContainsKey(coord))
            return;
        bool added;
        lock (_genQueueSet)
        {
            added = _genQueueSet.Add(coord);
        }
        if (!added) return;

        _profiler?.AddGenEnqueue();
        if (IsClientAuthoritative)
        {
            // Клиент не генерирует и ничего не запрашивает: сервер сам решает,
            // что прислать. Чанк помечаем как «ожидающий», чтобы
            // ProcessChunkColumn мог его переспросить при необходимости.
            _expectedServerChunks.TryAdd(coord, 0);
            if (lodLevel > 0)
            {
                lock (_genQueueSet) { _genQueueSet.Remove(coord); }
                // Кэш-декод чанка — на пуле, чтобы не дёргать синхронный I/O
                // с главного потока. Когда (и если) придёт настоящий чанк от
                // сервера — ApplyServerChunk просто перезапишет слот.
                Task.Run(() => BuildClientLodChunk(coord, lodLevel));
            }
            return;
        }

        _genChannel.Writer.TryWrite((coord, lodLevel));
    }

    /// <summary>Клиент: LOD-чанк из дискового кэша (приоритет) или
    /// экстраполяция из соседей (запасной путь). Запускается на пуле потоков —
    /// файл-IO и декомпрессия не блокируют главный. Когда сервер пришлёт
    /// настоящий чанк, ApplyServerChunk перезапишет слот позже.</summary>
    private void BuildClientLodChunk(Vector3Int coord, int lodLevel)
    {
        try
        {
            var chunk = BuildClientLodChunkCore(coord, lodLevel);
            if (chunk == null) return;

            // Финальная гонка: пока читали/строили, чанк мог подъехать по сети.
            if (!IsClientAuthoritative) return;
            if (_chunks.TryGetValue(coord, out var current) && !IsExpectedChunk(coord))
            {
                // Что-то реальное уже сидит в слоте — не затираем.
                if (current.IsModified) return;
            }

            _chunks[coord] = chunk;
            _chunkLod[coord] = lodLevel;
            _expectedServerChunks.TryRemove(coord, out _);
            EnqueueMesh(chunk);
            _meshesUpdated = true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[VoxelWorld] client LOD-from-cache failed {coord}: {ex}");
        }
    }

    /// <summary>Клиент: LOD-чанк из дискового кэша или null, если для этого
    /// чанка ничего не накоплено. Никакой экстраполяции из соседей — если
    /// сервер ещё ни разу не посещал эту территорию, клиент просто не рисует
    /// её (чёрная дыра снаружи честнее фейкового мира).</summary>
    private Chunk? BuildClientLodChunkCore(Vector3Int coord, int lodLevel)
    {
        var cached = _clientChunkCache?.TryReadSync(coord);
        if (cached == null) return null;
        var chunk = new Chunk(coord);
        chunk.SetVoxelBatch(cached);
        chunk.IsModified = true;
        if (lodLevel > 0)
            chunk.DownsampleToLod(lodLevel);
        return chunk;
    }

    private static readonly Vector3Int[] NeighborOffsets =
    [
        new(1, 0, 0), new(-1, 0, 0),
        new(0, 1, 0), new(0, -1, 0),
        new(0, 0, 1), new(0, 0, -1)
    ];

    // Есть ли в чанке хотя бы один не-Air блок на грани, обращённой к соседу
    // (NeighborOffsets[faceIndex]). Мешер трогает соседа только через эти
    // блоки — если по грани Air, ремеш соседа не нужен.
    private static bool ChunkHasSolidFace(Chunk chunk, int faceIndex)
    {
        int s = ChunkSize;
        int x0 = 0, y0 = 0, z0 = 0, x1 = s - 1, y1 = s - 1, z1 = s - 1;
        switch (faceIndex)
        {
            case 0: x0 = s - 1; break;        // +X
            case 1: x1 = 0; break;            // -X
            case 2: y0 = s - 1; break;        // +Y
            case 3: y1 = 0; break;            // -Y
            case 4: z0 = s - 1; break;        // +Z
            case 5: z1 = 0; break;            // -Z
        }
        for (int z = z0; z <= z1; z++)
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            if (chunk.GetVoxel(x, y, z) != BlockId.Air)
                return true;
        }
        return false;
    }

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
        int unloadDistance = EffectiveSimulationDistance + LodDistance + 2;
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
                        _chunkLod.TryRemove(key, out _);
                        _pendingLodZero.TryRemove(key, out _);
                        _expectedServerChunks.TryRemove(key, out _);
                        OnChunkUnloaded?.Invoke(key);
                    }
        }
    }

    public event Action<Vector3Int>? OnChunkUnloaded;

    private ChunkMeshData GenerateChunkMesh(Chunk chunk)
    {
        if (_chunks.TryGetValue(chunk.ChunkCoord, out var current) && current != chunk)
            return new ChunkMeshData { Vertices = [], Indices = [] };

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
        var mesh = ChunkMesher.GenerateMesh(chunk, LocalGet, snapshot, lod);
        mesh.LodLevel = lod;
        return mesh;
    }

    public int GetLod(Vector3Int coord)
    {
        return _chunkLod.GetValueOrDefault(coord);
    }

    // Забирает не больше maxCount мешей за вызов. Остаток остаётся в
    // _updatedMeshes и будет обработан следующими вызовами (распределяем
    // стоимость glBufferData по кадрам, убирая worst-frame спайки).
    public bool ConsumeUpdatedMeshes(List<(Vector3Int Coord, ChunkMeshData Mesh)> output, int maxCount)
    {
        output.Clear();
        while (output.Count < maxCount && _updatedMeshes.TryDequeue(out var updatedMesh))
        {
            output.Add(updatedMesh);
        }
        return output.Count > 0;
    }

    // Возвращает меш в очередь загрузки (для time-budgeted upload).
    // Может вызываться только если ConsumeUpdatedMeshes вернул true.
    public void RequeueMeshUpload((Vector3Int Coord, ChunkMeshData Mesh) item)
    {
        _updatedMeshes.Enqueue(item);
        _meshesUpdated = true;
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
        _savedChunkData.Clear();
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

    // ---------- Предгенерация мира (команда /genworld) ----------

    private Task? _pregenTask;
    private CancellationTokenSource? _pregenCts;
    private int _pregenTotal;
    private int _pregenDone;

    public bool IsPregenerating => _pregenTask is { IsCompleted: false };
    public (int Done, int Total) PregenProgress => (_pregenDone, _pregenTotal);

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
                        chunk = _generator.GenerateChunk(coord, out saplings);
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
                chunk = _generator.GenerateChunk(coord, out saplings);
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

    public ICollection<Chunk> GetLoadedChunks() => _chunks.Values;

    // Альтернатива GetLoadedChunks без аллокации: копирует значения в
    // пуловый массив (ArrayPool). Между Count и CopyTo чанки могут
    // выгрузиться — CopyTo бросит исключение; в этом случае считаем по
    // фактическому chunkCount/повторной попытке через ToArray-подобный
    // fallback. После использования обязателен ReturnLoadedChunks.
    // Используется горячими тикерами (BlockUpdateManager), которые иначе
    // аллоцируют массив + итератор Values каждые 0.1 с.
    public Chunk[] RentLoadedChunks(out int count)
    {
        count = _chunks.Count;
        var buffer = System.Buffers.ArrayPool<Chunk>.Shared.Rent(count);
        try
        {
            _chunks.Values.CopyTo(buffer, 0);
        }
        catch (ArgumentException)
        {
            // Размер коллекции сократился между Count и CopyTo: повторим,
            // зафиксировав, что актуальный count может быть меньше первого.
            count = _chunks.Count;
            if (count > buffer.Length)
            {
                // Крайне маловероятно (выгрузка быстрее добавления),
                // но не роняем игру: выделяем новый под фактический объём.
                System.Buffers.ArrayPool<Chunk>.Shared.Return(buffer, clearArray: true);
                buffer = System.Buffers.ArrayPool<Chunk>.Shared.Rent(count);
            }
            _chunks.Values.CopyTo(buffer, 0);
        }
        return buffer;
    }

    public void ReturnLoadedChunks(Chunk[] buffer)
        => System.Buffers.ArrayPool<Chunk>.Shared.Return(buffer, clearArray: true);

    public IEnumerable<Chunk> GetLodZeroChunks()
    {
        foreach (var kv in _chunks)
        {
            if (!_chunkLod.ContainsKey(kv.Key))
                yield return kv.Value;
        }
    }

    // Только хост/одиночная; на клиенте null (seed и гене-настройки не
    // доступны — они не пересылаются по сети нарочно).
    public WorldGeneratorSettings? GeneratorSettings => _generator?.Settings;

    /// <summary>
    /// Клиент: сохраняет присланный сервером чанк локально. Чанк меняет
    /// существующий (LOD-заглушку) или добавляется свежим, после чего
    /// отправляется на меш. Также помечает граничных соседей — мешер
    /// смотрит через грани, и новые блоки требуют пересчёта соседних мешей.
    /// </summary>
    public void ApplyServerChunk(Vector3Int coord, uint[] voxelData)
    {
        var chunk = new Chunk(coord);
        chunk.SetVoxelBatch(voxelData);
        chunk.IsModified = true;
        _chunks[coord] = chunk;
        _chunkLod.TryRemove(coord, out _);
        _pendingLodZero.TryRemove(coord, out _);
        _expectedServerChunks.TryRemove(coord, out _);
        lock (_genQueueSet)
        {
            _genQueueSet.Remove(coord);
        }
        EnqueueMesh(chunk);

        // Каждый полученный от сервера чанк — на диск. Чтение его же при
        // следующем LOD-стриминге не требует seed мира, которого у клиента нет.
        ScheduleCacheWrite(coord, (uint[])voxelData.Clone());

        bool isEmpty = chunk.IsEmpty;
        for (int i = 0; i < NeighborOffsets.Length; i++)
        {
            var neighbor = coord + NeighborOffsets[i];
            if (_pendingLodZero.ContainsKey(neighbor)) continue;
            if (!isEmpty && !ChunkHasSolidFace(chunk, i)) continue;
            if (_chunks.TryGetValue(neighbor, out var nChunk))
            {
                if (nChunk.IsDirty) continue;
                nChunk.IsDirty = true;
                EnqueueMesh(nChunk);
            }
        }
        _meshesUpdated = true;
    }

    public void StoreSavedChunks(IEnumerable<(Vector3Int Coord, uint[] VoxelData)> savedChunks)
    {
        foreach (var (coord, voxelData) in savedChunks)
            _savedChunkData[coord] = voxelData;
    }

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
