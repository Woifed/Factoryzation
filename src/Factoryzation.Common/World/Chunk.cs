using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Factoryzation.Common.Math;
namespace Factoryzation.Common.World;

public sealed class Chunk
{
    public const int Size = 32;
    public const int Volume = Size * Size * Size;

    public const uint BlockIdMask = 0x000000FF;
    public const int VariantBit = 8;
    public const uint VariantMask = 0x0000FF00;
    public const int MaterialBit = 16;
    public const uint MaterialMask = 0x00FF0000;

    public Vector3Int ChunkCoord { get; }
    public Vector3 WorldOrigin { get; }
    public bool IsDirty { get; set; } = true;
    public bool IsModified { get; set; }
    public bool IsEmpty => _nonAirCount == 0;

    // Монотонный счётчик: каждая мутация вокселей инкрементирует. Хост
    // держит per-client "последний отправленный" и шлёт чанк только при
    // изменении — иначе каждые 100 мс клиент получает полный набор заново
    // и бесконечно перемешивает мир (визуально — постоянное моргание).
    public int DataVersion { get; private set; }

    /// <summary>Вызывается при чисто рендерной смене LOD (данные те же,
    /// но меш нужно перестроить). Без этого хост, видя "тот же" воксельный
    /// массив, посчитал бы повторную отправку избыточной, а клиент не
    /// получил бы актуальный вид LOD-чанка.</summary>
    public void BumpDataVersion() => DataVersion++;

    private readonly uint[] _voxels = new uint[Volume];
    private int _nonAirCount;

