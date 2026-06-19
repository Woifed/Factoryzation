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

using Silk.NET.Maths;

namespace Factoryzation.Core.Engine;

public sealed class GLRenderer : IDisposable
{
    private GL _gl = null!;
    private uint _shaderProgram;
    private uint _vao;

    private readonly Dictionary<Vector3Int, (uint Vbo, uint Ibo, int IndexCount)> _chunkBuffers = new();
    private int _totalIndexCount;

    private int _modelLoc;
    private int _viewLoc;
    private int _projLoc;
    private int _lightDirLoc;
    private int _fogColorLoc;
    private int _fogDistLoc;
    private int _atlasLoc;
    private int _isOpaqueLoc;
    private int _timeLoc;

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

    private uint _blockProgram;
    private uint _blockVao;
    private uint _blockVbo;

    private TextureAtlas? _atlas;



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
        SetupIsometricBlock();

        _atlas = new TextureAtlas();

        byte[] waterData = WaterTexture.Generate(16);

        _atlas.Load(_gl, [
            "Textures/stone.png",
            "Textures/dirt.png",
            "Textures/wood.png",
            "Textures/grassblocktop.png",
            "Textures/grassblockside.png",
            "Textures/leaves.png",
            "Textures/logtop.png",
            "Textures/sand.png"
        ], 3, [
            (waterData, 16)
        ]);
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
        _isOpaqueLoc = _gl.GetUniformLocation(_shaderProgram, "uIsOpaque");
        _timeLoc = _gl.GetUniformLocation(_shaderProgram, "uTime");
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
        _gl.BindVertexArray(0);
    }

    public unsafe void UploadChunkMesh(Vector3Int coord, ChunkMeshData mesh)
    {
        if (!mesh.IsValid)
        {
            DestroyChunkBuffer(coord);
            return;
        }

        if (_chunkBuffers.TryGetValue(coord, out var existing))
        {
            _gl.BindBuffer(BufferTargetARB.ArrayBuffer, existing.Vbo);
            fixed (World.Vertex* ptr = mesh.Vertices)
            {
                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(mesh.VertexCount * World.Vertex.Stride), ptr, BufferUsageARB.DynamicDraw);
            }

            _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, existing.Ibo);
            fixed (uint* ptr = mesh.Indices)
            {
                _gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(mesh.IndexCount * sizeof(uint)), ptr, BufferUsageARB.DynamicDraw);
            }

            _chunkBuffers[coord] = (existing.Vbo, existing.Ibo, mesh.IndexCount);
        }
        else
        {
            uint vbo = _gl.GenBuffer();
            _gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
            fixed (World.Vertex* ptr = mesh.Vertices)
            {
                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(mesh.VertexCount * World.Vertex.Stride), ptr, BufferUsageARB.DynamicDraw);
            }

            uint ibo = _gl.GenBuffer();
            _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, ibo);
            fixed (uint* ptr = mesh.Indices)
            {
                _gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(mesh.IndexCount * sizeof(uint)), ptr, BufferUsageARB.DynamicDraw);
            }

            _chunkBuffers[coord] = (vbo, ibo, mesh.IndexCount);
        }

        _totalIndexCount = 0;
        foreach (var buf in _chunkBuffers.Values)
            _totalIndexCount += buf.IndexCount;
    }

    public void DestroyChunkBuffer(Vector3Int coord)
    {
        if (_chunkBuffers.TryGetValue(coord, out var buf))
        {
            _gl.DeleteBuffer(buf.Vbo);
            _gl.DeleteBuffer(buf.Ibo);
            _chunkBuffers.Remove(coord);

            _totalIndexCount = 0;
            foreach (var b in _chunkBuffers.Values)
                _totalIndexCount += b.IndexCount;
        }
    }

    public unsafe void Render(Matrix4x4 view, Matrix4x4 projection, Vector3 lightDir, Vector3 fogColor, float fogDistance, float time)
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
        _gl.Uniform1(_timeLoc, time);

        _atlas?.Bind(TextureUnit.Texture0);

        _gl.BindVertexArray(_vao);

        // Pass 1: opaque — alpha=1.0, depth write ON
        _gl.Uniform1(_isOpaqueLoc, 1);
        _gl.Disable(EnableCap.Blend);
        _gl.DepthMask(true);
        DrawAllChunks();

        // Pass 2: transparent — alpha from texture, depth write OFF, blend ON
        _gl.Uniform1(_isOpaqueLoc, 0);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        _gl.DepthMask(false);
        _gl.DepthFunc(DepthFunction.Lequal);
        DrawAllChunks();

        _gl.BindVertexArray(0);
        _gl.DepthMask(true);
        _gl.DepthFunc(DepthFunction.Less);
        _gl.Disable(EnableCap.Blend);
    }

    private unsafe void DrawAllChunks()
    {
        uint stride = World.Vertex.Stride;
        foreach (var (coord, buf) in _chunkBuffers)
        {
            if (buf.IndexCount == 0) continue;

            _gl.BindBuffer(BufferTargetARB.ArrayBuffer, buf.Vbo);
            _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, buf.Ibo);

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

            _gl.DrawElements(PrimitiveType.Triangles, (uint)buf.IndexCount, DrawElementsType.UnsignedInt, (void*)0);
        }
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

    private void SetupHUD()
    {
        _hudProgram = CompileProgram("Shaders/hud.vert", "Shaders/hud.frag");
        _hudVao = _gl.GenVertexArray();
        _hudVbo = _gl.GenBuffer();
    }

    private unsafe void SetupIsometricBlock()
    {
        _blockProgram = CompileProgram("Shaders/block.vert", "Shaders/block.frag");

        _blockVao = _gl.GenVertexArray();
        _gl.BindVertexArray(_blockVao);

        _blockVbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _blockVbo);

        uint stride = (2 + 2 + 1) * 4;
        _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, stride, (void*)8);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(2, 1, VertexAttribPointerType.Float, false, stride, (void*)16);
        _gl.EnableVertexAttribArray(2);

        _gl.BindVertexArray(0);
    }

    private static (float x, float y) IsoProject(float x, float y, float z)
    {
        return ((x - z) * 0.866f, y - (x + z) * 0.5f);
    }

    private unsafe void RenderIsometricBlock(float centerX, float centerY, float slotSize, BlockId blockId)
    {
        var data = BlockRegistry.Get(blockId);

        _gl.Disable(EnableCap.CullFace);

        _gl.UseProgram(_blockProgram);
        _gl.BindVertexArray(_blockVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _blockVbo);

        _atlas?.Bind(TextureUnit.Texture0);

        int atlasCols = _atlas?.Columns ?? 3;
        int atlasRows = (_atlas != null) ? (int)System.Math.Ceiling(8.0 / atlasCols) : 3;

        int topTex = data.TopTex;
        int sideTex = data.SideTex;

        float topUMin = (float)(topTex % atlasCols) / atlasCols;
        float topUMax = (float)(topTex % atlasCols + 1) / atlasCols;
        float topVMin = (float)(topTex / atlasCols) / atlasRows;
        float topVMax = (float)(topTex / atlasCols + 1) / atlasRows;

        float sideUMin = (float)(sideTex % atlasCols) / atlasCols;
        float sideUMax = (float)(sideTex % atlasCols + 1) / atlasCols;
        float sideVMin = (float)(sideTex / atlasCols) / atlasRows;
        float sideVMax = (float)(sideTex / atlasCols + 1) / atlasRows;

        float s = slotSize * 0.3f;

        var (tx0, ty0) = IsoProject(-0.5f, 0.5f, -0.5f);
        var (tx1, ty1) = IsoProject(0.5f, 0.5f, -0.5f);
        var (tx2, ty2) = IsoProject(0.5f, 0.5f, 0.5f);
        var (tx3, ty3) = IsoProject(-0.5f, 0.5f, 0.5f);

        var (rx0, ry0) = IsoProject(0.5f, -0.5f, -0.5f);
        var (rx1, ry1) = IsoProject(0.5f, 0.5f, -0.5f);
        var (rx2, ry2) = IsoProject(0.5f, 0.5f, 0.5f);
        var (rx3, ry3) = IsoProject(0.5f, -0.5f, 0.5f);

        var (lx0, ly0) = IsoProject(-0.5f, -0.5f, 0.5f);
        var (lx1, ly1) = IsoProject(-0.5f, 0.5f, 0.5f);
        var (lx2, ly2) = IsoProject(0.5f, 0.5f, 0.5f);
        var (lx3, ly3) = IsoProject(0.5f, -0.5f, 0.5f);

        float[] verts = [
            tx0 * s + centerX, ty0 * s + centerY, topUMin, topVMin, 2f,
            tx1 * s + centerX, ty1 * s + centerY, topUMax, topVMin, 2f,
            tx2 * s + centerX, ty2 * s + centerY, topUMax, topVMax, 2f,
            tx0 * s + centerX, ty0 * s + centerY, topUMin, topVMin, 2f,
            tx2 * s + centerX, ty2 * s + centerY, topUMax, topVMax, 2f,
            tx3 * s + centerX, ty3 * s + centerY, topUMin, topVMax, 2f,

            rx0 * s + centerX, ry0 * s + centerY, sideUMin, sideVMax, 1f,
            rx1 * s + centerX, ry1 * s + centerY, sideUMin, sideVMin, 1f,
            rx2 * s + centerX, ry2 * s + centerY, sideUMax, sideVMin, 1f,
            rx0 * s + centerX, ry0 * s + centerY, sideUMin, sideVMax, 1f,
            rx2 * s + centerX, ry2 * s + centerY, sideUMax, sideVMin, 1f,
            rx3 * s + centerX, ry3 * s + centerY, sideUMax, sideVMax, 1f,

            lx0 * s + centerX, ly0 * s + centerY, sideUMin, sideVMax, 0f,
            lx1 * s + centerX, ly1 * s + centerY, sideUMin, sideVMin, 0f,
            lx2 * s + centerX, ly2 * s + centerY, sideUMax, sideVMin, 0f,
            lx0 * s + centerX, ly0 * s + centerY, sideUMin, sideVMax, 0f,
            lx2 * s + centerX, ly2 * s + centerY, sideUMax, sideVMin, 0f,
            lx3 * s + centerX, ly3 * s + centerY, sideUMax, sideVMax, 0f
        ];

        fixed (float* ptr = verts)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(verts.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
        }

        _gl.DrawArrays(PrimitiveType.Triangles, 0, 18);

        _gl.BindVertexArray(0);
        _gl.Enable(EnableCap.CullFace);
    }

    public unsafe void RenderHotbar(BlockId[] hotbar, int selectedSlot, float miningProgress, float miningTime)
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        float slotW = 0.08f;
        float slotH = slotW;
        float gap = 0.006f;
        float totalWidth = HotbarSize * slotW + (HotbarSize - 1) * gap;
        float startX = -totalWidth / 2f;
        float startY = -0.85f;

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        for (int i = 0; i < HotbarSize; i++)
        {
            float x = startX + i * (slotW + gap);
            float y = startY;

            float bgR = 0.2f, bgG = 0.2f, bgB = 0.2f, bgA = 0.7f;
            if (i == selectedSlot)
            {
                bgR = 0.9f; bgG = 0.9f; bgB = 0.9f; bgA = 0.9f;
            }

            float[] bgVerts = [
                x, y, bgR, bgG, bgB, bgA,
                x + slotW, y, bgR, bgG, bgB, bgA,
                x + slotW, y + slotH, bgR, bgG, bgB, bgA,
                x, y, bgR, bgG, bgB, bgA,
                x + slotW, y + slotH, bgR, bgG, bgB, bgA,
                x, y + slotH, bgR, bgG, bgB, bgA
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
        }

        for (int i = 0; i < HotbarSize; i++)
        {
            if (hotbar[i] != BlockId.Air)
            {
                float x = startX + i * (slotW + gap);
                float blockCenterX = x + slotW * 0.5f;
                float blockCenterY = startY + slotH * 0.5f;
                RenderIsometricBlock(blockCenterX, blockCenterY, slotW, hotbar[i]);
            }
        }

        if (miningTime > 0f && miningProgress > 0f)
        {
            float barWidth = 0.12f;
            float barHeight = 0.008f;
            float barX = -barWidth / 2f;
            float barY = startY + slotH + 0.02f;
            float fill = MathF.Min(miningProgress / miningTime, 1f);

            _gl.UseProgram(_hudProgram);
            _gl.BindVertexArray(_hudVao);
            _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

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

    public unsafe void RenderWaterOverlay(float alpha)
    {
        if (alpha <= 0f) return;

        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        DrawQuad(-1f, -1f, 2f, 2f, 0.02f, 0.08f, 0.22f, alpha);

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    public void Dispose()
    {
        foreach (var buf in _chunkBuffers.Values)
        {
            _gl.DeleteBuffer(buf.Vbo);
            _gl.DeleteBuffer(buf.Ibo);
        }
        _chunkBuffers.Clear();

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

        _gl.DeleteVertexArray(_blockVao);
        _gl.DeleteBuffer(_blockVbo);
        _gl.DeleteProgram(_blockProgram);

        _atlas?.Dispose();
    }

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

    public unsafe void RenderFps(int fps, Vector3 playerPos, int chunkCount)
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        float px = 0.010f;
        float charW = 4 * px;
        float lineH = 7 * px;
        float charGap = 2 * px;
        float lineGap = 3 * px;
        float padX = 4 * px;
        float padY = 3 * px;

        string fpsText = $"FPS {fps}";
        string posText = $"XYZ {playerPos.X:F1}  {playerPos.Y:F1}  {playerPos.Z:F1}";
        string chunkText = $"Chunks {chunkCount}";
        string[] lines = [fpsText, posText, chunkText];

        int maxLen = 0;
        foreach (var l in lines)
            if (l.Length > maxLen) maxLen = l.Length;

        float panelW = maxLen * (charW + charGap) + padX * 2;
        float panelH = lines.Length * lineH + (lines.Length - 1) * lineGap + padY * 2;
        float panelX = -1f;
        float panelY = 1f - panelH;

        DrawQuad(panelX, panelY, panelW, panelH, 0f, 0f, 0f, 0.55f);

        float textX = panelX + padX;
        float textY = panelY + panelH - padY - lineH;

        for (int line = 0; line < lines.Length; line++)
        {
            float x = textX;
            float y = textY - line * (lineH + lineGap);

            for (int c = 0; c < lines[line].Length; c++)
            {
                char ch = lines[line][c];
                float r = 1f, g = 1f, b = 1f;

                if (line == 0 && c < 3)
                {
                    r = 0.3f; g = 1f; b = 0.3f;
                }

                if (ch >= '0' && ch <= '9')
                {
                    DrawDigit(ch - '0', x, y, px, r, g, b);
                }
                else if (ch >= 'A' && ch <= 'Z')
                {
                    DrawLetter(ch, x, y, px, r, g, b);
                }
                else if (ch >= 'a' && ch <= 'z')
                {
                    DrawLetterLower(ch, x, y, px, r, g, b);
                }
                else if (ch == '.')
                {
                    DrawDot(x, y, px, r, g, b);
                }
                else if (ch == ':')
                {
                    DrawColon(x, y, px, r, g, b);
                }
                else if (ch == '-')
                {
                    DrawDash(x, y, px, r, g, b);
                }

                x += charW + charGap;
            }
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    private unsafe void DrawQuad(float x, float y, float w, float h, float r, float g, float b, float a)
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

    private unsafe void DrawPixel(float x, float y, float size, float r, float g, float b)
    {
        DrawQuad(x, y, size, size, r, g, b, 1f);
    }

    private void DrawDigit(int d, float ox, float oy, float px, float r, float g, float b)
    {
        bool[] m = DigitBitmaps[d];
        for (int py = 0; py < 5; py++)
            for (int pxx = 0; pxx < 3; pxx++)
                if (m[py * 3 + pxx])
                    DrawPixel(ox + pxx * px, oy - py * px, px, r, g, b);
    }

    private void DrawLetter(char ch, float ox, float oy, float px, float r, float g, float b)
    {
        bool[]? m = ch switch
        {
            'X' => [true,false,true, false,true,false, false,true,false, false,true,false, true,false,true],
            'Y' => [true,false,true, true,false,true, false,true,false, false,true,false, false,true,false],
            'Z' => [true,true,true, false,false,true, false,true,false, true,false,false, true,true,true],
            'F' => [true,true,true, true,false,false, true,true,false, true,false,false, true,false,false],
            'P' => [true,true,false, true,false,true, true,true,false, true,false,false, true,false,false],
            'S' => [false,true,true, true,false,false, false,true,false, false,false,true, true,true,false],
            'C' => [false,true,true, true,false,false, true,false,false, true,false,false, false,true,true],
            'H' => [true,false,true, true,false,true, true,true,true, true,false,true, true,false,true],
            'U' => [true,false,true, true,false,true, true,false,true, true,false,true, false,true,false],
            'K' => [true,false,true, true,false,true, true,true,false, true,false,true, true,false,true],
            'R' => [true,true,false, true,false,true, true,true,false, true,false,true, true,false,true],
            'G' => [false,true,true, true,false,false, true,false,true, true,false,true, false,true,true],
            'B' => [true,true,false, true,false,true, true,true,false, true,false,true, true,true,false],
            'L' => [true,false,false, true,false,false, true,false,false, true,false,false, true,true,true],
            'I' => [true,true,true, false,true,false, false,true,false, false,true,false, true,true,true],
            'T' => [true,true,true, false,true,false, false,true,false, false,true,false, false,true,false],
            'O' => [false,true,false, true,false,true, true,false,true, true,false,true, false,true,false],
            'N' => [true,false,true, true,true,true, true,true,true, true,false,true, true,false,true],
            'M' => [true,false,true, true,true,true, true,true,true, true,false,true, true,false,true],
            'D' => [true,true,false, true,false,true, true,false,true, true,false,true, true,true,false],
            'W' => [true,false,true, true,false,true, true,true,true, true,true,true, true,false,true],
            'E' => [true,true,true, true,false,false, true,true,false, true,false,false, true,true,true],
            'A' => [false,true,false, true,false,true, true,true,true, true,false,true, true,false,true],
            'V' => [true,false,true, true,false,true, true,false,true, false,true,false, false,true,false],
            _ => null,
        };
        if (m != null)
            for (int py = 0; py < 5; py++)
                for (int pxx = 0; pxx < 3; pxx++)
                    if (m[py * 3 + pxx])
                        DrawPixel(ox + pxx * px, oy - py * px, px, r, g, b);
    }

    private void DrawLetterLower(char ch, float ox, float oy, float px, float r, float g, float b)
    {
        bool[]? m = ch switch
        {
            'c' => [false,true,true, true,false,false, true,false,false, true,false,false, false,true,true],
            'f' => [false,true,true, true,false,false, true,true,false, true,false,false, true,false,false],
            'h' => [true,false,false, true,true,false, true,false,true, true,false,true, true,false,true],
            'i' => [false,true,false, false,false,false, false,true,false, false,true,false, false,true,false],
            'k' => [true,false,false, true,false,true, true,true,false, true,false,true, true,false,true],
            'l' => [true,true,false, false,true,false, false,true,false, false,true,false, false,true,false],
            'm' => [false,false,false, true,true,false, true,false,true, true,false,true, true,false,true],
            'n' => [false,false,false, true,true,false, true,false,true, true,false,true, true,false,true],
            'o' => [false,false,false, false,true,false, true,false,true, true,false,true, false,true,false],
            'p' => [false,false,false, true,true,false, true,false,true, true,true,false, true,false,false],
            'r' => [false,false,false, true,true,false, true,false,false, true,false,false, true,false,false],
            's' => [false,true,true, true,false,false, false,true,false, false,false,true, true,true,false],
            't' => [true,false,false, true,true,false, true,false,false, true,false,false, false,true,true],
            'u' => [false,false,false, true,false,true, true,false,true, true,false,true, false,true,true],
            'w' => [false,false,false, true,false,true, true,false,true, true,true,true, true,false,true],
            'x' => [false,false,false, true,false,true, false,true,false, true,false,true, false,false,false],
            'y' => [false,false,false, true,false,true, false,true,true, false,false,true, true,true,false],
            'z' => [false,false,false, true,true,false, false,true,false, true,false,false, true,true,false],
            'a' => [false,false,false, false,true,true, true,false,true, true,false,true, false,true,true],
            'b' => [true,false,false, true,true,false, true,false,true, true,false,true, true,true,false],
            'd' => [false,false,true, false,true,true, true,false,true, true,false,true, false,true,true],
            'e' => [false,true,false, true,false,true, true,true,true, true,false,false, false,true,true],
            'g' => [false,true,true, true,false,true, false,true,true, false,false,true, true,true,false],
            'j' => [false,true,false, false,false,false, false,true,false, false,true,false, true,false,false],
            'q' => [false,true,false, true,false,true, false,true,true, false,false,true, false,false,true],
            'v' => [false,false,false, true,false,true, true,false,true, false,true,false, false,true,false],
            _ => null,
        };
        if (m != null)
            for (int py = 0; py < 5; py++)
                for (int pxx = 0; pxx < 3; pxx++)
                    if (m[py * 3 + pxx])
                        DrawPixel(ox + pxx * px, oy - py * px, px, r, g, b);
    }

    private void DrawDot(float ox, float oy, float px, float r, float g, float b)
    {
        DrawPixel(ox, oy, px, r, g, b);
    }

    private void DrawColon(float ox, float oy, float px, float r, float g, float b)
    {
        DrawPixel(ox, oy - px, px, r, g, b);
        DrawPixel(ox, oy - 3 * px, px, r, g, b);
    }

    private void DrawDash(float ox, float oy, float px, float r, float g, float b)
    {
        DrawPixel(ox, oy - 2 * px, px, r, g, b);
        DrawPixel(ox + px, oy - 2 * px, px, r, g, b);
    }
}
