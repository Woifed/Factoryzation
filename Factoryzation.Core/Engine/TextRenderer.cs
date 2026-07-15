using System.Collections.Generic;
using Silk.NET.OpenGL;

namespace Factoryzation.Core.Engine;

public sealed class TextRenderer
{
    private readonly GL _gl;
    private readonly uint _program;
    private readonly uint _vao;
    private readonly uint _vbo;

    private readonly uint _textProgram;
    private readonly uint _textVao;
    private readonly uint _textVbo;
    private readonly int _uFontLoc;
    private readonly Font _font;

    public TextRenderer(GL gl, uint program, uint vao, uint vbo)
    {
        _gl = gl;
        _program = program;
        _vao = vao;
        _vbo = vbo;

        _font = Font.Current ?? new Font(gl, "Fonts/consola.ttf");

        _textProgram = ShaderHelper.CompileProgram(gl, "Shaders/text.vert", "Shaders/text.frag");
        _uFontLoc = gl.GetUniformLocation(_textProgram, "uFont");

        _textVao = gl.GenVertexArray();
        _textVbo = gl.GenBuffer();
    }

    public unsafe void DrawQuad(float x, float y, float w, float h, float r, float g, float b, float a)
    {
        _gl.UseProgram(_program);
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);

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

    public float LineHeight(float scale) => _font.LineHeightUnits(scale);

    public unsafe void DrawText(string text, float ox, float oy, float scale, float r, float g, float b, float a = 1f)
    {
        if (string.IsNullOrEmpty(text)) return;

        float rs = _font.RenderScale(scale);
        float baseline = oy - _font.AscentUnits(scale);
        float penX = ox;

        var verts = new List<float>(text.Length * 48);
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (_font.TryGetGlyph(ch, out var glyph))
            {
                if (glyph.Width > 0 && glyph.Height > 0)
                {
                    float xl = penX + glyph.XOff * rs;
                    float yt = baseline - glyph.YOff * rs;
                    float xr = xl + glyph.Width * rs;
                    float yb = yt - glyph.Height * rs;

                    AddVertex(verts, xl, yb, glyph.U0, glyph.V1, r, g, b, a);
                    AddVertex(verts, xr, yb, glyph.U1, glyph.V1, r, g, b, a);
                    AddVertex(verts, xr, yt, glyph.U1, glyph.V0, r, g, b, a);
                    AddVertex(verts, xl, yb, glyph.U0, glyph.V1, r, g, b, a);
                    AddVertex(verts, xr, yt, glyph.U1, glyph.V0, r, g, b, a);
                    AddVertex(verts, xl, yt, glyph.U0, glyph.V0, r, g, b, a);
                }
                penX += glyph.Advance * rs;
            }
            else
            {
                penX += _font.FallbackAdvance * rs;
            }
        }

        if (verts.Count == 0) return;

        _gl.UseProgram(_textProgram);
        _gl.BindVertexArray(_textVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _textVbo);

        float[] arr = verts.ToArray();
        fixed (float* p = arr)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(arr.Length * sizeof(float)), p, BufferUsageARB.StreamDraw);

        _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 32, (void*)0);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, 32, (void*)8);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, 32, (void*)16);
        _gl.EnableVertexAttribArray(2);

        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, _font.Texture);
        _gl.Uniform1(_uFontLoc, 0);

        _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)(arr.Length / 8));

        _gl.BindTexture(TextureTarget.Texture2D, 0);

        _gl.UseProgram(_program);
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
    }

    private static void AddVertex(List<float> v, float x, float y, float u, float w, float r, float g, float b, float a)
    {
        v.Add(x); v.Add(y);
        v.Add(u); v.Add(w);
        v.Add(r); v.Add(g); v.Add(b); v.Add(a);
    }
}
