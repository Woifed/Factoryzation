using System;
using System.IO;
using Silk.NET.OpenGL;
using StbImageSharp;

namespace Factoryzation.Core.Engine;

public sealed class TextureAtlas : IDisposable
{
    private GL _gl = null!;
    private uint _texture;
    private int _tileSize;
    private int _columns;

    public uint Handle => _texture;
    public int TileSize => _tileSize;
    public int Columns => _columns;

    public unsafe void Load(GL gl, string[] texturePaths, int columns)
    {
        _gl = gl;
        _columns = columns;

        ImageResult[] images = new ImageResult[texturePaths.Length];
        int maxSize = 0;

        for (int i = 0; i < texturePaths.Length; i++)
        {
            string path = FindTexturePath(texturePaths[i]);
            images[i] = ImageResult.FromMemory(File.ReadAllBytes(path), ColorComponents.RedGreenBlueAlpha);
            maxSize = System.Math.Max(maxSize, System.Math.Max(images[i].Width, images[i].Height));
        }

        _tileSize = maxSize;
        int rows = (texturePaths.Length + columns - 1) / columns;
        int atlasWidth = columns * _tileSize;
        int atlasHeight = rows * _tileSize;

        byte[] atlasData = new byte[atlasWidth * atlasHeight * 4];

        for (int i = 0; i < images.Length; i++)
        {
            ImageResult image = images[i];
            int col = i % columns;
            int row = i / columns;

            int copyW = System.Math.Min(image.Width, _tileSize);
            int copyH = System.Math.Min(image.Height, _tileSize);

            for (int y = 0; y < copyH; y++)
            {
                for (int x = 0; x < copyW; x++)
                {
                    int srcIdx = (y * image.Width + x) * 4;
                    int dstX = col * _tileSize + x;
                    int dstY = row * _tileSize + y;
                    int dstIdx = (dstY * atlasWidth + dstX) * 4;

                    atlasData[dstIdx + 0] = image.Data[srcIdx + 0];
                    atlasData[dstIdx + 1] = image.Data[srcIdx + 1];
                    atlasData[dstIdx + 2] = image.Data[srcIdx + 2];
                    atlasData[dstIdx + 3] = image.Data[srcIdx + 3];
                }
            }
        }

        _texture = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, _texture);

        int wrapRepeat = (int)TextureWrapMode.Repeat;
        int filterNearest = (int)TextureMagFilter.Nearest;
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, ref wrapRepeat);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, ref wrapRepeat);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, ref filterNearest);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, ref filterNearest);

        fixed (byte* ptr = atlasData)
        {
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba, (uint)atlasWidth, (uint)atlasHeight, 0, PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        }

        _gl.GenerateTextureMipmap(_texture);
    }

    private static string FindTexturePath(string texturePath)
    {
        string path = Path.Combine(AppContext.BaseDirectory, texturePath);
        if (File.Exists(path)) return path;

        string projectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
        path = Path.Combine(projectDir, texturePath);
        if (File.Exists(path)) return path;

        Console.Error.WriteLine($"[TextureAtlas] Warning: Texture not found: {texturePath}, using fallback");
        path = Path.Combine(AppContext.BaseDirectory, "Textures/stone.png");
        if (File.Exists(path)) return path;

        path = Path.Combine(projectDir, "Textures/stone.png");
        if (File.Exists(path)) return path;

        throw new FileNotFoundException($"Texture not found and no fallback available: {texturePath}");
    }

    public void Bind(TextureUnit unit = TextureUnit.Texture0)
    {
        _gl.ActiveTexture(unit);
        _gl.BindTexture(TextureTarget.Texture2D, _texture);
    }

    public void Dispose()
    {
        if (_texture != 0)
        {
            _gl.DeleteTexture(_texture);
            _texture = 0;
        }
    }
}
