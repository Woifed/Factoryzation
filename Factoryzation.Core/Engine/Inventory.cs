using System;
using System.Collections.Generic;
using Factoryzation.Core.World;

namespace Factoryzation.Core.Engine;

public sealed class Inventory
{
    public const int HotbarSize = 9;
    public const int GridCols = 9;
    public const int GridRows = 4;
    public const int GridSize = GridCols * GridRows;
    public const int MaxStackSize = 64;

    private readonly BlockId[] _gridBlocks = new BlockId[GridSize];
    private readonly int[] _gridCounts = new int[GridSize];
    private readonly GameMode _mode;
    private readonly bool _isCreative;

    public Inventory(GameMode mode)
    {
        _mode = mode;
        _isCreative = mode == GameMode.Creative;

        for (int i = 0; i < GridSize; i++)
        {
            _gridBlocks[i] = BlockId.Air;
            _gridCounts[i] = 0;
        }
    }

    public GameMode Mode => _mode;
    public bool IsCreative => _isCreative;

    public BlockId GetBlock(int slot)
    {
        if (slot < 0 || slot >= GridSize) return BlockId.Air;
        return _gridBlocks[slot];
    }

    public int GetCount(int slot)
    {
        if (slot < 0 || slot >= GridSize) return 0;
        return _isCreative ? 999 : _gridCounts[slot];
    }

    public void SetSlot(int slot, BlockId block, int count = 1)
    {
        if (slot < 0 || slot >= GridSize) return;
        _gridBlocks[slot] = block;
        _gridCounts[slot] = count;
    }

    public void SetHotbarBlocks(BlockId[] blocks)
    {
        for (int i = 0; i < HotbarSize && i < blocks.Length; i++)
        {
            _gridBlocks[i] = blocks[i];
            _gridCounts[i] = _isCreative ? 999 : 0;
        }
    }

    public bool HasBlock(int slot)
    {
        if (slot < 0 || slot >= GridSize) return false;
        if (_isCreative) return _gridBlocks[slot] != BlockId.Air;
        return _gridBlocks[slot] != BlockId.Air && _gridCounts[slot] > 0;
    }

    public bool ConsumeBlock(int slot)
    {
        if (!HasBlock(slot)) return false;
        if (_isCreative) return true;
        _gridCounts[slot]--;
        if (_gridCounts[slot] <= 0)
        {
            _gridCounts[slot] = 0;
            _gridBlocks[slot] = BlockId.Air;
        }
        return true;
    }

    public void AddBlock(BlockId block, int count = 1)
    {
        if (_isCreative) return;

        for (int i = 0; i < GridSize; i++)
        {
            if (_gridBlocks[i] == block && _gridCounts[i] < MaxStackSize)
            {
                int canAdd = System.Math.Min(count, MaxStackSize - _gridCounts[i]);
                _gridCounts[i] += canAdd;
                count -= canAdd;
                if (count <= 0) return;
            }
        }

        for (int i = 0; i < GridSize; i++)
        {
            if (_gridBlocks[i] == BlockId.Air)
            {
                int canAdd = System.Math.Min(count, MaxStackSize);
                _gridBlocks[i] = block;
                _gridCounts[i] = canAdd;
                count -= canAdd;
                if (count <= 0) return;
            }
        }
    }

    public BlockId[] GetHotbarBlocks()
    {
        var result = new BlockId[HotbarSize];
        Array.Copy(_gridBlocks, result, HotbarSize);
        return result;
    }

    public int[] GetHotbarCounts()
    {
        var result = new int[HotbarSize];
        Array.Copy(_gridCounts, result, HotbarSize);
        return result;
    }

    public BlockId[] GetGridBlocks()
    {
        var result = new BlockId[GridSize];
        Array.Copy(_gridBlocks, result, GridSize);
        return result;
    }

    public int[] GetGridCounts()
    {
        var result = new int[GridSize];
        Array.Copy(_gridCounts, result, GridSize);
        return result;
    }

    public static BlockId[] GetAllBlockIds()
    {
        var ids = BlockRegistry.GetAllBlockIds();
        var result = new List<BlockId>();
        foreach (var id in ids)
        {
            if (id != BlockId.Air)
                result.Add(id);
        }
        return result.ToArray();
    }
}
