using System;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Common.Items;
namespace Factoryzation.Common.Items;

public sealed class Inventory
{
    public const int HotbarSize = Storage.HotbarSize;
    public const int GridCols = Storage.GridCols;
    public const int GridRows = Storage.DefaultRows;
    public const int GridSize = GridCols * GridRows;
    public const int MaxStackSize = Storage.MaxStackSize;

    private readonly Storage _storage;
    private HeldStack _held;
    private GameMode _mode;
    private bool _isCreative;

    public Inventory(GameMode mode)
    {
        _mode = mode;
        _isCreative = mode == GameMode.Creative;
        _storage = new Storage(StorageKind.Player);
        _held = new HeldStack();
    }

    public GameMode Mode => _mode;
    public bool IsCreative => _isCreative;

    /// <summary>The player's own grid storage.</summary>
    public Storage Grid => _storage;

    public void SetMode(GameMode mode)
    {
        _mode = mode;
        _isCreative = mode == GameMode.Creative;
    }

    public BlockId HeldBlock => _held.Block;
    public ItemId HeldItem => _held.Item;
    public int HeldCount => _held.Count;
    public bool HasHeldItem => _held.Has;

    public void SetHeld(BlockId block, int count)
    {
        _held.Set(block, ItemId.None, count);
    }

    public void SetHeldItem(ItemId item, int count)
    {
        _held.Set(BlockId.Air, item, count);
    }

    public BlockId GetBlock(int slot) => _storage.GetBlock(slot);
    public ItemId GetItem(int slot) => _storage.GetItem(slot);
    public int GetCount(int slot) => _storage.GetCount(slot);

    public bool IsItem(int slot) => _storage.IsItem(slot);
    public bool HasBlock(int slot) => _storage.HasBlock(slot);
    public bool HasItem(int slot) => _storage.HasItem(slot);
    public bool HasContent(int slot) => _storage.HasContent(slot);

    public void SetSlot(int slot, BlockId block, int count = 1) => _storage.SetSlot(slot, block, count);
    public void SetSlotItem(int slot, ItemId item, int count = 1) => _storage.SetSlotItem(slot, item, count);

    public void SetHotbarBlocks(BlockId[] blocks)
    {
        _storage.SetHotbarBlocks(blocks, _isCreative ? MaxStackSize : 0);
    }

    public void PickUpSlot(int slot) => _storage.TakeFromSlot(slot, false, ref _held);
    public void PickUpSlotRight(int slot) => _storage.TakeFromSlot(slot, true, ref _held);
    public void PlaceHeld(int slot) => _storage.PutToSlot(slot, false, ref _held);

    /// <summary>
    /// Drag-to-distribute: move up to <paramref name="count"/> held items into the
    /// given slot of the target storage (player grid or an open container).
    /// </summary>
    public void PlaceDrag(Storage target, int slot, int count)
        => target.PlaceCount(slot, count, ref _held);

    /// <summary>
    /// Collect every matching item from the player's own grid into the held stack
    /// (double-click behaviour). Items are only moved, never created, so this can
    /// never duplicate content.
    /// </summary>
    public void GatherHeld() => _storage.GatherIntoHeld(ref _held);

    /// <summary>
    /// Collect every matching item from an external storage (e.g. a chest) into the
    /// held stack (double-click behaviour).
    /// </summary>
    public void GatherFromOther(Storage other) => other.GatherIntoHeld(ref _held);

    public void ClearHeld() => _held.Clear();

    /// <summary>
    /// Remove up to <paramref name="count"/> items from the held (cursor) stack and
    /// return a description of what was removed so it can be dropped into the world.
    /// The held stack is left with whatever remains.
    /// </summary>
    public (BlockId Block, ItemId Item, int Count) TakeFromHeld(int count)
    {
        if (!_held.Has) return (BlockId.Air, ItemId.None, 0);
        int take = System.Math.Min(count, _held.Count);
        var result = (_held.Block, _held.Item, take);
        _held.Count -= take;
        if (_held.Count <= 0) _held.Clear();
        return result;
    }

    public void DropHeld()
    {
        if (!_held.Has) return;

        if (_isCreative)
        {
            _held.Clear();
            return;
        }

        if (_held.Block != BlockId.Air)
            AddBlock(_held.Block, _held.Count);
        else if (_held.Item != ItemId.None)
            AddItem(_held.Item, _held.Count);

        _held.Clear();
    }

