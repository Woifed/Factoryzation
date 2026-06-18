using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using Silk.NET.Input;
using Factoryzation.Core.World;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.Engine;

public sealed class GLRenderer : IDisposable
{
    private GL _gl = null!;
    private uint _shaderProgram;
    private uint _vao;
    private uint _vbo;
    private uint _ibo;

    private readonly Dictionary<Vector3Int, ChunkBuffer> _chunkBuffers = new();

    private int _modelLoc;
    private int _viewLoc;
    private int _projLoc;
    private int _lightDirLoc;
    private int _fogColorLoc;
    private int _fogDistLoc;
    private int _atlasLoc;

    private uint _crosshairProgram;
    private uint _crosshairVao;
    private uint _crosshairVbo;

    private uint _highlightProgram;
    private uint _highlightVao;
    private uint _highlightVbo;
    private int _highlightViewLoc;
    private int _highlightProjLoc;
    private int _highlightBlockPosLoc;

    private uint _hudProgram;
    private uint _hudVao;
    private uint _hudVbo;

    private TextureAtlas? _atlas;

    private struct ChunkBuffer
    {
        public uint VBO;
        public uint IBO;
        public int IndexCount;
    }

    public void Initialize(GL gl)
    {
        _gl = gl;

        _gl.Enable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.CullFace);
        _gl.CullFace(TriangleFace.Back);
        _gl.FrontFace(FrontFaceDirection.Ccw);
        _gl.ClearColor(0.74f, 0.86f, 0.96f, 1.0f);

        CompileShaders();
        SetupVAO();
        CompileCrosshairShader();
        SetupCrosshairVAO();
        CompileHighlightShader();
        SetupHighlightVAO();
        SetupHUD();

