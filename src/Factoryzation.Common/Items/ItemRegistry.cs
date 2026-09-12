using System.Collections.Generic;
using System.Numerics;

namespace Factoryzation.Common.Items;

public enum ItemId : ushort
{
    None = 0,
    MP5 = 1,
    Spear = 2,
    PortalGun = 3
}

public enum ItemCategory : byte
{
    Block = 0,
    Tool = 1,
    Weapon = 2,
    Item = 3,
    Gun = 4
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

    public ItemData(ItemId id, string name, string modelPath, ItemCategory category,
        float damage = 0f, float attackSpeed = 4f, float miningSpeed = 1f, int maxStack = 64)
    {
        Id = id;
        Name = name;
        ModelPath = modelPath;
        Category = category;
        Damage = damage;
        AttackSpeed = attackSpeed;
        MiningSpeed = miningSpeed;
        MaxStack = maxStack;
    }
}

public struct GunData
{
    public int MagazineSize;

    public GunData(int magazineSize = 0)
    {
        MagazineSize = magazineSize;
    }
}

public static class ItemRegistry
{
    private static readonly Dictionary<ItemId, ItemData> _items = new();
    private static readonly Dictionary<ItemId, GunData> _guns = new();

    static ItemRegistry()
    {
        Register(new ItemData(
            ItemId.MP5,
            "MP5",
            "Models/mp5_bb.bbmodel",
            ItemCategory.Gun,
            damage: 15f,
            attackSpeed: 12.5f,
            maxStack: 1
        ));
        RegisterGun(ItemId.MP5, new GunData(magazineSize: 30));

        Register(new ItemData(
            ItemId.Spear,
            "Spear",
            "Models/Spear.bbmodel",
            ItemCategory.Weapon,
            damage: 8f,
            attackSpeed: 4f,
            maxStack: 1
        ));

        Register(new ItemData(
            ItemId.PortalGun,
            "PortalGun",
            "Models/Spear.bbmodel",
            ItemCategory.Gun,
            damage: 0f,
            attackSpeed: 2f,
            maxStack: 1
        ));
    }

    private static void Register(ItemData itemData)
    {
        _items[itemData.Id] = itemData;
    }

    private static void RegisterGun(ItemId id, GunData gun)
    {
        _guns[id] = gun;
    }

    public static bool IsGun(ItemId id) => _guns.ContainsKey(id);

    public static int GetMagazineSize(ItemId id)
    {
        if (_guns.TryGetValue(id, out var gun))
            return gun.MagazineSize;
        return 0;
    }

    public static ItemData Get(ItemId id)
    {
        if (_items.TryGetValue(id, out var data))
            return data;
        return default;
    }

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
