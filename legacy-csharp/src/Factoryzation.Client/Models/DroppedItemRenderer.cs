using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Silk.NET.OpenGL;
using Factoryzation.Common.Items;
using Factoryzation.Common.Ecs;
using Factoryzation.Game.Ecs;
using Factoryzation.Client;
using Factoryzation.Common;
using Factoryzation.Common.World;
using Factoryzation.Engine;
using Factoryzation.Game.Content;
using Factoryzation.Engine.Rendering;

namespace Factoryzation.Client.Models;

/// <summary>
/// Renders item-type drops (e.g. weapons) lying in the world as spinning 3D
/// models, using each item's Blockbench model and texture. Block-type drops are
/// rendered separately by <see cref="GLRenderer"/> as textured cubes.
/// </summary>
public sealed class DroppedItemRenderer : IDisposable
{
    private GL _gl = null!;
    private uint _shaderProgram;
    private int _viewLoc;
    private int _projLoc;
    private int _modelLoc;
    private int _textureLoc;

    private readonly ModelCache _modelCache;
    private readonly ModelTextureRegistry _textureRegistry;

    private readonly Dictionary<ItemId, string> _itemTextureNames = new();
    private readonly Dictionary<ItemId, (uint Vao, uint Vbo, uint Ibo, int IndexCount)> _gpuBuffers = new();
    private readonly Dictionary<ItemId, (Vector3 Center, float Scale)> _modelInfo = new();

    public DroppedItemRenderer(ModelTextureRegistry textureRegistry)
    {
        _modelCache = new ModelCache(new BbModelLoader());
        _textureRegistry = textureRegistry;
    }

    public void Initialize(GL gl)
    {
        _gl = gl;
        _shaderProgram = ShaderHelper.CompileProgram(_gl, "Shaders/item.vert", "Shaders/item.frag");
        _viewLoc = _gl.GetUniformLocation(_shaderProgram, "uView");
        _projLoc = _gl.GetUniformLocation(_shaderProgram, "uProjection");
        _modelLoc = _gl.GetUniformLocation(_shaderProgram, "uModel");
        _textureLoc = _gl.GetUniformLocation(_shaderProgram, "uTexture");
    }

    public void LoadItem(ItemId itemId, string modelPath)
    {
        if (_gpuBuffers.ContainsKey(itemId)) return;

        BbModelData model;
        try
        {
            model = _modelCache.GetOrLoad(modelPath);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[DroppedItemRenderer] Failed to load {modelPath}: {ex.Message}");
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
        float span = MathF.Max(max.X - min.X, MathF.Max(max.Y - min.Y, max.Z - min.Z));
        float scale = span > 1e-4f ? 0.0875f / span : 1f;

        string textureName = model.Name;
        if (model.HasExternalTexture && !string.IsNullOrEmpty(model.TextureFilePath))
        {
            textureName = model.TextureFilePath;
            _textureRegistry.RegisterTexture(textureName, model.TextureFilePath, model.TextureWidth, model.TextureHeight);
        }
        else if (model.TextureData != null && model.TextureData.Length > 0)
        {
            _textureRegistry.RegisterTexture(textureName, model.TextureData, model.TextureWidth, model.TextureHeight);
        }

        _itemTextureNames[itemId] = textureName;
        _modelInfo[itemId] = (center, scale);

        UploadMesh(itemId, mesh);
        mesh.Dispose();
    }

    public unsafe void RenderItems(IReadOnlyList<CDroppedItemRender> items, Matrix4x4 view, Matrix4x4 projection)
    {
        if (_shaderProgram == 0) return;

        bool any = false;
        foreach (var it in items)
        {
            if (it.Item != ItemId.None && _gpuBuffers.ContainsKey(it.Item)) { any = true; break; }
        }
        if (!any) return;

        _gl.UseProgram(_shaderProgram);
        _gl.UniformMatrix4(_viewLoc, 1, false, (float*)&view);
        _gl.UniformMatrix4(_projLoc, 1, false, (float*)&projection);

        _gl.Enable(EnableCap.DepthTest);
        _gl.DepthMask(true);
        _gl.DepthFunc(DepthFunction.Less);
        _gl.Disable(EnableCap.CullFace);
        _gl.Enable(EnableCap.Blend);

        foreach (var it in items)
        {
            if (!it.Visible) continue;
            if (it.Item == ItemId.None) continue;
            if (!_gpuBuffers.TryGetValue(it.Item, out var buffers)) continue;
            if (!_itemTextureNames.TryGetValue(it.Item, out var textureName)) continue;
            if (!_modelInfo.TryGetValue(it.Item, out var info)) continue;

            uint tex = _textureRegistry.GetOrLoadTexture(textureName);

            float bob = MathF.Sin(it.Age * 3f) * 0.06f;
            Matrix4x4 rot = Matrix4x4.CreateRotationY(it.Age * 2f);
            Matrix4x4 scale = Matrix4x4.CreateScale(info.Scale);
            Matrix4x4 center = Matrix4x4.CreateTranslation(-info.Center);
            Matrix4x4 lift = Matrix4x4.CreateTranslation(it.Position + new Vector3(0, bob + 0.25f, 0));
            Matrix4x4 baseModel = center * scale * rot * lift;

            int c = it.Count < 1 ? 1 : (it.Count > 64 ? 64 : it.Count);
            int renderCount = 1 + (c - 1) / 10;

            for (int s = 0; s < renderCount; s++)
            {
                Matrix4x4 model = baseModel;
                if (s > 0)
                {
                    float a = s * 2.39996323f;
                    float r = 0.05f * MathF.Sqrt(s);
                    Vector3 offset = new Vector3(MathF.Cos(a) * r, s * 0.02f, MathF.Sin(a) * r);
                    model = Matrix4x4.CreateTranslation(offset) * baseModel;
                }

                _gl.UniformMatrix4(_modelLoc, 1, false, (float*)&model);

                _gl.ActiveTexture(TextureUnit.Texture0);
                _gl.BindTexture(TextureTarget.Texture2D, tex);
                _gl.Uniform1(_textureLoc, 0);

                _gl.BindVertexArray(buffers.Vao);
                _gl.DrawElements(PrimitiveType.Triangles, (uint)buffers.IndexCount, DrawElementsType.UnsignedInt, (void*)0);
            }
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.CullFace);
    }

    private unsafe void UploadMesh(ItemId itemId, BbMeshBuilder mesh)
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

        _gpuBuffers[itemId] = (vao, vbo, ibo, mesh.IndexCount);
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

        _gl.DeleteProgram(_shaderProgram);
    }
}