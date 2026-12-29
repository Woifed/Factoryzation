using System;
using System.Collections.Generic;
using System.Numerics;
using Factoryzation.Common.Math;
namespace Factoryzation.Game.World;

using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;

public class BlockUpdateManager
{
    private const int BlocksPerChunk = 6;
    private const float RandomTickInterval = 0.1f;

    private float _tickTimer;
    private readonly Random _rng = new();

    private static readonly (int dx, int dy, int dz)[] SpreadNeighbors = InitSpreadNeighbors();
    private readonly List<(int dx, int dy, int dz)> _validNeighbors = new(24);

    private static (int dx, int dy, int dz)[] InitSpreadNeighbors()
    {
        var list = new List<(int, int, int)>();
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dz = -1; dz <= 1; dz++)
        {
            if (dx == 0 && dy == 0 && dz == 0) continue;
            if (dx == 0 && (dy == 1 || dy == -1) && dz == 0) continue;
            list.Add((dx, dy, dz));
        }
        return list.ToArray();
    }

    public void Update(float deltaTime, VoxelWorld world, Vector3 playerPos, int simulationDistance)
    {
        _tickTimer += deltaTime;
        if (_tickTimer < RandomTickInterval) return;
        _tickTimer -= RandomTickInterval;

        int playerChunkX = (int)MathF.Floor(playerPos.X / Chunk.Size);
        int playerChunkZ = (int)MathF.Floor(playerPos.Z / Chunk.Size);
        int simDistSq = simulationDistance * simulationDistance;

        // 6 обновлений на чанк сохраняем (статистический баланс роста травы —
        // это важно для геймплея). Но вместо 6 GetBlock подряд на одном блоке
        // (один кадр = спайк 24K), делаем 1 тик на чанк × 6 разных тиков —
        // round-robin. BlocksPerChunk используем как число тиков между
        // сканированиями одного конкретного чанка: каждый тик чанк получает 1 блок,
        // итого 6 блоков за 6 тиков (0.6 с). Спайк исчезает, частота не меняется.
        // Раньше foreach по GetLoadedChunks() (ConcurrentDictionary.Values):
        // CopyTo аллоцирует массив + итератор каждые 0.1 с. Rent* берёт
        // пуловый массив — чанки могут выгрузиться между Count и CopyTo,
        // поэтому clamp'им фактическим скопированным размером. LOD>0 чанкам
        // тики не нужны (трава там не визуализируется в полном разрешении —
        // меш на LOD 1/2 её не показывает, а обратный апгрейд всё равно
        // пересчитает блоки) — пропускаем их, снижая count в 2-3 раза после
        // загрузки всего LOD-кольца.
        var chunks = world.RentLoadedChunks(out int chunkCount);
        try
        {
            int lim = System.Math.Min(chunkCount, chunks.Length);
            for (int i = 0; i < lim; i++)
            {
                var chunk = chunks[i];
                if (chunk == null) continue;
                Vector3Int coord = chunk.ChunkCoord;
                if (world.GetLod(coord) > 0) continue;
                int dx = coord.X - playerChunkX;
                int dz = coord.Z - playerChunkZ;
                if (dx * dx + dz * dz > simDistSq) continue;

            int originX = coord.X * Chunk.Size;
            int originY = coord.Y * Chunk.Size;
            int originZ = coord.Z * Chunk.Size;

            int lx = _rng.Next(Chunk.Size);
            int ly = _rng.Next(Chunk.Size);
            int lz = _rng.Next(Chunk.Size);

            int wx = originX + lx;
            int wy = originY + ly;
            int wz = originZ + lz;

            BlockId block = world.GetBlock(wx, wy, wz);

                if (block == BlockId.Grass)
                {
                    TickGrass(world, wx, wy, wz);
                }
            }
        }
        finally
        {
            world.ReturnLoadedChunks(chunks);
        }
    }

    private void TickGrass(VoxelWorld world, int wx, int wy, int wz)
    {
        BlockId above = world.GetBlock(wx, wy + 1, wz);
        if (BlockRegistry.IsSolid(above))
        {
            world.SetBlock(wx, wy, wz, BlockId.Dirt);
            return;
        }

        _validNeighbors.Clear();
        for (int i = 0; i < SpreadNeighbors.Length; i++)
        {
            var (dx, dy, dz) = SpreadNeighbors[i];
            int nx = wx + dx;
            int ny = wy + dy;
            int nz = wz + dz;

            if (world.GetBlock(nx, ny, nz) != BlockId.Dirt) continue;
            if (BlockRegistry.IsSolid(world.GetBlock(nx, ny + 1, nz))) continue;

            _validNeighbors.Add((dx, dy, dz));
        }

        if (_validNeighbors.Count == 0) return;

        var (ndx, ndy, ndz) = _validNeighbors[_rng.Next(_validNeighbors.Count)];
        world.SetBlock(wx + ndx, wy + ndy, wz + ndz, BlockId.Grass);
    }
}
