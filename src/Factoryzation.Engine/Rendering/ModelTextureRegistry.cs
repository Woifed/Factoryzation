using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;
using StbImageSharp;
using Factoryzation.Engine;

namespace Factoryzation.Engine.Rendering;

public sealed class ModelTextureRegistry : IDisposable
{
    private GL _gl = null!;

    private readonly Dictionary<string, uint> _textureHandles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ModelTextureInfo> _textureInfos = new(StringComparer.OrdinalIgnoreCase);

    public struct ModelTextureInfo
    {
        public string Name;
        public string? FilePath;
        public byte[]? EmbeddedData;
        public int Width;
        public int Height;
        public bool IsExternalFile;
    }

    public void Initialize(GL gl)
    {
        _gl = gl;
    }

    public void RegisterTexture(string name, string filePath, int width = 0, int height = 0)
    {
        if (_textureInfos.ContainsKey(name)) return;

        _textureInfos[name] = new ModelTextureInfo
        {
            Name = name,
            FilePath = filePath,
            Width = width,
            Height = height,
            IsExternalFile = true
        };
    }

    public void RegisterTexture(string name, byte[] embeddedData, int width, int height)
    {
        if (_textureInfos.ContainsKey(name)) return;

        _textureInfos[name] = new ModelTextureInfo
        {
            Name = name,
            EmbeddedData = embeddedData,
            Width = width,
            Height = height,
            IsExternalFile = false
        };
    }

    public uint GetOrLoadTexture(string name)
    {
        if (_textureHandles.TryGetValue(name, out uint handle))
            return handle;

        if (!_textureInfos.TryGetValue(name, out var info))
            return CreateFallbackTexture();

        handle = info.IsExternalFile
            ? LoadTextureFromFile(info.FilePath!)
            : LoadTextureFromData(info.EmbeddedData!, info.Width, info.Height);

        _textureHandles[name] = handle;
        return handle;
    }

    public bool TryGetTexture(string name, out uint handle)
    {
        if (_textureHandles.TryGetValue(name, out handle))
            return true;

        if (!_textureInfos.TryGetValue(name, out var info))
            return false;

        handle = info.IsExternalFile
            ? LoadTextureFromFile(info.FilePath!)
            : LoadTextureFromData(info.EmbeddedData!, info.Width, info.Height);

        _textureHandles[name] = handle;
        return true;
    }

    private unsafe uint LoadTextureFromFile(string filePath)
    {
        string fullPath = ResourceLocator.Resolve(filePath);
        byte[] png = File.ReadAllBytes(fullPath);
        var image = ImageResult.FromMemory(png, ColorComponents.RedGreenBlueAlpha);

        uint tex = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, tex);

        int wrapRepeat = (int)TextureWrapMode.Repeat;
        int filterNearest = (int)TextureMagFilter.Nearest;
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, ref wrapRepeat);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, ref wrapRepeat);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, ref filterNearest);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, ref filterNearest);

        fixed (byte* ptr = image.Data)
        {
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba,
                (uint)image.Width, (uint)image.Height, 0,
                PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        }

        _gl.GenerateTextureMipmap(tex);
        return tex;
    }

    private unsafe uint LoadTextureFromData(byte[] pngData, int width, int height)
    {
        var image = ImageResult.FromMemory(pngData, ColorComponents.RedGreenBlueAlpha);

        uint tex = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, tex);

        int wrapRepeat = (int)TextureWrapMode.Repeat;
        int filterNearest = (int)TextureMagFilter.Nearest;
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, ref wrapRepeat);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, ref wrapRepeat);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, ref filterNearest);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, ref filterNearest);

        fixed (byte* ptr = image.Data)
        {
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba,
                (uint)image.Width, (uint)image.Height, 0,
                PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        }

        _gl.GenerateTextureMipmap(tex);
        return tex;
    }

    private unsafe uint CreateFallbackTexture()
    {
        uint tex = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, tex);

        byte[] data = [255, 0, 255, 255];
        fixed (byte* ptr = data)
        {
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba, 1, 1, 0,
                PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        }

        return tex;
    }

    public void Dispose()
    {
        foreach (var handle in _textureHandles.Values)
        {
            if (handle != 0)
                _gl.DeleteTexture(handle);
        }
        _textureHandles.Clear();
        _textureInfos.Clear();
    }
}