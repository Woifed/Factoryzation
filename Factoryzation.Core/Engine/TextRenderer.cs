using System.Numerics;
using Silk.NET.OpenGL;

namespace Factoryzation.Core.Engine;

public sealed class TextRenderer
{
    private readonly GL _gl;
    private readonly uint _program;
    private readonly uint _vao;
    private readonly uint _vbo;

    private static readonly bool[][] DigitBitmaps =
    [
        [true,true,true, true,false,true, true,false,true, true,false,true, true,true,true],
        [false,true,false, false,true,false, false,true,false, false,true,false, false,true,false],
        [true,true,true, false,false,true, true,true,true, true,false,false, true,true,true],
        [true,true,true, false,false,true, true,true,true, false,false,true, true,true,true],
        [true,false,true, true,false,true, true,true,true, false,false,true, false,false,true],
        [true,true,true, true,false,false, true,true,true, false,false,true, true,true,true],
        [true,true,true, true,false,false, true,true,true, true,false,true, true,true,true],
        [true,true,true, false,false,true, false,false,true, false,false,true, false,false,true],
        [true,true,true, true,false,true, true,true,true, true,false,true, true,true,true],
        [true,true,true, true,false,true, true,true,true, false,false,true, true,true,true],
    ];

    private static readonly bool[]?[] UpperBitmaps = new bool[]?[26];
    private static readonly bool[]?[] LowerBitmaps = new bool[]?[26];

