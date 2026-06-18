using System;
using System.Collections.Generic;
using System.Numerics;

namespace Factoryzation.Core.World;

public enum BlockId : ushort
{
    Air = 0,
    Stone = 1,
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
    Glass = 15
}

public struct BlockData
{
    public BlockId Id;
    public string Name;
    public bool IsSolid;
    public bool IsTransparent;
    public float MiningTime;
    public Vector3 Color;
    public int TopTex;
    public int SideTex;
    public int BottomTex;

    public BlockData(BlockId id, string name, bool solid, bool transparent, float miningTime, Vector3 color,
        int topTex = 0, int sideTex = 0, int bottomTex = 0)
    {
        Id = id;
        Name = name;
        IsSolid = solid;
        IsTransparent = transparent;
        MiningTime = miningTime;
        Color = color;
        TopTex = topTex;
        SideTex = sideTex;
        BottomTex = bottomTex;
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
        Register(new BlockData(BlockId.Stone,          "Stone",          true,  false, 3.0f,  new Vector3(0.5f, 0.5f, 0.5f),            0, 0, 0));
        Register(new BlockData(BlockId.Dirt,           "Dirt",           true,  false, 0.75f, new Vector3(0.55f, 0.35f, 0.15f),         1, 1, 1));
        Register(new BlockData(BlockId.Grass,          "Grass",          true,  false, 0.9f,  new Vector3(0.3f, 0.65f, 0.2f),           1, 1, 1));
        Register(new BlockData(BlockId.Wood,           "Wood",           true,  false, 2.0f,  new Vector3(0.45f, 0.3f, 0.15f),          2, 2, 2));
        Register(new BlockData(BlockId.Leaves,         "Leaves",         true,  false, 0.3f,  new Vector3(0.1f, 0.5f, 0.1f),            1, 1, 1));
        Register(new BlockData(BlockId.Sand,           "Sand",           true,  false, 0.5f,  new Vector3(0.85f, 0.8f, 0.55f),          1, 1, 1));
        Register(new BlockData(BlockId.Water,          "Water",          false, true,  0f,    new Vector3(0.2f, 0.4f, 0.9f),            1, 1, 1));
        Register(new BlockData(BlockId.IronOre,        "Iron Ore",       true,  false, 4.0f,  new Vector3(0.6f, 0.5f, 0.4f),            0, 0, 0));
        Register(new BlockData(BlockId.CoalOre,        "Coal Ore",       true,  false, 3.5f,  new Vector3(0.2f, 0.2f, 0.2f),            0, 0, 0));
        Register(new BlockData(BlockId.CopperOre,      "Copper Ore",     true,  false, 3.8f,  new Vector3(0.75f, 0.45f, 0.2f),          0, 0, 0));
        Register(new BlockData(BlockId.FactoryBlock,   "Factory Block",  true,  false, 5.0f,  new Vector3(0.6f, 0.6f, 0.65f),           0, 0, 0));
        Register(new BlockData(BlockId.ConveyorBelt,   "Conveyor Belt",  true,  false, 2.5f,  new Vector3(0.4f, 0.4f, 0.1f),            1, 1, 1));
        Register(new BlockData(BlockId.Assembler,      "Assembler",      true,  false, 8.0f,  new Vector3(0.5f, 0.5f, 0.7f),            0, 0, 0));
        Register(new BlockData(BlockId.Bed,            "Bed",            true,  false, 1.0f,  new Vector3(0.7f, 0.15f, 0.15f),          1, 1, 1));
        Register(new BlockData(BlockId.Glass,          "Glass",          true,  true,  0.5f,  new Vector3(0.8f, 0.9f, 1.0f),            0, 0, 0));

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
    public static float GetMiningTime(BlockId id) => Get(id).MiningTime;
    public static Vector3 GetColor(BlockId id) => Get(id).Color;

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
