using System;
using System.Collections.Generic;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Common.Items;
namespace Factoryzation.Common.Items;

public enum StorageKind
{
    Player,
    Creative,
    Chest
}

public struct HeldStack
{
    public BlockId Block;
    public ItemId Item;
    public int Count;

    public bool Has => Block != BlockId.Air || Item != ItemId.None;

    public void Clear()
    {
        Block = BlockId.Air;
        Item = ItemId.None;
        Count = 0;
    }

    public void Set(BlockId block, ItemId item, int count)
    {
        Block = block;
        Item = item;
        Count = count;
    }
}

public struct CreativeEntry
{
    public BlockId Block;
    public ItemId Item;
    public bool IsItem => Item != ItemId.None;
}

/// <summary>
/// A generic grid of item/block slots. This is the "storage" abstraction used by
/// the player inventory, the creative menu and (in the future) containers like chests.
/// </summary>
public sealed class Storage
{
    public const int HotbarSize = 9;
    public const int GridCols = 9;
    public const int DefaultRows = 4;
    public const int MaxStackSize = 64;

    private readonly BlockId[] _blocks;
    private readonly ItemId[] _items;
    private readonly int[] _counts;

    public int Rows { get; }
    public int Cols => GridCols;
    public int Size => _blocks.Length;
    public bool IsReadOnly { get; }
    public StorageKind Kind { get; }
    public string? Title { get; set; }

    public Storage(StorageKind kind, int rows = DefaultRows, bool readOnly = false)
    {
        Kind = kind;
        Rows = rows;
        IsReadOnly = readOnly;

        int size = GridCols * rows;
        _blocks = new BlockId[size];
        _items = new ItemId[size];
        _counts = new int[size];

        for (int i = 0; i < size; i++)
        {
            _blocks[i] = BlockId.Air;
            _items[i] = ItemId.None;
            _counts[i] = 0;
        }
    }

    private bool InRange(int slot) => slot >= 0 && slot < Size;

    public BlockId GetBlock(int slot) => InRange(slot) ? _blocks[slot] : BlockId.Air;
    public ItemId GetItem(int slot) => InRange(slot) ? _items[slot] : ItemId.None;
    public int GetCount(int slot) => InRange(slot) ? _counts[slot] : 0;

    public bool IsItem(int slot) => InRange(slot) && _items[slot] != ItemId.None;
    public bool HasBlock(int slot) => InRange(slot) && _blocks[slot] != BlockId.Air && _counts[slot] > 0;
    public bool HasItem(int slot) => InRange(slot) && _items[slot] != ItemId.None && _counts[slot] > 0;
    public bool HasContent(int slot) => HasBlock(slot) || HasItem(slot);

    public void SetSlot(int slot, BlockId block, int count = 1)
    {
        if (!InRange(slot)) return;
        _blocks[slot] = block;
        _items[slot] = ItemId.None;
        _counts[slot] = count;
    }

    public void SetSlotItem(int slot, ItemId item, int count = 1)
    {
        if (!InRange(slot)) return;
        _blocks[slot] = BlockId.Air;
        _items[slot] = item;
        _counts[slot] = count;
    }

    public void ClearSlot(int slot)
    {
        if (!InRange(slot)) return;
        _blocks[slot] = BlockId.Air;
        _items[slot] = ItemId.None;
        _counts[slot] = 0;
    }

    public void RestoreSlot(int slot, BlockId block, ItemId item, int count)
    {
        if (!InRange(slot)) return;
        _blocks[slot] = block;
        _items[slot] = item;
        _counts[slot] = count;
    }

    public void SetHotbarBlocks(BlockId[] blocks, int fillCount = MaxStackSize)
    {
        for (int i = 0; i < HotbarSize && i < blocks.Length; i++)
        {
            _blocks[i] = blocks[i];
            _items[i] = ItemId.None;
            _counts[i] = blocks[i] == BlockId.Air ? 0 : fillCount;
        }
    }

