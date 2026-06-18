using System;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using Silk.NET.OpenGL;
using Silk.NET.Input;
using System.Numerics;
using Factoryzation.Core.Player;
using Factoryzation.Core.World;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.Engine;

public class Game
{
    private IWindow _window = null!;
    private GL? _gl;
    private GLRenderer? _renderer;

    private VoxelWorld? _world;
    private Player.Player? _player;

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

    private Vector3Int? _miningTarget;
    private float _miningProgress;
    private bool _lastLeftButton;
    private float _holdBreakTimer;
    private const float HoldBreakInterval = 0.5f;

    private const int WindowWidth = 1280;
    private const int WindowHeight = 720;

    public void Run()
    {
        var options = WindowOptions.Default with
        {
            Size = new Vector2D<int>(WindowWidth, WindowHeight),
            Title = "Factoryzation",
            API = new GraphicsAPI(
                ContextAPI.OpenGL,
                ContextProfile.Core,
                ContextFlags.Default,
                new APIVersion(4, 1)),
            VSync = true,
        };

        _window = Window.Create(options);
        _window.Load += OnInit;
        _window.Update += OnUpdate;
        _window.Render += OnRender;
        _window.Closing += OnClose;

        _window.Run();
    }

    private void OnInit()
    {
        try
        {
            Console.WriteLine("[Game] OnInit start");

            _gl = GL.GetApi(_window);
            Console.WriteLine("[Game] GL loaded");

            _renderer = new GLRenderer();
            _renderer.Initialize(_gl);
            Console.WriteLine("[Game] Renderer initialized");

            _world = new VoxelWorld(seed: 42);
            _world.RenderDistance = 4;
            _world.UpdateChunksAroundPlayer(Vector3.Zero);

            var spawnPos = FindSpawnPosition();
            _player = new Player.Player(spawnPos);
            _yaw = -90f;
            _pitch = 0f;
            Console.WriteLine($"[Game] Player at {_player.Position}");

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
        if (!_initialized || _player == null || _world == null) return;

        try
        {
            float deltaTime = MathF.Min((float)dt, 0.1f);

            if (_mouse != null && _mouseCaptured)
            {
                var currentPos = _mouse.Position;
                float deltaX = currentPos.X - _lastMousePos.X;
                float deltaY = currentPos.Y - _lastMousePos.Y;
                _yaw += deltaX * 0.08f;
                _pitch -= deltaY * 0.08f;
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

            _player.Update(deltaTime, _world, jumpPressed, sprintHeld, crouchHeld, flyHeld, dashPressed, moveInput, _yaw, _pitch);

            _world.UpdateChunksAroundPlayer(_player.Position);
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
        if (_mouse == null || !_mouseCaptured || _player == null || _world == null) return;

        bool leftDown = _mouse.IsButtonPressed(MouseButton.Left);
        bool leftClicked = leftDown && !_lastLeftButton;
        _lastLeftButton = leftDown;

        if (leftClicked)
        {
            var ray = new Ray(_player.Camera.Position, _player.Camera.Forward, 6f);
            if (_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out _))
            {
                _world.SetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z, BlockId.Air);
            }
            _holdBreakTimer = 0f;
        }
        else if (leftDown)
        {
            _holdBreakTimer += deltaTime;
            if (_holdBreakTimer >= HoldBreakInterval)
            {
                _holdBreakTimer -= HoldBreakInterval;
                var ray = new Ray(_player.Camera.Position, _player.Camera.Forward, 6f);
                if (_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out _))
                {
                    _world.SetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z, BlockId.Air);
                }
            }
        }
        else
        {
            _holdBreakTimer = 0f;
        }

        if (_mouse.IsButtonPressed(MouseButton.Right))
        {
            var ray = new Ray(_player.Camera.Position, _player.Camera.Forward, 6f);
            if (_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out var hitNormal))
            {
                int px = hitBlock.X + hitNormal.X;
                int py = hitBlock.Y + hitNormal.Y;
                int pz = hitBlock.Z + hitNormal.Z;

                var playerBox = _player.BoundingBox;
                var blockBox = new AABB(new Vector3(px, py, pz), new Vector3(px + 1, py + 1, pz + 1));

                if (!playerBox.Intersects(blockBox))
                    _world.SetBlock(px, py, pz, BlockId.Stone);
            }
        }
    }

    private void UpdateTargetedBlock()
    {
        if (_player == null || _world == null)
        {
            _targetedBlock = null;
            return;
        }

        var ray = new Ray(_player.Camera.Position, _player.Camera.Forward, 6f);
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
        if (!_initialized || _player == null || _renderer == null || _world == null) return;

        try
        {
            var meshes = _world.GetChunkMeshes();
            foreach (var (coord, mesh) in meshes)
            {
                if (mesh.IsValid)
                    _renderer.UploadChunkMesh(coord, mesh);
            }

            _renderer.Render(
                _player.Camera.ViewMatrix,
                _player.Camera.ProjectionMatrix,
                new Vector3(0.5f, 1.0f, 0.3f),
                new Vector3(0.52f, 0.73f, 0.92f),
                200f);

            if (_targetedBlock.HasValue)
            {
                _renderer.RenderBlockHighlight(
                    _player.Camera.ViewMatrix,
                    _player.Camera.ProjectionMatrix,
                    new Vector3(_targetedBlock.Value.X, _targetedBlock.Value.Y, _targetedBlock.Value.Z));
            }

            _renderer.RenderCrosshair();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Game] Render error: {ex.Message}");
        }
    }

    private void OnClose()
    {
        _renderer?.Dispose();
        _inputContext?.Dispose();
    }
}
