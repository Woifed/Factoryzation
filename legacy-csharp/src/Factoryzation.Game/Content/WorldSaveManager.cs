using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Factoryzation.Common.Items;
using Factoryzation.Common.Math;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
namespace Factoryzation.Game.Content;

using Factoryzation.Common;

public static class WorldSaveManager
{
    private const int RegionSize = 4;

    private static readonly string SavesRoot =
        Path.Combine(AppContext.BaseDirectory, "saves");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string GetSavePath(string worldName)
        => Path.Combine(SavesRoot, SanitizeFileName(worldName));

    public static bool SaveExists(string worldName)
        => Directory.Exists(GetSavePath(worldName));

    public static string[] GetSaveNames()
    {
        if (!Directory.Exists(SavesRoot))
            return Array.Empty<string>();

        var dirs = Directory.GetDirectories(SavesRoot);
        var names = new string[dirs.Length];
        for (int i = 0; i < dirs.Length; i++)
            names[i] = Path.GetFileName(dirs[i]);
        return names;
    }

    public static void SaveWorld(
        string worldName,
        VoxelWorld world,
        WorldGeneratorSettings genSettings,
        Vector3 playerPosition,
        float yaw,
        float pitch,
        float health,
        float maxHealth,
        Inventory inventory,
        float dayTime,
        GameMode gameMode,
        int selectedSlot,
        bool isFlying)
    {
        string saveDir = GetSavePath(worldName);
        Directory.CreateDirectory(saveDir);

        string headerPath = Path.Combine(saveDir, "world.json");
        var header = new SaveHeader
        {
            Seed = genSettings.Seed,
            GenFrequency = genSettings.TerrainFrequency,
            GenHeight = genSettings.TerrainHeight,
            GenSeaLevel = genSettings.SeaLevel,
            GenOctaves = genSettings.Octaves,
            GenPersistence = genSettings.Persistence,
            GenLacunarity = genSettings.Lacunarity,
            GenCaveScale = genSettings.CaveScale,
            DayTime = dayTime,
            PlayerX = playerPosition.X,
            PlayerY = playerPosition.Y,
            PlayerZ = playerPosition.Z,
            Yaw = yaw,
            Pitch = pitch,
            Health = health,
            MaxHealth = maxHealth,
            GameMode = gameMode.ToString(),
            IsFlying = isFlying,
            SelectedSlot = selectedSlot,
            HotbarBlocks = inventory.GetHotbarBlocks(),
            HotbarCounts = inventory.GetHotbarCounts(),
            HotbarItems = inventory.GetHotbarItems(),
            GridBlocks = inventory.GetGridBlocks(),
            GridCounts = inventory.GetGridCounts(),
            GridItems = inventory.GetGridItems()
        };
        File.WriteAllText(headerPath, JsonSerializer.Serialize(header, JsonOptions));

        var snapshot = new List<(Vector3Int Coord, uint[]? Data, uint SingleValue)>();
        foreach (var chunk in world.GetLodZeroChunks())
        {
            if (chunk.TryGetSingleValue(out uint single))
                snapshot.Add((chunk.ChunkCoord, null, single));
            else
                snapshot.Add((chunk.ChunkCoord, (uint[])chunk.GetVoxelData().Clone(), 0u));
        }

        var regions = new Dictionary<(int, int, int), List<(Vector3Int Coord, uint[]? Data, uint SingleValue)>>();
        foreach (var entry in snapshot)
        {
            int rx = entry.Coord.X / RegionSize;
            int ry = entry.Coord.Y / RegionSize;
            int rz = entry.Coord.Z / RegionSize;
            var key = (rx, ry, rz);
            if (!regions.TryGetValue(key, out var list))
            {
                list = new List<(Vector3Int Coord, uint[]? Data, uint SingleValue)>();
                regions[key] = list;
            }
            list.Add(entry);
        }

        string chunksDir = Path.Combine(saveDir, "regions");
        Directory.CreateDirectory(chunksDir);

        Parallel.ForEach(regions, kv =>
        {
            var (rx, ry, rz) = kv.Key;
            var regionChunks = kv.Value;

            using var ms = new MemoryStream();
            using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            using (var bw = new BinaryWriter(gz, Encoding.UTF8, leaveOpen: true))
            {
                bw.Write(regionChunks.Count);
                foreach (var (coord, data, single) in regionChunks)
                {
                    bw.Write(coord.X);
                    bw.Write(coord.Y);
                    bw.Write(coord.Z);
                    if (data == null)
                    {
                        // Однородный чанк: компактная форма — length == 1 + одно значение.
                        bw.Write(1);
                        bw.Write(single);
                    }
                    else
                    {
                        bw.Write(data.Length);
                        bw.Write(MemoryMarshal.AsBytes(data.AsSpan()));
                    }
                }
            }

            string regionPath = Path.Combine(chunksDir, $"region_{rx}_{ry}_{rz}.dat");
            File.WriteAllBytes(regionPath, ms.ToArray());
        });

    }

