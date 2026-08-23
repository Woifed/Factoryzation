using System;
using System.Numerics;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public class WorldPreview
{
    public const int PreviewSize = 64;

    private byte[] _pixels = new byte[PreviewSize * PreviewSize * 4];
    private bool _dirty = true;

    private double _frequency = 0.005;
    private double _height = 64;
    private double _caveThreshold = 0.62;
    private int _octaves = 6;
    private double _persistence = 0.5;
    private double _lacunarity = 2.0;
    private int _seed = 42;
    private int _seaLevel = 32;

    public float Frequency { get => (float)_frequency; set { _frequency = value; _dirty = true; } }
    public float Height { get => (float)_height; set { _height = value; _dirty = true; } }
    public float CaveThreshold { get => (float)_caveThreshold; set { _caveThreshold = value; _dirty = true; } }
    public int Octaves { get => _octaves; set { _octaves = value; _dirty = true; } }
    public float Persistence { get => (float)_persistence; set { _persistence = value; _dirty = true; } }
    public float Lacunarity { get => (float)_lacunarity; set { _lacunarity = value; _dirty = true; } }
    public int Seed { get => _seed; set { _seed = value; _dirty = true; } }
    public int SeaLevel { get => _seaLevel; set { _seaLevel = value; _dirty = true; } }
    public bool CavesEnabled { get; set; } = true;

    public byte[] Pixels => _pixels;
    public bool IsDirty => _dirty;

    public void RegenerateIfNeeded()
    {
        if (_dirty || _pixels == null)
            Regenerate();
    }

    public void MarkClean() => _dirty = false;

    public void Regenerate()
    {
        int previewHeight = (int)_height + 8;

        for (int z = 0; z < PreviewSize; z++)
        {
            for (int x = 0; x < PreviewSize; x++)
            {
                int worldX = x * 2;
                int worldZ = z * 2;

                double nx = (worldX + _seed) * _frequency;
                double nz = (worldZ + _seed) * _frequency;

                double h = Noise.OctaveNoise(nx, 0, nz, _octaves, _persistence, _lacunarity);
                h = (h + 1.0) * 0.5;
                int surfaceHeight = (int)(h * _height) + 8;

                float r, g, b;

                if (surfaceHeight <= _seaLevel + 1)
                {
                    r = 0.15f; g = 0.35f; b = 0.60f;
                }
                else if (surfaceHeight <= _seaLevel + 3)
                {
                    r = 0.76f; g = 0.70f; b = 0.50f;
                }
                else if (surfaceHeight < _height * 0.4 + 8)
                {
                    r = 0.30f; g = 0.65f; b = 0.20f;
                }
                else if (surfaceHeight < _height * 0.7 + 8)
                {
                    r = 0.45f; g = 0.35f; b = 0.25f;
                }
                else
                {
                    r = 0.50f; g = 0.50f; b = 0.50f;
                }

                int idx = (z * PreviewSize + x) * 4;
                _pixels[idx + 0] = (byte)(r * 255);
                _pixels[idx + 1] = (byte)(g * 255);
                _pixels[idx + 2] = (byte)(b * 255);
                _pixels[idx + 3] = 255;
            }
        }

        _dirty = false;
    }
}
