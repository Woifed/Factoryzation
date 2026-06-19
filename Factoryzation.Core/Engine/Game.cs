using System;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using Silk.NET.OpenGL;
using Silk.NET.Input;
using System.Numerics;
using Factoryzation.Core.Ecs;
using Factoryzation.Core.World;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.Engine;

public class Game
{
    private IWindow _window = null!;
    private GL? _gl;
    private GLRenderer? _renderer;

    private VoxelWorld? _world;
    private WorldFacade? _ecs;

    private IInputContext? _inputContext;
    private IKeyboard? _keyboard;
    private IMouse? _mouse;

    private float _yaw;
    private float _pitch;
    private Vector2 _lastMousePos;

    private bool _lastSpaceState;
    private bool _mouseCaptured = true;
    private bool _initialized;

    private Vector3Int? _targetedBlock;

    private bool _lastLeftButton;
    private bool _lastRightButton;

    private Vector3Int? _miningTarget;
    private float _miningProgress;

    private readonly List<(Vector3Int Coord, World.ChunkMeshData Mesh)> _meshUpdateBuffer = new();

    private bool _showFps;
    private int _frameCount;
    private double _fpsTimer;
    private int _currentFps;
    private float _totalTime;

    private const int HotbarSize = 9;
    private BlockId[] _hotbar = new BlockId[HotbarSize];
    private int _selectedSlot;

    private const int DefaultWindowWidth = 1280;
    private const int DefaultWindowHeight = 720;
    private bool _isFullscreen;

    public void Run()
    {
        var options = WindowOptions.Default with
        {
            Size = new Vector2D<int>(DefaultWindowWidth, DefaultWindowHeight),
            Title = "Factoryzation",
            API = new GraphicsAPI(
                ContextAPI.OpenGL,
                ContextProfile.Core,
                ContextFlags.Default,
                new APIVersion(4, 1)),
            VSync = true,
            WindowState = WindowState.Normal,
        };

        _window = Window.Create(options);
        _window.Load += OnInit;
        _window.Update += OnUpdate;
        _window.Render += OnRender;
        _window.Closing += OnClose;
        _window.Resize += OnResize;

        _window.Run();
    }

