using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Silk.NET.OpenGL;
using Factoryzation.Common.Items;
using Factoryzation.Client;
using Factoryzation.Common;
using Factoryzation.Common.World;
using Factoryzation.Engine;
using Factoryzation.Game.Content;
using Factoryzation.Common.Ecs;
using Factoryzation.Game.Ecs;
using StbImageSharp;

namespace Factoryzation.Client.Models;

public sealed class WeaponRenderer : IDisposable
{
    private GL _gl = null!;
    private uint _shaderProgram;
    private int _viewLoc;
    private int _projLoc;
    private int _modelLoc;
    private int _textureLoc;

    private readonly ResourceLocator _locator;
    private readonly ModelCache _modelCache;

    private readonly Dictionary<ItemId, BbModelData> _models = new();
    private readonly Dictionary<ItemId, BbMeshBuilder> _meshes = new();
    private readonly Dictionary<ItemId, BbSkeletalAnimator> _animators = new();
    private readonly Dictionary<ItemId, BbAnimationPlayer> _animPlayers = new();
    private readonly Dictionary<ItemId, uint> _textures = new();
    private readonly Dictionary<ItemId, (uint Vao, uint Vbo, uint Ibo, int IndexCount)> _gpuBuffers = new();
    private readonly Dictionary<ItemId, ModelOffset> _offsets = new();

    private ItemId _currentItemId;
    private ItemId _targetItemId;
    private bool _isShooting;
    private float _shootTimer;
    private bool _isReloading;
    private float _reloadTimer;
    private bool _pendingReload;
    private bool _isTaking;
    private float _takeTimer;
    private bool _isHiding;
    private float _hideTimer;
    private bool _idleEnabled = true;

    private bool _isInspecting;
    private float _inspectTimer;
    private bool _isAiming;

    private float _camYaw;
    private float _camPitch;

    public bool WireframeMode { get; set; }
    private float _prevYaw;
    private float _prevPitch;
    private bool _hasPrevCam;
    private Vector3 _swayPos;
    private Vector3 _swayRot;

    private const float SwayPosGain = 0.00008f;
    private const float SwayRotGain = 0.010f;
    private const float SwayMaxPos = 0.05f;
    private const float SwayMaxRot = 6f;
    private const float SwaySmoothing = 10f;

    private const float ShootAnimDuration = 0.1f;
    private const float ReloadAnimDuration = 2.5f;

