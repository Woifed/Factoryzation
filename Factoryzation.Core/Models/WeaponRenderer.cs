using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Silk.NET.OpenGL;
using Factoryzation.Core.Items;
using StbImageSharp;

namespace Factoryzation.Core.Models;

public sealed class WeaponRenderer : IDisposable
{
    private GL _gl = null!;
    private uint _shaderProgram;
    private int _viewLoc;
    private int _projLoc;
    private int _modelLoc;
    private int _textureLoc;

    private readonly Dictionary<ItemId, BbModelData> _models = new();
    private readonly Dictionary<ItemId, BbModelMesh> _meshes = new();
    private readonly Dictionary<ItemId, BbAnimationPlayer> _animPlayers = new();
    private readonly Dictionary<ItemId, uint> _textures = new();
    private readonly Dictionary<ItemId, (uint Vao, uint Vbo, uint Ibo, int IndexCount)> _gpuBuffers = new();
    private readonly Dictionary<ItemId, ModelOffset> _offsets = new();
    private readonly Dictionary<ItemId, BbVertex[]> _animatedVertices = new();

    private float _idleTime;
    private ItemId _currentItemId;
    private bool _isShooting;
    private float _shootTimer;
    private bool _isReloading;
    private float _reloadTimer;

    private const float IdleBobSpeed = 1.5f;
    private const float IdleBobAmount = 0.003f;
    private const float ShootAnimDuration = 0.1f;
    private const float ReloadAnimDuration = 2.5f;

    public void Initialize(GL gl)
    {
        _gl = gl;
        _shaderProgram = CompileProgram("Shaders/item.vert", "Shaders/item.frag");
        _viewLoc = _gl.GetUniformLocation(_shaderProgram, "uView");
        _projLoc = _gl.GetUniformLocation(_shaderProgram, "uProjection");
        _modelLoc = _gl.GetUniformLocation(_shaderProgram, "uModel");
        _textureLoc = _gl.GetUniformLocation(_shaderProgram, "uTexture");
    }

    public void LoadWeapon(ItemId itemId, string modelPath, int rootGroupIndex = 0)
    {
        if (_models.ContainsKey(itemId)) return;

        var model = BbModelLoader.Load(modelPath, rootGroupIndex);
        _models[itemId] = model;

        var mesh = new BbModelMesh();
        mesh.Build(model);
        _meshes[itemId] = mesh;

        var animPlayer = new BbAnimationPlayer(model);
        _animPlayers[itemId] = animPlayer;

        if (model.Animations.Count > 0)
        {
            string idleAnim = FindIdleAnimation(model);
            if (idleAnim != null)
                animPlayer.Play(idleAnim);
        }

        uint tex = LoadTextureFromData(model.TextureData);
        _textures[itemId] = tex;

        _animatedVertices[itemId] = new BbVertex[mesh.VertexCount];

        UploadMesh(itemId, mesh);
    }

    private static string? FindIdleAnimation(BbModelData model)
    {
        foreach (var name in model.Animations.Keys)
        {
            if (name.Contains("idle") && !name.Contains("shoot") && !name.Contains("reload"))
                return name;
        }
        foreach (var name in model.Animations.Keys)
            return name;
        return null;
    }

    private static string? FindAnimation(BbModelData model, string keyword)
    {
        foreach (var name in model.Animations.Keys)
        {
            if (name.Contains(keyword))
                return name;
        }
        return null;
    }

    public void SetWeaponOffset(ItemId itemId, ModelOffset offset)
    {
        _offsets[itemId] = offset;
    }

    public ModelOffset GetWeaponOffset(ItemId itemId)
    {
        return _offsets.TryGetValue(itemId, out var offset) ? offset : ModelOffset.Identity;
    }

    public void SetCurrentWeapon(ItemId itemId)
    {
        if (_currentItemId == itemId) return;

        if (_currentItemId != ItemId.None && _animPlayers.TryGetValue(_currentItemId, out var oldPlayer))
            oldPlayer.Stop();

        _currentItemId = itemId;

        if (itemId != ItemId.None && _animPlayers.TryGetValue(itemId, out var player))
        {
            if (_models.TryGetValue(itemId, out var model) && model.Animations.Count > 0)
            {
                string? idle = FindIdleAnimation(model);
                if (idle != null)
                    player.Play(idle);
            }
        }
    }

    public void TriggerShoot()
    {
        _isShooting = true;
        _shootTimer = ShootAnimDuration;

        if (_currentItemId != ItemId.None && _animPlayers.TryGetValue(_currentItemId, out var player)
            && _models.TryGetValue(_currentItemId, out var model))
        {
            string? shoot = FindAnimation(model, "shoot");
            if (shoot != null)
                player.Play(shoot);
        }
    }

    public void TriggerReload()
    {
        if (_isReloading) return;
        _isReloading = true;
        _reloadTimer = ReloadAnimDuration;

        if (_currentItemId != ItemId.None && _animPlayers.TryGetValue(_currentItemId, out var player)
            && _models.TryGetValue(_currentItemId, out var model))
        {
            string? reload = FindAnimation(model, "reload");
            if (reload != null)
                player.Play(reload);
        }
    }