    private void OnInit()
    {
        try
        {
            Console.WriteLine("[Game] OnInit start");

            _gl = GL.GetApi(_window);
            Console.WriteLine("[Game] GL loaded");

            var size = _window.Size;
            _gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);
            if (size.Y > 0)
                CameraSyncSystem.AspectRatio = (float)size.X / size.Y;

            _renderer = new GLRenderer();
            _renderer.Initialize(_gl);
            Console.WriteLine("[Game] Renderer initialized");

            _world = new VoxelWorld(seed: 42);
            _world.RenderDistance = 4;
            _world.OnChunkUnloaded += coord => _renderer?.DestroyChunkBuffer(coord);
            _world.UpdateChunksAroundPlayer(Vector3.Zero);

            _ecs = new WorldFacade();
            var spawnPos = FindSpawnPosition();
            _ecs.CreatePlayer(spawnPos);
            _yaw = -90f;
            _pitch = 0f;

            _hotbar[0] = BlockId.Stone;
            _hotbar[1] = BlockId.Dirt;
            _hotbar[2] = BlockId.Grass;
            _hotbar[3] = BlockId.Wood;
            _hotbar[4] = BlockId.Leaves;
            _hotbar[5] = BlockId.Sand;
            _hotbar[6] = BlockId.Glass;
            _hotbar[7] = BlockId.Sapling;
            _hotbar[8] = BlockId.Branch;
            _selectedSlot = 0;

            Console.WriteLine($"[Game] Player at {_ecs.GetPlayerPosition()}");

            _inputContext = _window.CreateInput();
            _keyboard = _inputContext.Keyboards.Count > 0 ? _inputContext.Keyboards[0] : null;
            _mouse = _inputContext.Mice.Count > 0 ? _inputContext.Mice[0] : null;

            if (_mouse != null)
            {
                _mouse.Cursor.CursorMode = CursorMode.Disabled;
                _lastMousePos = new Vector2(0f, 0f);
            }

            if (_keyboard != null)
            {
                _keyboard.KeyDown += (_, key, _) =>
                {
                    if (key == Key.Escape)
                        _window.Close();
                    if (key == Key.F1)
                    {
                        _mouseCaptured = !_mouseCaptured;
                        if (_mouse != null)
                            _mouse.Cursor.CursorMode = _mouseCaptured ? CursorMode.Disabled : CursorMode.Normal;
                    }
                    if (key == Key.F11)
                    {
                        ToggleFullscreen();
                    }
                    if (key == Key.F3)
                    {
                        _showFps = !_showFps;
                    }

                    int slot = key switch
                    {
                        Key.Number1 => 0,
                        Key.Number2 => 1,
                        Key.Number3 => 2,
                        Key.Number4 => 3,
                        Key.Number5 => 4,
                        Key.Number6 => 5,
                        Key.Number7 => 6,
                        Key.Number8 => 7,
                        Key.Number9 => 8,
                        _ => -1
                    };
                    if (slot >= 0) _selectedSlot = slot;
                };
            }

            if (_mouse != null)
            {
                _mouse.Scroll += (_, scroll) =>
                {
                    int delta = scroll.Y > 0 ? 1 : scroll.Y < 0 ? -1 : 0;
                    if (delta != 0)
                        _selectedSlot = ((_selectedSlot - delta) % HotbarSize + HotbarSize) % HotbarSize;
                };
            }

            _initialized = true;
            Console.WriteLine("[Game] OnInit complete - window should be visible");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Game] INIT FAILED: {ex}");
            throw;
        }
    }

    private Vector3 FindSpawnPosition()
    {
        int spawnCX = (int)MathF.Floor(0f / Chunk.Size);
        int spawnCZ = (int)MathF.Floor(0f / Chunk.Size);

        for (int y = 128; y >= 0; y--)
        {
            int spawnCY = (int)MathF.Floor((float)y / Chunk.Size);
            _world!.GetOrCreateChunk(new Vector3Int(spawnCX, spawnCY, spawnCZ));

            var block = _world.GetBlock(0, y, 0);
            if (block != BlockId.Air && block != BlockId.Water)
                return new Vector3(0.5f, y + 2f, 0.5f);
        }
        return new Vector3(0.5f, 80f, 0.5f);
    }

    private void OnUpdate(double dt)
    {
        if (!_initialized || _ecs == null || _world == null) return;

        try
        {
            float deltaTime = MathF.Min((float)dt, 0.1f);
            _totalTime += deltaTime;

            _frameCount++;
            _fpsTimer += dt;
            if (_fpsTimer >= 1.0)
            {
                _currentFps = _frameCount;
                _frameCount = 0;
                _fpsTimer -= 1.0;
            }

            if (_mouse != null && _mouseCaptured)
            {
                var currentPos = _mouse.Position;
                float deltaX = currentPos.X - _lastMousePos.X;
                float deltaY = currentPos.Y - _lastMousePos.Y;
                _yaw += deltaX * CameraSyncSystem.Sensitivity;
                _pitch -= deltaY * CameraSyncSystem.Sensitivity;
                _pitch = MathHelper.Clamp(_pitch, -89f, 89f);
                _lastMousePos = currentPos;
            }

            Vector3 moveInput = Vector3.Zero;
            if (_keyboard != null)
            {
                if (_keyboard.IsKeyPressed(Key.W)) moveInput.Z += 1;
                if (_keyboard.IsKeyPressed(Key.S)) moveInput.Z -= 1;
                if (_keyboard.IsKeyPressed(Key.A)) moveInput.X -= 1;
                if (_keyboard.IsKeyPressed(Key.D)) moveInput.X += 1;
            }

            bool spaceHeld = _keyboard?.IsKeyPressed(Key.Space) ?? false;
            bool jumpPressed = spaceHeld && !_lastSpaceState;
            _lastSpaceState = spaceHeld;

            bool sprintHeld = _keyboard?.IsKeyPressed(Key.ShiftLeft) ?? false;
            bool crouchHeld = _keyboard?.IsKeyPressed(Key.ControlLeft) ?? false;
            bool flyHeld = _keyboard?.IsKeyPressed(Key.F) ?? false;
            bool dashPressed = _keyboard?.IsKeyPressed(Key.AltLeft) ?? false;

            var input = new CMoveInput
            {
                MoveDirection = moveInput,
                JumpPressed = jumpPressed,
                SprintHeld = sprintHeld,
                CrouchHeld = crouchHeld,
                FlyHeld = flyHeld,
                DashPressed = dashPressed,
                Yaw = _yaw,
                Pitch = _pitch
            };

            _ecs.SetPlayerInput(input);
            _ecs.UpdateSystems(deltaTime, _world);

            _world.UpdateChunksAroundPlayer(_ecs.GetPlayerPosition());
            _world.UpdateTreeGrowth(deltaTime);
            ProcessMining(deltaTime);
            UpdateTargetedBlock();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Game] Update error: {ex.Message}");
        }
    }

    private void ProcessMining(float deltaTime)
    {
        if (_mouse == null || !_mouseCaptured || _ecs == null || _world == null) return;

        bool leftDown = _mouse.IsButtonPressed(MouseButton.Left);
        bool leftClicked = leftDown && !_lastLeftButton;
        _lastLeftButton = leftDown;

        bool rightDown = _mouse.IsButtonPressed(MouseButton.Right);
        bool rightClicked = rightDown && !_lastRightButton;
        _lastRightButton = rightDown;

        var eye = _ecs.GetPlayerEyePosition();
        var moveInput = _ecs.GetPlayerInput();
        var (forward, _, _) = CameraSyncSystem.GetOrientation(moveInput);

        if (leftDown)
        {
            var ray = new Ray(eye.Value, forward, 6f);
            if (_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out _))
            {
                if (!BlockRegistry.IsBreakable(_world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z)))
                {
                    _miningTarget = null;
                    _miningProgress = 0f;
                    return;
                }

                if (!_miningTarget.HasValue || _miningTarget.Value != hitBlock)
                {
                    _miningTarget = hitBlock;
                    _miningProgress = 0f;
                }

                float miningTime = _world.GetBlockMiningTime(hitBlock.X, hitBlock.Y, hitBlock.Z, _ecs.GetPlayerToolSpeedMultiplier());
                if (miningTime <= 0f) miningTime = 0.1f;

                _miningProgress += deltaTime;

                if (_miningProgress >= miningTime)
                {
                    _world.SetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z, BlockId.Air);
                    _miningTarget = null;
                    _miningProgress = 0f;
                }
            }
            else
            {
                _miningTarget = null;
                _miningProgress = 0f;
            }
        }
        else
        {
            _miningTarget = null;
            _miningProgress = 0f;
        }

        if (rightClicked)
        {
            var ray = new Ray(eye.Value, forward, 6f);
            if (_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out var hitNormal))
            {
                int px = hitBlock.X + hitNormal.X;
                int py = hitBlock.Y + hitNormal.Y;
                int pz = hitBlock.Z + hitNormal.Z;

                var playerBox = _ecs.GetPlayerBoundingBox();
                var blockBox = new AABB(new Vector3(px, py, pz), new Vector3(px + 1, py + 1, pz + 1));

                if (!playerBox.Intersects(blockBox))
                    _world.SetBlock(px, py, pz, _hotbar[_selectedSlot]);
            }
        }
    }

    private void UpdateTargetedBlock()
    {
        if (_ecs == null || _world == null)
        {
            _targetedBlock = null;
            return;
        }

        var eye = _ecs.GetPlayerEyePosition();
        var moveInput = _ecs.GetPlayerInput();
        var (forward, _, _) = CameraSyncSystem.GetOrientation(moveInput);

        var ray = new Ray(eye.Value, forward, 6f);
        if (_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out _))
        {
            _targetedBlock = hitBlock;
        }
        else
        {
            _targetedBlock = null;
        }
    }

    private void OnRender(double dt)
    {
        if (!_initialized || _ecs == null || _renderer == null || _world == null) return;

        try
        {
            if (_world.ConsumeMeshesUpdated())
            {
                if (_world.ConsumeUpdatedMeshes(_meshUpdateBuffer))
                {
                    foreach (var (coord, mesh) in _meshUpdateBuffer)
                    {
                        if (mesh.IsValid)
                            _renderer.UploadChunkMesh(coord, mesh);
                        else
                            _renderer.DestroyChunkBuffer(coord);
                    }
                }
            }

            var matrices = _ecs.GetPlayerMatrices();

            var eye = _ecs.GetPlayerEyePosition();
            int eyeBX = (int)MathF.Floor(eye.Value.X);
            int eyeBY = (int)MathF.Floor(eye.Value.Y);
            int eyeBZ = (int)MathF.Floor(eye.Value.Z);
            bool isUnderwater = _world.GetBlock(eyeBX, eyeBY, eyeBZ) == BlockId.Water;

            Vector3 fogColor = new Vector3(0.52f, 0.73f, 0.92f);
            float fogDistance = 200f;
            if (isUnderwater)
            {
                fogColor = new Vector3(0.15f, 0.35f, 0.60f);
                fogDistance = 80f;
            }

            _renderer.Render(
                matrices.View,
                matrices.Projection,
                new Vector3(0.5f, 1.0f, 0.3f),
                fogColor,
                fogDistance,
                _totalTime);

            if (_targetedBlock.HasValue)
            {
                _renderer.RenderBlockHighlight(
                    matrices.View,
                    matrices.Projection,
                    new Vector3(_targetedBlock.Value.X, _targetedBlock.Value.Y, _targetedBlock.Value.Z));
            }

            _renderer.RenderCrosshair();

            float miningTime = 0f;
            float miningProgress = 0f;
            if (_miningTarget.HasValue && _world != null)
            {
                miningTime = _world.GetBlockMiningTime(_miningTarget.Value.X, _miningTarget.Value.Y, _miningTarget.Value.Z, _ecs.GetPlayerToolSpeedMultiplier());
                miningProgress = _miningProgress;
            }
            _renderer.RenderHotbar(_hotbar, _selectedSlot, miningProgress, miningTime);

            if (isUnderwater)
            {
                float surfaceY = eyeBY + 0.9f;
                for (int y = eyeBY + 1; y < eyeBY + 32; y++)
                {
                    if (_world.GetBlock(eyeBX, y, eyeBZ) == BlockId.Water)
                        surfaceY = y + 0.9f;
                    else
                        break;
                }
                float depth = surfaceY - eye.Value.Y;
                float waterAlpha = MathF.Min(MathF.Max(depth * 0.15f, 0.0f), 0.4f);
                _renderer.RenderWaterOverlay(waterAlpha);
            }

            if (_showFps)
            {
                _renderer.RenderFps(_currentFps, _ecs.GetPlayerPosition(), _world.LoadedChunkCount);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Game] Render error: {ex.Message}");
        }
    }

    private void OnClose()
    {
        _ecs?.Dispose();
        _world?.Dispose();
        _renderer?.Dispose();
        _inputContext?.Dispose();
    }

    private void ToggleFullscreen()
    {
        _isFullscreen = !_isFullscreen;
        _window.WindowState = _isFullscreen ? WindowState.Fullscreen : WindowState.Normal;
        UpdateViewport();
    }

    private void OnResize(Vector2D<int> size)
    {
        UpdateViewport();
    }

    private void UpdateViewport()
    {
        if (_gl == null) return;

        var size = _window.Size;
        _gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);

        if (size.Y > 0)
            CameraSyncSystem.AspectRatio = (float)size.X / size.Y;
    }
}
