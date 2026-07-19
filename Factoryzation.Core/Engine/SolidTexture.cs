using System;

namespace Factoryzation.Core.Engine;

public static class SolidTexture
{
    public static byte[] Generate(int size, byte r, byte g, byte b)
    {
        byte[] data = new byte[size * size * 4];
        for (int i = 0; i < size * size; i++)
        {
            int idx = i * 4;
            data[idx + 0] = r;
            data[idx + 1] = g;
            data[idx + 2] = b;
            data[idx + 3] = 255;
        }
        return data;
    }
}