    static TextRenderer()
    {
        UpperBitmaps['A' - 'A'] = [false,true,false, true,false,true, true,true,true, true,false,true, true,false,true];
        UpperBitmaps['B' - 'A'] = [true,true,false, true,false,true, true,true,false, true,false,true, true,true,false];
        UpperBitmaps['C' - 'A'] = [false,true,true, true,false,false, true,false,false, true,false,false, false,true,true];
        UpperBitmaps['D' - 'A'] = [true,true,false, true,false,true, true,false,true, true,false,true, true,true,false];
        UpperBitmaps['E' - 'A'] = [true,true,true, true,false,false, true,true,false, true,false,false, true,true,true];
        UpperBitmaps['F' - 'A'] = [true,true,true, true,false,false, true,true,false, true,false,false, true,false,false];
        UpperBitmaps['G' - 'A'] = [false,true,true, true,false,false, true,false,true, true,false,true, false,true,true];
        UpperBitmaps['H' - 'A'] = [true,false,true, true,false,true, true,true,true, true,false,true, true,false,true];
        UpperBitmaps['I' - 'A'] = [true,true,true, false,true,false, false,true,false, false,true,false, true,true,true];
        UpperBitmaps['J' - 'A'] = [false,false,true, false,false,true, false,false,true, true,false,true, false,true,false];
        UpperBitmaps['K' - 'A'] = [true,false,true, true,false,true, true,true,false, true,false,true, true,false,true];
        UpperBitmaps['L' - 'A'] = [true,false,false, true,false,false, true,false,false, true,false,false, true,true,true];
        UpperBitmaps['M' - 'A'] = [true,false,true, true,true,true, true,true,true, true,false,true, true,false,true];
        UpperBitmaps['N' - 'A'] = [true,false,true, true,true,true, true,true,true, true,false,true, true,false,true];
        UpperBitmaps['O' - 'A'] = [false,true,false, true,false,true, true,false,true, true,false,true, false,true,false];
        UpperBitmaps['P' - 'A'] = [true,true,false, true,false,true, true,true,false, true,false,false, true,false,false];
        UpperBitmaps['Q' - 'A'] = [false,true,false, true,false,true, true,false,true, true,true,true, false,true,true];
        UpperBitmaps['R' - 'A'] = [true,true,false, true,false,true, true,true,false, true,false,true, true,false,true];
        UpperBitmaps['S' - 'A'] = [false,true,true, true,false,false, false,true,false, false,false,true, true,true,false];
        UpperBitmaps['T' - 'A'] = [true,true,true, false,true,false, false,true,false, false,true,false, false,true,false];
        UpperBitmaps['U' - 'A'] = [true,false,true, true,false,true, true,false,true, true,false,true, false,true,false];
        UpperBitmaps['V' - 'A'] = [true,false,true, true,false,true, true,false,true, false,true,false, false,true,false];
        UpperBitmaps['W' - 'A'] = [true,false,true, true,false,true, true,true,true, true,true,true, true,false,true];
        UpperBitmaps['X' - 'A'] = [true,false,true, true,false,true, false,true,false, true,false,true, true,false,true];
        UpperBitmaps['Y' - 'A'] = [true,false,true, true,false,true, false,true,false, false,true,false, false,true,false];
        UpperBitmaps['Z' - 'A'] = [true,true,true, false,false,true, false,true,false, true,false,false, true,true,true];

        LowerBitmaps['a' - 'a'] = [false,false,false, false,true,true, true,false,true, true,false,true, false,true,true];
        LowerBitmaps['b' - 'a'] = [true,false,false, true,true,false, true,false,true, true,false,true, true,true,false];
        LowerBitmaps['c' - 'a'] = [false,true,true, true,false,false, true,false,false, true,false,false, false,true,true];
        LowerBitmaps['d' - 'a'] = [false,false,true, false,true,true, true,false,true, true,false,true, false,true,true];
        LowerBitmaps['e' - 'a'] = [false,true,false, true,false,true, true,true,true, true,false,false, false,true,true];
        LowerBitmaps['f' - 'a'] = [false,true,true, true,false,false, true,true,false, true,false,false, true,false,false];
        LowerBitmaps['g' - 'a'] = [false,true,true, true,false,true, false,true,true, false,false,true, true,true,false];
        LowerBitmaps['h' - 'a'] = [true,false,false, true,true,false, true,false,true, true,false,true, true,false,true];
        LowerBitmaps['i' - 'a'] = [false,true,false, false,false,false, false,true,false, false,true,false, false,true,false];
        LowerBitmaps['j' - 'a'] = [false,true,false, false,false,false, false,true,false, false,true,false, true,false,false];
        LowerBitmaps['k' - 'a'] = [true,false,false, true,false,true, true,true,false, true,false,true, true,false,true];
        LowerBitmaps['l' - 'a'] = [true,true,false, false,true,false, false,true,false, false,true,false, false,true,false];
        LowerBitmaps['m' - 'a'] = [false,false,false, true,true,false, true,false,true, true,false,true, true,false,true];
        LowerBitmaps['n' - 'a'] = [false,false,false, true,true,false, true,false,true, true,false,true, true,false,true];
        LowerBitmaps['o' - 'a'] = [false,false,false, false,true,false, true,false,true, true,false,true, false,true,false];
        LowerBitmaps['p' - 'a'] = [false,false,false, true,true,false, true,false,true, true,true,false, true,false,false];
        LowerBitmaps['q' - 'a'] = [false,true,false, true,false,true, false,true,true, false,false,true, false,false,true];
        LowerBitmaps['r' - 'a'] = [false,false,false, true,true,false, true,false,false, true,false,false, true,false,false];
        LowerBitmaps['s' - 'a'] = [false,true,true, true,false,false, false,true,false, false,false,true, true,true,false];
        LowerBitmaps['t' - 'a'] = [true,false,false, true,true,false, true,false,false, true,false,false, false,true,true];
        LowerBitmaps['u' - 'a'] = [false,false,false, true,false,true, true,false,true, true,false,true, false,true,true];
        LowerBitmaps['v' - 'a'] = [false,false,false, true,false,true, true,false,true, false,true,false, false,true,false];
        LowerBitmaps['w' - 'a'] = [false,false,false, true,false,true, true,false,true, true,true,true, true,false,true];
        LowerBitmaps['x' - 'a'] = [false,false,false, true,false,true, false,true,false, true,false,true, false,false,false];
        LowerBitmaps['y' - 'a'] = [false,false,false, true,false,true, false,true,true, false,false,true, true,true,false];
        LowerBitmaps['z' - 'a'] = [false,false,false, true,true,false, false,true,false, true,false,false, true,true,false];
    }