	private static bool SameKind(BlockId firstBlock, ItemId firstItem, BlockId secondBlock, ItemId secondItem)
		=> firstBlock == secondBlock && firstItem == secondItem && (firstBlock != BlockId.Air || firstItem != ItemId.None);

    private int MaxStackOf(BlockId block, ItemId item)
    {
        if (item != ItemId.None)
        {
            int ms = ItemRegistry.Get(item).MaxStack;
            return ms > 0 ? ms : 1;
        }
        return MaxStackSize;
    }

    public void AddBlock(BlockId block, int count = 1)
    {
        if (IsReadOnly) return;

        for (int i = 0; i < Size; i++)
        {
            if (_blocks[i] == block && _items[i] == ItemId.None && _counts[i] < MaxStackSize)
            {
                int canAdd = System.Math.Min(count, MaxStackSize - _counts[i]);
                _counts[i] += canAdd;
                count -= canAdd;
                if (count <= 0) return;
            }
        }

        for (int i = 0; i < Size; i++)
        {
            if (_blocks[i] == BlockId.Air && _items[i] == ItemId.None)
            {
                int canAdd = System.Math.Min(count, MaxStackSize);
                _blocks[i] = block;
                _counts[i] = canAdd;
                count -= canAdd;
                if (count <= 0) return;
            }
        }
    }

    public void AddItem(ItemId item, int count = 1)
    {
        if (IsReadOnly) return;

        int maxStack = ItemRegistry.Get(item).MaxStack;
        if (maxStack <= 0) maxStack = 1;

        for (int i = 0; i < Size; i++)
        {
            if (_items[i] == item && _counts[i] < maxStack)
            {
                int canAdd = System.Math.Min(count, maxStack - _counts[i]);
                _counts[i] += canAdd;
                count -= canAdd;
                if (count <= 0) return;
            }
        }

        for (int i = 0; i < Size; i++)
        {
            if (_blocks[i] == BlockId.Air && _items[i] == ItemId.None)
            {
                int canAdd = System.Math.Min(count, maxStack);
                _items[i] = item;
                _counts[i] = canAdd;
                count -= canAdd;
                if (count <= 0) return;
            }
        }
    }

    public bool ConsumeBlock(int slot)
    {
        if (!HasBlock(slot)) return false;
        if (IsReadOnly) return true;
        _counts[slot]--;
        if (_counts[slot] <= 0)
        {
            _counts[slot] = 0;
            _blocks[slot] = BlockId.Air;
        }
        return true;
    }

    public bool ConsumeItem(int slot)
    {
        if (!HasItem(slot)) return false;
        if (IsReadOnly) return true;
        _counts[slot]--;
        if (_counts[slot] <= 0)
        {
            _counts[slot] = 0;
            _items[slot] = ItemId.None;
        }
        return true;
    }

