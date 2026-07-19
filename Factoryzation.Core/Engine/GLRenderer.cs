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
using Factoryzation.Core.Ecs;

using Silk.NET.Maths;

namespace Factoryzation.Core.Engine;

public sealed class GLRenderer : IDisposable
{
    private GL _gl = null!;
    private uint _shaderProgram;
    private uint _vao;

    private readonly Dictionary<Vector3Int, (uint Vao, uint Vbo, uint Ibo, int VertexCapacity, int IndexCapacity, int IndexCount)> _chunkBuffers = new();
    private int _totalIndexCount;

    private uint _fallingVao;
    private uint _fallingVbo;

    private uint _itemVao;
    private uint _itemVbo;

    private int _modelLoc;
    private int _viewLoc;
    private int _projLoc;
    private int _lightDirLoc;
    private int _fogColorLoc;
    private int _fogDistLoc;
    private int _cameraPosLoc;
    private int _atlasLoc;
    private int _isOpaqueLoc;
    private int _timeLoc;
    private int _ambientLoc;
    private int _diffuseLoc;
    private int _rainBlurLoc;
    private int _holePosLoc;
    private int _holeNormalLoc;
    private int _holeCountLoc;
    private float[] _holePosData = new float[BulletHoles.Max * 3];
    private float[] _holeNormalData = new float[BulletHoles.Max * 3];

    private uint _crosshairProgram;
    private uint _crosshairVao;
    private uint _crosshairVbo;

    private uint _highlightProgram;
    private uint _highlightVao;
    private uint _highlightVbo;
    private int _highlightViewLoc;
    private int _highlightProjLoc;
    private int _highlightBlockPosLoc;

    private uint _playerProgram;
    private uint _playerVao;
    private uint _playerVbo;
    private int _playerViewLoc;
    private int _playerProjLoc;
    private int _playerOffsetLoc;
    private int _playerScaleLoc;
    private int _playerColorLoc;

    private uint _hudProgram;
    private uint _hudVao;
    private uint _hudVbo;

    private uint _blockProgram;
    private int _blockAlphaLoc;
    private uint _blockVao;
    private uint _blockVbo;

    private uint _sunProgram;
    private uint _sunVao;
    private uint _sunVbo;
    private int _sunViewLoc;
    private int _sunProjLoc;
    private int _sunDirLoc;
    private int _sunSkyColorLoc;
    private int _sunSunsetColorLoc;
    private int _sunZenithColorLoc;
    private int _sunDayFactorLoc;

    private uint _afterimageProgram;
    private uint _afterimageVao;
    private uint _afterimageVbo;
    private int _afterimageIntensityLoc;
    private int _afterimageAspectLoc;

    private uint _sceneFbo;
    private uint _sceneColor;
    private uint _sceneDepth;
    private int _fboWidth;
    private int _fboHeight;

    private uint _blurProgram;
    private uint _blurVao;
    private int _blurSceneLoc;
    private int _blurDepthLoc;
    private int _blurResLoc;
    private int _blurBlurLoc;
    private int _blurNearLoc;
    private int _blurFarLoc;
    private int _blurMaxRadiusLoc;
    private int _blurTimeLoc;

    private TextureAtlas? _atlas;

    private bool _wireframeMode;
    private TextRenderer? _text;
    private Frustum _frustum;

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
        CompileSunShader();
        SetupSunVAO();
        CompileAfterimageShader();
        SetupAfterimageVAO();
        CompileBlurShader();
        SetupBlurVAO();
        CompilePlayerShader();
        SetupPlayerVAO();

        _fallingVao = _gl.GenVertexArray();
        _fallingVbo = _gl.GenBuffer();

        _itemVao = _gl.GenVertexArray();
        _itemVbo = _gl.GenBuffer();

        _atlas = new TextureAtlas();

        byte[] waterData = WaterTexture.Generate(16);
        byte[] lavaData = LavaTexture.Generate(16);