    public static bool LoadWorld(
        string worldName,
        out SaveHeader? header,
        out List<(Vector3Int Coord, uint[] VoxelData)> modifiedChunks)
    {
        header = null;
        modifiedChunks = new List<(Vector3Int, uint[])>();

        string saveDir = GetSavePath(worldName);
        if (!Directory.Exists(saveDir))
            return false;

        string headerPath = Path.Combine(saveDir, "world.json");
        if (!File.Exists(headerPath))
            return false;

        try
        {
            string json = File.ReadAllText(headerPath);
            header = JsonSerializer.Deserialize<SaveHeader>(json, JsonOptions);
            if (header == null) return false;
        }
        catch
        {
            return false;
        }

        string regionsDir = Path.Combine(saveDir, "regions");
        if (!Directory.Exists(regionsDir))
            return false;

        LoadFromRegions(regionsDir, modifiedChunks);
        return true;
    }

    private static void LoadFromRegions(
        string regionsDir,
        List<(Vector3Int Coord, uint[] VoxelData)> modifiedChunks)
    {
        var files = Directory.GetFiles(regionsDir, "region_*.dat");
        var results = new ConcurrentBag<(Vector3Int, uint[])>();

        Parallel.ForEach(files, file =>
        {
            try
            {
                byte[] compressed = File.ReadAllBytes(file);
                using var ms = new MemoryStream(compressed);
                using var gz = new GZipStream(ms, CompressionMode.Decompress);
                using var br = new BinaryReader(gz, Encoding.UTF8);

                int count = br.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    int cx = br.ReadInt32();
                    int cy = br.ReadInt32();
                    int cz = br.ReadInt32();
                    int length = br.ReadInt32();

                    if (length == 1)
                    {
                        // Компактный формат однородного чанка — одно значение на весь чанк.
                        uint single = br.ReadUInt32();
                        var data = new uint[Chunk.Volume];
                        Array.Fill(data, single);
                        results.Add((new Vector3Int(cx, cy, cz), data));
                        continue;
                    }

                    if (length != Chunk.Volume)
                        throw new InvalidDataException($"Unexpected voxel data length {length} (expected 1 or {Chunk.Volume})");

                    byte[] raw = br.ReadBytes(length * sizeof(uint));
                    var full = MemoryMarshal.Cast<byte, uint>(raw).ToArray();
                    results.Add((new Vector3Int(cx, cy, cz), full));
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Save] Failed to read region file {file}: {ex.Message}");
            }
        });

        modifiedChunks.AddRange(results);
    }


    public static void DeleteWorld(string worldName)
    {
        string saveDir = GetSavePath(worldName);
        if (Directory.Exists(saveDir))
            Directory.Delete(saveDir, true);
    }

    private static string SanitizeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }
}

[Serializable]
public class SaveHeader
{
    public int Seed { get; set; }
    public double GenFrequency { get; set; } = 0.005;
    public double GenHeight { get; set; } = 64;
    public int GenSeaLevel { get; set; } = 32;
    public int GenOctaves { get; set; } = 6;
    public double GenPersistence { get; set; } = 0.5;
    public double GenLacunarity { get; set; } = 2.0;
    public double GenCaveScale { get; set; } = 1.0;
    public float DayTime { get; set; }
    public float PlayerX { get; set; }
    public float PlayerY { get; set; }
    public float PlayerZ { get; set; }
    public float Yaw { get; set; }
    public float Pitch { get; set; }
    public float Health { get; set; }
    public float MaxHealth { get; set; }
    public string GameMode { get; set; } = "Survival";
    public bool IsFlying { get; set; }
    public int SelectedSlot { get; set; }
    public BlockId[] HotbarBlocks { get; set; } = Array.Empty<BlockId>();
    public int[] HotbarCounts { get; set; } = Array.Empty<int>();
    public ItemId[] HotbarItems { get; set; } = Array.Empty<ItemId>();
    public BlockId[] GridBlocks { get; set; } = Array.Empty<BlockId>();
    public int[] GridCounts { get; set; } = Array.Empty<int>();
    public ItemId[] GridItems { get; set; } = Array.Empty<ItemId>();
}