using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using Silk.NET.Input;
using Factoryzation.Core.World;
using Factoryzation.Core.Items;
using Factoryzation.Core.Math;

using Silk.NET.Maths;

namespace Factoryzation.Core.Engine;

public sealed class GLRenderer : IDisposable
{
    private GL _gl = null!;
    private uint _shaderProgram;
    private uint _vao;

    private readonly Dictionary<Vector3Int, (uint Vao, uint Vbo, uint Ibo, int VertexCapacity, int IndexCapacity, int IndexCount)> _chunkBuffers = new();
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
    private TextRenderer? _text;

    public TextureAtlas? Atlas => _atlas;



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
        _text = new TextRenderer(_gl, _hudProgram, _hudVao, _hudVbo);
        SetupIsometricBlock();

        _atlas = new TextureAtlas();

        byte[] waterData = WaterTexture.Generate(16);

        _atlas.Load(_gl, [
            "Textures/dustone.png",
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
        _shaderProgram = ShaderHelper.CompileProgram(_gl, "Shaders/shader.vert", "Shaders/shader.frag");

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

    private void CompileCrosshairShader()
    {
        _crosshairProgram = ShaderHelper.CompileProgram(_gl, "Shaders/crosshair.vert", "Shaders/crosshair.frag");
    }

    private unsafe void SetupCrosshairVAO()
    {
        float size = 0.02f;
        float t = 0.001f;
        float aspect = 720f / 1280f;

        float sx = size * aspect;
        float ty = t / aspect;

        float[] vertices = [
            -sx, -ty,  sx, -ty,  sx, ty,
            -sx, -ty,  sx, ty,  -sx, ty,
            -t, -size,  t, -size,  t, size,
            -t, -size,  t, size,  -t, size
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
        _highlightProgram = ShaderHelper.CompileProgram(_gl, "Shaders/highlight.vert", "Shaders/highlight.frag");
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

    private unsafe void ConfigureChunkAttribs(uint vao, uint vbo, uint ibo)
    {
        _gl.BindVertexArray(vao);

        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
        _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, ibo);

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

    public unsafe void UploadChunkMesh(Vector3Int coord, ChunkMeshData mesh)
    {
        if (!mesh.IsValid)
        {
            DestroyChunkBuffer(coord);
            return;
        }

        if (_chunkBuffers.TryGetValue(coord, out var existing))
        {
            _totalIndexCount -= existing.IndexCount;

            bool vboFit = mesh.VertexCount <= existing.VertexCapacity;
            bool iboFit = mesh.IndexCount <= existing.IndexCapacity;

            _gl.BindBuffer(BufferTargetARB.ArrayBuffer, existing.Vbo);
            fixed (World.Vertex* ptr = mesh.Vertices)
            {
                if (vboFit)
                    _gl.BufferSubData(BufferTargetARB.ArrayBuffer, 0, (nuint)(mesh.VertexCount * World.Vertex.Stride), ptr);
                else
                    _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(mesh.VertexCount * World.Vertex.Stride), ptr, BufferUsageARB.DynamicDraw);
            }

            _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, existing.Ibo);
            fixed (uint* ptr = mesh.Indices)
            {
                if (iboFit)
                    _gl.BufferSubData(BufferTargetARB.ElementArrayBuffer, 0, (nuint)(mesh.IndexCount * sizeof(uint)), ptr);
                else
                    _gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(mesh.IndexCount * sizeof(uint)), ptr, BufferUsageARB.DynamicDraw);
            }

            int newVCap = vboFit ? existing.VertexCapacity : mesh.VertexCount;
            int newICap = iboFit ? existing.IndexCapacity : mesh.IndexCount;
            _chunkBuffers[coord] = (existing.Vao, existing.Vbo, existing.Ibo, newVCap, newICap, mesh.IndexCount);
            _totalIndexCount += mesh.IndexCount;
        }
        else
        {
            uint vao = _gl.GenVertexArray();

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

            ConfigureChunkAttribs(vao, vbo, ibo);

            _chunkBuffers[coord] = (vao, vbo, ibo, mesh.VertexCount, mesh.IndexCount, mesh.IndexCount);
            _totalIndexCount += mesh.IndexCount;
        }
    }

    public void DestroyChunkBuffer(Vector3Int coord)
    {
        if (_chunkBuffers.TryGetValue(coord, out var buf))
        {
            _gl.DeleteVertexArray(buf.Vao);
            _gl.DeleteBuffer(buf.Vbo);
            _gl.DeleteBuffer(buf.Ibo);
            _totalIndexCount -= buf.IndexCount;
            _chunkBuffers.Remove(coord);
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
        foreach (var (coord, buf) in _chunkBuffers)
        {
            if (buf.IndexCount == 0) continue;

            _gl.BindVertexArray(buf.Vao);
            _gl.DrawElements(PrimitiveType.Triangles, (uint)buf.IndexCount, DrawElementsType.UnsignedInt, (void*)0);
        }
    }

    public unsafe void RenderCrosshair()
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.Disable(EnableCap.CullFace);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_crosshairProgram);
        _gl.BindVertexArray(_crosshairVao);

        _gl.DrawArrays(PrimitiveType.Triangles, 0, 12);

        _gl.BindVertexArray(0);

        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.CullFace);
        _gl.Enable(EnableCap.DepthTest);
    }

    public unsafe void RenderBlockHighlight(Matrix4x4 view, Matrix4x4 projection, Vector3 blockPos, ReadOnlySpan<Vector3> wireframe)
    {
        if (wireframe.IsEmpty) return;

        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        _gl.LineWidth(3.0f);

        _gl.UseProgram(_highlightProgram);
        _gl.UniformMatrix4(_highlightViewLoc, 1, false, (float*)&view);
        _gl.UniformMatrix4(_highlightProjLoc, 1, false, (float*)&projection);
        _gl.Uniform3(_highlightBlockPosLoc, blockPos);

        float e = -0.02f;
        int vertexCount = wireframe.Length;
        float[] vertices = new float[vertexCount * 3];
        for (int i = 0; i < vertexCount; i++)
        {
            vertices[i * 3 + 0] = wireframe[i].X + (wireframe[i].X < 0.5f ? e : -e);
            vertices[i * 3 + 1] = wireframe[i].Y + (wireframe[i].Y < 0.5f ? e : -e);
            vertices[i * 3 + 2] = wireframe[i].Z + (wireframe[i].Z < 0.5f ? e : -e);
        }

        _gl.BindVertexArray(_highlightVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _highlightVbo);

        fixed (float* ptr = vertices)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
        }

        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 12, (void*)0);
        _gl.EnableVertexAttribArray(0);

        _gl.DrawArrays(PrimitiveType.Lines, 0, (uint)vertexCount);

        _gl.BindVertexArray(0);

        _gl.Disable(EnableCap.Blend);
    }

    private void SetupHUD()
    {
        _hudProgram = ShaderHelper.CompileProgram(_gl, "Shaders/hud.vert", "Shaders/hud.frag");
        _hudVao = _gl.GenVertexArray();
        _hudVbo = _gl.GenBuffer();
    }

    private unsafe void SetupIsometricBlock()
    {
        _blockProgram = ShaderHelper.CompileProgram(_gl, "Shaders/block.vert", "Shaders/block.frag");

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

    private unsafe void DrawBoxFaces(
        float centerX, float centerY, float s,
        float ox, float oy, float oz, float sx, float sy, float sz,
        float topUMin, float topUMax, float topVMin, float topVMax,
        float sideUMin, float sideUMax, float sideVMin, float sideVMax)
    {
        var (tx0, ty0) = IsoProject(ox, oy + sy, oz);
        var (tx1, ty1) = IsoProject(ox + sx, oy + sy, oz);
        var (tx2, ty2) = IsoProject(ox + sx, oy + sy, oz + sz);
        var (tx3, ty3) = IsoProject(ox, oy + sy, oz + sz);

        var (rx0, ry0) = IsoProject(ox + sx, oy, oz);
        var (rx1, ry1) = IsoProject(ox + sx, oy + sy, oz);
        var (rx2, ry2) = IsoProject(ox + sx, oy + sy, oz + sz);
        var (rx3, ry3) = IsoProject(ox + sx, oy, oz + sz);

        var (lx0, ly0) = IsoProject(ox, oy, oz + sz);
        var (lx1, ly1) = IsoProject(ox, oy + sy, oz + sz);
        var (lx2, ly2) = IsoProject(ox + sx, oy + sy, oz + sz);
        var (lx3, ly3) = IsoProject(ox + sx, oy, oz + sz);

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

        float s = slotSize * 0.45f;

        switch (blockId)
        {
            case BlockId.Stair:
                DrawBoxFaces(centerX, centerY, s,
                    0, 0, 0, 1, 0.5f, 1,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                DrawBoxFaces(centerX, centerY, s,
                    0, 0.5f, 0.5f, 1, 0.5f, 0.5f,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.HorizontalPlate:
                DrawBoxFaces(centerX, centerY, s,
                    0, 0, 0, 1, 0.5f, 1,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.VerticalPlate:
                DrawBoxFaces(centerX, centerY, s,
                    0, 0, 0, 0.5f, 1, 1,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.Wire:
                DrawBoxFaces(centerX, centerY, s,
                    0.375f, 0, 0.375f, 0.25f, 0.125f, 0.25f,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.Sapling:
                DrawBoxFaces(centerX, centerY, s,
                    0.4f, 0, 0.4f, 0.2f, 0.6f, 0.2f,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            default:
                if (data.ScaleWidthOnly && data.Size < 1.0f)
                {
                    float halfW = data.Size * 0.5f;
                    float ox = 0.5f - halfW;
                    float oz = 0.5f - halfW;
                    float height = BlockClassifier.IsTrunk(blockId) ? 1f : data.Size;
                    DrawBoxFaces(centerX, centerY, s,
                        ox, 0, oz, data.Size, height, data.Size,
                        topUMin, topUMax, topVMin, topVMax,
                        sideUMin, sideUMax, sideVMin, sideVMax);
                }
                else if (data.Size < 1.0f)
                {
                    DrawBoxFaces(centerX, centerY, s,
                        0, 0, 0, data.Size, data.Size, data.Size,
                        topUMin, topUMax, topVMin, topVMax,
                        sideUMin, sideUMax, sideVMin, sideVMax);
                }
                else
                {
                    DrawBoxFaces(centerX, centerY, s,
                        0, 0, 0, 1, 1, 1,
                        topUMin, topUMax, topVMin, topVMax,
                        sideUMin, sideUMax, sideVMin, sideVMax);
                }
                break;
        }

        _gl.BindVertexArray(0);
        _gl.Enable(EnableCap.CullFace);
    }

    public unsafe void RenderHotbar(BlockId[] hotbar, int selectedSlot, float miningProgress, float miningTime, int[]? counts = null, ItemId[]? hotbarItems = null)
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        float slotW = 0.08f;
        float slotH = slotW * 8f / 5f;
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

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        if (hotbarItems != null)
        {
            for (int i = 0; i < HotbarSize; i++)
            {
                if (hotbar[i] == BlockId.Air && hotbarItems[i] != ItemId.None)
                {
                    float x = startX + i * (slotW + gap);
                    var itemData = ItemRegistry.Get(hotbarItems[i]);
                    string name = itemData.Name;
                    float nameScale = 0.005f;
                    _text!.DrawText(name,
                        x + slotW * 0.5f - TextHelper.MeasureWidth(name, nameScale) / 2f,
                        startY + slotH * 0.5f - nameScale * 2f,
                        nameScale, 0.9f, 0.8f, 0.3f);
                }
            }
        }

        if (counts != null)
        {
            for (int i = 0; i < HotbarSize; i++)
            {
                bool hasBlock = hotbar[i] != BlockId.Air;
                bool hasItem = hotbarItems != null && hotbar[i] == BlockId.Air && hotbarItems[i] != ItemId.None;
                if ((hasBlock || hasItem) && counts[i] > 1)
                {
                    float x = startX + i * (slotW + gap);
                    float countScale = 0.006f;
                    string countText = counts[i].ToString();
                    float textWidth = countText.Length * countScale * 4f;
                    float textX = x + slotW - textWidth - 0.003f;
                    float textY = startY + slotH * 0.35f;
                    _text!.DrawText(countText, textX, textY, countScale, 1f, 1f, 1f);
                }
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

        _text!.DrawQuad(-1f, -1f, 2f, 2f, 0.15f, 0.35f, 0.60f, alpha);

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    public unsafe void RenderInventory(BlockId[] gridBlocks, int[] gridCounts, GameMode mode, float time, int creativeScrollOffset, BlockId heldBlock, ItemId heldItem, int heldCount, float mouseScreenX, float mouseScreenY, int screenW, int screenH)
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        _text!.DrawQuad(-1f, -1f, 2f, 2f, 0f, 0f, 0f, 0.65f);

        float slotW = 0.08f;
        float slotH = slotW * 8f / 5f;
        float gap = 0.006f;

        if (mode == GameMode.Creative)
        {
            RenderCreativeInventory(time, slotW, slotH, gap, creativeScrollOffset, gridBlocks, gridCounts);
        }
        else
        {
            RenderSurvivalInventory(gridBlocks, gridCounts, time, slotW, slotH, gap);
        }

        if (heldBlock != BlockId.Air || heldItem != ItemId.None)
        {
            float cursorNX = (mouseScreenX / screenW) * 2f - 1f;
            float cursorNY = 1f - (mouseScreenY / screenH) * 2f;

            if (heldItem != ItemId.None)
            {
                var itemData = ItemRegistry.Get(heldItem);
                string name = itemData.Name;
                float nameScale = 0.006f;
                _text.DrawText(name,
                    cursorNX - TextHelper.MeasureWidth(name, nameScale) / 2f,
                    cursorNY + 0.01f,
                    nameScale, 1f, 1f, 0.5f);
            }
            else if (heldBlock != BlockId.Air)
            {
                RenderInventoryBlock(cursorNX, cursorNY, 0.08f, heldBlock);
            }

            if (heldCount > 1)
            {
                string countText = heldCount.ToString();
                float countScale = 0.005f;
                float tw = countText.Length * countScale * 4f;
                _text.DrawText(countText, cursorNX + 0.02f - tw, cursorNY - 0.03f, countScale, 1f, 1f, 1f);
            }
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    private unsafe void RenderSurvivalInventory(BlockId[] gridBlocks, int[] gridCounts, float time, float slotW, float slotH, float gap)
    {
        float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
        float gridHeight = Inventory.GridRows * slotH + (Inventory.GridRows - 1) * gap;
        float gridX = -gridWidth / 2f;
        float gridY = -0.448f;

        float pad = 0.01f;
        float bgLeft = gridX - pad;
        float bgTop = gridY + slotH + pad;
        float bgRight = gridX + gridWidth + pad;
        float bgBottom = gridY - (Inventory.GridRows - 1) * (slotH + gap) - pad;
        _text!.DrawQuad(bgLeft, bgBottom, bgRight - bgLeft, bgTop - bgBottom,
            0.15f, 0.15f, 0.2f, 0.85f);

        for (int row = 0; row < Inventory.GridRows; row++)
        {
            for (int col = 0; col < Inventory.GridCols; col++)
            {
                int slot = (Inventory.GridRows - 1 - row) * Inventory.GridCols + col;
                float x = gridX + col * (slotW + gap);
                float y = gridY - row * (slotH + gap);

                float bgR = 0.22f, bgG = 0.22f, bgB = 0.28f;
                if (slot < Inventory.HotbarSize)
                {
                    bgR = 0.18f; bgG = 0.25f; bgB = 0.35f;
                }

                _text.DrawQuad(x, y, slotW, slotH, bgR, bgG, bgB, 0.9f);
                _text.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f,
                    bgR + 0.06f, bgG + 0.06f, bgB + 0.06f, 0.85f);

                if (slot < gridBlocks.Length && gridBlocks[slot] != BlockId.Air)
                {
                    float blockCX = x + slotW * 0.5f;
                    float blockCY = y + slotH * 0.5f;
                    RenderInventoryBlock(blockCX, blockCY, slotW, gridBlocks[slot]);

                    int count = gridCounts[slot];
                    if (count > 1)
                    {
                        string countText = count.ToString();
                        float countScale = 0.006f;
                        float tw = countText.Length * countScale * 4f;
                        _text.DrawText(countText, x + slotW - tw - 0.003f, y + slotH * 0.35f, countScale, 1f, 1f, 1f);
                    }
                }
            }
        }
    }

    private unsafe void RenderCreativeInventory(float time, float slotW, float slotH, float gap, int scrollOffset, BlockId[] gridBlocks, int[] gridCounts)
    {
        var entries = Inventory.GetAllCreativeEntries();
        int totalRows = (int)MathF.Ceiling(entries.Count / (float)Inventory.GridCols);

        float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
        float gridHeight = totalRows * slotH + (totalRows - 1) * gap;
        float gridX = -gridWidth / 2f;
        float startY = 0.6f + scrollOffset * (slotH + gap);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        float pGridHeight = Inventory.GridRows * slotH + (Inventory.GridRows - 1) * gap;
        float playerGridY = -0.448f;

        float pad = 0.02f;
        float bgLeft = gridX - pad;
        float bgRight = gridX + gridWidth + pad;
        float bgTop = startY + slotH + pad;
        float bgBottom = playerGridY - (Inventory.GridRows - 1) * (slotH + gap) - pad;
        _text.DrawQuad(bgLeft, bgBottom, bgRight - bgLeft, bgTop - bgBottom,
            0.15f, 0.15f, 0.2f, 0.85f);

        for (int i = 0; i < entries.Count; i++)
        {
            int col = i % Inventory.GridCols;
            int row = i / Inventory.GridCols;

            float x = gridX + col * (slotW + gap);
            float y = startY - row * (slotH + gap);

            if (y < -1.1f || y > 0.9f) continue;

            float bgR = 0.22f, bgG = 0.22f, bgB = 0.28f;
            if (entries[i].IsItem)
            {
                bgR = 0.28f; bgG = 0.22f; bgB = 0.18f;
            }
            _text.DrawQuad(x, y, slotW, slotH, bgR, bgG, bgB, 0.9f);
            _text.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f,
                bgR + 0.06f, bgG + 0.06f, bgB + 0.06f, 0.85f);

            float blockCX = x + slotW * 0.5f;
            float blockCY = y + slotH * 0.5f;

            if (entries[i].IsItem)
            {
                var itemData = ItemRegistry.Get(entries[i].Item);
                string name = itemData.Name;
                float nameScale = 0.005f;
                _text.DrawText(name,
                    blockCX - TextHelper.MeasureWidth(name, nameScale) / 2f,
                    blockCY - nameScale * 2f,
                    nameScale, 0.9f, 0.8f, 0.3f);
            }
            else
            {
                RenderInventoryBlock(blockCX, blockCY, slotW, entries[i].Block);
            }
        }

        for (int row = 0; row < Inventory.GridRows; row++)
        {
            for (int col = 0; col < Inventory.GridCols; col++)
            {
                int slot = (Inventory.GridRows - 1 - row) * Inventory.GridCols + col;
                float x = gridX + col * (slotW + gap);
                float y = playerGridY - row * (slotH + gap);

                float bgR = 0.22f, bgG = 0.22f, bgB = 0.28f;
                if (slot < Inventory.HotbarSize)
                {
                    bgR = 0.18f; bgG = 0.25f; bgB = 0.35f;
                }

                _text.DrawQuad(x, y, slotW, slotH, bgR, bgG, bgB, 0.9f);
                _text.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f,
                    bgR + 0.06f, bgG + 0.06f, bgB + 0.06f, 0.85f);

                if (slot < gridBlocks.Length && gridBlocks[slot] != BlockId.Air)
                {
                    float blockCX = x + slotW * 0.5f;
                    float blockCY = y + slotH * 0.5f;
                    RenderInventoryBlock(blockCX, blockCY, slotW, gridBlocks[slot]);

                    int count = gridCounts[slot];
                    if (count > 1)
                    {
                        string countText = count.ToString();
                        float countScale = 0.006f;
                        float tw = countText.Length * countScale * 4f;
                        _text.DrawText(countText, x + slotW - tw - 0.003f, y + slotH * 0.35f, countScale, 1f, 1f, 1f);
                    }
                }
            }
        }
    }

    private unsafe void RenderInventoryBlock(float centerX, float centerY, float slotSize, BlockId blockId)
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

        float s = slotSize * 0.45f;

        switch (blockId)
        {
            case BlockId.Stair:
                DrawBoxFaces(centerX, centerY, s,
                    0, 0, 0, 1, 0.5f, 1,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                DrawBoxFaces(centerX, centerY, s,
                    0, 0.5f, 0.5f, 1, 0.5f, 0.5f,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.HorizontalPlate:
                DrawBoxFaces(centerX, centerY, s,
                    0, 0, 0, 1, 0.5f, 1,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.VerticalPlate:
                DrawBoxFaces(centerX, centerY, s,
                    0, 0, 0, 0.5f, 1, 1,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.Wire:
                DrawBoxFaces(centerX, centerY, s,
                    0.375f, 0, 0.375f, 0.25f, 0.125f, 0.25f,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.Sapling:
                DrawBoxFaces(centerX, centerY, s,
                    0.4f, 0, 0.4f, 0.2f, 0.6f, 0.2f,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            default:
                if (data.ScaleWidthOnly && data.Size < 1.0f)
                {
                    float halfW = data.Size * 0.5f;
                    float ox = 0.5f - halfW;
                    float oz = 0.5f - halfW;
                    float height = BlockClassifier.IsTrunk(blockId) ? 1f : data.Size;
                    DrawBoxFaces(centerX, centerY, s,
                        ox, 0, oz, data.Size, height, data.Size,
                        topUMin, topUMax, topVMin, topVMax,
                        sideUMin, sideUMax, sideVMin, sideVMax);
                }
                else if (data.Size < 1.0f)
                {
                    DrawBoxFaces(centerX, centerY, s,
                        0, 0, 0, data.Size, data.Size, data.Size,
                        topUMin, topUMax, topVMin, topVMax,
                        sideUMin, sideUMax, sideVMin, sideVMax);
                }
                else
                {
                    DrawBoxFaces(centerX, centerY, s,
                        0, 0, 0, 1, 1, 1,
                        topUMin, topUMax, topVMin, topVMax,
                        sideUMin, sideUMax, sideVMin, sideVMax);
                }
                break;
        }

        _gl.BindVertexArray(0);
        _gl.Enable(EnableCap.CullFace);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);
    }



    public void Dispose()
    {
        foreach (var buf in _chunkBuffers.Values)
        {
            _gl.DeleteVertexArray(buf.Vao);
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
        float padY = 1 * px;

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

        _text!.DrawQuad(panelX, panelY, panelW, panelH, 0f, 0f, 0f, 0.55f);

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
                    _text.DrawDigit(ch - '0', x, y, px, r, g, b);
                else if (ch >= 'A' && ch <= 'Z')
                    _text.DrawUpperChar(ch, x, y, px, r, g, b);
                else if (ch >= 'a' && ch <= 'z')
                    _text.DrawLowerChar(ch, x, y, px, r, g, b);
                else if (ch == '.')
                    _text.DrawPixel(x, y, px, r, g, b);
                else if (ch == ':')
                {
                    _text.DrawPixel(x, y - px, px, r, g, b);
                    _text.DrawPixel(x, y - 3 * px, px, r, g, b);
                }
                else if (ch == '-')
                {
                    _text.DrawPixel(x, y - 2 * px, px, r, g, b);
                    _text.DrawPixel(x + px, y - 2 * px, px, r, g, b);
                }

                x += charW + charGap;
            }
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }
}
