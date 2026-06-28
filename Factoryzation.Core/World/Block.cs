using System;
using System.Collections.Generic;
using System.Numerics;

namespace Factoryzation.Core.World;

public enum BlockId : ushort
{
    Air = 0,
    Dustone = 1,
    Dirt = 2,
    Grass = 3,
    Wood = 4,
    Leaves = 5,
    Sand = 6,
    Water = 7,
    IronOre = 8,
    CoalOre = 9,
    CopperOre = 10,
    FactoryBlock = 11,
    ConveyorBelt = 12,
    Assembler = 13,
    Bed = 14,
    Glass = 15,
    Branch = 16,
    Sapling = 17,
    Trunk16 = 18,
    Trunk14 = 19,
    Trunk12 = 20,
    Trunk10 = 21,
    Trunk8 = 22,
    Trunk4 = 23,
    Branch8 = 24,
    Branch6 = 25,
    Branch4 = 26,
    Stair = 27,
    HorizontalPlate = 28,
    VerticalPlate = 29,
    Wire = 30,
    Root = 31,
    Root8 = 32,
    Root6 = 33,
    Root4 = 34,
    DoorDown = 35,
    DoorUp = 36
}

public struct BlockData
{
    public BlockId Id;
    public string Name;
    public bool IsSolid;
    public bool IsTransparent;
    public bool IsBreakable;
    public float MiningTime;
    public Vector3 Color;
    public int TopTex;
    public int SideTex;
    public int BottomTex;
    public float Size;
    public bool ScaleWidthOnly;

    public BlockData(BlockId id, string name, bool solid, bool transparent, float miningTime, Vector3 color,
        int topTex = 0, int sideTex = 0, int bottomTex = 0, bool breakable = true, float size = 1.0f, bool scaleWidthOnly = false)
    {
        Id = id;
        Name = name;
        IsSolid = solid;
        IsTransparent = transparent;
        IsBreakable = breakable;
        MiningTime = miningTime;
        Color = color;
        TopTex = topTex;
        SideTex = sideTex;
        BottomTex = bottomTex;
        Size = size;
        ScaleWidthOnly = scaleWidthOnly;
    }
}

public static class BlockRegistry
{
    private static readonly Dictionary<BlockId, BlockData> _blocks = new();
    private static BlockData[] _blockArray = [];

