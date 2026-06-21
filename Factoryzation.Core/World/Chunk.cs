using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.World;

public sealed class Chunk
{
    public const int Size = 32;
    public const int Volume = Size * Size * Size;

    public const ushort BlockIdMask = 0x00FF;
    public const int VariantBit = 8;

    public Vector3Int ChunkCoord { get; }
    public Vector3 WorldOrigin { get; }
    public bool IsDirty { get; set; } = true;
    public bool IsEmpty => _nonAirCount == 0;

    private readonly ushort[] _voxels = new ushort[Volume];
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
        return (ushort)(_voxels[Index(x, y, z)] >> VariantBit);
    }

    public void SetVoxelWithVariant(int x, int y, int z, BlockId block, ushort variant)
    {
        if (!InBounds(x, y, z)) return;
        int idx = Index(x, y, z);
        BlockId old = (BlockId)(_voxels[idx] & BlockIdMask);
        _voxels[idx] = (ushort)((ushort)block | (variant << VariantBit));
        IsDirty = true;

        if (old == BlockId.Air && block != BlockId.Air)
            _nonAirCount++;
        else if (old != BlockId.Air && block == BlockId.Air)
            _nonAirCount--;
    }

    public void SetVoxel(int x, int y, int z, BlockId block)
    {
        if (!InBounds(x, y, z)) return;
        int idx = Index(x, y, z);
        BlockId old = (BlockId)_voxels[idx];
        _voxels[idx] = (ushort)block;
        IsDirty = true;

        if (old == BlockId.Air && block != BlockId.Air)
            _nonAirCount++;
        else if (old != BlockId.Air && block == BlockId.Air)
            _nonAirCount--;
    }

    public ushort GetVoxelRaw(int x, int y, int z)
    {
        if (!InBounds(x, y, z)) return 0;
        return _voxels[Index(x, y, z)];
    }

    public void SetVoxelBatch(ushort[] data)
    {
        if (data.Length != Volume) return;
        Buffer.BlockCopy(data, 0, _voxels, 0, Volume * sizeof(ushort));
        IsDirty = true;
        RecalculateNonAirCount();
    }

    public ushort[] GetVoxelData() => _voxels;

    public void RecalculateEmpty()
    {
        RecalculateNonAirCount();
    }

    private void RecalculateNonAirCount()
    {
        int count = 0;
        for (int i = 0; i < Volume; i++)
        {
            if (_voxels[i] != 0) count++;
        }
        _nonAirCount = count;
    }

    public static int LocalToWorldIndex(int localX, int localY, int localZ)
        => Index(localX, localY, localZ);
}