    public void Update(float deltaTime)
    {
        _idleTime += deltaTime;

        if (_isShooting)
        {
            _shootTimer -= deltaTime;
            if (_shootTimer <= 0)
            {
                _isShooting = false;
                ReturnToIdle();
            }
        }

        if (_isReloading)
        {
            _reloadTimer -= deltaTime;
            if (_reloadTimer <= 0)
            {
                _isReloading = false;
                ReturnToIdle();
            }
        }

        if (_currentItemId != ItemId.None && _animPlayers.TryGetValue(_currentItemId, out var animPlayer))
            animPlayer.Update(deltaTime);
    }

    private void ReturnToIdle()
    {
        if (_currentItemId != ItemId.None && _animPlayers.TryGetValue(_currentItemId, out var player)
            && _models.TryGetValue(_currentItemId, out var model))
        {
            if (model.Animations.Count > 0)
            {
                string? idle = FindIdleAnimation(model);
                if (idle != null)
                    player.Play(idle);
            }
        }
    }

    public unsafe void Render(Matrix4x4 view, Matrix4x4 projection)
    {
        if (_currentItemId == ItemId.None) return;
        if (!_gpuBuffers.TryGetValue(_currentItemId, out var buffers)) return;
        if (!_textures.TryGetValue(_currentItemId, out var tex)) return;
        if (!_meshes.TryGetValue(_currentItemId, out var mesh)) return;
        if (!_animPlayers.TryGetValue(_currentItemId, out var animPlayer)) return;
        if (!_animatedVertices.TryGetValue(_currentItemId, out var animatedVerts)) return;

        animPlayer.ApplyBoneTransforms(mesh, animatedVerts.AsSpan());

        float bobX = MathF.Sin(_idleTime * IdleBobSpeed) * IdleBobAmount;
        float bobY = MathF.Abs(MathF.Cos(_idleTime * IdleBobSpeed * 0.7f)) * IdleBobAmount;

        ModelOffset weaponOffset = GetWeaponOffset(_currentItemId);
        Vector3 finalPosition = weaponOffset.Position + new Vector3(bobX, bobY, 0f);

        Matrix4x4 translation = Matrix4x4.CreateTranslation(finalPosition);
        Matrix4x4 rotationX = Matrix4x4.CreateRotationX(BbMathHelper.DegreesToRadians(weaponOffset.Rotation.X));
        Matrix4x4 rotationY = Matrix4x4.CreateRotationY(BbMathHelper.DegreesToRadians(weaponOffset.Rotation.Y));
        Matrix4x4 rotationZ = Matrix4x4.CreateRotationZ(BbMathHelper.DegreesToRadians(weaponOffset.Rotation.Z));
        Matrix4x4 scale = Matrix4x4.CreateScale(weaponOffset.Scale);

        Matrix4x4 model = scale * rotationX * rotationY * rotationZ * translation;

        Matrix4x4 viewNoTranslation = view;
        viewNoTranslation.M14 = 0;
        viewNoTranslation.M24 = 0;
        viewNoTranslation.M34 = 0;
        viewNoTranslation.M41 = 0;
        viewNoTranslation.M42 = 0;
        viewNoTranslation.M43 = 0;
        viewNoTranslation.M44 = 1;

        _gl.Disable(EnableCap.CullFace);
        _gl.Enable(EnableCap.DepthTest);

        _gl.UseProgram(_shaderProgram);
        _gl.UniformMatrix4(_viewLoc, 1, false, (float*)&viewNoTranslation);
        _gl.UniformMatrix4(_projLoc, 1, false, (float*)&projection);
        _gl.UniformMatrix4(_modelLoc, 1, false, (float*)&model);

        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, tex);
        _gl.Uniform1(_textureLoc, 0);

        _gl.BindVertexArray(buffers.Vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, buffers.Vbo);

        fixed (BbVertex* ptr = animatedVerts)
        {
            _gl.BufferSubData(BufferTargetARB.ArrayBuffer, 0, (nuint)(mesh.VertexCount * BbVertex.Stride), ptr);
        }

        _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, buffers.Ibo);

        uint stride = BbVertex.Stride;
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)12);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, stride, (void*)24);
        _gl.EnableVertexAttribArray(2);

        _gl.DrawElements(PrimitiveType.Triangles, (uint)buffers.IndexCount, DrawElementsType.UnsignedInt, (void*)0);

        _gl.BindVertexArray(0);
        _gl.Enable(EnableCap.CullFace);
        _gl.Enable(EnableCap.DepthTest);
    }

    private unsafe void UploadMesh(ItemId itemId, BbModelMesh mesh)
    {
        uint vao = _gl.GenVertexArray();
        _gl.BindVertexArray(vao);

        uint vbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
        fixed (BbVertex* ptr = mesh.Vertices)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(mesh.VertexCount * BbVertex.Stride), ptr, BufferUsageARB.StreamDraw);
        }

        uint ibo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, ibo);
        fixed (uint* ptr = mesh.Indices)
        {
            _gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(mesh.IndexCount * sizeof(uint)), ptr, BufferUsageARB.StaticDraw);
        }

        _gl.BindVertexArray(0);

        _gpuBuffers[itemId] = (vao, vbo, ibo, mesh.IndexCount);
    }

    private unsafe uint LoadTextureFromData(byte[]? pngData)
    {
        if (pngData == null || pngData.Length == 0)
        {
            return CreateFallbackTexture();
        }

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
        {
            _gl.DeleteTexture(tex);
        }
        _textures.Clear();

        _gl.DeleteProgram(_shaderProgram);

        foreach (var mesh in _meshes.Values)
            mesh.Dispose();
        _meshes.Clear();
    }
}
