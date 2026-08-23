using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;

namespace Factoryzation.Common.World;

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
    DoorUp = 36,
    Frame = 37,
    Lava = 41,
    SmallRock6 = 42,
    Lantern = 43
}

public struct BlockData
{
    public BlockId Id;
    public string Name;
    public bool IsSolid;
    public bool HasCollision;
    public bool IsTransparent;
    public bool IsBreakable;
    public float MiningTime;
    public Vector3 Color;
    public int TopTex;
    public int SideTex;
    public int BottomTex;
    public float Size;
    public bool ScaleWidthOnly;
    public BlockHitbox Hitbox;
    public BlockMeshStrategy? MeshStrategy;

    public BlockData(BlockId id, string name, bool solid, bool transparent, float miningTime, Vector3 color,
        int topTex = 0, int sideTex = 0, int bottomTex = 0, bool breakable = true, float size = 1.0f, bool scaleWidthOnly = false, bool hasCollision = true)
    {
        Id = id;
        Name = name;
        IsSolid = solid;
        HasCollision = hasCollision;
        IsTransparent = transparent;
        IsBreakable = breakable;
        MiningTime = miningTime;
        Color = color;
        TopTex = topTex;
        SideTex = sideTex;
        BottomTex = bottomTex;
        Size = size;
        ScaleWidthOnly = scaleWidthOnly;
        Hitbox = FullBlockHitbox.Instance;
        MeshStrategy = null;
    }
}

public abstract class BlockDefinition
{
    public abstract BlockData Data { get; }

    /// <summary>
    /// Collision shape of this block. Defaults to a full cube; override to
    /// provide a custom shape, just like choosing a mesh strategy.
    /// </summary>
    public virtual BlockHitbox Hitbox => FullBlockHitbox.Instance;

    /// <summary>
    /// Custom mesh generator. Returns null to use the default full-cube mesh.
    /// </summary>
    public virtual BlockMeshStrategy? MeshStrategy => null;
}

public static class BlockRegistry
{
    private static readonly Dictionary<BlockId, BlockData> _blocks = new();
    private static BlockData[] _blockArray = [];

    static BlockRegistry()
    {
        var definitions = Assembly.GetExecutingAssembly()
            .GetTypes()
            .Where(t => typeof(BlockDefinition).IsAssignableFrom(t) && !t.IsAbstract)
            .Select(t => (BlockDefinition)Activator.CreateInstance(t)!)
            .OrderBy(d => (ushort)d.Data.Id);

        foreach (var def in definitions)
        {
            BlockData block = def.Data;
            block.Hitbox = def.Hitbox;
            block.MeshStrategy = def.MeshStrategy;
            Register(block);
        }

        ushort maxId = 0;
        foreach (var id in _blocks.Keys)
            maxId = System.Math.Max(maxId, (ushort)id);

        _blockArray = new BlockData[maxId + 1];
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
    public static bool HasCollision(BlockId id) => Get(id).HasCollision;
    public static bool IsTransparent(BlockId id) => Get(id).IsTransparent;
    public static bool IsBreakable(BlockId id) => Get(id).IsBreakable;
    public static float GetMiningTime(BlockId id) => Get(id).MiningTime;
    public static Vector3 GetColor(BlockId id) => Get(id).Color;
    public static float GetSize(BlockId id) => Get(id).Size;
    public static bool GetScaleWidthOnly(BlockId id) => Get(id).ScaleWidthOnly;

    public static BlockHitbox GetHitbox(BlockId id) => Get(id).Hitbox;

    public static BlockMeshStrategy? GetMeshStrategy(BlockId id) => Get(id).MeshStrategy;

    public static int GetTextureIndex(BlockId id, int face)
    {
        var blockData = Get(id);
        return face switch
        {
            2 => blockData.TopTex,
            3 => blockData.BottomTex,
            _ => blockData.SideTex
        };
    }

    public static BlockId[] GetAllBlockIds() => [.. _blocks.Keys];
}
