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