    public Chunk(Vector3Int coord)
    {
        ChunkCoord = coord;
        WorldOrigin = new Vector3(coord.X * Size, coord.Y * Size, coord.Z * Size);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Index(int x, int y, int z)
        => x + y * Size + z * Size * Size;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool InBounds(int x, int y, int z)
        => (uint)x < Size && (uint)y < Size && (uint)z < Size;

    public BlockId GetVoxel(int x, int y, int z)
    {
        if (!InBounds(x, y, z)) return BlockId.Air;
        return (BlockId)(_voxels[Index(x, y, z)] & BlockIdMask);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ushort GetVariant(int x, int y, int z)
    {
        if (!InBounds(x, y, z)) return 0;
        return (ushort)((_voxels[Index(x, y, z)] & VariantMask) >> VariantBit);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public BlockId GetMaterial(int x, int y, int z)
    {
        if (!InBounds(x, y, z)) return BlockId.Air;
        return (BlockId)((_voxels[Index(x, y, z)] & MaterialMask) >> MaterialBit);
    }

    public void SetVoxelWithVariant(int x, int y, int z, BlockId block, ushort variant)
    {
        if (!InBounds(x, y, z)) return;
        int idx = Index(x, y, z);
        BlockId old = (BlockId)(_voxels[idx] & BlockIdMask);
        _voxels[idx] = (uint)block | ((uint)variant << VariantBit);
        IsDirty = true;
        DataVersion++;

        if (old == BlockId.Air && block != BlockId.Air)
            _nonAirCount++;
        else if (old != BlockId.Air && block == BlockId.Air)
            _nonAirCount--;
    }

    public void SetVoxel(int x, int y, int z, BlockId block)
    {
        if (!InBounds(x, y, z)) return;
        int idx = Index(x, y, z);
        BlockId old = (BlockId)(_voxels[idx] & BlockIdMask);
        _voxels[idx] = (uint)block;
        IsDirty = true;
        DataVersion++;

        if (old == BlockId.Air && block != BlockId.Air)
            _nonAirCount++;
        else if (old != BlockId.Air && block == BlockId.Air)
            _nonAirCount--;
    }

    public void SetMaterial(int x, int y, int z, BlockId material)
    {
        if (!InBounds(x, y, z)) return;
        int idx = Index(x, y, z);
        uint current = _voxels[idx];
        current &= ~MaterialMask;
        current |= ((uint)material << MaterialBit) & MaterialMask;
        _voxels[idx] = current;
        IsDirty = true;
        DataVersion++;
    }

    public uint GetVoxelRaw(int x, int y, int z)
    {
        if (!InBounds(x, y, z)) return 0;
        return _voxels[Index(x, y, z)];
    }

    public void SetVoxelBatch(uint[] voxelData)
    {
        if (voxelData.Length != Volume) return;
        Buffer.BlockCopy(voxelData, 0, _voxels, 0, Volume * sizeof(uint));
        IsDirty = true;
        DataVersion++;
        RecalculateNonAirCount();
    }

    public uint[] GetVoxelData() => _voxels;

    // Если все воксели чанка равны одному значению (включая полностью
    // воздушный чанк), возвращает true через out singleValue. Используется
    // сериализацией, чтобы не писать Volume * 4 байт для однородных чанков.
    public bool TryGetSingleValue(out uint singleValue)
    {
        singleValue = _voxels[0];
        for (int i = 1; i < Volume; i++)
        {
            if (_voxels[i] != singleValue)
            {
                singleValue = 0;
                return false;
            }
        }
        return true;
    }

    public void FillWithSingleValue(uint value)
    {
        Array.Fill(_voxels, value);
        IsDirty = true;
        DataVersion++;
        _nonAirCount = value != 0 ? Volume : 0;
    }

    public void RecalculateEmpty()
    {
        RecalculateNonAirCount();
    }

    private void RecalculateNonAirCount()
    {
        int nonAirCount = 0;
        for (int i = 0; i < Volume; i++)
        {
            if (_voxels[i] != 0) nonAirCount++;
        }
        _nonAirCount = nonAirCount;
    }

    public static int LocalToWorldIndex(int localX, int localY, int localZ)
        => Index(localX, localY, localZ);

    /// <summary>Сливает локальные супервоксели (step×step×step) по большинству
    /// в единичный raw. Используется клиентом мультиплеера: чанк из кэша
    /// приходит полным, но рендерится на LOD как упрощённый. Изменяет чанк
    /// in-place и возвращает void — результат сразу можно отправлять на меш.</summary>
    /// <summary>Сливает локальные супервоксели (step×step×step) по большинству
    /// в единичный raw. Используется клиентом мультиплеера: чанк из кэша
    /// приходит полным, но рендерится на LOD как упрощённый.</summary>
    public void DownsampleToLod(int lodLevel)
    {
        if (lodLevel <= 0) return;
        int step = 1 << lodLevel;
        // step <= 4 (по MaxLodLevel=2); буфер на один супервоксель макс 4*4*4=64.
        Span<uint> candidates = stackalloc uint[64];
        var result = new uint[Volume];
        for (int cz = 0; cz < Size; cz += step)
        for (int cy = 0; cy < Size; cy += step)
        for (int cx = 0; cx < Size; cx += step)
        {
            int count = 0;
            for (int lz = 0; lz < step && cz + lz < Size; lz++)
            for (int ly = 0; ly < step && cy + ly < Size; ly++)
            for (int lx = 0; lx < step && cx + lx < Size; lx++)
                candidates[count++] = GetVoxelRaw(cx + lx, cy + ly, cz + lz);

            // Мажоритарный элемент через голосование Бойера-Мура (без сортировки).
            uint maj = 0;
            int majCount = 0;
            for (int i = 0; i < count; i++)
            {
                if (majCount == 0) { maj = candidates[i]; majCount = 1; }
                else if (candidates[i] == maj) majCount++;
                else majCount--;
            }

            for (int lz = 0; lz < step && cz + lz < Size; lz++)
            for (int ly = 0; ly < step && cy + ly < Size; ly++)
            for (int lx = 0; lx < step && cx + lx < Size; lx++)
                result[Index(cx + lx, cy + ly, cz + lz)] = maj;
        }
        Array.Copy(result, _voxels, Volume);
        IsDirty = true;
        DataVersion++;
        RecalculateNonAirCount();
    }
}
