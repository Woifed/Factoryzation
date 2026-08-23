using System;
using System.IO;
using System.Text.Json;

namespace Factoryzation.Game.Content;

using Factoryzation.Common;
using Factoryzation.Common.Items;

public sealed class GameSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly string SettingsPath =
        Path.Combine(AppContext.BaseDirectory, "settings.json");

    public bool Fullscreen { get; set; }
    public bool VSync { get; set; } = true;
    public float Fov { get; set; } = 70f;
    public int SimulationDistance { get; set; } = 8;
    public float MouseSensitivity { get; set; } = 0.2f;
    public float MasterVolume { get; set; } = 1.0f;
    public int GrassDistance { get; set; }
    public int LodDistance { get; set; } = 6;
    public float WorldSaturation { get; set; } = 1.4f;

    public static GameSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                var settings = JsonSerializer.Deserialize<GameSettings>(json, JsonOptions) ?? new GameSettings();
                if (settings.GrassDistance > settings.SimulationDistance)
                    settings.GrassDistance = settings.SimulationDistance;
                return settings;
            }
        }
        catch
        {
        }
        return new GameSettings();
    }

    public void ResetToDefaults()
    {
        Fullscreen = false;
        VSync = true;
        Fov = 70f;
        SimulationDistance = 8;
        MouseSensitivity = 0.2f;
        MasterVolume = 1.0f;
        GrassDistance = 0;
        LodDistance = 6;
        WorldSaturation = 1.4f;
    }

    public void Save()
    {
        try
        {
            string json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
        }
    }
}