    /// <summary>
    /// Move items between this slot and the held stack. For read-only storages
    /// (e.g. the creative menu) the slot is an infinite source: the held stack is
    /// simply filled with the slot's content without removing anything.
    /// </summary>
    public void TakeFromSlot(int slot, bool rightClick, ref HeldStack held)
    {
        if (!InRange(slot)) return;

        if (IsReadOnly)
        {
            if (!HasContent(slot)) { held.Clear(); return; }
            int max = MaxStackOf(_blocks[slot], _items[slot]);
            held.Set(_blocks[slot], _items[slot], rightClick ? 1 : max);
            return;
        }

        // Right-click: pick up half a stack when empty-handed, otherwise move a
        // single item at a time (classic inventory split behaviour).
        if (rightClick)
        {
            if (!held.Has)
            {
                if (!HasContent(slot)) return;
                int take = (_counts[slot] + 1) / 2;
                held.Block = _blocks[slot];
                held.Item = _items[slot];
                held.Count = take;
                _counts[slot] -= take;
                if (_counts[slot] <= 0) ClearSlot(slot);
                return;
            }

            if (!HasContent(slot))
            {
                int place = System.Math.Min(1, held.Count);
                _blocks[slot] = held.Block;
                _items[slot] = held.Item;
                _counts[slot] = place;
                held.Count -= place;
                if (held.Count <= 0) held.Clear();
                return;
            }

            if (SameKind(held.Block, held.Item, _blocks[slot], _items[slot]))
            {
                int max = MaxStackOf(_blocks[slot], _items[slot]);
                int space = max - _counts[slot];
                if (space > 0)
                {
                    int place = System.Math.Min(1, System.Math.Min(space, held.Count));
                    _counts[slot] += place;
                    held.Count -= place;
                    if (held.Count <= 0) held.Clear();
                }
                return;
            }

            var swapBlock = _blocks[slot];
            var swapItem = _items[slot];
            var swapCount = _counts[slot];

            _blocks[slot] = held.Block;
            _items[slot] = held.Item;
            _counts[slot] = held.Count;

            held.Block = swapBlock;
            held.Item = swapItem;
            held.Count = swapCount;
            return;
        }

        if (!HasContent(slot) && !held.Has) return;

        if (!held.Has)
        {
            held.Block = _blocks[slot];
            held.Item = _items[slot];
            held.Count = _counts[slot];
            ClearSlot(slot);
            return;
        }

        if (SameKind(held.Block, held.Item, _blocks[slot], _items[slot]))
        {
            int max = MaxStackOf(_blocks[slot], _items[slot]);
            int space = max - _counts[slot];
            if (space > 0)
            {
                int move = System.Math.Min(space, held.Count);
                _counts[slot] += move;
                held.Count -= move;
                if (held.Count <= 0) held.Clear();
            }
            return;
        }

        var tmpBlock = _blocks[slot];
        var tmpItem = _items[slot];
        var tmpCount = _counts[slot];

        _blocks[slot] = held.Block;
        _items[slot] = held.Item;
        _counts[slot] = held.Count;

        held.Block = tmpBlock;
        held.Item = tmpItem;
        held.Count = tmpCount;
    }

    /// <summary>
    /// Drop the held stack into this slot. Read-only storages ignore the operation.
    /// </summary>
    public void PutToSlot(int slot, bool rightClick, ref HeldStack held)
    {
        if (!InRange(slot) || IsReadOnly) return;
        if (!held.Has) return;

        if (!HasContent(slot))
        {
            _blocks[slot] = held.Block;
            _items[slot] = held.Item;
            _counts[slot] = held.Count;
            held.Clear();
        }
        else
        {
            TakeFromSlot(slot, rightClick, ref held);
        }
    }

    /// <summary>
    /// Whether the held kind of item could be placed into this slot: the slot is
    /// empty, or it already holds the same kind with free space left.
    /// </summary>
    public bool CanAccept(int slot, BlockId block, ItemId item)
    {
        if (!InRange(slot) || IsReadOnly) return false;
        if (!HasContent(slot)) return true;
        if (!SameKind(block, item, _blocks[slot], _items[slot])) return false;
        int max = MaxStackOf(_blocks[slot], _items[slot]);
        return _counts[slot] < max;
    }

    /// <summary>
    /// Remove up to <paramref name="count"/> items from a slot and return a
    /// description of what was removed (used to drop items into the world).
    /// Read-only storages never yield anything.
    /// </summary>
    public (BlockId Block, ItemId Item, int Count) RemoveFromSlot(int slot, int count)
    {
        if (!InRange(slot) || IsReadOnly || !HasContent(slot))
            return (BlockId.Air, ItemId.None, 0);

        int take = System.Math.Min(count, _counts[slot]);
        var result = (_blocks[slot], _items[slot], take);
        _counts[slot] -= take;
        if (_counts[slot] <= 0) ClearSlot(slot);
        return result;
    }