    public TextRenderer(GL gl, uint program, uint vao, uint vbo)
    {
        _gl = gl;
        _program = program;
        _vao = vao;
        _vbo = vbo;
    }

    public unsafe void DrawQuad(float x, float y, float w, float h, float r, float g, float b, float a)
    {
        float[] v = [
            x, y, r, g, b, a,
            x + w, y, r, g, b, a,
            x + w, y + h, r, g, b, a,
            x, y, r, g, b, a,
            x + w, y + h, r, g, b, a,
            x, y + h, r, g, b, a,
        ];
        fixed (float* p = v)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(v.Length * sizeof(float)), p, BufferUsageARB.StreamDraw);
        _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 24, (void*)0);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, 24, (void*)8);
        _gl.EnableVertexAttribArray(1);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
    }

    public void DrawPixel(float x, float y, float size, float r, float g, float b)
    {
        DrawQuad(x, y, size, size, r, g, b, 1f);
    }

    public void DrawText(string text, float ox, float oy, float scale, float r, float g, float b)
    {
        float x = ox;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch >= '0' && ch <= '9')
            {
                DrawDigit(ch - '0', x, oy, scale, r, g, b);
                x += scale * 4;
            }
            else if (ch >= 'A' && ch <= 'Z')
            {
                DrawUpperChar(ch, x, oy, scale, r, g, b);
                x += scale * 4;
            }
            else if (ch >= 'a' && ch <= 'z')
            {
                DrawLowerChar(ch, x, oy, scale, r, g, b);
                x += scale * 4;
            }
            else if (ch == ' ')
            {
                x += scale * 2;
            }
            else if (ch == '.')
            {
                DrawPixel(x, oy, scale, r, g, b);
                x += scale * 4;
            }
            else if (ch == ':')
            {
                DrawPixel(x, oy - scale, scale, r, g, b);
                DrawPixel(x, oy - 3 * scale, scale, r, g, b);
                x += scale * 4;
            }
            else if (ch == '-')
            {
                DrawPixel(x, oy - 2 * scale, scale, r, g, b);
                DrawPixel(x + scale, oy - 2 * scale, scale, r, g, b);
                x += scale * 4;
            }
            else
            {
                x += scale * 2;
            }
        }
    }

    public void DrawDigit(int d, float ox, float oy, float px, float r, float g, float b)
    {
        bool[] m = DigitBitmaps[d];
        for (int py = 0; py < 5; py++)
            for (int pxx = 0; pxx < 3; pxx++)
                if (m[py * 3 + pxx])
                    DrawPixel(ox + pxx * px, oy - py * px, px, r, g, b);
    }

    public void DrawUpperChar(char ch, float ox, float oy, float px, float r, float g, float b)
    {
        if (ch < 'A' || ch > 'Z') return;
        bool[]? m = UpperBitmaps[ch - 'A'];
        if (m != null)
            for (int py = 0; py < 5; py++)
                for (int pxx = 0; pxx < 3; pxx++)
                    if (m[py * 3 + pxx])
                        DrawPixel(ox + pxx * px, oy - py * px, px, r, g, b);
    }

    public void DrawLowerChar(char ch, float ox, float oy, float px, float r, float g, float b)
    {
        if (ch < 'a' || ch > 'z') return;
        bool[]? m = LowerBitmaps[ch - 'a'];
        if (m != null)
            for (int py = 0; py < 5; py++)
                for (int pxx = 0; pxx < 3; pxx++)
                    if (m[py * 3 + pxx])
                        DrawPixel(ox + pxx * px, oy - py * px, px, r, g, b);
    }
}
