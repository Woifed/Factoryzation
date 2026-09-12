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


    private int TryGetGenChannelCount()
    {
        try { return _genChannel.Reader.Count; }
        catch { return -1; }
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

    private static Vector3Int ChunkCoordFromWorld(int wx, int wy, int wz)
    {
        return new Vector3Int(
            (int)MathF.Floor((float)wx / ChunkSize),
            (int)MathF.Floor((float)wy / ChunkSize),
            (int)MathF.Floor((float)wz / ChunkSize));
    }

    private ChunkMeshData GenerateChunkMesh(Chunk chunk)
    {
        if (_chunks.TryGetValue(chunk.ChunkCoord, out var current) && current != chunk)
            return new ChunkMeshData { Vertices = [], Indices = [] };

        EnsureFaceNeighborsExist(chunk);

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
        // границы — из предзагруженных 6 соседей (O(1) lookup). Все 6
        // гарантированно существуют благодаря EnsureFaceNeighborsExist.
        BlockId LocalGet(int wx, int wy, int wz)
        {
            int lx = wx - ox, ly = wy - oy, lz = wz - oz;
            if ((uint)lx < Chunk.Size && (uint)ly < Chunk.Size && (uint)lz < Chunk.Size)
                return chunk.GetVoxel(lx, ly, lz);

            var nc = ChunkCoordFromWorld(wx, wy, wz);
            if (_chunks.TryGetValue(nc, out var nChunk))
                return nChunk.GetVoxel(wx - nc.X * ChunkSize, wy - nc.Y * ChunkSize, wz - nc.Z * ChunkSize);

            return BlockId.Air;
        }
        var mesh = ChunkMesher.GenerateMesh(chunk, LocalGet, snapshot, lod);
        mesh.LodLevel = lod;
        return mesh;
    }

    private void EnsureFaceNeighborsExist(Chunk chunk)
    {
        var cc = chunk.ChunkCoord;
        int currentLod = GetLod(cc);
        int lodRadius = EffectiveSimulationDistance + LodDistance;
        int lodRadiusSq = lodRadius * lodRadius;
        for (int i = 0; i < NeighborOffsets.Length; i++)
        {
            var nc = cc + NeighborOffsets[i];
            if (_chunks.ContainsKey(nc)) continue;

            if (currentLod > 0)
            {
                int dx = nc.X - _genCursorCenter.X;
                int dz = nc.Z - _genCursorCenter.Z;
                if (dx * dx + dz * dz > lodRadiusSq)
                    continue;
            }

            GetOrCreateChunk(nc);
        }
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
}
