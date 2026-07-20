using System;
using System.Collections.Generic;
using System.IO;
using Silk.NET.OpenGL;
using StbTrueTypeSharp;

namespace Factoryzation.Core.Engine;

public sealed class Font
{
    public struct Glyph
    {
        public float U0, V0, U1, V1;
        public int Width, Height;
        public int XOff, YOff;
        public float Advance;
    }

    private const int BakePixelHeight = 48;
    private const int AtlasWidth = 1024;
    private const int AtlasHeight = 1024;
    private const float PixelToUnit = 6f / BakePixelHeight;

    private readonly GL _gl;
    private readonly Dictionary<int, Glyph> _glyphs = new();
    private readonly uint _texture;
    private readonly float _ascentPx;
    private readonly float _descentPx;
    private readonly float _fallbackAdvance;

    public uint Texture => _texture;

    public static Font? Current { get; private set; }

    public unsafe Font(GL gl, string fontPath)
    {
        _gl = gl;

        byte[] fontData = File.ReadAllBytes(ResolvePath(fontPath));
        var info = StbTrueType.CreateFont(fontData, 0);
        if (info == null)
            throw new Exception($"Failed to load font: {fontPath}");

        float scale = StbTrueType.stbtt_ScaleForPixelHeight(info, BakePixelHeight);

        int ascent, descent, lineGap;
        StbTrueType.stbtt_GetFontVMetrics(info, &ascent, &descent, &lineGap);
        _ascentPx = ascent * scale;
        _descentPx = descent * scale;

        byte[] atlas = new byte[AtlasWidth * AtlasHeight];
        int penX = 0, penY = 0, shelfHeight = 0;
        const int pad = 1;

        var codepoints = BuildCharset();

        foreach (int cp in codepoints)
        {
            int aw, lsb;
            StbTrueType.stbtt_GetCodepointHMetrics(info, cp, &aw, &lsb);
            float advance = aw * scale;

            int w, h, xoff, yoff;
            byte* bitmap = StbTrueType.stbtt_GetCodepointBitmap(info, scale, scale, cp, &w, &h, &xoff, &yoff);

            var glyph = new Glyph
            {
                Width = w,
                Height = h,
                XOff = xoff,
                YOff = yoff,
                Advance = advance,
            };

            if (bitmap != null && w > 0 && h > 0)
            {
                if (penX + w + pad > AtlasWidth)
                {
                    penX = 0;
                    penY += shelfHeight + pad;
                    shelfHeight = 0;
                }

                if (penY + h <= AtlasHeight)
                {
                    for (int row = 0; row < h; row++)
                        for (int col = 0; col < w; col++)
                            atlas[(penY + row) * AtlasWidth + (penX + col)] = bitmap[row * w + col];

                    glyph.U0 = penX / (float)AtlasWidth;
                    glyph.V0 = penY / (float)AtlasHeight;
                    glyph.U1 = (penX + w) / (float)AtlasWidth;
                    glyph.V1 = (penY + h) / (float)AtlasHeight;

                    penX += w + pad;
                    if (h > shelfHeight) shelfHeight = h;
                }
                else
                {
                    glyph.Width = 0;
                    glyph.Height = 0;
                }

                StbTrueType.stbtt_FreeBitmap(bitmap, null);
            }

            _glyphs[cp] = glyph;
        }

        _fallbackAdvance = _glyphs.TryGetValue(' ', out var sp) ? sp.Advance : BakePixelHeight * 0.5f;

        _texture = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, _texture);
        gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

        fixed (byte* p = atlas)
            gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.R8, AtlasWidth, AtlasHeight, 0,
                PixelFormat.Red, PixelType.UnsignedByte, p);
        gl.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
        gl.BindTexture(TextureTarget.Texture2D, 0);

        Current = this;
    }

    private static List<int> BuildCharset()
    {
        var codepointList = new List<int>();
        for (int c = 0x20; c <= 0x7E; c++) codepointList.Add(c);      // basic ASCII
        for (int c = 0x0400; c <= 0x045F; c++) codepointList.Add(c);  // Cyrillic
        return codepointList;
    }

    public bool TryGetGlyph(char ch, out Glyph glyph)
    {
        if (_glyphs.TryGetValue(ch, out glyph)) return true;
        glyph = default;
        return false;
    }

    public float RenderScale(float scale) => scale * PixelToUnit;

    public float AscentUnits(float scale) => _ascentPx * RenderScale(scale);

    public float DescentUnits(float scale) => _descentPx * RenderScale(scale);

    public float LineHeightUnits(float scale)
    {
        float rs = RenderScale(scale);
        return (_ascentPx - _descentPx) * rs;
    }

    public float FallbackAdvance => _fallbackAdvance;

    public float Measure(string text, float scale)
    {
        float rs = RenderScale(scale);
        float width = 0f;
        for (int i = 0; i < text.Length; i++)
        {
            if (_glyphs.TryGetValue(text[i], out var g))
                width += g.Advance * rs;
            else
                width += _fallbackAdvance * rs;
        }
        return width;
    }

    private static string ResolvePath(string path)
    {
        string full = Path.Combine(AppContext.BaseDirectory, path);
        if (!File.Exists(full))
        {
            string projectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
            full = Path.Combine(projectDir, path);
        }
        if (!File.Exists(full))
            throw new FileNotFoundException($"Font not found: {path}");
        return full;
    }

    public void Dispose()
    {
        _gl.DeleteTexture(_texture);
    }
}
