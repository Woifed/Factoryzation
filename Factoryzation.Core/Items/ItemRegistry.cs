using System.Collections.Generic;
using System.Numerics;

namespace Factoryzation.Core.Items;

public enum ItemId : ushort
{
    None = 0,
    MP5 = 1,
    Spear = 2
}

public enum ItemCategory : byte
{
    Block = 0,
    Weapon = 1,
    Tool = 2,
    Misc = 3
}

public struct ItemData
{
    public ItemId Id;
    public string Name;
    public string ModelPath;
    public ItemCategory Category;
    public float Damage;
    public float AttackSpeed;
    public float MiningSpeed;
    public int MaxStack;
    public int MagazineSize;

    public ItemData(ItemId id, string name, string modelPath, ItemCategory category,
        float damage = 0f, float attackSpeed = 4f, float miningSpeed = 1f, int maxStack = 64, int magazineSize = 0)
    {
        Id = id;
        Name = name;
        ModelPath = modelPath;
        Category = category;
        Damage = damage;
        AttackSpeed = attackSpeed;
        MiningSpeed = miningSpeed;
        MaxStack = maxStack;
        MagazineSize = magazineSize;
    }
}

public static class ItemRegistry
{
    private static readonly Dictionary<ItemId, ItemData> _items = new();

    static ItemRegistry()
    {
        Register(new ItemData(
            ItemId.MP5,
            "MP5",
            "Models/mp5_bb.bbmodel",
            ItemCategory.Weapon,
            damage: 15f,
            attackSpeed: 12.5f,
            maxStack: 1,
            magazineSize: 30
        ));

        Register(new ItemData(
            ItemId.Spear,
            "Spear",
            "Models/Spear.bbmodel",
            ItemCategory.Weapon,
            damage: 8f,
            attackSpeed: 4f,
            maxStack: 1
        ));
    }

    private static void Register(ItemData item)
    {
        _items[item.Id] = item;
    }

    public static ItemData Get(ItemId id)
    {
        if (_items.TryGetValue(id, out var data))
            return data;
        return default;
    }

    public static bool Exists(ItemId id) => _items.ContainsKey(id);

    public static ItemId[] GetAllItemIds()
    {
        var ids = new List<ItemId>();
        foreach (var id in _items.Keys)
            ids.Add(id);
        return ids.ToArray();
    }

    public static ItemData[] GetAllItems()
    {
        var items = new List<ItemData>();
        foreach (var data in _items.Values)
            items.Add(data);
        return items.ToArray();
    }
}
