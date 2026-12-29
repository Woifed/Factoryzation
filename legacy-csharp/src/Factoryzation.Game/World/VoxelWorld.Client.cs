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
}
