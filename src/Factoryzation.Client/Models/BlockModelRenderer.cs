using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;
using Factoryzation.Client;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
using Factoryzation.Engine;
using Factoryzation.Game.Content;
using Factoryzation.Common.Math;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
using StbImageSharp;

namespace Factoryzation.Client.Models;

/// <summary>
/// Renders 3D bbmodel blocks (e.g. CrystalLanternUp) at cached positions.
/// Positions are tracked via <see cref="OnBlockChanged"/> and only iterated
/// during render, avoiding a full-chunk scan every frame.
/// </summary>
    public sealed class BlockModelRenderer : IDisposable
    {
        public const int MaxLights = 16;

        private GL _gl = null!;
        private uint _shaderProgram;
        private int _viewLoc;
        private int _projLoc;
        private int _modelLoc;
        private int _textureLoc;
        private int _glowLoc;

    private readonly ResourceLocator _locator;
    private readonly ModelCache _modelCache;

    private readonly Dictionary<BlockId, uint> _textures = new();
    private readonly Dictionary<BlockId, (uint Vao, uint Vbo, uint Ibo, int IndexCount)> _gpuBuffers = new();
    private readonly Dictionary<BlockId, (Vector3 Center, float Scale)> _modelInfo = new();

    private readonly HashSet<BlockId> _registeredBlocks = new();
    private readonly HashSet<Vector3Int> _positions = new();
    private float _renderDistance = 80f;

    // Cached lantern lights: rebuilt only when a lantern is placed/broken or a
    // chunk is rescanned, not every frame. Lights are static (no flicker).
    private readonly List<Vector3> _lanternPositions = new();
    private readonly HashSet<Vector3Int> _lanternSet = new();
    private int _lightsVersion;
    public int LightsVersion => _lightsVersion;

    private const float LanternLightRadius = 14f;
    private static readonly Vector3 LanternLightColor = new(1.0f, 0.85f, 0.55f);

    public BlockModelRenderer(ResourceLocator locator)
    {
        _locator = locator;
        _modelCache = new ModelCache(new BbModelLoader(locator));
    }

    public void Initialize(GL gl)
    {
        _gl = gl;
        _shaderProgram = ShaderHelper.CompileProgram(_gl, "Shaders/item.vert", "Shaders/item.frag");
        _viewLoc = _gl.GetUniformLocation(_shaderProgram, "uView");
        _projLoc = _gl.GetUniformLocation(_shaderProgram, "uProjection");
        _modelLoc = _gl.GetUniformLocation(_shaderProgram, "uModel");
        _textureLoc = _gl.GetUniformLocation(_shaderProgram, "uTexture");
        _glowLoc = _gl.GetUniformLocation(_shaderProgram, "uGlow");
    }

    public void RegisterBlockModel(BlockId blockId, string modelPath)
    {
        if (_gpuBuffers.ContainsKey(blockId)) return;

        BbModelData model;
        try
        {
            model = _modelCache.GetOrLoad(modelPath);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[BlockModelRenderer] Failed to load {modelPath}: {ex.Message}");
            return;
        }

        var mesh = new BbMeshBuilder();
        mesh.Build(model);

        Vector3 min = new Vector3(float.MaxValue);
        Vector3 max = new Vector3(float.MinValue);
        foreach (var v in mesh.Vertices)
        {
            min = Vector3.Min(min, v.Position);
            max = Vector3.Max(max, v.Position);
        }
        Vector3 center = (min + max) * 0.5f;

        uint tex = LoadTextureFromData(model.TextureData);
        _textures[blockId] = tex;
        _modelInfo[blockId] = (center, 1f);
        _registeredBlocks.Add(blockId);

        UploadMesh(blockId, mesh);
        mesh.Dispose();
    }

    public void OnBlockChanged(int x, int y, int z, BlockId block)
    {
        var pos = new Vector3Int(x, y, z);
        if (_registeredBlocks.Contains(block))
            _positions.Add(pos);
        else
            _positions.Remove(pos);

        if (block == BlockId.Lantern)
        {
            if (_lanternSet.Add(pos))
            {
                _lanternPositions.Add(new Vector3(pos.X + 0.5f, pos.Y + 0.6f, pos.Z + 0.5f));
                _lightsVersion++;
            }
        }
        else if (_lanternSet.Remove(pos))
        {
            _lightsVersion++;
            for (int i = 0; i < _lanternPositions.Count; i++)
            {
                var p = _lanternPositions[i];
                if ((int)(p.X - 0.5f) == pos.X && (int)(p.Y - 0.6f) == pos.Y && (int)(p.Z - 0.5f) == pos.Z)
                {
                    int last = _lanternPositions.Count - 1;
                    _lanternPositions[i] = _lanternPositions[last];
                    _lanternPositions.RemoveAt(last);
                    break;
                }
            }
        }
    }

    public void ScanChunk(Chunk chunk)
    {
        Vector3 origin = chunk.WorldOrigin;
        for (int z = 0; z < Chunk.Size; z++)
        for (int y = 0; y < Chunk.Size; y++)
        for (int x = 0; x < Chunk.Size; x++)
        {
            BlockId blockId = chunk.GetVoxel(x, y, z);
            if (!_registeredBlocks.Contains(blockId)) continue;
            var pos = new Vector3Int((int)origin.X + x, (int)origin.Y + y, (int)origin.Z + z);
            _positions.Add(pos);
            if (blockId == BlockId.Lantern && _lanternSet.Add(pos))
            {
                _lanternPositions.Add(new Vector3(pos.X + 0.5f, pos.Y + 0.6f, pos.Z + 0.5f));
                _lightsVersion++;
            }
        }
    }

    public unsafe void Render(Matrix4x4 view, Matrix4x4 projection, Vector3 cameraPos)
    {
        if (_shaderProgram == 0 || _positions.Count == 0) return;

        _gl.UseProgram(_shaderProgram);
        _gl.UniformMatrix4(_viewLoc, 1, false, (float*)&view);
        _gl.UniformMatrix4(_projLoc, 1, false, (float*)&projection);

        _gl.Enable(EnableCap.DepthTest);
        _gl.DepthMask(true);
        _gl.DepthFunc(DepthFunction.Less);
        _gl.Disable(EnableCap.CullFace);
        _gl.Enable(EnableCap.Blend);

        float distSq = _renderDistance * _renderDistance;

        foreach (var pos in _positions)
        {
            Vector3 blockWorldPos = new Vector3(pos.X + 0.5f, pos.Y + 0.5f, pos.Z + 0.5f);
            if (Vector3.DistanceSquared(blockWorldPos, cameraPos) > distSq)
                continue;

            BlockId blockId = _world?.GetBlock(pos.X, pos.Y, pos.Z) ?? BlockId.Air;
            if (!_gpuBuffers.TryGetValue(blockId, out var buffers)) continue;
            if (!_textures.TryGetValue(blockId, out var tex)) continue;
            if (!_modelInfo.TryGetValue(blockId, out var info)) continue;

            Matrix4x4 center = Matrix4x4.CreateTranslation(-info.Center);
            Matrix4x4 scale = Matrix4x4.CreateScale(info.Scale);
            Matrix4x4 lift = Matrix4x4.CreateTranslation(blockWorldPos);
            Matrix4x4 modelMatrix = center * scale * lift;

            _gl.UniformMatrix4(_modelLoc, 1, false, (float*)&modelMatrix);
            if (_glowLoc >= 0) _gl.Uniform1(_glowLoc, blockId == BlockId.Lantern ? 1 : 0);

            _gl.ActiveTexture(TextureUnit.Texture0);
            _gl.BindTexture(TextureTarget.Texture2D, tex);
            _gl.Uniform1(_textureLoc, 0);

            _gl.BindVertexArray(buffers.Vao);
            _gl.DrawElements(PrimitiveType.Triangles, (uint)buffers.IndexCount, DrawElementsType.UnsignedInt, (void*)0);
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.CullFace);
    }

    /// <summary>
    /// Copies up to <paramref name="positions"/>.Length nearest cached lantern
    /// lights into the output spans. Allocation-free: selection is done with an
    /// incremental partial selection sort over squared distances.
    /// </summary>
    public int GetLanternLights(Vector3 around, float maxDistance, Span<Vector3> positions, Span<float> radii, Span<Vector3> colors)
    {
        int maxOut = System.Math.Min(positions.Length, System.Math.Min(radii.Length, colors.Length));
        int lanternCount = _lanternPositions.Count;
        if (maxOut == 0 || lanternCount == 0) return 0;

        float maxDistSq = maxDistance * maxDistance;
        Span<float> bestDistSq = maxOut <= 64 ? stackalloc float[maxOut] : new float[maxOut];
        int outCount = 0;
        float worstDistSq = float.MaxValue;
        int worstIdx = 0;

        for (int i = 0; i < lanternCount; i++)
        {
            Vector3 center = _lanternPositions[i];
            float dx = center.X - around.X;
            float dy = center.Y - around.Y;
            float dz = center.Z - around.Z;
            float dSq = dx * dx + dy * dy + dz * dz;
            if (dSq > maxDistSq || dSq >= worstDistSq) continue;

            if (outCount < maxOut)
            {
                bestDistSq[outCount] = dSq;
                positions[outCount] = center;
                if (dSq > worstDistSq || outCount == 0) { worstDistSq = dSq; worstIdx = outCount; }
                outCount++;
                if (outCount == maxOut)
                {
                    // Buffer full once: from now on track the true farthest entry.
                    worstDistSq = bestDistSq[0];
                    worstIdx = 0;
                    for (int j = 1; j < outCount; j++)
                    {
                        if (bestDistSq[j] > worstDistSq) { worstDistSq = bestDistSq[j]; worstIdx = j; }
                    }
                }
            }
            else
            {
                // Replace the farthest selected light with this closer one.
                bestDistSq[worstIdx] = dSq;
                positions[worstIdx] = center;
                worstDistSq = bestDistSq[0];
                worstIdx = 0;
                for (int j = 1; j < outCount; j++)
                {
                    if (bestDistSq[j] > worstDistSq) { worstDistSq = bestDistSq[j]; worstIdx = j; }
                }
            }
        }

        for (int i = 0; i < outCount; i++)
        {
            radii[i] = LanternLightRadius;
            colors[i] = LanternLightColor;
        }
        return outCount;
    }

    private VoxelWorld? _world;

    public void SetWorld(VoxelWorld world)
    {
        _world = world;
        _positions.Clear();
        _lanternPositions.Clear();
        _lanternSet.Clear();
        foreach (var chunk in world.GetLoadedChunks())
            ScanChunk(chunk);
    }

    private unsafe void UploadMesh(BlockId blockId, BbMeshBuilder mesh)
    {
        if (mesh.VertexCount == 0) return;

        uint vao = _gl.GenVertexArray();
        _gl.BindVertexArray(vao);

        uint vbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
        fixed (BbVertex* ptr = mesh.Vertices)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(mesh.VertexCount * BbVertex.Stride), ptr, BufferUsageARB.StaticDraw);
        }

        uint ibo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, ibo);
        fixed (uint* ptr = mesh.Indices)
        {
            _gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(mesh.IndexCount * sizeof(uint)), ptr, BufferUsageARB.StaticDraw);
        }

        uint stride = BbVertex.Stride;
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)12);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, stride, (void*)24);
        _gl.EnableVertexAttribArray(2);

        _gl.BindVertexArray(0);

        _gpuBuffers[blockId] = (vao, vbo, ibo, mesh.IndexCount);
    }

    private unsafe uint LoadTextureFromData(byte[]? pngData)
    {
        if (pngData == null || pngData.Length == 0)
            return CreateFallbackTexture();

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
        foreach (var buf in _gpuBuffers.Values)
        {
            _gl.DeleteVertexArray(buf.Vao);
            _gl.DeleteBuffer(buf.Vbo);
            _gl.DeleteBuffer(buf.Ibo);
        }
        _gpuBuffers.Clear();

        foreach (var tex in _textures.Values)
            _gl.DeleteTexture(tex);
        _textures.Clear();

        _gl.DeleteProgram(_shaderProgram);
    }
}