        _atlas = new TextureAtlas();
        _atlas.Load(_gl, [
            "Textures/stone.png",
            "Textures/dirt.png",
            "Textures/wood.png",
            "Textures/grassblocktop.png",
            "Textures/grassblockside.png",
            "Textures/leaves.png",
            "Textures/logtop.png",
            "Textures/sand.png"
        ], 3);
    }

    private void CompileShaders()
    {
        string vertSource = LoadShaderSource("Shaders/shader.vert");
        string fragSource = LoadShaderSource("Shaders/shader.frag");

        uint vert = _gl.CreateShader(ShaderType.VertexShader);
        _gl.ShaderSource(vert, vertSource);
        _gl.CompileShader(vert);
        _gl.GetShader(vert, ShaderParameterName.CompileStatus, out int status);
        if (status == 0) throw new Exception($"Vertex shader error: {_gl.GetShaderInfoLog(vert)}");

        uint frag = _gl.CreateShader(ShaderType.FragmentShader);
        _gl.ShaderSource(frag, fragSource);
        _gl.CompileShader(frag);
        _gl.GetShader(frag, ShaderParameterName.CompileStatus, out status);
        if (status == 0) throw new Exception($"Fragment shader error: {_gl.GetShaderInfoLog(frag)}");

        _shaderProgram = _gl.CreateProgram();
        _gl.AttachShader(_shaderProgram, vert);
        _gl.AttachShader(_shaderProgram, frag);
        _gl.LinkProgram(_shaderProgram);
        _gl.GetProgram(_shaderProgram, ProgramPropertyARB.LinkStatus, out status);
        if (status == 0) throw new Exception($"Link error: {_gl.GetProgramInfoLog(_shaderProgram)}");

        _gl.DeleteShader(vert);
        _gl.DeleteShader(frag);

        _modelLoc = _gl.GetUniformLocation(_shaderProgram, "uModel");
        _viewLoc = _gl.GetUniformLocation(_shaderProgram, "uView");
        _projLoc = _gl.GetUniformLocation(_shaderProgram, "uProjection");
        _lightDirLoc = _gl.GetUniformLocation(_shaderProgram, "uLightDir");
        _fogColorLoc = _gl.GetUniformLocation(_shaderProgram, "uFogColor");
        _fogDistLoc = _gl.GetUniformLocation(_shaderProgram, "uFogDistance");
        _atlasLoc = _gl.GetUniformLocation(_shaderProgram, "uAtlas");
    }

    private static string LoadShaderSource(string path)
    {
        string fullPath = Path.Combine(AppContext.BaseDirectory, path);
        if (!File.Exists(fullPath))
        {
            string projectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
            fullPath = Path.Combine(projectDir, path);
        }

        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"Shader not found: {path}");

        return File.ReadAllText(fullPath);
    }

    private uint CompileProgram(string vertPath, string fragPath)
    {
        string vertSource = LoadShaderSource(vertPath);
        string fragSource = LoadShaderSource(fragPath);

        uint vert = _gl.CreateShader(ShaderType.VertexShader);
        _gl.ShaderSource(vert, vertSource);
        _gl.CompileShader(vert);
        _gl.GetShader(vert, ShaderParameterName.CompileStatus, out int status);
        if (status == 0) throw new Exception($"Vertex shader error ({vertPath}): {_gl.GetShaderInfoLog(vert)}");

        uint frag = _gl.CreateShader(ShaderType.FragmentShader);
        _gl.ShaderSource(frag, fragSource);
        _gl.CompileShader(frag);
        _gl.GetShader(frag, ShaderParameterName.CompileStatus, out status);
        if (status == 0) throw new Exception($"Fragment shader error ({fragPath}): {_gl.GetShaderInfoLog(frag)}");

        uint program = _gl.CreateProgram();
        _gl.AttachShader(program, vert);
        _gl.AttachShader(program, frag);
        _gl.LinkProgram(program);
        _gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out status);
        if (status == 0) throw new Exception($"Link error ({vertPath}): {_gl.GetProgramInfoLog(program)}");

        _gl.DeleteShader(vert);
        _gl.DeleteShader(frag);

        return program;
    }

    private void CompileCrosshairShader()
    {
        _crosshairProgram = CompileProgram("Shaders/crosshair.vert", "Shaders/crosshair.frag");
    }

    private unsafe void SetupCrosshairVAO()
    {
        float size = 0.02f;
        float thickness = 0.0025f;

        float[] vertices = [
            -size, thickness,  size, thickness,
            -size, -thickness, size, -thickness,
            -thickness, size,  thickness, size,
            -thickness, -size, thickness, -size
        ];

        _crosshairVao = _gl.GenVertexArray();
        _gl.BindVertexArray(_crosshairVao);

        _crosshairVbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _crosshairVbo);

        fixed (float* ptr = vertices)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Length * sizeof(float)), ptr, BufferUsageARB.StaticDraw);
        }

        _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 8, (void*)0);
        _gl.EnableVertexAttribArray(0);

        _gl.BindVertexArray(0);
    }

    private void CompileHighlightShader()
    {
        _highlightProgram = CompileProgram("Shaders/highlight.vert", "Shaders/highlight.frag");
        _highlightViewLoc = _gl.GetUniformLocation(_highlightProgram, "uView");
        _highlightProjLoc = _gl.GetUniformLocation(_highlightProgram, "uProjection");
        _highlightBlockPosLoc = _gl.GetUniformLocation(_highlightProgram, "uBlockPos");
    }

    private unsafe void SetupHighlightVAO()
    {
        float e = -0.02f;
        float[] vertices = [
            e, e, e,       1-e, e, e,
            1-e, e, e,     1-e, 1-e, e,
            1-e, 1-e, e,   e, 1-e, e,
            e, 1-e, e,     e, e, e,

            e, e, 1-e,     1-e, e, 1-e,
            1-e, e, 1-e,   1-e, 1-e, 1-e,
            1-e, 1-e, 1-e, e, 1-e, 1-e,
            e, 1-e, 1-e,   e, e, 1-e,

            e, e, e,       e, e, 1-e,
            1-e, e, e,     1-e, e, 1-e,
            1-e, 1-e, e,   1-e, 1-e, 1-e,
            e, 1-e, e,     e, 1-e, 1-e,
        ];

        _highlightVao = _gl.GenVertexArray();
        _gl.BindVertexArray(_highlightVao);

        _highlightVbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _highlightVbo);

        fixed (float* ptr = vertices)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Length * sizeof(float)), ptr, BufferUsageARB.StaticDraw);
        }

        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 12, (void*)0);
        _gl.EnableVertexAttribArray(0);

        _gl.BindVertexArray(0);
    }

    private unsafe void SetupVAO()
    {
        _vao = _gl.GenVertexArray();
        _gl.BindVertexArray(_vao);

        _vbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);

        _ibo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, _ibo);

        uint stride = World.Vertex.Stride;

        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.EnableVertexAttribArray(0);

        _gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)12);
        _gl.EnableVertexAttribArray(1);

        _gl.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, stride, (void*)24);
        _gl.EnableVertexAttribArray(2);

        _gl.VertexAttribPointer(3, 1, VertexAttribPointerType.Float, false, stride, (void*)36);
        _gl.EnableVertexAttribArray(3);

        _gl.VertexAttribPointer(4, 2, VertexAttribPointerType.Float, false, stride, (void*)40);
        _gl.EnableVertexAttribArray(4);

        _gl.BindVertexArray(0);
    }

    public void UploadChunkMesh(Vector3Int coord, ChunkMeshData mesh)
    {
        if (!mesh.IsValid) return;

        DestroyChunkBuffer(coord);

        uint vbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);

        nuint vSize = (nuint)(mesh.VertexCount * World.Vertex.Stride);
        unsafe
        {
            fixed (World.Vertex* ptr = mesh.Vertices)
            {
                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)vSize, ptr, BufferUsageARB.StaticDraw);
            }
        }

        uint ibo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, ibo);

        int iSize = mesh.IndexCount * sizeof(uint);
        unsafe
        {
            fixed (uint* ptr = mesh.Indices)
            {
                _gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)iSize, ptr, BufferUsageARB.StaticDraw);
            }
        }

        _chunkBuffers[coord] = new ChunkBuffer
        {
            VBO = vbo,
            IBO = ibo,
            IndexCount = mesh.IndexCount
        };
    }

    public void DestroyChunkBuffer(Vector3Int coord)
    {
        if (_chunkBuffers.TryGetValue(coord, out var buf))
        {
            _gl.DeleteBuffer(buf.VBO);
            _gl.DeleteBuffer(buf.IBO);
            _chunkBuffers.Remove(coord);
        }
    }

    public unsafe void Render(Matrix4x4 view, Matrix4x4 projection, Vector3 lightDir, Vector3 fogColor, float fogDistance)
    {
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

        _gl.UseProgram(_shaderProgram);

        var model = Matrix4x4.Identity;
        _gl.UniformMatrix4(_modelLoc, 1, false, (float*)&model);
        _gl.UniformMatrix4(_viewLoc, 1, false, (float*)&view);
        _gl.UniformMatrix4(_projLoc, 1, false, (float*)&projection);
        _gl.Uniform3(_lightDirLoc, lightDir);
        _gl.Uniform3(_fogColorLoc, fogColor);
        _gl.Uniform1(_fogDistLoc, fogDistance);
        _gl.Uniform1(_atlasLoc, 0);

        _atlas?.Bind(TextureUnit.Texture0);

        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.BindVertexArray(_vao);

        foreach (var (_, buf) in _chunkBuffers)
        {
            _gl.BindBuffer(BufferTargetARB.ArrayBuffer, buf.VBO);
            _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, buf.IBO);

            SetupVertexAttribPointers();

            _gl.DrawElements(PrimitiveType.Triangles, (uint)buf.IndexCount, DrawElementsType.UnsignedInt, (void*)0);
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
    }

    public unsafe void RenderCrosshair()
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_crosshairProgram);
        _gl.BindVertexArray(_crosshairVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _crosshairVbo);

        _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 8, (void*)0);
        _gl.EnableVertexAttribArray(0);

        _gl.DrawArrays(PrimitiveType.Triangles, 0, 12);

        _gl.BindVertexArray(0);

        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    public unsafe void RenderBlockHighlight(Matrix4x4 view, Matrix4x4 projection, Vector3 blockPos)
    {
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        _gl.LineWidth(3.0f);

        _gl.UseProgram(_highlightProgram);
        _gl.UniformMatrix4(_highlightViewLoc, 1, false, (float*)&view);
        _gl.UniformMatrix4(_highlightProjLoc, 1, false, (float*)&projection);
        _gl.Uniform3(_highlightBlockPosLoc, blockPos);

        _gl.BindVertexArray(_highlightVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _highlightVbo);

        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 12, (void*)0);
        _gl.EnableVertexAttribArray(0);

        _gl.DrawArrays(PrimitiveType.Lines, 0, 24);

        _gl.BindVertexArray(0);

        _gl.Disable(EnableCap.Blend);
    }

    private unsafe void SetupVertexAttribPointers()
    {
        uint stride = World.Vertex.Stride;
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)12);
        _gl.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, stride, (void*)24);
        _gl.VertexAttribPointer(3, 1, VertexAttribPointerType.Float, false, stride, (void*)36);
        _gl.VertexAttribPointer(4, 2, VertexAttribPointerType.Float, false, stride, (void*)40);
    }

    private void SetupHUD()
    {
        _hudProgram = CompileProgram("Shaders/hud.vert", "Shaders/hud.frag");
        _hudVao = _gl.GenVertexArray();
        _hudVbo = _gl.GenBuffer();
    }

    public unsafe void RenderHotbar(BlockId[] hotbar, int selectedSlot, float miningProgress, float miningTime)
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        float slotSize = 0.06f;
        float gap = 0.005f;
        float totalWidth = HotbarSize * slotSize + (HotbarSize - 1) * gap;
        float startX = -totalWidth / 2f;
        float startY = -0.42f;

        for (int i = 0; i < HotbarSize; i++)
        {
            float x = startX + i * (slotSize + gap);
            float y = startY;

            float bgR = 0.2f, bgG = 0.2f, bgB = 0.2f, bgA = 0.7f;
            if (i == selectedSlot)
            {
                bgR = 0.9f; bgG = 0.9f; bgB = 0.9f; bgA = 0.9f;
            }

            float[] bgVerts = [
                x, y, bgR, bgG, bgB, bgA,
                x + slotSize, y, bgR, bgG, bgB, bgA,
                x + slotSize, y + slotSize, bgR, bgG, bgB, bgA,
                x, y, bgR, bgG, bgB, bgA,
                x + slotSize, y + slotSize, bgR, bgG, bgB, bgA,
                x, y + slotSize, bgR, bgG, bgB, bgA
            ];

            fixed (float* ptr = bgVerts)
            {
                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(bgVerts.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
            }

            _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 24, (void*)0);
            _gl.EnableVertexAttribArray(0);
            _gl.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, 24, (void*)8);
            _gl.EnableVertexAttribArray(1);

            _gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            if (hotbar[i] != BlockId.Air)
            {
                var data = BlockRegistry.Get(hotbar[i]);
                float cR = data.Color.X, cG = data.Color.Y, cB = data.Color.Z;
                float pad = slotSize * 0.2f;
                float ix = x + pad;
                float iy = y + pad;
                float is_ = slotSize - pad * 2;

                float[] iconVerts = [
                    ix, iy, cR, cG, cB, 1f,
                    ix + is_, iy, cR, cG, cB, 1f,
                    ix + is_, iy + is_, cR, cG, cB, 1f,
                    ix, iy, cR, cG, cB, 1f,
                    ix + is_, iy + is_, cR, cG, cB, 1f,
                    ix, iy + is_, cR, cG, cB, 1f
                ];

                fixed (float* ptr = iconVerts)
                {
                    _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(iconVerts.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
                }

                _gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
            }
        }

        if (miningTime > 0f && miningProgress > 0f)
        {
            float barWidth = 0.12f;
            float barHeight = 0.008f;
            float barX = -barWidth / 2f;
            float barY = startY + slotSize + 0.02f;
            float fill = MathF.Min(miningProgress / miningTime, 1f);

            float[] bgBar = [
                barX, barY, 0.1f, 0.1f, 0.1f, 0.8f,
                barX + barWidth, barY, 0.1f, 0.1f, 0.1f, 0.8f,
                barX + barWidth, barY + barHeight, 0.1f, 0.1f, 0.1f, 0.8f,
                barX, barY, 0.1f, 0.1f, 0.1f, 0.8f,
                barX + barWidth, barY + barHeight, 0.1f, 0.1f, 0.1f, 0.8f,
                barX, barY + barHeight, 0.1f, 0.1f, 0.1f, 0.8f
            ];

            fixed (float* ptr = bgBar)
            {
                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(bgBar.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
            }

            _gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            float[] fillBar = [
                barX, barY, 0.9f, 0.3f, 0.1f, 1f,
                barX + barWidth * fill, barY, 0.9f, 0.3f, 0.1f, 1f,
                barX + barWidth * fill, barY + barHeight, 0.9f, 0.3f, 0.1f, 1f,
                barX, barY, 0.9f, 0.3f, 0.1f, 1f,
                barX + barWidth * fill, barY + barHeight, 0.9f, 0.3f, 0.1f, 1f,
                barX, barY + barHeight, 0.9f, 0.3f, 0.1f, 1f
            ];

            fixed (float* ptr = fillBar)
            {
                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(fillBar.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
            }

            _gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    private const int HotbarSize = 9;

    public void Dispose()
    {
        foreach (var (_, buf) in _chunkBuffers)
        {
            _gl.DeleteBuffer(buf.VBO);
            _gl.DeleteBuffer(buf.IBO);
        }
        _chunkBuffers.Clear();

        _gl.DeleteBuffer(_vbo);
        _gl.DeleteBuffer(_ibo);
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteProgram(_shaderProgram);

        _gl.DeleteVertexArray(_crosshairVao);
        _gl.DeleteBuffer(_crosshairVbo);
        _gl.DeleteProgram(_crosshairProgram);

        _gl.DeleteVertexArray(_highlightVao);
        _gl.DeleteBuffer(_highlightVbo);
        _gl.DeleteProgram(_highlightProgram);

        _gl.DeleteVertexArray(_hudVao);
        _gl.DeleteBuffer(_hudVbo);
        _gl.DeleteProgram(_hudProgram);

        _atlas?.Dispose();
    }
}