    public bool ConsumeBlock(int slot)
    {
        if (!HasBlock(slot)) return false;
        if (_isCreative) return true;
        return _storage.ConsumeBlock(slot);
    }

    public bool ConsumeItem(int slot)
    {
        if (!HasItem(slot)) return false;
        if (_isCreative) return true;
        return _storage.ConsumeItem(slot);
    }

    public void AddBlock(BlockId block, int count = 1)
    {
        if (_isCreative) return;
        _storage.AddBlock(block, count);
    }

    public void AddItem(ItemId item, int count = 1)
    {
        if (_isCreative) return;
        _storage.AddItem(item, count);
    }

    /// <summary>
    /// Take items out of an open storage (creative menu, chest, ...) into the held
    /// stack. Read-only storages act as infinite sources.
    /// </summary>
    public void TakeFromStorage(Storage other, int slot, bool rightClick)
        => other.TakeFromSlot(slot, rightClick, ref _held);

    /// <summary>Drop the held stack into an open storage.</summary>
    public void PlaceIntoStorage(Storage other, int slot)
        => other.PutToSlot(slot, false, ref _held);

    public BlockId[] GetHotbarBlocks() => _storage.GetBlocks()[..HotbarSize];
    public ItemId[] GetHotbarItems() => _storage.GetItems()[..HotbarSize];
    public int[] GetHotbarCounts() => _storage.GetCounts()[..HotbarSize];

    public BlockId[] GetGridBlocks() => _storage.GetBlocks();
    public ItemId[] GetGridItems() => _storage.GetItems();
    public int[] GetGridCounts() => _storage.GetCounts();

    public void RestoreGrid(BlockId[] blocks, ItemId[] items, int[] counts)
    {
        int size = System.Math.Min(System.Math.Min(blocks.Length, items.Length), counts.Length);
        for (int i = 0; i < size && i < _storage.Size; i++)
            _storage.RestoreSlot(i, blocks[i], items[i], counts[i]);
    }

    /// <summary>
    /// Применить АВТОРИТЕТНЫЙ снапшот с сервера. Пишет напрямую, минуя
    /// креативные guard'ы: это не предсказание, а навязанное сервером
    /// состояние (откат неверных предсказаний в том числе).
    /// </summary>
    public void ApplySnapshot(BlockId[] blocks, ItemId[] items, int[] counts, BlockId heldBlock, ItemId heldItem, int heldCount)
    {
        int size = System.Math.Min(System.Math.Min(blocks.Length, items.Length), counts.Length);
        for (int i = 0; i < size && i < _storage.Size; i++)
            _storage.RestoreSlot(i, blocks[i], items[i], System.Math.Max(0, counts[i]));
        for (int i = size; i < _storage.Size; i++)
            _storage.ClearSlot(i);
        _held.Set(heldBlock, heldItem, System.Math.Max(0, heldCount));
    }

    /// <summary>Сколько всего предметов такого типа лежит во всех слотах
    /// И в руке. Используется сервером для валидации дропов.</summary>
    public int CountOf(BlockId block, ItemId item)
    {
        int total = _held.Has && _held.Block == block && _held.Item == item ? _held.Count : 0;
        var blocks = _storage.GetBlocks();
        var items = _storage.GetItems();
        var counts = _storage.GetCounts();
        for (int i = 0; i < blocks.Length; i++)
            if (blocks[i] == block && items[i] == item && counts[i] > 0)
                total += counts[i];
        return total;
    }

    /// <summary>Списать до count предметов такого типа (сначала из руки,
    /// затем по слотам). Возвращает сколько реально списано.</summary>
    public int DeductItems(BlockId block, ItemId item, int count)
    {
        if (_held.Has && _held.Block == block && _held.Item == item)
        {
            int take = System.Math.Min(count, _held.Count);
            _held.Count -= take;
            count -= take;
            if (_held.Count <= 0) _held.Clear();
        }
        var counts = _storage.GetCounts();
        for (int i = 0; i < _storage.Size && count > 0; i++)
        {
            if (_storage.GetBlock(i) != block || _storage.GetItem(i) != item) continue;
            int have = counts[i];
            if (have <= 0) continue;
            int take = System.Math.Min(count, have);
            int left = have - take;
            if (left > 0)
                _storage.RestoreSlot(i, block, item, left);
            else
                _storage.ClearSlot(i);
            count -= take;
        }
        return count <= 0 ? 0 : count;
    }

    public (BlockId Block, ItemId Item, int Count) GetHeld() => (_held.Block, _held.Item, _held.Count);
}