    static BlockRegistry()
    {
        //                                                id                          name              solid  trans  mine   color                         top side bot
        Register(new BlockData(BlockId.Air,            "Air",            false, true,  0f,    Vector3.Zero));
        Register(new BlockData(BlockId.Dustone,          "Dustone",          true,  false, 3.0f,  Vector3.One,                         0, 0, 0));
        Register(new BlockData(BlockId.Dirt,           "Dirt",           true,  false, 0.75f, Vector3.One,                         1, 1, 1));
        Register(new BlockData(BlockId.Grass,          "Grass",          true,  false, 0.9f,  Vector3.One,                         3, 4, 1));
        Register(new BlockData(BlockId.Wood,           "Wood",           true,  false, 2.0f,  Vector3.One,                         2, 2, 2));
        Register(new BlockData(BlockId.Leaves,         "Leaves",         true,  true,  0.3f,  Vector3.One,                         5, 5, 5));
        Register(new BlockData(BlockId.Sand,           "Sand",           true,  false, 0.5f,  Vector3.One,                         7, 7, 7));
        Register(new BlockData(BlockId.Water,          "Water",          false, true,  0f,    new Vector3(0.2f, 0.4f, 0.9f),      11, 11, 11, false, 0.9f));
        Register(new BlockData(BlockId.IronOre,        "Iron Ore",       true,  false, 4.0f,  new Vector3(0.6f, 0.5f, 0.4f),       0, 0, 0));
        Register(new BlockData(BlockId.CoalOre,        "Coal Ore",       true,  false, 3.5f,  new Vector3(0.2f, 0.2f, 0.2f),       0, 0, 0));
        Register(new BlockData(BlockId.CopperOre,      "Copper Ore",     true,  false, 3.8f,  new Vector3(0.75f, 0.45f, 0.2f),     0, 0, 0));
        Register(new BlockData(BlockId.FactoryBlock,   "Factory Block",  true,  false, 5.0f,  new Vector3(0.6f, 0.6f, 0.65f),      0, 0, 0));
        Register(new BlockData(BlockId.ConveyorBelt,   "Conveyor Belt",  true,  false, 2.5f,  new Vector3(0.4f, 0.4f, 0.1f),       1, 1, 1));
        Register(new BlockData(BlockId.Assembler,      "Assembler",      true,  false, 8.0f,  new Vector3(0.5f, 0.5f, 0.7f),       0, 0, 0));
        Register(new BlockData(BlockId.Bed,            "Bed",            true,  false, 1.0f,  new Vector3(0.7f, 0.15f, 0.15f),     1, 1, 1));
        Register(new BlockData(BlockId.Glass,          "Glass",          true,  true,  0.5f,  Vector3.One,                         0, 0, 0));
        Register(new BlockData(BlockId.Branch,         "Branch",         true,  false, 2.0f,  Vector3.One,                         2, 2, 2, true, 0.5f, true));
        Register(new BlockData(BlockId.Branch8,        "Branch 8px",    true,  false, 2.0f,  Vector3.One,                         2, 2, 2, true, 0.4f, true));
        Register(new BlockData(BlockId.Branch6,        "Branch 6px",    true,  false, 2.0f,  Vector3.One,                         2, 2, 2, true, 0.3f, true));
        Register(new BlockData(BlockId.Branch4,        "Branch 4px",    true,  false, 2.0f,  Vector3.One,                         2, 2, 2, true, 0.2f, true));
        Register(new BlockData(BlockId.Sapling,        "Sapling",        false, true,  0.1f,  new Vector3(0.4f, 0.6f, 0.2f),      5, 5, 5, false, 0.15f));
        Register(new BlockData(BlockId.Trunk16,        "Trunk 16px",    true,  false, 2.0f,  Vector3.One,                         2, 2, 2, true, 1.0f, true));
        Register(new BlockData(BlockId.Trunk14,        "Trunk 14px",    true,  false, 2.0f,  Vector3.One,                         2, 2, 2, true, 0.875f, true));
        Register(new BlockData(BlockId.Trunk12,        "Trunk 12px",    true,  false, 2.0f,  Vector3.One,                         2, 2, 2, true, 0.75f, true));
        Register(new BlockData(BlockId.Trunk10,        "Trunk 10px",    true,  false, 2.0f,  Vector3.One,                         2, 2, 2, true, 0.625f, true));
        Register(new BlockData(BlockId.Trunk8,         "Trunk 8px",     true,  false, 2.0f,  Vector3.One,                         2, 2, 2, true, 0.5f, true));
        Register(new BlockData(BlockId.Trunk4,         "Trunk 4px",     true,  false, 2.0f,  Vector3.One,                         2, 2, 2, true, 0.25f, true));
        Register(new BlockData(BlockId.Stair,          "Stair",          true,  false, 1.5f,  Vector3.One,                         0, 0, 0));
        Register(new BlockData(BlockId.HorizontalPlate,"Horiz. Plate",   true,  false, 1.0f,  Vector3.One,                         0, 0, 0));
        Register(new BlockData(BlockId.VerticalPlate,  "Vert. Plate",    true,  false, 1.0f,  Vector3.One,                         0, 0, 0));
        Register(new BlockData(BlockId.Wire,           "Wire",           true,  false, 0.5f,  new Vector3(0.8f, 0.2f, 0.1f),      0, 0, 0));
        Register(new BlockData(BlockId.Root,           "Root",           true,  false, 2.0f,  Vector3.One,                         2, 2, 2, true, 0.5f, true));
        Register(new BlockData(BlockId.Root8,          "Root 8px",      true,  false, 2.0f,  Vector3.One,                         2, 2, 2, true, 0.4f, true));
        Register(new BlockData(BlockId.Root6,          "Root 6px",      true,  false, 2.0f,  Vector3.One,                         2, 2, 2, true, 0.3f, true));
        Register(new BlockData(BlockId.Root4,          "Root 4px",      true,  false, 2.0f,  Vector3.One,                         2, 2, 2, true, 0.2f, true));
        Register(new BlockData(BlockId.DoorDown,       "Door Down",     true,  true,  1.5f,  Vector3.One,                         8,  8,  8));
        Register(new BlockData(BlockId.DoorUp,         "Door Up",       true,  true,  1.5f,  Vector3.One,                         9,  9,  9));

        _blockArray = new BlockData[_blocks.Count + 1];
        foreach (var kvp in _blocks)
            _blockArray[(ushort)kvp.Key] = kvp.Value;
    }

    private static void Register(BlockData block)
    {
        _blocks[block.Id] = block;
    }

    public static BlockData Get(BlockId id)
    {
        ushort idx = (ushort)id;
        if (idx < _blockArray.Length)
            return _blockArray[idx];
        return _blockArray[0];
    }

    public static bool IsSolid(BlockId id) => Get(id).IsSolid;
    public static bool IsTransparent(BlockId id) => Get(id).IsTransparent;
    public static bool IsBreakable(BlockId id) => Get(id).IsBreakable;
    public static float GetMiningTime(BlockId id) => Get(id).MiningTime;
    public static Vector3 GetColor(BlockId id) => Get(id).Color;
    public static float GetSize(BlockId id) => Get(id).Size;
    public static bool GetScaleWidthOnly(BlockId id) => Get(id).ScaleWidthOnly;

    public static int GetTextureIndex(BlockId id, int face)
    {
        var data = Get(id);
        return face switch
        {
            2 => data.TopTex,
            3 => data.BottomTex,
            _ => data.SideTex
        };
    }

    public static BlockId[] GetAllBlockIds() => [.. _blocks.Keys];
}