    public WeaponRenderer(ResourceLocator locator)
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
    }

    public void LoadWeapon(ItemId itemId, string modelPath, int rootGroupIndex = -1)
    {
        if (_models.ContainsKey(itemId)) return;

        var model = _modelCache.GetOrLoad(modelPath, rootGroupIndex);
        _models[itemId] = model;

        var mesh = new BbMeshBuilder();
        mesh.Build(model);
        _meshes[itemId] = mesh;

        var animator = new BbSkeletalAnimator();
        animator.Initialize(mesh, model);
        _animators[itemId] = animator;

        var animPlayer = new BbAnimationPlayer(model);
        _animPlayers[itemId] = animPlayer;

        uint tex = LoadTextureFromData(model.TextureData);
        _textures[itemId] = tex;

        UploadMesh(itemId, mesh);
    }

    public void SetWeaponOffset(ItemId itemId, ModelOffset offset)
    {
        _offsets[itemId] = offset;
    }

    public void SetCameraRotation(float yaw, float pitch)
    {
        _camYaw = yaw;
        _camPitch = pitch;
    }

    private void UpdateSway(float dt)
    {
        if (dt <= 0f) return;

        if (!_hasPrevCam)
        {
            _prevYaw = _camYaw;
            _prevPitch = _camPitch;
            _hasPrevCam = true;
        }

        float velYaw = (_camYaw - _prevYaw) / dt;
        float velPitch = (_camPitch - _prevPitch) / dt;
        _prevYaw = _camYaw;
        _prevPitch = _camPitch;

        Vector3 targetPos = new Vector3(
            System.Math.Clamp(-velYaw * SwayPosGain, -SwayMaxPos, SwayMaxPos),
            System.Math.Clamp(velPitch * SwayPosGain, -SwayMaxPos, SwayMaxPos),
            0f);

        Vector3 targetRot = new Vector3(
            System.Math.Clamp(velPitch * SwayRotGain, -SwayMaxRot, SwayMaxRot),
            System.Math.Clamp(-velYaw * SwayRotGain, -SwayMaxRot, SwayMaxRot),
            System.Math.Clamp(-velYaw * SwayRotGain * 0.5f, -SwayMaxRot, SwayMaxRot));

        float t = 1f - MathF.Exp(-dt * SwaySmoothing);
        _swayPos = Vector3.Lerp(_swayPos, targetPos, t);
        _swayRot = Vector3.Lerp(_swayRot, targetRot, t);
    }

    public ModelOffset GetWeaponOffset(ItemId itemId)
    {
        return _offsets.TryGetValue(itemId, out var offset) ? offset : ModelOffset.Identity;
    }

    public void SetCurrentWeapon(ItemId itemId)
    {
        if (_targetItemId == itemId) return;
        _targetItemId = itemId;

        if (_isHiding) return;

        if (_currentItemId != ItemId.None && _currentItemId != itemId)
        {
            BeginHide();
        }
        else
        {
            EquipWeapon(itemId);
        }
    }

    private void BeginHide()
    {
        if (_animPlayers.TryGetValue(_currentItemId, out var player)
            && _models.TryGetValue(_currentItemId, out var model))
        {
            string? hide = FindAnimation(model, "hide");
            if (hide != null)
            {
                player.Play(hide);
                _isHiding = true;
                _isTaking = false;
                _hideTimer = player.GetAnimationLength(hide);
                if (_hideTimer <= 0f) _hideTimer = 0.01f;
                return;
            }
        }

        CompleteHide();
    }

    private void CompleteHide()
    {
        _isHiding = false;

        if (_currentItemId != ItemId.None && _animPlayers.TryGetValue(_currentItemId, out var oldPlayer))
            oldPlayer.Stop();

        if (_targetItemId != ItemId.None)
            EquipWeapon(_targetItemId);
        else
            _currentItemId = ItemId.None;
    }

    private void EquipWeapon(ItemId itemId)
    {
        _currentItemId = itemId;
        _isHiding = false;
        _isTaking = false;
        _isInspecting = false;
        _isAiming = false;
        _isReloading = false;
        _pendingReload = false;

        if (itemId == ItemId.None) return;
        if (!_animPlayers.TryGetValue(itemId, out var player)) return;
        if (!_models.TryGetValue(itemId, out var model) || model.Animations.Count == 0) return;

        string? take = FindAnimation(model, "take");
        if (take != null)
        {
            player.Play(take);
            _isTaking = true;
            _takeTimer = player.GetAnimationLength(take);
            if (_takeTimer <= 0f) _takeTimer = 0.01f;
        }
        else if (_idleEnabled)
        {
            string? idle = FindIdleAnimation(model);
            if (idle != null)
                player.Play(idle);
        }
    }

    public void TriggerShoot()
    {
        _isShooting = true;
        _shootTimer = ShootAnimDuration;

        if (_currentItemId != ItemId.None && _animPlayers.TryGetValue(_currentItemId, out var player)
            && _models.TryGetValue(_currentItemId, out var model))
        {
            bool aiming = CameraSyncSystem.AimActive;
            string? shoot = aiming ? FindAnimation(model, "aim_shoot") : FindAnimation(model, "shoot");
            if (shoot == null && aiming)
                shoot = FindAnimation(model, "shoot");
            if (shoot != null)
                player.Play(shoot);
        }
    }

    public void ToggleIdle()
    {
        _idleEnabled = !_idleEnabled;

        if (_currentItemId == ItemId.None) return;
        if (!_animPlayers.TryGetValue(_currentItemId, out var player)) return;
        if (!_models.TryGetValue(_currentItemId, out var model)) return;

        if (_idleEnabled)
        {
            if (model.Animations.Count > 0)
            {
                string? idle = FindIdleAnimation(model);
                if (idle != null)
                    player.Play(idle);
            }
        }
        else
        {
            player.Stop();
        }
    }

    public void TriggerReload()
    {
        if (_isReloading || _pendingReload) return;
        _isReloading = true;
        _reloadTimer = ReloadAnimDuration;

        if (_isShooting)
        {
            _pendingReload = true;
            return;
        }

        PlayReloadAnimation();
    }

    private void PlayReloadAnimation()
    {
        _reloadTimer = ReloadAnimDuration;

        if (_currentItemId != ItemId.None && _animPlayers.TryGetValue(_currentItemId, out var player)
            && _models.TryGetValue(_currentItemId, out var model))
        {
            string? reload = FindAnimation(model, "reload");
            if (reload != null)
                player.Play(reload);
        }
    }

    public bool IsAiming => _isAiming;

    public void TriggerAim(bool aiming)
    {
        bool aim = CameraSyncSystem.AimActive;
        if (_isAiming == aim) return;
        _isAiming = aim;

        if (_currentItemId == ItemId.None) return;
        if (!_animPlayers.TryGetValue(_currentItemId, out var player)) return;
        if (!_models.TryGetValue(_currentItemId, out var model)) return;

        if (aim)
        {
            string? a = FindAnimation(model, "aim");
            if (a != null)
                player.Play(a);
        }
        else if (!_isShooting && !_isReloading && !_isInspecting && !_isTaking && !_isHiding)
        {
            PlayRest(model, player);
        }
    }

    public void TriggerInspect()
    {
        if (_isInspecting || _isReloading || _isTaking || _isHiding) return;

        if (_currentItemId != ItemId.None && _animPlayers.TryGetValue(_currentItemId, out var player)
            && _models.TryGetValue(_currentItemId, out var model))
        {
            string? inspect = FindAnimation(model, "inspect");
            if (inspect == null) return;

            player.Play(inspect);
            _isInspecting = true;
            _inspectTimer = player.GetAnimationLength(inspect);
            if (_inspectTimer <= 0f) _inspectTimer = 2f;
        }
    }

    public void Update(float deltaTime)
    {
        UpdateSway(deltaTime);

        if (_isHiding)
        {
            _hideTimer -= deltaTime;
            if (_hideTimer <= 0)
                CompleteHide();
        }
        else if (_isTaking)
        {
            _takeTimer -= deltaTime;
            if (_takeTimer <= 0)
            {
                _isTaking = false;
                ReturnToIdle();
            }
        }

        if (_isShooting)
        {
            _shootTimer -= deltaTime;
            if (_shootTimer <= 0)
            {
                _isShooting = false;
                if (_pendingReload)
                {
                    _pendingReload = false;
                    PlayReloadAnimation();
                }
                else
                {
                    ReturnToIdle();
                }
            }
        }

        if (_isReloading)
        {
            _reloadTimer -= deltaTime;
            if (_reloadTimer <= 0)
            {
                _isReloading = false;
                _pendingReload = false;
                ReturnToIdle();
            }
        }

        if (_isInspecting)
        {
            _inspectTimer -= deltaTime;
            if (_inspectTimer <= 0)
            {
                _isInspecting = false;
                ReturnToIdle();
            }
        }

        if (_currentItemId != ItemId.None && _animPlayers.TryGetValue(_currentItemId, out var animPlayer))
        {
            animPlayer.Update(deltaTime);
            ApplyAndUploadAnimation(_currentItemId, animPlayer);
        }
    }

    private unsafe void ApplyAndUploadAnimation(ItemId itemId, BbAnimationPlayer animPlayer)
    {
        if (!_animators.TryGetValue(itemId, out var animator)) return;
        if (!_gpuBuffers.TryGetValue(itemId, out var buffers)) return;

        var animatedVertices = animator.ApplyAnimation(animPlayer);
        if (animatedVertices.Length == 0) return;

        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, buffers.Vbo);
        fixed (BbVertex* ptr = animatedVertices)
        {
            _gl.BufferSubData(BufferTargetARB.ArrayBuffer, 0,
                (nuint)(animatedVertices.Length * BbVertex.Stride), ptr);
        }
    }

    private void ReturnToIdle()
    {
        if (!_idleEnabled) return;

        if (_currentItemId != ItemId.None && _animPlayers.TryGetValue(_currentItemId, out var player)
            && _models.TryGetValue(_currentItemId, out var model))
        {
            PlayRest(model, player);
        }
    }

    private void PlayRest(BbModelData model, BbAnimationPlayer player)
    {
        if (_isAiming && !_isShooting && !_isReloading && !_isInspecting)
        {
            string? aim = FindAnimation(model, "aim");
            if (aim != null)
            {
                player.Play(aim);
                return;
            }
        }

        if (model.Animations.Count > 0)
        {
            string? idle = FindIdleAnimation(model);
            if (idle != null)
                player.Play(idle);
        }
    }

    public unsafe void Render(Matrix4x4 view, Matrix4x4 projection)
    {
        if (_currentItemId == ItemId.None) return;
        if (!_gpuBuffers.TryGetValue(_currentItemId, out var buffers)) return;
        if (!_textures.TryGetValue(_currentItemId, out var tex)) return;

        ModelOffset holdOffset = GetWeaponOffset(_currentItemId);
        ModelOffset weaponOffset = holdOffset;

        Vector3 sway = _swayPos;
        Vector3 swayRot = _swayRot;
        weaponOffset.Position += sway;
        weaponOffset.Rotation += swayRot;
        Matrix4x4 model = weaponOffset.ToMatrix();

        Matrix4x4 weaponView = Matrix4x4.Identity;

        _gl.Disable(EnableCap.CullFace);
        _gl.Enable(EnableCap.DepthTest);
        _gl.DepthMask(true);
        _gl.DepthFunc(DepthFunction.Less);
        _gl.Clear(ClearBufferMask.DepthBufferBit);

        _gl.UseProgram(_shaderProgram);
        _gl.UniformMatrix4(_viewLoc, 1, false, (float*)&weaponView);
        _gl.UniformMatrix4(_projLoc, 1, false, (float*)&projection);
        _gl.UniformMatrix4(_modelLoc, 1, false, (float*)&model);

        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, tex);
        _gl.Uniform1(_textureLoc, 0);

        _gl.BindVertexArray(buffers.Vao);

        _gl.PolygonMode(GLEnum.FrontAndBack, WireframeMode ? GLEnum.Line : GLEnum.Fill);
        _gl.DrawElements(PrimitiveType.Triangles, (uint)buffers.IndexCount, DrawElementsType.UnsignedInt, (void*)0);
        _gl.PolygonMode(GLEnum.FrontAndBack, GLEnum.Fill);

        _gl.BindVertexArray(0);
        _gl.Enable(EnableCap.CullFace);
    }

    private unsafe void UploadMesh(ItemId itemId, BbMeshBuilder mesh)
    {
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
        string? containsMatch = null;
        foreach (var name in model.Animations.Keys)
        {
            string norm = NormalizeAnimationName(name);
            if (norm == keyword)
                return name;
            if (containsMatch == null && norm.Contains(keyword))
                containsMatch = name;
        }
        return containsMatch;
    }

    private static string NormalizeAnimationName(string name)
    {
        int idx = name.LastIndexOf('.');
        string trimmed = (idx >= 0 ? name[(idx + 1)..] : name).Trim();
        return trimmed;
    }

    private string LoadShaderSource(string path)
    {
        string fullPath = _locator.Resolve(path);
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