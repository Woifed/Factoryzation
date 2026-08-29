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
            var ringCoords = _ringCache![r];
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
}
