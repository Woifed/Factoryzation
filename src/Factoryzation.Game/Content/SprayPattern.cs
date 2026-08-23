using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Factoryzation.Game.Content;

using Factoryzation.Common;
using Factoryzation.Common.Items;

/// <summary>
/// Spray pattern for a weapon. The trajectory of consecutive shots can be
/// described in two ways:
///   1. A free-form polyline (<see cref="Points"/>) — drawn by hand in the editor.
///      The path is sampled uniformly across its vertices.
///   2. A cubic Bézier curve (P0..P3) — used as a fallback when no points are set,
///      so older / default patterns keep working.
/// Coordinates are in 2D spray-space:
///   X = horizontal offset (yaw, degrees)
///   Y = vertical offset (pitch, degrees, positive = climb up)
/// The path is sampled at t = shotIndex / (ShotCount - 1) to get the absolute
/// aim offset for each shot. A small random spread (<see cref="Spread"/>) keeps
/// the pattern from being perfectly deterministic.
/// </summary>
public sealed class SprayPattern
{
    public Vector2 P0 { get; set; } = new(0f, 0f);
    public Vector2 P1 { get; set; } = new(1.5f, 5f);
    public Vector2 P2 { get; set; } = new(-1.5f, 12f);
    public Vector2 P3 { get; set; } = new(0.5f, 20f);

    /// <summary>
    /// Hand-drawn trajectory. When it has 2+ points it overrides the Bézier curve.
    /// </summary>
    public List<Vector2> Points { get; set; } = new();

    public int ShotCount { get; set; } = 30;

    /// <summary>
    /// Random cone applied to every shot, independent of the deterministic
    /// trajectory. Models the natural inaccuracy of a weapon — a small
    /// circular scatter around the otherwise calculated aim point.
    /// </summary>
    public float Spread { get; set; } = 0.6f;

    /// <summary>
    /// Overall recoil strength multiplier. Applied on top of the pattern trajectory.
    /// Smaller weapons (SMGs) use a higher value so the spray climbs harder and
    /// forces players to fight at close range; rifles use a lower value so they
    /// stay accurate at medium range. 1.0 = pattern coordinates used as-is.
    /// </summary>
    public float RecoilScale { get; set; } = 1f;

    public static SprayPattern Default => new();

    public bool HasCustomShape => Points.Count >= 2;

    public Vector2 SampleAt(float t)
    {
        if (HasCustomShape)
        {
            t = SprayMath.Clamp(t, 0f, 1f);
            float f = t * (Points.Count - 1);
            int i = (int)MathF.Floor(f);
            if (i >= Points.Count - 1) return Points[Points.Count - 1];
            float frac = f - i;
            return Vector2.Lerp(Points[i], Points[i + 1], frac);
        }

        t = SprayMath.Clamp(t, 0f, 1f);
        float u = 1f - t;
        float w0 = u * u * u;
        float w1 = 3f * u * u * t;
        float w2 = 3f * u * t * t;
        float w3 = t * t * t;
        return P0 * w0 + P1 * w1 + P2 * w2 + P3 * w3;
    }

    public Vector2 GetShotOffset(int shotIndex, Random? rng = null)
    {
        int n = SprayMath.Max(ShotCount, 2);
        float t = shotIndex / (float)(n - 1);
        Vector2 p = SampleAt(t);
        if (rng != null && Spread > 0f)
        {
            float angle = rng.NextSingle() * MathF.Tau;
            float radius = MathF.Sqrt(rng.NextSingle()) * Spread;
            p.X += MathF.Cos(angle) * radius;
            p.Y += MathF.Sin(angle) * radius;
        }
        return p;
    }

    public SprayPattern Clone()
    {
        return new SprayPattern
        {
            P0 = P0,
            P1 = P1,
            P2 = P2,
            P3 = P3,
            Points = new List<Vector2>(Points),
            ShotCount = ShotCount,
            Spread = Spread,
            RecoilScale = RecoilScale,
        };
    }
}

/// <summary>
/// Collection of per-weapon spray patterns, serialized to JSON.
/// Keyed by <see cref="ItemId"/> name (e.g. "MP5", "Spear"). Falls back to
/// <see cref="SprayPattern.Default"/> when a weapon has no entry.
/// </summary>
public sealed class SprayPatternSet
{
    public Dictionary<string, SprayPattern> Weapons { get; set; } = new();

    private static string Folder(string baseDir) => Path.Combine(baseDir, "spray_patterns");
    private static string LegacyFile(string baseDir) => Path.Combine(baseDir, "spray_patterns.json");

    /// <summary>
    /// Directory the running game loads its resources from at runtime. This is the
    /// same location the game uses for Shaders/Textures/Models (they are copied here
    /// by the build), so the editor must write here for the game to pick up changes.
    /// For single-file / published builds this is the folder next to the executable.
    /// </summary>
    private static string RuntimeDir => AppContext.BaseDirectory;

