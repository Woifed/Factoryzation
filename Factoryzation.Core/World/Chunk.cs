using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.World;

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
        RecalculateNonAirCount();
    }

    public uint[] GetVoxelData() => _voxels;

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
}