    /// <summary>
    /// Move up to <paramref name="count"/> items from the held stack into this slot,
    /// merging with an existing same-kind stack or filling an empty slot. Items are
    /// only ever moved, never created. A slot holding a different kind is skipped.
    /// </summary>
    public void PlaceCount(int slot, int count, ref HeldStack held)
    {
        if (!InRange(slot) || IsReadOnly || !held.Has || count <= 0) return;

        if (!HasContent(slot))
        {
            int give = System.Math.Min(count, held.Count);
            _blocks[slot] = held.Block;
            _items[slot] = held.Item;
            _counts[slot] = give;
            held.Count -= give;
            if (held.Count <= 0) held.Clear();
            return;
        }

        if (SameKind(held.Block, held.Item, _blocks[slot], _items[slot]))
        {
            int max = MaxStackOf(_blocks[slot], _items[slot]);
            int space = max - _counts[slot];
            int give = System.Math.Min(count, System.Math.Min(space, held.Count));
            if (give > 0)
            {
                _counts[slot] += give;
                held.Count -= give;
                if (held.Count <= 0) held.Clear();
            }
        }
    }

    /// <summary>
    /// Pull every matching item from this storage into the held stack, up to the
    /// held stack's maximum size. Read-only storages contain nothing to gather, so
    /// this is a no-op for them. Items are only ever moved, never created, so this
    /// can never duplicate content.
    /// </summary>
    public void GatherIntoHeld(ref HeldStack held)
    {
        if (IsReadOnly || !held.Has) return;

        int max = MaxStackOf(held.Block, held.Item);
        if (held.Count >= max) return;

        for (int i = 0; i < Size; i++)
        {
            if (!SameKind(held.Block, held.Item, _blocks[i], _items[i])) continue;

            int space = max - held.Count;
            int move = System.Math.Min(space, _counts[i]);
            if (move <= 0) continue;

            held.Count += move;
            _counts[i] -= move;
            if (_counts[i] <= 0) ClearSlot(i);

            if (held.Count >= max) return;
        }
    }

    public BlockId[] GetBlocks()
    {
        var result = new BlockId[Size];
        Array.Copy(_blocks, result, Size);
        return result;
    }

    public ItemId[] GetItems()
    {
        var result = new ItemId[Size];
        Array.Copy(_items, result, Size);
        return result;
    }

    public int[] GetCounts()
    {
        var result = new int[Size];
        Array.Copy(_counts, result, Size);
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

    public static ItemId[] GetAllItemIds()
    {
        return ItemRegistry.GetAllItemIds();
    }

    public static List<CreativeEntry> GetAllCreativeEntries()
    {
        var entries = new List<CreativeEntry>();
        foreach (var id in BlockRegistry.GetAllBlockIds())
        {
            // TODO: Добавить Мультиблоки, чтобы не было DoorUp и DoorDown, а только один тип блока, Door —
            // тогда этот фильтр станет не нужен.
            if (id != BlockId.Air && id != BlockId.DoorUp)
                entries.Add(new CreativeEntry { Block = id, Item = ItemId.None });
        }
        foreach (var id in ItemRegistry.GetAllItemIds())
        {
            if (id != ItemId.None)
                entries.Add(new CreativeEntry { Block = BlockId.Air, Item = id });
        }
        return entries;
    }
}

/// <summary>
/// Read-only storage that lists every block and item. Used as the creative-mode
/// menu, and structured so that future containers (chests, crafting tables) can
/// reuse the same <see cref="Storage"/> abstraction.
/// </summary>
public sealed class CreativeStorage
{
    public static Storage Create()
    {
        int count = Storage.GetAllCreativeEntries().Count;
        int rows = (int)System.Math.Ceiling(count / (double)Storage.GridCols);

        var storage = new Storage(StorageKind.Creative, rows, readOnly: true);
        storage.Title = "Creative";

        var entries = Storage.GetAllCreativeEntries();
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].IsItem)
                storage.SetSlotItem(i, entries[i].Item, 1);
            else
                storage.SetSlot(i, entries[i].Block, 1);
        }

        return storage;
    }
}