    /// <summary>
    /// The project source directory (<c>bin/&lt;cfg&gt;/&lt;tfm&gt;/../../..</c>) when
    /// running from a dev build, otherwise <c>null</c>. Saving here keeps the pattern
    /// in the source tree so it survives rebuilds and ships with the published game.
    /// </summary>
    private static string? SourceDir
    {
        get
        {
            string candidate = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
            if (candidate == RuntimeDir) return null;
            if (Directory.Exists(candidate) && Directory.EnumerateFiles(candidate, "*.csproj").Any())
                return candidate;
            return null;
        }
    }

    /// <summary>
    /// Directories the game reads from, in priority order: runtime dir first (where
    /// the build copies resources), then the project source dir as a dev fallback.
    /// </summary>
    private static IEnumerable<string> ReadDirs()
    {
        yield return RuntimeDir;
        string? src = SourceDir;
        if (src != null) yield return src;
    }

    /// <summary>Folder the editor writes to / the game reads from.</summary>
    public static string ResolvedPath() => Folder(RuntimeDir);

    public static SprayPatternSet Load()
    {
        var set = new SprayPatternSet();

        foreach (var baseDir in ReadDirs())
        {
            string folder = Folder(baseDir);
            if (!Directory.Exists(folder)) continue;

            foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
            {
                try
                {
                    var json = File.ReadAllText(file);
                    var p = JsonSerializer.Deserialize<SprayPattern>(json, JsonOptions);
                    if (p != null)
                        set.Weapons[Path.GetFileNameWithoutExtension(file)] = p;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[SprayPattern] failed to load {file}: {ex.Message}");
                }
            }
            return set;
        }

        // Backwards-compat: migrate an old single-file spray_patterns.json.
        foreach (var baseDir in ReadDirs())
        {
            string legacy = LegacyFile(baseDir);
            if (!File.Exists(legacy)) continue;

            try
            {
                var json = File.ReadAllText(legacy);
                var loaded = JsonSerializer.Deserialize<SprayPatternSet>(json, JsonOptions);
                if (loaded != null) set.Weapons = loaded.Weapons;
                MigrateFromLegacy(set, baseDir);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[SprayPattern] failed to load {legacy}: {ex.Message}");
            }
            break;
        }

        return set;
    }

    private static void MigrateFromLegacy(SprayPatternSet set, string baseDir)
    {
        try
        {
            string folder = Folder(baseDir);
            Directory.CreateDirectory(folder);
            foreach (var kv in set.Weapons)
                File.WriteAllText(Path.Combine(folder, kv.Key + ".json"),
                    JsonSerializer.Serialize(kv.Value, JsonOptions));
            File.Delete(LegacyFile(baseDir));
            Console.WriteLine($"[SprayPattern] migrated {set.Weapons.Count} pattern(s) to {folder}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SprayPattern] migration failed: {ex.Message}");
        }
    }

    public void Save()
    {
        // Always write to the runtime dir so the game picks up the change immediately,
        // and to the project source dir (when in a dev build) so it persists across
        // rebuilds and is included when the game is published.
        var targets = new List<string> { RuntimeDir };
        string? src = SourceDir;
        if (src != null) targets.Add(src);

        foreach (var baseDir in targets)
        {
            string folder = Folder(baseDir);
            try
            {
                Directory.CreateDirectory(folder);
                foreach (var kv in Weapons)
                {
                    string path = Path.Combine(folder, kv.Key + ".json");
                    File.WriteAllText(path, JsonSerializer.Serialize(kv.Value, JsonOptions));
                }
                Console.WriteLine($"[SprayPattern] saved {Weapons.Count} pattern(s) to {folder}");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[SprayPattern] failed to save {folder}: {ex.Message}");
            }
        }
    }

    public SprayPattern GetOrAdd(string weapon)
    {
        if (!Weapons.TryGetValue(weapon, out var p))
        {
            p = SprayPattern.Default.Clone();
            Weapons[weapon] = p;
        }
        return p;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new Vector2Converter() },
    };
}

/// <summary>
/// System.Text.Json does not serialize System.Numerics.Vector2 by default.
/// This stores it as a compact [x, y] array.
/// </summary>
public sealed class Vector2Converter : JsonConverter<Vector2>
{
    public override Vector2 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            reader.Read();
            float x = reader.GetSingle();
            reader.Read();
            float y = reader.GetSingle();
            reader.Read();
            return new Vector2(x, y);
        }

        float rx = 0f, ry = 0f;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType == JsonTokenType.PropertyName)
            {
                string? prop = reader.GetString();
                reader.Read();
                if (prop == "X") rx = reader.GetSingle();
                else if (prop == "Y") ry = reader.GetSingle();
            }
        }
        return new Vector2(rx, ry);
    }

    public override void Write(Utf8JsonWriter writer, Vector2 value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.X);
        writer.WriteNumberValue(value.Y);
        writer.WriteEndArray();
    }
}
