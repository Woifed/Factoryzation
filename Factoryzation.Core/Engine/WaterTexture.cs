using System;

namespace Factoryzation.Core.Engine;

public static class WaterTexture
{
    public static byte[] Generate(int size)
    {
        byte[] data = new byte[size * size * 4];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int idx = (y * size + x) * 4;

                float nx = (float)x / size;
                float ny = (float)y / size;

                float wave1 = MathF.Sin(nx * 6.283185f + ny * 6.283185f) * 0.5f + 0.5f;
                float wave2 = MathF.Sin(nx * 6.283185f * 2.0f - ny * 6.283185f) * 0.5f + 0.5f;
                float noise = (wave1 + wave2) * 0.5f;

                float r = Lerp(25f, 60f, noise);
                float g = Lerp(80f, 140f, noise);
                float b = Lerp(180f, 230f, noise);

                data[idx + 0] = (byte)System.Math.Clamp((int)r, 0, 255);
                data[idx + 1] = (byte)System.Math.Clamp((int)g, 0, 255);
                data[idx + 2] = (byte)System.Math.Clamp((int)b, 0, 255);
                data[idx + 3] = 255;
            }
        }

        return data;
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
