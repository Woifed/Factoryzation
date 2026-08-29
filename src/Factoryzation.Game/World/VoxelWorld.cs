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
    private ClientChunkDiskCache? _clientChunkCache;
    // Разграничитель записи в диск-кэш: ApplyServerChunk выстреливает
    // десятками/сотнями чанков в начале, без регулирования Task.Run на каждую
    // ронял бы пул потоков. Полевой интерлок-флаг делает одну запись за раз.
    private readonly SemaphoreSlim _cacheWriteGate = new(2, 2);
    private readonly ConcurrentDictionary<Vector3Int, byte> _expectedServerChunks = new();
    // Мягкий backpressure для очереди мешей: при сильном превышении
    // лимита чанк не ставится в канал повторно, но Chunk.IsDirty
    // сохраняется. Перекачка пропущенных (RequeueDirtyChunks) вызывается
    // из UpdateChunksAroundPlayer каждый кадр и доставляет их, когда
    // очередь спадает ниже лимита. Так pending mesh не растёт до тысяч.
    private const int MeshQueueLimit = 1024;
    // Сколько requeue-chanков может вернуть назад в канал RequeueDirtyChunks
    // за один кадр. Небольшой лимит разглаживает пиковую нагрузку на
    // меш-воркеры при массовой генерации: без него один кадр мог вернуть
    // сотни чанков, и Render.UploadMeshes в них упирался.
    private const int MaxRequeuesPerFrame = 32;
    private sealed class RingPriorityComparer : IComparer<(int ox, int oz, float pri)>
    {
        public static readonly RingPriorityComparer Instance = new();
        public int Compare((int ox, int oz, float pri) a, (int ox, int oz, float pri) b)
            => b.pri.CompareTo(a.pri);
    }
    private readonly List<Vector3Int> _unloadBuffer = new();
    public event Action<Vector3Int>? OnChunkUnloaded;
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
    // ---------- Предгенерация мира (команда /genworld) ----------

    private Task? _pregenTask;
    private CancellationTokenSource? _pregenCts;
    private int _pregenTotal;
    private int _pregenDone;

    public bool IsPregenerating => _pregenTask is { IsCompleted: false };
    public (int Done, int Total) PregenProgress => (_pregenDone, _pregenTotal);
    public ICollection<Chunk> GetLoadedChunks() => _chunks.Values;
    // Только хост/одиночная; на клиенте null (seed и гене-настройки не
    // доступны — они не пересылаются по сети нарочно).
    public WorldGeneratorSettings? GeneratorSettings => _generator?.Settings;
}