        _atlas.Load(_gl, [
            "Textures/dustone.png",
            "Textures/dirt.png",
            "Textures/wood.png",
            "Textures/grassblocktop.png",
            "Textures/grassblockside.png",
            "Textures/leaves.png",
            "Textures/logtop.png",
            "Textures/sand.png",
            "Textures/doordown.png",
            "Textures/doorup.png",
            "Textures/planks.png",
            "Textures/frame.png",
            "Textures/coalore.png",
            "Textures/copperore.png"
        ], 3, [
            (waterData, 16),
            (lavaData, 16)
        ]);
        AtlasConfig.Init(_atlas!);
    }

    public void SetClearColor(float r, float g, float b)
    {
        _gl.ClearColor(r, g, b, 1.0f);
    }

    public void SetWireframeMode(bool enabled)
    {
        _wireframeMode = enabled;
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
        _cameraPosLoc = _gl.GetUniformLocation(_shaderProgram, "uCameraPos");
        _atlasLoc = _gl.GetUniformLocation(_shaderProgram, "uAtlas");
        _isOpaqueLoc = _gl.GetUniformLocation(_shaderProgram, "uIsOpaque");
        _timeLoc = _gl.GetUniformLocation(_shaderProgram, "uTime");
        _ambientLoc = _gl.GetUniformLocation(_shaderProgram, "uAmbient");
        _diffuseLoc = _gl.GetUniformLocation(_shaderProgram, "uDiffuse");
        _rainBlurLoc = _gl.GetUniformLocation(_shaderProgram, "uRainBlur");
        _holePosLoc = _gl.GetUniformLocation(_shaderProgram, "uHolePos[0]");
        if (_holePosLoc < 0) _holePosLoc = _gl.GetUniformLocation(_shaderProgram, "uHolePos");
        _holeNormalLoc = _gl.GetUniformLocation(_shaderProgram, "uHoleNormal[0]");
        if (_holeNormalLoc < 0) _holeNormalLoc = _gl.GetUniformLocation(_shaderProgram, "uHoleNormal");
        _holeCountLoc = _gl.GetUniformLocation(_shaderProgram, "uHoleCount");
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

    private void CompilePlayerShader()
    {
        _playerProgram = ShaderHelper.CompileProgram(_gl, "Shaders/player.vert", "Shaders/player.frag");
        _playerViewLoc = _gl.GetUniformLocation(_playerProgram, "uView");
        _playerProjLoc = _gl.GetUniformLocation(_playerProgram, "uProjection");
        _playerOffsetLoc = _gl.GetUniformLocation(_playerProgram, "uOffset");
        _playerScaleLoc = _gl.GetUniformLocation(_playerProgram, "uScale");
        _playerColorLoc = _gl.GetUniformLocation(_playerProgram, "uColor");
    }

    private unsafe void SetupPlayerVAO()
    {
        float[] vertices = [
            0,0,0,  1,0,0,
            1,0,0,  1,1,0,
            1,1,0,  0,1,0,
            0,1,0,  0,0,0,

            0,0,1,  1,0,1,
            1,0,1,  1,1,1,
            1,1,1,  0,1,1,
            0,1,1,  0,0,1,

            0,0,0,  0,0,1,
            1,0,0,  1,0,1,
            1,1,0,  1,1,1,
            0,1,0,  0,1,1,
        ];

        _playerVao = _gl.GenVertexArray();
        _gl.BindVertexArray(_playerVao);

        _playerVbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _playerVbo);

        fixed (float* ptr = vertices)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Length * sizeof(float)), ptr, BufferUsageARB.StaticDraw);
        }

        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 12, (void*)0);
        _gl.EnableVertexAttribArray(0);

        _gl.BindVertexArray(0);
    }

    public unsafe void RenderPlayer(Matrix4x4 view, Matrix4x4 projection, Vector3 center, Vector3 size, Vector3 color)
    {
        _gl.Enable(EnableCap.DepthTest);
        _gl.UseProgram(_playerProgram);
        _gl.UniformMatrix4(_playerViewLoc, 1, false, (float*)&view);
        _gl.UniformMatrix4(_playerProjLoc, 1, false, (float*)&projection);
        _gl.Uniform3(_playerOffsetLoc, center.X - size.X * 0.5f, center.Y - size.Y * 0.5f, center.Z - size.Z * 0.5f);
        _gl.Uniform3(_playerScaleLoc, size.X, size.Y, size.Z);
        _gl.Uniform3(_playerColorLoc, color.X, color.Y, color.Z);

        _gl.BindVertexArray(_playerVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _playerVbo);
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 12, (void*)0);
        _gl.EnableVertexAttribArray(0);
        _gl.DrawArrays(PrimitiveType.Lines, 0, 24);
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

    public unsafe void Render(Matrix4x4 view, Matrix4x4 projection, Vector3 lightDir, Vector3 fogColor, float fogDistance, float time, float ambient, float diffuse, Vector3 skyColor, Vector3 sunsetColor, Vector3 zenithColor, bool renderSun = true, float rainBlur = 0f)
    {
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _sceneFbo);
        _gl.Viewport(0, 0, (uint)_fboWidth, (uint)_fboHeight);
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

        if (renderSun)
            RenderSun(view, projection, lightDir, skyColor, sunsetColor, zenithColor);

        _gl.UseProgram(_shaderProgram);

        var model = Matrix4x4.Identity;
        _gl.UniformMatrix4(_modelLoc, 1, false, (float*)&model);
        _gl.UniformMatrix4(_viewLoc, 1, false, (float*)&view);
        _gl.UniformMatrix4(_projLoc, 1, false, (float*)&projection);
        _gl.Uniform3(_lightDirLoc, lightDir);
        _gl.Uniform3(_fogColorLoc, fogColor);
        _gl.Uniform1(_fogDistLoc, fogDistance);
        Matrix4x4.Invert(view, out var invViewMain);
        _gl.Uniform3(_cameraPosLoc, invViewMain.Translation);
        _gl.Uniform1(_atlasLoc, 0);
        _gl.Uniform1(_timeLoc, time);
        _gl.Uniform1(_ambientLoc, ambient);
        _gl.Uniform1(_diffuseLoc, diffuse);
        _gl.Uniform1(_rainBlurLoc, rainBlur);

        int holeCount = BulletHoles.Count;
        if (holeCount > 0)
        {
            BulletHoles.CopyTo(_holePosData, _holeNormalData);
            fixed (float* pPos = _holePosData, pNorm = _holeNormalData)
            {
                _gl.Uniform3(_holePosLoc, (uint)holeCount, pPos);
                _gl.Uniform3(_holeNormalLoc, (uint)holeCount, pNorm);
            }
        }
        _gl.Uniform1(_holeCountLoc, holeCount);

        _atlas?.Bind(TextureUnit.Texture0);

        var viewProj = view * projection;
        _frustum.Update(viewProj);

        _gl.BindVertexArray(_vao);

        // Wireframe mode only affects the world geometry. Screen-space passes
        // (present, HUD, crosshair, overlays) must stay filled or their
        // fullscreen triangles would render as bare edges and never overwrite
        // the framebuffer, causing ghosting.
        _gl.PolygonMode(GLEnum.FrontAndBack, _wireframeMode ? GLEnum.Line : GLEnum.Fill);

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

        _gl.PolygonMode(GLEnum.FrontAndBack, GLEnum.Fill);

        _gl.BindVertexArray(0);
        _gl.DepthMask(true);
        _gl.DepthFunc(DepthFunction.Less);
        _gl.Disable(EnableCap.Blend);

        // Copy depth into the default framebuffer so overlays (block highlight,
        // etc.) still depth-test correctly against the world.
        _gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _sceneFbo);
        _gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, 0);
        _gl.BlitFramebuffer(0, 0, _fboWidth, _fboHeight, 0, 0, _fboWidth, _fboHeight,
            ClearBufferMask.DepthBufferBit, BlitFramebufferFilter.Nearest);
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
    }

    private const int ChunkSize = 32;

    private unsafe void DrawAllChunks()
    {
        foreach (var (coord, buf) in _chunkBuffers)
        {
            if (buf.IndexCount == 0) continue;

            Vector3 min = new Vector3(coord.X * ChunkSize, coord.Y * ChunkSize, coord.Z * ChunkSize);
            Vector3 max = min + new Vector3(ChunkSize, ChunkSize, ChunkSize);
            if (!_frustum.IntersectsAABB(min, max)) continue;

            _gl.BindVertexArray(buf.Vao);
            _gl.DrawElements(PrimitiveType.Triangles, (uint)buf.IndexCount, DrawElementsType.UnsignedInt, (void*)0);
        }
    }

    public unsafe void RenderFallingBlocks(Matrix4x4 view, Matrix4x4 projection, Vector3 lightDir, Vector3 fogColor, float fogDistance, float time, IReadOnlyList<World.FallingBlock> blocks, float ambient, float diffuse, float rainBlur = 0f)
    {
        if (blocks.Count == 0) return;

        _gl.UseProgram(_shaderProgram);
        _gl.UniformMatrix4(_viewLoc, 1, false, (float*)&view);
        _gl.UniformMatrix4(_projLoc, 1, false, (float*)&projection);
        _gl.Uniform3(_lightDirLoc, lightDir);
        _gl.Uniform3(_fogColorLoc, fogColor);
        _gl.Uniform1(_fogDistLoc, fogDistance);
        Matrix4x4.Invert(view, out var invViewFalling);
        _gl.Uniform3(_cameraPosLoc, invViewFalling.Translation);
        _gl.Uniform1(_atlasLoc, 0);
        _gl.Uniform1(_timeLoc, time);
        _gl.Uniform1(_isOpaqueLoc, 1);
        _gl.Uniform1(_ambientLoc, ambient);
        _gl.Uniform1(_diffuseLoc, diffuse);
        _gl.Uniform1(_rainBlurLoc, rainBlur);

        _gl.Disable(EnableCap.Blend);
        _gl.Disable(EnableCap.CullFace);
        _gl.DepthMask(true);
        _gl.DepthFunc(DepthFunction.Lequal);

        _atlas?.Bind(TextureUnit.Texture0);

        int atlasCols = _atlas!.Columns;
        int atlasRows = _atlas!.Rows;

        uint stride = 48;
        _gl.BindVertexArray(_fallingVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _fallingVbo);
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

        var verts = new List<float>();

        for (int i = 0; i < blocks.Count; i++)
        {
            var fb = blocks[i];

            var data = BlockRegistry.Get(fb.Block);

            int topTex = data.TopTex;
            int sideTex = data.SideTex;
            int bottomTex = data.BottomTex;

            float topUMin = (float)(topTex % atlasCols) / atlasCols;
            float topUMax = (float)(topTex % atlasCols + 1) / atlasCols;
            float topVMin = (float)(topTex / atlasCols) / atlasRows;
            float topVMax = (float)(topTex / atlasCols + 1) / atlasRows;

            float sideUMin = (float)(sideTex % atlasCols) / atlasCols;
            float sideUMax = (float)(sideTex % atlasCols + 1) / atlasCols;
            float sideVMin = (float)(sideTex / atlasCols) / atlasRows;
            float sideVMax = (float)(sideTex / atlasCols + 1) / atlasRows;

            float bottomUMin = (float)(bottomTex % atlasCols) / atlasCols;
            float bottomUMax = (float)(bottomTex % atlasCols + 1) / atlasCols;
            float bottomVMin = (float)(bottomTex / atlasCols) / atlasRows;
            float bottomVMax = (float)(bottomTex / atlasCols + 1) / atlasRows;

            Matrix4x4 rot = Matrix4x4.CreateFromQuaternion(fb.Rotation);
            Matrix4x4 translation = Matrix4x4.CreateTranslation(fb.Position - new Vector3(0.5f, 0.5f, 0.5f));
            Matrix4x4 model = rot * translation;
            _gl.UniformMatrix4(_modelLoc, 1, false, (float*)&model);

            float sz = data.Size;
            float o = (1.0f - sz) / 2.0f;
            bool isTrunk = BlockClassifier.IsTrunk(fb.Block);
            float yBot = isTrunk ? 0.0f : o;
            float yTop = isTrunk ? 1.0f : o + sz;

            if (isTrunk && fb.Connections != null)
            {
                float hw = sz * 0.5f;
                float cx = 0.5f - hw;
                float cz = 0.5f - hw;

                AppendBoxVertsTiled(verts, cx, 0, cz, sz, 1.0f, sz,
                    sideUMin, sideVMin, sideUMax, sideVMax);

                if (fb.Connections[0])
                    AppendBoxVertsTiled(verts, cx + sz, 0, cz, 1.0f - cx - sz, sz, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[1])
                    AppendBoxVertsTiled(verts, 0, 0, cz, cx, sz, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[2])
                    AppendBoxVertsTiled(verts, cx, 0.5f + hw, cz, sz, 0.5f - hw, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[3])
                    AppendBoxVertsTiled(verts, cx, 0, cz, sz, 0.5f - hw, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[4])
                    AppendBoxVertsTiled(verts, cx, 0, cz + sz, sz, sz, 1.0f - cz - sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[5])
                    AppendBoxVertsTiled(verts, cx, 0, 0, sz, sz, cz,
                        sideUMin, sideVMin, sideUMax, sideVMax);

                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(verts.Count * sizeof(float)), verts.ToArray(), BufferUsageARB.StreamDraw);
                _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)(verts.Count / 12));
                verts.Clear();
            }
            else if (BlockClassifier.IsBranch(fb.Block) && fb.Connections != null)
            {
                float hw = sz * 0.5f;
                float cx = 0.5f - hw;
                float cz = 0.5f - hw;

                AppendBoxVertsTiled(verts, cx, 0, cz, sz, sz, sz,
                    sideUMin, sideVMin, sideUMax, sideVMax);

                if (fb.Connections[0])
                    AppendBoxVertsTiled(verts, cx + sz, 0, cz, 1.0f - cx - sz, sz, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[1])
                    AppendBoxVertsTiled(verts, 0, 0, cz, cx, sz, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[2])
                    AppendBoxVertsTiled(verts, cx, sz, cz, sz, 1.0f - sz, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[3])
                    AppendBoxVertsTiled(verts, cx, 0, cz, sz, 0.5f - hw, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[4])
                    AppendBoxVertsTiled(verts, cx, 0, cz + sz, sz, sz, 1.0f - cz - sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[5])
                    AppendBoxVertsTiled(verts, cx, 0, 0, sz, sz, cz,
                        sideUMin, sideVMin, sideUMax, sideVMax);

                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(verts.Count * sizeof(float)), verts.ToArray(), BufferUsageARB.StreamDraw);
                _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)(verts.Count / 12));
                verts.Clear();
            }
            else
            {
                AppendBoxVerts(verts, o, yBot, o, sz, yTop - yBot, sz,
                    topUMin, topVMin, topUMax, topVMax,
                    sideUMin, sideVMin, sideUMax, sideVMax,
                    bottomUMin, bottomVMin, bottomUMax, bottomVMax);

                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(verts.Count * sizeof(float)), verts.ToArray(), BufferUsageARB.StreamDraw);
                _gl.DrawArrays(PrimitiveType.Triangles, 0, 36);
                verts.Clear();
            }
        }

        _gl.Enable(EnableCap.CullFace);
        _gl.DepthFunc(DepthFunction.Less);
        var identity = Matrix4x4.Identity;
        _gl.UniformMatrix4(_modelLoc, 1, false, (float*)&identity);
        _gl.BindVertexArray(0);
    }

    public unsafe void RenderDroppedItems(Matrix4x4 view, Matrix4x4 projection, Vector3 lightDir, Vector3 fogColor, float fogDistance, float time, IReadOnlyList<CDroppedItemRender> items, float ambient, float diffuse, float rainBlur = 0f)
    {
        if (items.Count == 0) return;

        _gl.UseProgram(_shaderProgram);
        _gl.UniformMatrix4(_viewLoc, 1, false, (float*)&view);
        _gl.UniformMatrix4(_projLoc, 1, false, (float*)&projection);
        _gl.Uniform3(_lightDirLoc, lightDir);
        _gl.Uniform3(_fogColorLoc, fogColor);
        _gl.Uniform1(_fogDistLoc, fogDistance);
        Matrix4x4.Invert(view, out var invViewDropped);
        _gl.Uniform3(_cameraPosLoc, invViewDropped.Translation);
        _gl.Uniform1(_atlasLoc, 0);
        _gl.Uniform1(_timeLoc, time);
        _gl.Uniform1(_isOpaqueLoc, 1);
        _gl.Uniform1(_ambientLoc, ambient);
        _gl.Uniform1(_diffuseLoc, diffuse);
        _gl.Uniform1(_rainBlurLoc, rainBlur);

        _gl.Disable(EnableCap.Blend);
        _gl.Disable(EnableCap.CullFace);
        _gl.DepthMask(true);
        _gl.DepthFunc(DepthFunction.Lequal);

        _atlas?.Bind(TextureUnit.Texture0);

        int atlasCols = _atlas!.Columns;
        int atlasRows = _atlas!.Rows;

        uint stride = 48;
        _gl.BindVertexArray(_itemVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _itemVbo);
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

        float h = 0.125f;

        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            if (!it.Visible) continue;
            var data = BlockRegistry.Get(it.Block);

            int topTex = data.TopTex;
            int sideTex = data.SideTex;
            int bottomTex = data.BottomTex;

            float topUMin = (float)(topTex % atlasCols) / atlasCols;
            float topUMax = (float)(topTex % atlasCols + 1) / atlasCols;
            float topVMin = (float)(topTex / atlasCols) / atlasRows;
            float topVMax = (float)(topTex / atlasCols + 1) / atlasRows;

            float sideUMin = (float)(sideTex % atlasCols) / atlasCols;
            float sideUMax = (float)(sideTex % atlasCols + 1) / atlasCols;
            float sideVMin = (float)(sideTex / atlasCols) / atlasRows;
            float sideVMax = (float)(sideTex / atlasCols + 1) / atlasRows;

            float bottomUMin = (float)(bottomTex % atlasCols) / atlasCols;
            float bottomUMax = (float)(bottomTex % atlasCols + 1) / atlasCols;
            float bottomVMin = (float)(bottomTex / atlasCols) / atlasRows;
            float bottomVMax = (float)(bottomTex / atlasCols + 1) / atlasRows;

            float bob = MathF.Sin(it.Age * 3f) * 0.06f;
            Matrix4x4 rot = Matrix4x4.CreateRotationY(it.Age * 2f);
            Matrix4x4 translation = Matrix4x4.CreateTranslation(it.Position + new Vector3(0, bob, 0));
            Matrix4x4 baseModel = rot * translation;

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

                var verts = new List<float>();
                AppendBoxVerts(verts, -h, -h, -h, h * 2, h * 2, h * 2,
                    topUMin, topVMin, topUMax, topVMax,
                    sideUMin, sideVMin, sideUMax, sideVMax,
                    bottomUMin, bottomVMin, bottomUMax, bottomVMax);

                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(verts.Count * sizeof(float)), verts.ToArray(), BufferUsageARB.StreamDraw);
                _gl.DrawArrays(PrimitiveType.Triangles, 0, 36);
            }
        }

        _gl.Enable(EnableCap.CullFace);
        _gl.DepthFunc(DepthFunction.Less);
        var identity = Matrix4x4.Identity;
        _gl.UniformMatrix4(_modelLoc, 1, false, (float*)&identity);
        _gl.BindVertexArray(0);
    }

    private static void AppendBoxVerts(List<float> verts,
        float x0, float y0, float z0, float sx, float sy, float sz,
        float topUMin, float topVMin, float topUMax, float topVMax,
        float sideUMin, float sideVMin, float sideUMax, float sideVMax,
        float botUMin, float botVMin, float botUMax, float botVMax)
    {
        float x1 = x0 + sx, y1 = y0 + sy, z1 = z0 + sz;

        // top (+Y)
        verts.AddRange([x0,y1,z0, 0,1,0, 1,1,1,1, topUMin,topVMin]);
        verts.AddRange([x1,y1,z0, 0,1,0, 1,1,1,1, topUMax,topVMin]);
        verts.AddRange([x1,y1,z1, 0,1,0, 1,1,1,1, topUMax,topVMax]);
        verts.AddRange([x0,y1,z0, 0,1,0, 1,1,1,1, topUMin,topVMin]);
        verts.AddRange([x1,y1,z1, 0,1,0, 1,1,1,1, topUMax,topVMax]);
        verts.AddRange([x0,y1,z1, 0,1,0, 1,1,1,1, topUMin,topVMax]);
        // bottom (-Y)
        verts.AddRange([x0,y0,z0, 0,-1,0, 1,1,1,1, botUMin,botVMin]);
        verts.AddRange([x1,y0,z1, 0,-1,0, 1,1,1,1, botUMax,botVMax]);
        verts.AddRange([x1,y0,z0, 0,-1,0, 1,1,1,1, botUMax,botVMin]);
        verts.AddRange([x0,y0,z0, 0,-1,0, 1,1,1,1, botUMin,botVMin]);
        verts.AddRange([x0,y0,z1, 0,-1,0, 1,1,1,1, botUMin,botVMax]);
        verts.AddRange([x1,y0,z1, 0,-1,0, 1,1,1,1, botUMax,botVMax]);
        // front (+Z)
        verts.AddRange([x0,y0,z1, 0,0,1, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x1,y0,z1, 0,0,1, 1,1,1,1, sideUMax,sideVMax]);
        verts.AddRange([x1,y1,z1, 0,0,1, 1,1,1,1, sideUMax,sideVMin]);
        verts.AddRange([x0,y0,z1, 0,0,1, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x1,y1,z1, 0,0,1, 1,1,1,1, sideUMax,sideVMin]);
        verts.AddRange([x0,y1,z1, 0,0,1, 1,1,1,1, sideUMin,sideVMin]);
        // back (-Z)
        verts.AddRange([x0,y0,z0, 0,0,-1, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x1,y1,z0, 0,0,-1, 1,1,1,1, sideUMax,sideVMin]);
        verts.AddRange([x1,y0,z0, 0,0,-1, 1,1,1,1, sideUMax,sideVMax]);
        verts.AddRange([x0,y0,z0, 0,0,-1, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x0,y1,z0, 0,0,-1, 1,1,1,1, sideUMin,sideVMin]);
        verts.AddRange([x1,y1,z0, 0,0,-1, 1,1,1,1, sideUMax,sideVMin]);
        // right (+X)
        verts.AddRange([x1,y0,z0, 1,0,0, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x1,y1,z1, 1,0,0, 1,1,1,1, sideUMax,sideVMin]);
        verts.AddRange([x1,y0,z1, 1,0,0, 1,1,1,1, sideUMax,sideVMax]);
        verts.AddRange([x1,y0,z0, 1,0,0, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x1,y1,z0, 1,0,0, 1,1,1,1, sideUMin,sideVMin]);
        verts.AddRange([x1,y1,z1, 1,0,0, 1,1,1,1, sideUMax,sideVMin]);
        // left (-X)
        verts.AddRange([x0,y0,z0, -1,0,0, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x0,y0,z1, -1,0,0, 1,1,1,1, sideUMax,sideVMax]);
        verts.AddRange([x0,y1,z1, -1,0,0, 1,1,1,1, sideUMax,sideVMin]);
        verts.AddRange([x0,y0,z0, -1,0,0, 1,1,1,1, sideUMin,sideVMax]);
        verts.AddRange([x0,y1,z1, -1,0,0, 1,1,1,1, sideUMax,sideVMin]);
        verts.AddRange([x0,y1,z0, -1,0,0, 1,1,1,1, sideUMin,sideVMin]);
    }

    private static void AppendBoxVertsTiled(List<float> verts,
        float x0, float y0, float z0, float sx, float sy, float sz,
        float uMin, float vMin, float uMax, float vMax)
    {
        float x1 = x0 + sx, y1 = y0 + sy, z1 = z0 + sz;
        float uRange = uMax - uMin, vRange = vMax - vMin;

        // top (+Y)
        verts.AddRange([x0,y1,z0, 0,1,0, 1,1,1,1, uMin+x0*uRange, vMin+z0*vRange]);
        verts.AddRange([x1,y1,z0, 0,1,0, 1,1,1,1, uMin+x1*uRange, vMin+z0*vRange]);
        verts.AddRange([x1,y1,z1, 0,1,0, 1,1,1,1, uMin+x1*uRange, vMin+z1*vRange]);
        verts.AddRange([x0,y1,z0, 0,1,0, 1,1,1,1, uMin+x0*uRange, vMin+z0*vRange]);
        verts.AddRange([x1,y1,z1, 0,1,0, 1,1,1,1, uMin+x1*uRange, vMin+z1*vRange]);
        verts.AddRange([x0,y1,z1, 0,1,0, 1,1,1,1, uMin+x0*uRange, vMin+z1*vRange]);
        // bottom (-Y)
        verts.AddRange([x0,y0,z0, 0,-1,0, 1,1,1,1, uMin+x0*uRange, vMin+z0*vRange]);
        verts.AddRange([x1,y0,z1, 0,-1,0, 1,1,1,1, uMin+x1*uRange, vMin+z1*vRange]);
        verts.AddRange([x1,y0,z0, 0,-1,0, 1,1,1,1, uMin+x1*uRange, vMin+z0*vRange]);
        verts.AddRange([x0,y0,z0, 0,-1,0, 1,1,1,1, uMin+x0*uRange, vMin+z0*vRange]);
        verts.AddRange([x0,y0,z1, 0,-1,0, 1,1,1,1, uMin+x0*uRange, vMin+z1*vRange]);
        verts.AddRange([x1,y0,z1, 0,-1,0, 1,1,1,1, uMin+x1*uRange, vMin+z1*vRange]);
        // front (+Z)
        verts.AddRange([x0,y0,z1, 0,0,1, 1,1,1,1, uMin+x0*uRange, vMin+y0*vRange]);
        verts.AddRange([x1,y0,z1, 0,0,1, 1,1,1,1, uMin+x1*uRange, vMin+y0*vRange]);
        verts.AddRange([x1,y1,z1, 0,0,1, 1,1,1,1, uMin+x1*uRange, vMin+y1*vRange]);
        verts.AddRange([x0,y0,z1, 0,0,1, 1,1,1,1, uMin+x0*uRange, vMin+y0*vRange]);
        verts.AddRange([x1,y1,z1, 0,0,1, 1,1,1,1, uMin+x1*uRange, vMin+y1*vRange]);
        verts.AddRange([x0,y1,z1, 0,0,1, 1,1,1,1, uMin+x0*uRange, vMin+y1*vRange]);
        // back (-Z)
        verts.AddRange([x0,y0,z0, 0,0,-1, 1,1,1,1, uMin+x0*uRange, vMin+y0*vRange]);
        verts.AddRange([x1,y1,z0, 0,0,-1, 1,1,1,1, uMin+x1*uRange, vMin+y1*vRange]);
        verts.AddRange([x1,y0,z0, 0,0,-1, 1,1,1,1, uMin+x1*uRange, vMin+y0*vRange]);
        verts.AddRange([x0,y0,z0, 0,0,-1, 1,1,1,1, uMin+x0*uRange, vMin+y0*vRange]);
        verts.AddRange([x0,y1,z0, 0,0,-1, 1,1,1,1, uMin+x0*uRange, vMin+y1*vRange]);
        verts.AddRange([x1,y1,z0, 0,0,-1, 1,1,1,1, uMin+x1*uRange, vMin+y1*vRange]);
        // right (+X)
        verts.AddRange([x1,y0,z0, 1,0,0, 1,1,1,1, uMin+z0*uRange, vMin+y0*vRange]);
        verts.AddRange([x1,y1,z1, 1,0,0, 1,1,1,1, uMin+z1*uRange, vMin+y1*vRange]);
        verts.AddRange([x1,y0,z1, 1,0,0, 1,1,1,1, uMin+z1*uRange, vMin+y0*vRange]);
        verts.AddRange([x1,y0,z0, 1,0,0, 1,1,1,1, uMin+z0*uRange, vMin+y0*vRange]);
        verts.AddRange([x1,y1,z0, 1,0,0, 1,1,1,1, uMin+z0*uRange, vMin+y1*vRange]);
        verts.AddRange([x1,y1,z1, 1,0,0, 1,1,1,1, uMin+z1*uRange, vMin+y1*vRange]);
        // left (-X)
        verts.AddRange([x0,y0,z0, -1,0,0, 1,1,1,1, uMin+z0*uRange, vMin+y0*vRange]);
        verts.AddRange([x0,y0,z1, -1,0,0, 1,1,1,1, uMin+z1*uRange, vMin+y0*vRange]);
        verts.AddRange([x0,y1,z1, -1,0,0, 1,1,1,1, uMin+z1*uRange, vMin+y1*vRange]);
        verts.AddRange([x0,y0,z0, -1,0,0, 1,1,1,1, uMin+z0*uRange, vMin+y0*vRange]);
        verts.AddRange([x0,y1,z1, -1,0,0, 1,1,1,1, uMin+z1*uRange, vMin+y1*vRange]);
        verts.AddRange([x0,y1,z0, -1,0,0, 1,1,1,1, uMin+z0*uRange, vMin+y1*vRange]);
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

        _blockAlphaLoc = _gl.GetUniformLocation(_blockProgram, "uAlpha");
        _gl.UseProgram(_blockProgram);
        _gl.Uniform1(_blockAlphaLoc, 1f);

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

    private void CompileSunShader()
    {
        _sunProgram = ShaderHelper.CompileProgram(_gl, "Shaders/sun.vert", "Shaders/sun.frag");
        _sunViewLoc = _gl.GetUniformLocation(_sunProgram, "uView");
        _sunProjLoc = _gl.GetUniformLocation(_sunProgram, "uProjection");
        _sunDirLoc = _gl.GetUniformLocation(_sunProgram, "uSunDir");
        _sunSkyColorLoc = _gl.GetUniformLocation(_sunProgram, "uSkyColor");
        _sunSunsetColorLoc = _gl.GetUniformLocation(_sunProgram, "uSunsetColor");
        _sunZenithColorLoc = _gl.GetUniformLocation(_sunProgram, "uZenithColor");
        _sunDayFactorLoc = _gl.GetUniformLocation(_sunProgram, "uDayFactor");
    }

    private unsafe void SetupSunVAO()
    {
        _sunVao = _gl.GenVertexArray();
        _gl.BindVertexArray(_sunVao);

        _sunVbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _sunVbo);

        float[] quad = [-1f, -1f, 1f, -1f, 1f, 1f, -1f, 1f];
        fixed (float* p = quad)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (uint)(quad.Length * sizeof(float)), p, BufferUsageARB.StaticDraw);
        }

        _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 8, (void*)0);
        _gl.EnableVertexAttribArray(0);

        _gl.BindVertexArray(0);
    }

    public unsafe void RenderSun(Matrix4x4 view, Matrix4x4 projection, Vector3 sunDir, Vector3 skyColor, Vector3 sunsetColor, Vector3 zenithColor)
    {
        _gl.UseProgram(_sunProgram);
        _gl.UniformMatrix4(_sunViewLoc, 1, false, (float*)&view);
        _gl.UniformMatrix4(_sunProjLoc, 1, false, (float*)&projection);
        _gl.Uniform3(_sunDirLoc, sunDir);
        _gl.Uniform3(_sunSkyColorLoc, skyColor);
        _gl.Uniform3(_sunSunsetColorLoc, sunsetColor);
        _gl.Uniform3(_sunZenithColorLoc, zenithColor);
        _gl.Uniform1(_sunDayFactorLoc, MathHelper.Clamp(sunDir.Y * 2.0f + 0.5f, 0.0f, 1.0f));

        _gl.Disable(EnableCap.DepthTest);
        _gl.Disable(EnableCap.CullFace);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.BindVertexArray(_sunVao);
        _gl.DrawArrays(PrimitiveType.TriangleFan, 0, 4);
        _gl.BindVertexArray(0);

        _gl.Enable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.CullFace);
        _gl.Disable(EnableCap.Blend);
    }

    private void CompileAfterimageShader()
    {
        _afterimageProgram = ShaderHelper.CompileProgram(_gl, "Shaders/afterimage.vert", "Shaders/afterimage.frag");
        _afterimageIntensityLoc = _gl.GetUniformLocation(_afterimageProgram, "uIntensity");
        _afterimageAspectLoc = _gl.GetUniformLocation(_afterimageProgram, "uAspect");
    }

    private unsafe void SetupAfterimageVAO()
    {
        _afterimageVao = _gl.GenVertexArray();
        _gl.BindVertexArray(_afterimageVao);

        _afterimageVbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _afterimageVbo);

        float[] quad = [-1f, -1f, 1f, -1f, 1f, 1f, -1f, 1f];
        fixed (float* p = quad)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (uint)(quad.Length * sizeof(float)), p, BufferUsageARB.StaticDraw);
        }

        _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 8, (void*)0);
        _gl.EnableVertexAttribArray(0);

        _gl.BindVertexArray(0);
    }

    private void CompileBlurShader()
    {
        _blurProgram = ShaderHelper.CompileProgram(_gl, "Shaders/blur.vert", "Shaders/blur.frag");
        _blurSceneLoc = _gl.GetUniformLocation(_blurProgram, "uScene");
        _blurDepthLoc = _gl.GetUniformLocation(_blurProgram, "uDepth");
        _blurResLoc = _gl.GetUniformLocation(_blurProgram, "uResolution");
        _blurBlurLoc = _gl.GetUniformLocation(_blurProgram, "uBlur");
        _blurNearLoc = _gl.GetUniformLocation(_blurProgram, "uNear");
        _blurFarLoc = _gl.GetUniformLocation(_blurProgram, "uFar");
        _blurMaxRadiusLoc = _gl.GetUniformLocation(_blurProgram, "uMaxRadius");
        _blurTimeLoc = _gl.GetUniformLocation(_blurProgram, "uTime");
    }

    private unsafe void SetupBlurVAO()
    {
        _blurVao = _gl.GenVertexArray();
        _gl.BindVertexArray(_blurVao);
        _gl.BindVertexArray(0);
    }

    private unsafe void InitSceneFbo(int width, int height)
    {
        _fboWidth = System.Math.Max(1, width);
        _fboHeight = System.Math.Max(1, height);

        if (_sceneFbo == 0)
            _sceneFbo = _gl.GenFramebuffer();

        if (_sceneColor != 0)
            _gl.DeleteTexture(_sceneColor);
        if (_sceneDepth != 0)
            _gl.DeleteTexture(_sceneDepth);

        _sceneColor = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, _sceneColor);
        _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8,
            (uint)_fboWidth, (uint)_fboHeight, 0, PixelFormat.Rgba, PixelType.UnsignedByte, null);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

        _sceneDepth = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, _sceneDepth);
        _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.DepthComponent24,
            (uint)_fboWidth, (uint)_fboHeight, 0, PixelFormat.DepthComponent, PixelType.Float, null);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _sceneFbo);
        _gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _sceneColor, 0);
        _gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, TextureTarget.Texture2D, _sceneDepth, 0);
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

        _gl.BindTexture(TextureTarget.Texture2D, 0);
    }

    public void Resize(int width, int height)
    {
        InitSceneFbo(width, height);
    }

    public unsafe void PresentBlur(float rainBlur, float near, float far, float time, float maxRadius = 14f)
    {
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        _gl.Viewport(0, 0, (uint)_fboWidth, (uint)_fboHeight);
        _gl.PolygonMode(GLEnum.FrontAndBack, GLEnum.Fill);
        _gl.Disable(EnableCap.DepthTest);
        _gl.DepthMask(false);
        _gl.Disable(EnableCap.Blend);

        _gl.UseProgram(_blurProgram);
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, _sceneColor);
        _gl.ActiveTexture(TextureUnit.Texture1);
        _gl.BindTexture(TextureTarget.Texture2D, _sceneDepth);

        _gl.Uniform1(_blurSceneLoc, 0);
        _gl.Uniform1(_blurDepthLoc, 1);
        _gl.Uniform2(_blurResLoc, (float)_fboWidth, (float)_fboHeight);
        _gl.Uniform1(_blurBlurLoc, rainBlur);
        _gl.Uniform1(_blurNearLoc, near);
        _gl.Uniform1(_blurFarLoc, far);
        _gl.Uniform1(_blurMaxRadiusLoc, maxRadius);
        _gl.Uniform1(_blurTimeLoc, time);

        _gl.BindVertexArray(_blurVao);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        _gl.BindVertexArray(0);

        _gl.DepthMask(true);
        _gl.Enable(EnableCap.DepthTest);
    }

    public unsafe void RenderAfterimage(float intensity, float aspectRatio)
    {
        if (intensity <= 0.001f) return;

        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);

        _gl.UseProgram(_afterimageProgram);
        _gl.Uniform1(_afterimageIntensityLoc, intensity);
        _gl.Uniform1(_afterimageAspectLoc, aspectRatio);

        _gl.BindVertexArray(_afterimageVao);
        _gl.DrawArrays(PrimitiveType.TriangleFan, 0, 4);
        _gl.BindVertexArray(0);

        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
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

        int atlasCols = _atlas!.Columns;
        int atlasRows = _atlas!.Rows;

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

    public unsafe void RenderHotbar(BlockId[] hotbar, int selectedSlot, float miningProgress, float miningTime, int[]? counts = null, ItemId[]? hotbarItems = null, float mouseScreenX = -1f, float mouseScreenY = -1f, int screenW = 1, int screenH = 1)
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

        if (mouseScreenX >= 0f && mouseScreenY >= 0f)
        {
            float cursorNX = (mouseScreenX / screenW) * 2f - 1f;
            float cursorNY = 1f - (mouseScreenY / screenH) * 2f;

            for (int i = 0; i < HotbarSize; i++)
            {
                float sx = startX + i * (slotW + gap);
                if (cursorNX >= sx && cursorNX <= sx + slotW && cursorNY >= startY && cursorNY <= startY + slotH)
                {
                    string? tooltipName = null;
                    if (hotbar[i] != BlockId.Air)
                        tooltipName = BlockRegistry.Get(hotbar[i]).Name;
                    else if (hotbarItems != null && hotbarItems[i] != ItemId.None)
                        tooltipName = ItemRegistry.Get(hotbarItems[i]).Name;

                    if (tooltipName != null)
                    {
                        float ttScale = 0.008f;
                        float ttW = TextHelper.MeasureWidth(tooltipName, ttScale) + 0.012f;
                        float ttH = ttScale * 2.5f;
                        float ttX = cursorNX - ttW / 2f;
                        float ttY = cursorNY + 0.025f;
                        if (ttX + ttW > 0.98f) ttX = 0.98f - ttW;
                        if (ttX < -0.98f) ttX = -0.98f;
                        _text!.DrawQuad(ttX, ttY, ttW, ttH, 0.08f, 0.08f, 0.12f, 0.92f);
                        _text.DrawText(tooltipName, ttX + 0.006f, ttY + ttScale * 0.4f, ttScale, 1f, 1f, 1f);
                    }
                    break;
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

    public unsafe void RenderDeathVignette(float alpha)
    {
        if (alpha <= 0f) return;

        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        float thickness = 0.32f;
        _text!.DrawQuad(-1f, -1f, 2f, thickness, 0.45f, 0.0f, 0.0f, alpha);          // bottom
        _text!.DrawQuad(-1f, 1f - thickness, 2f, thickness, 0.45f, 0.0f, 0.0f, alpha); // top
        _text!.DrawQuad(-1f, -1f, thickness, 2f, 0.45f, 0.0f, 0.0f, alpha);          // left
        _text!.DrawQuad(1f - thickness, -1f, thickness, 2f, 0.45f, 0.0f, 0.0f, alpha); // right

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    public unsafe void RenderInventory(Storage playerStorage, Storage? openStorage, float time, int openScrollOffset, BlockId heldBlock, ItemId heldItem, int heldCount, float mouseScreenX, float mouseScreenY, int screenW, int screenH, Storage? dragStorage = null, System.Collections.Generic.Dictionary<int, int>? dragPreview = null)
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

        if (openStorage != null)
        {
            if (openStorage.Kind == StorageKind.Creative)
                RenderCreativePanel(openStorage, time, slotW, slotH, gap, openScrollOffset);
            else
                RenderStoragePanel(openStorage, slotW, slotH, gap, OpenStorageTopY, dragStorage, dragPreview, heldBlock, heldItem);
        }

        RenderPlayerPanel(playerStorage, slotW, slotH, gap, openStorage != null, dragStorage, dragPreview, heldBlock, heldItem);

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

        {
            float cursorNX = (mouseScreenX / screenW) * 2f - 1f;
            float cursorNY = 1f - (mouseScreenY / screenH) * 2f;

            float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
            float gridX = -gridWidth / 2f;

            string? tooltipName = null;

            if (openStorage != null)
            {
                if (openStorage.Kind == StorageKind.Creative)
                {
                    float startY = OpenStorageTopY + openScrollOffset * (slotH + gap);
                    for (int i = 0; i < openStorage.Size; i++)
                    {
                        if (!openStorage.HasContent(i)) continue;
                        int col = i % Inventory.GridCols;
                        int row = i / Inventory.GridCols;
                        float x = gridX + col * (slotW + gap);
                        float y = startY - row * (slotH + gap);
                        if (y < -1.1f || y > 0.9f) continue;
                        if (cursorNX >= x && cursorNX <= x + slotW && cursorNY >= y && cursorNY <= y + slotH)
                        {
                            if (openStorage.IsItem(i))
                                tooltipName = ItemRegistry.Get(openStorage.GetItem(i)).Name;
                            else
                                tooltipName = BlockRegistry.Get(openStorage.GetBlock(i)).Name;
                            break;
                        }
                    }
                }
                else
                {
                    float startY = OpenStorageTopY;
                    for (int row = 0; row < openStorage.Rows; row++)
                    {
                        for (int col = 0; col < Inventory.GridCols; col++)
                        {
                            int slot = (openStorage.Rows - 1 - row) * Inventory.GridCols + col;
                            float x = gridX + col * (slotW + gap);
                            float y = startY - row * (slotH + gap);
                            if (cursorNX >= x && cursorNX <= x + slotW && cursorNY >= y && cursorNY <= y + slotH)
                            {
                                if (openStorage.HasBlock(slot))
                                    tooltipName = BlockRegistry.Get(openStorage.GetBlock(slot)).Name;
                                else if (openStorage.HasItem(slot))
                                    tooltipName = ItemRegistry.Get(openStorage.GetItem(slot)).Name;
                                break;
                            }
                        }
                        if (tooltipName != null) break;
                    }
                }
            }

            if (tooltipName == null)
            {
                float gridY = -0.448f;
                for (int row = 0; row < Inventory.GridRows; row++)
                {
                    for (int col = 0; col < Inventory.GridCols; col++)
                    {
                        int slot = (Inventory.GridRows - 1 - row) * Inventory.GridCols + col;
                        float x = gridX + col * (slotW + gap);
                        float y = gridY - row * (slotH + gap);
                        if (cursorNX >= x && cursorNX <= x + slotW && cursorNY >= y && cursorNY <= y + slotH)
                        {
                            if (playerStorage.HasBlock(slot))
                                tooltipName = BlockRegistry.Get(playerStorage.GetBlock(slot)).Name;
                            else if (playerStorage.HasItem(slot))
                                tooltipName = ItemRegistry.Get(playerStorage.GetItem(slot)).Name;
                            break;
                        }
                    }
                    if (tooltipName != null) break;
                }
            }

            if (tooltipName != null)
            {
                float ttScale = 0.008f;
                float ttW = TextHelper.MeasureWidth(tooltipName, ttScale) + 0.012f;
                float ttH = ttScale * 2.5f;
                float ttX = cursorNX - ttW / 2f;
                float ttY = cursorNY + 0.025f;
                if (ttX + ttW > 0.98f) ttX = 0.98f - ttW;
                if (ttX < -0.98f) ttX = -0.98f;
                _text!.DrawQuad(ttX, ttY, ttW, ttH, 0.08f, 0.08f, 0.12f, 0.92f);
                _text.DrawText(tooltipName, ttX + 0.006f, ttY + ttScale * 0.4f, ttScale, 1f, 1f, 1f);
            }
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    private const float OpenStorageTopY = 0.6f;

    private unsafe void RenderPlayerPanel(Storage storage, float slotW, float slotH, float gap, bool drawBackground, Storage? dragStorage = null, System.Collections.Generic.Dictionary<int, int>? dragPreview = null, BlockId dragBlock = BlockId.Air, ItemId dragItem = ItemId.None)
    {
        float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
        float gridX = -gridWidth / 2f;
        float gridY = -0.448f;

        if (drawBackground)
        {
            float pad = 0.01f;
            float bgLeft = gridX - pad;
            float bgTop = gridY + slotH + pad;
            float bgRight = gridX + gridWidth + pad;
            float bgBottom = gridY - (Inventory.GridRows - 1) * (slotH + gap) - pad;
            _text!.DrawQuad(bgLeft, bgBottom, bgRight - bgLeft, bgTop - bgBottom,
                0.15f, 0.15f, 0.2f, 0.85f);
        }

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

                _text!.DrawQuad(x, y, slotW, slotH, bgR, bgG, bgB, 0.9f);
                _text!.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f,
                    bgR + 0.06f, bgG + 0.06f, bgB + 0.06f, 0.85f);

                if (storage.HasBlock(slot))
                {
                    float blockCX = x + slotW * 0.5f;
                    float blockCY = y + slotH * 0.5f;
                    RenderInventoryBlock(blockCX, blockCY, slotW, storage.GetBlock(slot));

                    int count = storage.GetCount(slot);
                    if (count > 1)
                    {
                        string countText = count.ToString();
                        float countScale = 0.006f;
                        float tw = countText.Length * countScale * 4f;
                        _text.DrawText(countText, x + slotW - tw - 0.003f, y + slotH * 0.35f, countScale, 1f, 1f, 1f);
                    }
                }
                else if (storage.HasItem(slot))
                {
                    var itemData = ItemRegistry.Get(storage.GetItem(slot));
                    string name = itemData.Name;
                    float nameScale = 0.005f;
                    _text.DrawText(name,
                        x + slotW * 0.5f - TextHelper.MeasureWidth(name, nameScale) / 2f,
                        y + slotH * 0.5f - nameScale * 2f,
                        nameScale, 0.9f, 0.8f, 0.3f);

                    int count = storage.GetCount(slot);
                    if (count > 1)
                    {
                        string countText = count.ToString();
                        float countScale = 0.006f;
                        float tw = countText.Length * countScale * 4f;
                        _text.DrawText(countText, x + slotW - tw - 0.003f, y + slotH * 0.35f, countScale, 1f, 1f, 1f);
                    }
                }

                if (dragStorage == storage && dragPreview != null && dragPreview.TryGetValue(slot, out int ghostCount))
                {
                    RenderDragGhost(storage, slot, x, y, slotW, slotH, dragBlock, dragItem, ghostCount);
                }
            }
        }
    }

    private unsafe void RenderStoragePanel(Storage storage, float slotW, float slotH, float gap, float startY, Storage? dragStorage = null, System.Collections.Generic.Dictionary<int, int>? dragPreview = null, BlockId dragBlock = BlockId.Air, ItemId dragItem = ItemId.None)
    {
        float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
        float gridX = -gridWidth / 2f;

        float pad = 0.02f;
        float bgLeft = gridX - pad;
        float bgRight = gridX + gridWidth + pad;
        float bgTop = startY + slotH + pad;
        float bgBottom = startY - (storage.Rows - 1) * (slotH + gap) - pad;
        _text!.DrawQuad(bgLeft, bgBottom, bgRight - bgLeft, bgTop - bgBottom,
            0.15f, 0.15f, 0.2f, 0.85f);

        for (int row = 0; row < storage.Rows; row++)
        {
            for (int col = 0; col < Inventory.GridCols; col++)
            {
                int slot = (storage.Rows - 1 - row) * Inventory.GridCols + col;
                float x = gridX + col * (slotW + gap);
                float y = startY - row * (slotH + gap);

                float bgR = 0.22f, bgG = 0.22f, bgB = 0.28f;
                if (storage.Kind == StorageKind.Chest)
                {
                    bgR = 0.3f; bgG = 0.22f; bgB = 0.15f;
                }

                _text!.DrawQuad(x, y, slotW, slotH, bgR, bgG, bgB, 0.9f);
                _text!.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f,
                    bgR + 0.06f, bgG + 0.06f, bgB + 0.06f, 0.85f);

                if (storage.HasBlock(slot))
                {
                    float blockCX = x + slotW * 0.5f;
                    float blockCY = y + slotH * 0.5f;
                    RenderInventoryBlock(blockCX, blockCY, slotW, storage.GetBlock(slot));
                }
                else if (storage.HasItem(slot))
                {
                    var itemData = ItemRegistry.Get(storage.GetItem(slot));
                    string name = itemData.Name;
                    float nameScale = 0.005f;
                    _text.DrawText(name,
                        x + slotW * 0.5f - TextHelper.MeasureWidth(name, nameScale) / 2f,
                        y + slotH * 0.5f - nameScale * 2f,
                        nameScale, 0.9f, 0.8f, 0.3f);
                }

                int count = storage.GetCount(slot);
                if (count > 1)
                {
                    string countText = count.ToString();
                    float countScale = 0.006f;
                    float tw = countText.Length * countScale * 4f;
                    _text.DrawText(countText, x + slotW - tw - 0.003f, y + slotH * 0.35f, countScale, 1f, 1f, 1f);
                }

                if (dragStorage == storage && dragPreview != null && dragPreview.TryGetValue(slot, out int ghostCount))
                {
                    RenderDragGhost(storage, slot, x, y, slotW, slotH, dragBlock, dragItem, ghostCount);
                }
            }
        }
    }

    private unsafe void RenderCreativePanel(Storage storage, float time, float slotW, float slotH, float gap, int scrollOffset)
    {
        float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
        float gridX = -gridWidth / 2f;
        float startY = OpenStorageTopY + scrollOffset * (slotH + gap);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        float playerGridY = -0.448f;

        float pad = 0.02f;
        float bgLeft = gridX - pad;
        float bgRight = gridX + gridWidth + pad;
        float bgTop = startY + slotH + pad;
        float bgBottom = playerGridY - (Inventory.GridRows - 1) * (slotH + gap) - pad;
        _text!.DrawQuad(bgLeft, bgBottom, bgRight - bgLeft, bgTop - bgBottom,
            0.15f, 0.15f, 0.2f, 0.85f);

        for (int i = 0; i < storage.Size; i++)
        {
            if (!storage.HasContent(i)) continue;

            int col = i % Inventory.GridCols;
            int row = i / Inventory.GridCols;

            float x = gridX + col * (slotW + gap);
            float y = startY - row * (slotH + gap);

            if (y < -1.1f || y > 0.9f) continue;

            float bgR = 0.22f, bgG = 0.22f, bgB = 0.28f;
            if (storage.IsItem(i))
            {
                bgR = 0.28f; bgG = 0.22f; bgB = 0.18f;
            }
            _text!.DrawQuad(x, y, slotW, slotH, bgR, bgG, bgB, 0.9f);
            _text!.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f,
                bgR + 0.06f, bgG + 0.06f, bgB + 0.06f, 0.85f);

            float blockCX = x + slotW * 0.5f;
            float blockCY = y + slotH * 0.5f;

            if (storage.IsItem(i))
            {
                var itemData = ItemRegistry.Get(storage.GetItem(i));
                string name = itemData.Name;
                float nameScale = 0.005f;
                _text.DrawText(name,
                    blockCX - TextHelper.MeasureWidth(name, nameScale) / 2f,
                    blockCY - nameScale * 2f,
                    nameScale, 0.9f, 0.8f, 0.3f);
            }
            else
            {
                RenderInventoryBlock(blockCX, blockCY, slotW, storage.GetBlock(i));
            }
        }
    }

    /// <summary>
    /// Draw a "ghost" preview of the item that a left-drag will drop into the given
    /// slot: a translucent highlight, a faded item icon (block or name) and the total
    /// resulting count. This gives live feedback of the even distribution while the
    /// player is still holding the mouse button down.
    /// </summary>
    private unsafe void RenderDragGhost(Storage storage, int slot, float x, float y, float slotW, float slotH, BlockId block, ItemId item, int ghostCount)
    {
        // No items will land in this slot (not enough to go around): mark it red and
        // leave its existing contents visible. No count, no ghost icon.
        if (ghostCount <= 0)
        {
            _text!.DrawQuad(x, y, slotW, slotH, 0.95f, 0.3f, 0.3f, 0.28f);
            return;
        }

        // Clear the slot's existing contents so the ghost preview is unambiguous.
        _text!.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f, 0.28f, 0.28f, 0.34f, 0.9f);

        // Highlight the target slot (green = will receive items).
        _text.DrawQuad(x, y, slotW, slotH, 0.35f, 0.95f, 0.45f, 0.22f);

        float cx = x + slotW * 0.5f;
        float cy = y + slotH * 0.5f;

        if (item != ItemId.None)
        {
            var itemData = ItemRegistry.Get(item);
            string name = itemData.Name;
            float nameScale = 0.005f;
            _text.DrawText(name,
                cx - TextHelper.MeasureWidth(name, nameScale) / 2f,
                cy - nameScale * 2f,
                nameScale, 0.8f, 0.95f, 0.7f);
        }
        else
        {
            RenderInventoryBlock(cx, cy, slotW, block, 0.5f);
        }

        int existing = storage.HasContent(slot)
            && storage.GetBlock(slot) == block
            && storage.GetItem(slot) == item
            ? storage.GetCount(slot) : 0;
        int total = existing + ghostCount;

        if (total > 0)
        {
            string countText = total.ToString();
            float countScale = 0.006f;
            float tw = countText.Length * countScale * 4f;
            _text.DrawText(countText, x + slotW - tw - 0.003f, y + slotH * 0.35f, countScale, 0.5f, 1f, 0.6f);
        }
    }

    private unsafe void RenderInventoryBlock(float centerX, float centerY, float slotSize, BlockId blockId, float alpha = 1f)
    {
        var data = BlockRegistry.Get(blockId);

        _gl.Disable(EnableCap.CullFace);

        _gl.UseProgram(_blockProgram);
        _gl.BindVertexArray(_blockVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _blockVbo);

        _gl.Uniform1(_blockAlphaLoc, alpha);

        _atlas?.Bind(TextureUnit.Texture0);

        int atlasCols = _atlas!.Columns;
        int atlasRows = _atlas!.Rows;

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

        _gl.Uniform1(_blockAlphaLoc, 1f);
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

        if (_sceneFbo != 0) _gl.DeleteFramebuffer(_sceneFbo);
        if (_sceneColor != 0) _gl.DeleteTexture(_sceneColor);
        if (_sceneDepth != 0) _gl.DeleteTexture(_sceneDepth);
        _gl.DeleteVertexArray(_blurVao);
        _gl.DeleteProgram(_blurProgram);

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

        _gl.DeleteVertexArray(_fallingVao);
        _gl.DeleteBuffer(_fallingVbo);

        _gl.DeleteVertexArray(_itemVao);
        _gl.DeleteBuffer(_itemVbo);

        _gl.DeleteVertexArray(_afterimageVao);
        _gl.DeleteBuffer(_afterimageVbo);
        _gl.DeleteProgram(_afterimageProgram);

        _atlas?.Dispose();
    }

    public unsafe void RenderChat(IReadOnlyList<ChatMessage> messages, bool open, string input, float currentTime, string[] suggestions = null, int selectedIndex = 0)
    {
        if (!open && (messages == null || messages.Count == 0))
            return;

        // When closed, only show messages sent within the last few seconds.
        if (!open)
        {
            float last = messages[messages.Count - 1].Time;
            if (currentTime - last >= 10f)
                return;
        }

        suggestions ??= Array.Empty<string>();
        int sugCount = suggestions.Length;

        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        float px = 0.006f;
        float lineH = 6f * px;
        float lineGap = 2.5f * px;
        float x = -0.97f;
        float baseY = -0.66f;

        const int maxLines = 12;
        int count = System.Math.Min(messages.Count, maxLines);
        var visible = new List<(string Text, Vector3 Color)>();
        for (int i = messages.Count - count; i < messages.Count; i++)
            visible.Add((messages[i].Text, messages[i].Color));

        int totalLines = visible.Count + sugCount + (open ? 1 : 0);
        if (totalLines == 0)
        {
            _gl.BindVertexArray(0);
            _gl.Disable(EnableCap.Blend);
            _gl.Enable(EnableCap.DepthTest);
            return;
        }

        float panelX = -0.98f;
        float panelW = 1.62f;
        float inputGap = (lineH + lineGap);
        float panelH = totalLines * (lineH + lineGap) + 0.02f + inputGap;
        float panelBottom = baseY - lineH - 0.01f;
        _text!.DrawQuad(panelX, panelBottom, panelW, panelH, 0f, 0f, 0f, 0.5f);

        for (int k = 0; k < visible.Count; k++)
        {
            var entry = visible[visible.Count - 1 - k];
            float y = baseY + (sugCount + 1 + k) * (lineH + lineGap);
            _text.DrawText(entry.Text, x, y, px, entry.Color.X, entry.Color.Y, entry.Color.Z);
        }

        if (open)
        {
            bool blink = (int)(currentTime * 2f) % 2 == 0;
            string caret = blink ? "_" : " ";
            _text.DrawText("> " + input + caret, x, baseY, px, 1f, 1f, 1f);
        }

        // Command suggestion menu (Minecraft-style), shown above the input line,
        // positioned over the insertion point (end of the typed text).
        // The box is sized to exactly wrap the text rows so alignment is automatic.
        if (sugCount > 0)
        {
            float rowH = lineH + lineGap;
            float caretX = x + TextHelper.MeasureWidth("> " + input, px);
            float maxLabelW = 0f;
            string[] disp = new string[sugCount];
            for (int s = 0; s < sugCount; s++)
            {
                string name = suggestions[s];
                if (name.StartsWith("/")) name = name.Substring(1);
                disp[s] = name;
                maxLabelW = System.Math.Max(maxLabelW, TextHelper.MeasureWidth(name, px));
            }
            float sugW = System.Math.Min(maxLabelW + 0.02f, 0.6f);
            float sugX = System.Math.Min(caretX, 0.64f - sugW);
            if (sugX < -0.97f) sugX = -0.97f;

            float bottomAnchor = baseY + inputGap + lineH * 0.5f;
            float[] anchorY = new float[sugCount];
            for (int s = 0; s < sugCount; s++)
                anchorY[s] = bottomAnchor + (sugCount - 1 - s) * rowH;

            float padY = 0.006f;
            float boxTop = anchorY[0] + padY;
            float boxBottom = anchorY[sugCount - 1] - lineH - padY;
            float sugH = boxTop - boxBottom;

            _text!.DrawQuad(sugX, boxBottom, sugW, sugH, 0.05f, 0.1f, 0.18f, 0.85f);
            for (int s = 0; s < sugCount; s++)
            {
                bool selected = s == selectedIndex;
                Vector3 col = selected ? new Vector3(1f, 1f, 0.6f) : new Vector3(0.7f, 0.85f, 1f);
                _text.DrawText(disp[s], sugX + 0.01f, anchorY[s], px, col.X, col.Y, col.Z);
            }
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    public unsafe void RenderFps(int fps, Vector3 playerPos, int chunkCount, float dayTime, float speed)
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        float px = 0.010f;
        float lineH = 7 * px;
        float lineGap = 3 * px;
        float padX = 4 * px;
        float padY = 1 * px;

        int hours = (int)dayTime;
        int minutes = (int)((dayTime - hours) * 60f);
        string timeText = $"TIME {hours:D2}:{minutes:D2}";
        string fpsText = $"FPS {fps}";
        string posText = $"XYZ {playerPos.X:F1}  {playerPos.Y:F1}  {playerPos.Z:F1}";
        string chunkText = $"Chunks {chunkCount}";
        string speedText = $"Speed {speed:F1}";
        string[] lines = [fpsText, posText, speedText, chunkText, timeText];

        float maxW = 0f;
        foreach (var l in lines)
        {
            float w = TextHelper.MeasureWidth(l, px);
            if (w > maxW) maxW = w;
        }

        float panelW = maxW + padX * 2;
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

            if (line == 0)
            {
                _text.DrawText("FPS", x, y, px, 0.3f, 1f, 0.3f);
                float labelW = TextHelper.MeasureWidth("FPS", px);
                _text.DrawText(fpsText.Substring(3), x + labelW, y, px, 1f, 1f, 1f);
            }
            else if (line == 4)
            {
                _text.DrawText("TIME", x, y, px, 1f, 0.9f, 0.3f);
                float labelW = TextHelper.MeasureWidth("TIME", px);
                _text.DrawText(timeText.Substring(4), x + labelW, y, px, 1f, 1f, 1f);
            }
            else if (line == 2)
            {
                _text.DrawText("Speed", x, y, px, 1f, 0.6f, 0.2f);
                float labelW = TextHelper.MeasureWidth("Speed", px);
                _text.DrawText($": {speed:F1}", x + labelW, y, px, 1f, 1f, 1f);
            }
            else if (line == 2)
            {
                _text.DrawText("Speed", x, y, px, 1f, 0.6f, 0.2f);
                float labelW = TextHelper.MeasureWidth("Speed", px);
                _text.DrawText($": {speed:F1}", x + labelW, y, px, 1f, 1f, 1f);
            }
            else
            {
                _text.DrawText(lines[line], x, y, px, 1f, 1f, 1f);
            }
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }
}
