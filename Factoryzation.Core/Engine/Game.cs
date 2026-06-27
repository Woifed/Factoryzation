using System;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using Silk.NET.OpenGL;
using Silk.NET.Input;
using System.Numerics;
using Arch.Core.Extensions;
using Factoryzation.Core.Ecs;
using Factoryzation.Core.World;
using Factoryzation.Core.Math;
using Factoryzation.Core.Items;
using Factoryzation.Core.Models;

namespace Factoryzation.Core.Engine;

public class Game : IDisposable
{
    private IWindow _window = null!;
    private GL? _gl;
    private GLRenderer? _renderer;
    private MenuUI? _menu;

    private VoxelWorld? _world;
    private WorldFacade? _ecs;

    private IInputContext? _inputContext;
    private IKeyboard? _keyboard;
    private IMouse? _mouse;

    private float _yaw;
    private float _pitch;
    private Vector2 _lastMousePos;

    private bool _lastSpaceState;
    private bool _mouseCaptured;
    private bool _initialized;

    private Vector3Int? _targetedBlock;
    private BlockId _targetedBlockId;
    private ushort _targetedBlockVariant;
    private Vector3[] _targetedWireframe = [];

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
    private Inventory? _inventory;
    private int _selectedSlot;
    private bool _inventoryOpen;
    private int _creativeScrollOffset;

    private GameMode _gameMode = GameMode.Survival;

    private float _doubleSpaceTimer;
    private const float DoubleSpaceWindow = 0.3f;

    private const int DefaultWindowWidth = 1280;
    private const int DefaultWindowHeight = 720;
    private const float MaxDeltaTime = 0.1f;
    private const float InteractionRange = 6f;
    private const float CreativeInstantMineTime = 0.25f;
    private const float SurvivalFallbackMineTime = 0.1f;
    private const float SpawnSearchMaxY = 128f;
    private const float DefaultSpawnY = 80f;
    private const float PlayerSpawnOffset = 2f;
    private const float WaterOverlayAlpha = 0.35f;
    private const float DefaultFogDistance = 200f;
    private const float UnderwaterFogDistance = 80f;
    private bool _isFullscreen;

    private GameState _gameState = GameState.MainMenu;

    private WeaponRenderer? _weaponRenderer;

    private float _aspectRatio = CameraSyncSystem.DefaultAspectRatio;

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
            _gl = GL.GetApi(_window);

            var size = _window.Size;
            _gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);
            if (size.Y > 0)
                _aspectRatio = (float)size.X / size.Y;

            _renderer = new GLRenderer();
            _renderer.Initialize(_gl);

            _weaponRenderer = new WeaponRenderer(new ResourceLocator());
            _weaponRenderer.Initialize(_gl);

            _menu = new MenuUI(_gl);

            _inputContext = _window.CreateInput();
            _keyboard = _inputContext.Keyboards.Count > 0 ? _inputContext.Keyboards[0] : null;
            _mouse = _inputContext.Mice.Count > 0 ? _inputContext.Mice[0] : null;

            if (_mouse != null)
            {
                _lastMousePos = new Vector2(0f, 0f);
            }

            if (_keyboard != null)
            {
                _keyboard.KeyDown += OnKeyDown;
            }

            if (_mouse != null)
            {
                _mouse.Cursor.CursorMode = CursorMode.Normal;
                _mouse.MouseDown += OnMouseDown;
                _mouse.MouseUp += OnMouseUp;
                _mouse.MouseMove += OnMouseMove;
                _mouse.Scroll += OnMouseScroll;
            }

            _initialized = true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Game] INIT FAILED: {ex}");
            throw;
        }
    }

    private void OnKeyDown(IKeyboard keyboard, Key key, int code)
    {
        if (_menu != null)
            _gameState = _menu.State;

        if (_gameState != GameState.Playing)
        {
            if (key == Key.Escape)
            {
                if (_gameState == GameState.CreateWorld || _gameState == GameState.WorldSelect)
                {
                    _gameState = GameState.MainMenu;
                    _menu!.State = GameState.MainMenu;
                }

            }
            return;
        }

        if (key == Key.Escape)
        {
            if (_inventoryOpen)
            {
                _inventory?.DropHeld();
                _inventoryOpen = false;
                _mouseCaptured = true;
                if (_mouse != null)
                {
                    _lastMousePos = _mouse.Position;
                    _mouse.Cursor.CursorMode = CursorMode.Disabled;
                }
                return;
            }
            _gameState = GameState.MainMenu;
            _menu!.State = GameState.MainMenu;
            _mouseCaptured = false;
            if (_mouse != null)
                _mouse.Cursor.CursorMode = CursorMode.Normal;
            return;
        }

        if (key == Key.E)
        {
            _inventoryOpen = !_inventoryOpen;
            if (_inventoryOpen)
            {
                _mouseCaptured = false;
                if (_mouse != null)
                    _mouse.Cursor.CursorMode = CursorMode.Normal;
            }
            else
            {
                _inventory?.DropHeld();
                _mouseCaptured = true;
                if (_mouse != null)
                {
                    _lastMousePos = _mouse.Position;
                    _mouse.Cursor.CursorMode = CursorMode.Disabled;
                }
            }
            return;
        }

        if (_inventoryOpen) return;

        if (key == Key.F1)
        {
            _mouseCaptured = !_mouseCaptured;
            if (_mouse != null)
            {
                if (_mouseCaptured)
                    _lastMousePos = _mouse.Position;
                _mouse.Cursor.CursorMode = _mouseCaptured ? CursorMode.Disabled : CursorMode.Normal;
            }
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

        if (key == Key.R)
        {
            _weaponRenderer?.TriggerReload();
        }

        if (key == Key.Equal)
        {
            var entity = _ecs!.GetPlayerEntity();
            if (entity.IsAlive())
            {
                var s = entity.Get<CPlayerScale>();
                s.Value = MathF.Min(s.Value + 0.1f, 5.0f);
                entity.Set(s);
            }
        }
        if (key == Key.Minus)
        {
            var entity = _ecs!.GetPlayerEntity();
            if (entity.IsAlive())
            {
                var s = entity.Get<CPlayerScale>();
                s.Value = MathF.Max(s.Value - 0.1f, 0.1f);
                entity.Set(s);
            }
        }
    }

    private void OnMouseDown(IMouse mouse, MouseButton button)
    {
        if (_menu != null)
            _gameState = _menu.State;

        if (_gameState != GameState.Playing)
        {
            if (button == MouseButton.Left)
            {
                var pos = mouse.Position;
                _menu?.HandleMouseDown(pos.X, pos.Y, _window.Size.X, _window.Size.Y);

                if (_menu?.QuitRequested == true)
                {
                    _window.Close();
                    return;
                }

                if (_menu?.StartGameRequested == true)
                {
                    _menu.StartGameRequested = false;
                    StartGame(_menu.StartGameSeed ?? 42, _menu.SelectedGameMode);
                }
            }
            return;
        }

        if (button == MouseButton.Left && _mouseCaptured)
        {
            if (_inventory != null && _inventory.IsItem(_selectedSlot))
            {
                _weaponRenderer?.ToggleIdle();
            }
        }

        if (_inventoryOpen && button == MouseButton.Left)
        {
            var pos = mouse.Position;
            HandleInventoryClick(pos.X, pos.Y, _window.Size.X, _window.Size.Y);
        }
    }

    private void OnMouseUp(IMouse mouse, MouseButton button)
    {
        if (_menu != null)
            _gameState = _menu.State;

        if (_gameState != GameState.Playing)
        {
            _menu?.HandleMouseUp();
            return;
        }
    }

    private void OnMouseMove(IMouse mouse, Vector2 position)
    {
        if (_menu != null)
            _gameState = _menu.State;

        if (_gameState != GameState.Playing)
        {
            _menu?.HandleMouseMove(position.X, position.Y, _window.Size.X, _window.Size.Y);
            return;
        }

        if (_mouseCaptured)
        {
            float deltaX = position.X - _lastMousePos.X;
            float deltaY = position.Y - _lastMousePos.Y;
            _yaw += deltaX * CameraSyncSystem.Sensitivity;
            _pitch -= deltaY * CameraSyncSystem.Sensitivity;
            _pitch = MathHelper.Clamp(_pitch, -89f, 89f);
        }
        _lastMousePos = position;
    }

    private void OnMouseScroll(IMouse mouse, ScrollWheel scroll)
    {
        if (_menu != null)
            _gameState = _menu.State;

        if (_gameState != GameState.Playing)
        {
            _menu?.HandleScroll(scroll.Y);
            return;
        }

        if (_inventoryOpen)
        {
            int scrollDelta = scroll.Y > 0 ? -1 : scroll.Y < 0 ? 1 : 0;
            _creativeScrollOffset += scrollDelta;
            if (_creativeScrollOffset < 0) _creativeScrollOffset = 0;
            return;
        }

        int delta = scroll.Y > 0 ? 1 : scroll.Y < 0 ? -1 : 0;
        if (delta != 0)
            _selectedSlot = ((_selectedSlot - delta) % HotbarSize + HotbarSize) % HotbarSize;
    }

    private void StartGame(int seed, GameMode mode)
    {
        _gameMode = mode;
        _world?.Dispose();

        _world = new VoxelWorld(seed: seed);
        _world.RenderDistance = 4;
        _world.OnChunkUnloaded += coord => _renderer?.DestroyChunkBuffer(coord);
        _world.UpdateChunksAroundPlayer(Vector3.Zero);

        _ecs?.Dispose();
        _ecs = new WorldFacade();
        var spawnPos = FindSpawnPosition();
        _ecs.CreatePlayer(spawnPos);
        _yaw = -90f;
        _pitch = 0f;

        _inventory = new Inventory(mode);

        _weaponRenderer?.LoadWeapon(ItemId.MP5, "Models/mp5_bb.bbmodel");
        _weaponRenderer?.LoadWeapon(ItemId.Spear, "Models/Spear.bbmodel");

        _weaponRenderer?.SetWeaponOffset(ItemId.MP5, new ModelOffset
        {
            Position = new Vector3(0.25f, -0.25f, -0.5f),
            Rotation = Vector3.Zero,
            Scale = Vector3.One
        });

        _weaponRenderer?.SetWeaponOffset(ItemId.Spear, new ModelOffset
        {
            Position = new Vector3(0.25f, -0.25f, -0.5f),
            Rotation = Vector3.Zero,
            Scale = Vector3.One
        });

        if (mode == GameMode.Creative)
        {
            _inventory.SetHotbarBlocks([
                BlockId.Dustone, BlockId.Dirt, BlockId.Grass, BlockId.Wood, BlockId.Leaves,
                BlockId.Sand, BlockId.Glass, BlockId.Water, BlockId.Branch
            ]);
            _inventory.SetSlotItem(0, ItemId.MP5, 1);
        }
        else
        {
            _inventory.SetHotbarBlocks([
                BlockId.Air, BlockId.Air, BlockId.Air, BlockId.Air, BlockId.Air,
                BlockId.Air, BlockId.Air, BlockId.Air, BlockId.Air
            ]);
        }
        _selectedSlot = 0;

        _gameState = GameState.Playing;
        _menu!.State = GameState.Playing;

        _mouseCaptured = true;
        if (_mouse != null)
        {
            _lastMousePos = _mouse.Position;
            _mouse.Cursor.CursorMode = CursorMode.Disabled;
        }

    }

    private Vector3 FindSpawnPosition()
    {
        int spawnCX = (int)MathF.Floor(0f / Chunk.Size);
        int spawnCZ = (int)MathF.Floor(0f / Chunk.Size);

        for (int y = (int)SpawnSearchMaxY; y >= 0; y--)
        {
            int spawnCY = (int)MathF.Floor((float)y / Chunk.Size);
            _world!.GetOrCreateChunk(new Vector3Int(spawnCX, spawnCY, spawnCZ));

            var block = _world.GetBlock(0, y, 0);
            if (block != BlockId.Air && block != BlockId.Water)
                return new Vector3(0.5f, y + PlayerSpawnOffset, 0.5f);
        }
        return new Vector3(0.5f, DefaultSpawnY, 0.5f);
    }

    private void OnUpdate(double dt)
    {
        if (!_initialized) return;

        try
        {
            float deltaTime = MathF.Min((float)dt, MaxDeltaTime);
            _totalTime += deltaTime;

            _frameCount++;
            _fpsTimer += dt;
            if (_fpsTimer >= 1.0)
            {
                _currentFps = _frameCount;
                _frameCount = 0;
                _fpsTimer -= 1.0;
            }

            if (_menu != null)
                _gameState = _menu.State;

            if (_gameState != GameState.Playing || _ecs == null || _world == null) return;

            if (_inventoryOpen) return;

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

            bool flyHeld = false;
            if (_gameMode == GameMode.Creative && _ecs != null)
            {
                if (jumpPressed)
                {
                    if (_doubleSpaceTimer > 0f)
                    {
                        bool wasFlying = _ecs.IsPlayerFlying();
                        _ecs.SetPlayerFlying(!wasFlying);
                        _doubleSpaceTimer = 0f;
                    }
                    else
                    {
                        _doubleSpaceTimer = DoubleSpaceWindow;
                    }
                }
                _doubleSpaceTimer = MathF.Max(0f, _doubleSpaceTimer - deltaTime);

                if (_ecs.IsPlayerFlying())
                {
                    flyHeld = true;
                }
            }

            bool sprintHeld = _keyboard?.IsKeyPressed(Key.ControlLeft) ?? false;
            bool crouchHeld = _keyboard?.IsKeyPressed(Key.ShiftLeft) ?? false;

            bool flyUpHeld = false;
            bool flyDownHeld = false;
            if (_gameMode == GameMode.Creative && _ecs != null && _ecs.IsPlayerFlying())
            {
                flyUpHeld = spaceHeld;
                flyDownHeld = crouchHeld;
            }

            var input = new CMoveInput
            {
                MoveDirection = moveInput,
                JumpPressed = jumpPressed,
                SprintHeld = sprintHeld,
                CrouchHeld = crouchHeld,
                FlyHeld = flyHeld,
                FlyUpHeld = flyUpHeld,
                FlyDownHeld = flyDownHeld,
                Yaw = _yaw,
                Pitch = _pitch
            };

            _ecs!.SetPlayerInput(input);
            _ecs.UpdateSystems(deltaTime, _world!, _aspectRatio);

            _world.UpdateChunksAroundPlayer(_ecs.GetPlayerPosition());
            _world.UpdateTreeGrowth(deltaTime);
            ProcessMining(deltaTime);
            UpdateTargetedBlock();

            UpdateWeapon(deltaTime);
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
            var ray = new Ray(eye.Value, forward, InteractionRange);
            if (_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out _, out _))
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

                if (_gameMode == GameMode.Creative)
                {
                    if (leftClicked)
                    {
                        _world.SetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z, BlockId.Air);
                        _miningProgress = 0f;
                    }
                    else
                    {
                        _miningProgress += deltaTime;
                        if (_miningProgress >= CreativeInstantMineTime)
                        {
                            _world.SetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z, BlockId.Air);
                            _miningProgress = 0f;
                        }
                    }
                }
                else
                {
                    float miningTime = _world.GetBlockMiningTime(hitBlock.X, hitBlock.Y, hitBlock.Z, _ecs.GetPlayerToolSpeedMultiplier());
                    if (miningTime <= 0f) miningTime = SurvivalFallbackMineTime;

                    _miningProgress += deltaTime;

                    if (_miningProgress >= miningTime)
                    {
                        BlockId minedBlock = _world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z);
                        _world.SetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z, BlockId.Air);
                        _inventory?.AddBlock(minedBlock, 1);
                        _miningTarget = null;
                        _miningProgress = 0f;
                    }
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

        if (rightClicked && _inventory != null)
        {
            var ray = new Ray(eye.Value, forward, InteractionRange);
            if (_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out var hitNormal, out var hitPoint))
            {
                int px = hitBlock.X + hitNormal.X;
                int py = hitBlock.Y + hitNormal.Y;
                int pz = hitBlock.Z + hitNormal.Z;

                var playerBox = _ecs.GetPlayerBoundingBox();
                bool overlaps = false;

                BlockId blockToPlace = _inventory.GetBlock(_selectedSlot);
                if (blockToPlace != BlockId.Air && _inventory.HasBlock(_selectedSlot))
                {
                    var placeHitbox = BlockHitboxRegistry.Get(blockToPlace);
                    ushort placeVariant = 0;
                    if (blockToPlace == BlockId.HorizontalPlate)
                    {
                        if (hitNormal.Y > 0.5f)
                            placeVariant = 0;
                        else if (hitNormal.Y < -0.5f)
                            placeVariant = 1;
                        else
                        {
                            float localY = hitPoint.Y - hitBlock.Y;
                            placeVariant = localY > 0.5f ? (ushort)1 : (ushort)0;
                        }
                    }
                    else if (blockToPlace == BlockId.VerticalPlate)
                    {
                        if (hitNormal.X > 0.5f)
                            placeVariant = 0;
                        else if (hitNormal.X < -0.5f)
                            placeVariant = 1;
                        else if (hitNormal.Z > 0.5f)
                            placeVariant = 2;
                        else if (hitNormal.Z < -0.5f)
                            placeVariant = 3;
                        else
                        {
                            float offsetX = hitPoint.X - (hitBlock.X + 0.5f);
                            float offsetZ = hitPoint.Z - (hitBlock.Z + 0.5f);
                            if (MathF.Abs(offsetX) >= MathF.Abs(offsetZ))
                                placeVariant = offsetX < 0 ? (ushort)0 : (ushort)1;
                            else
                                placeVariant = offsetZ < 0 ? (ushort)2 : (ushort)3;
                        }
                    }

                    var placeAABBs = placeHitbox.GetLocalAABBs(placeVariant);
                    Vector3 placePos = new Vector3(px, py, pz);
                    foreach (var localAABB in placeAABBs)
                    {
                        AABB blockBox = new(placePos + localAABB.Min, placePos + localAABB.Max);
                        if (playerBox.Intersects(blockBox))
                        {
                            overlaps = true;
                            break;
                        }
                    }
                }

                if (!overlaps && blockToPlace != BlockId.Air && _inventory.HasBlock(_selectedSlot))
                {
                    if (blockToPlace == BlockId.HorizontalPlate)
                    {
                        ushort variant;
                        if (hitNormal.Y > 0.5f)
                            variant = 0;
                        else if (hitNormal.Y < -0.5f)
                            variant = 1;
                        else
                        {
                            float localY = hitPoint.Y - hitBlock.Y;
                            variant = localY > 0.5f ? (ushort)1 : (ushort)0;
                        }
                        _world.SetBlockWithVariant(px, py, pz, blockToPlace, variant);
                    }
                    else if (blockToPlace == BlockId.VerticalPlate)
                    {
                        ushort variant;
                        if (hitNormal.X > 0.5f)
                            variant = 0;
                        else if (hitNormal.X < -0.5f)
                            variant = 1;
                        else if (hitNormal.Z > 0.5f)
                            variant = 2;
                        else if (hitNormal.Z < -0.5f)
                            variant = 3;
                        else
                        {
                            float offsetX = hitPoint.X - (hitBlock.X + 0.5f);
                            float offsetZ = hitPoint.Z - (hitBlock.Z + 0.5f);
                            if (MathF.Abs(offsetX) >= MathF.Abs(offsetZ))
                                variant = offsetX < 0 ? (ushort)0 : (ushort)1;
                            else
                                variant = offsetZ < 0 ? (ushort)2 : (ushort)3;
                        }
                        _world.SetBlockWithVariant(px, py, pz, blockToPlace, variant);
                    }
                    else
                    {
                        _world.SetBlock(px, py, pz, blockToPlace);
                    }

                    _inventory.ConsumeBlock(_selectedSlot);
                }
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

        var ray = new Ray(eye.Value, forward, InteractionRange);
        if (_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out _, out _))
        {
            _targetedBlock = hitBlock;
            _targetedBlockId = _world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z);
            _targetedBlockVariant = _world.GetVariant(hitBlock.X, hitBlock.Y, hitBlock.Z);

            var hitbox = BlockHitboxRegistry.Get(_targetedBlockId);
            var wireframe = hitbox.GetWireframeVertices(_world.GetBlock, hitBlock.X, hitBlock.Y, hitBlock.Z, _targetedBlockVariant);
            _targetedWireframe = wireframe.ToArray();
        }
        else
        {
            _targetedBlock = null;
            _targetedWireframe = [];
        }
    }

    private void UpdateWeapon(float deltaTime)
    {
        if (_inventory == null || _weaponRenderer == null) return;

        if (_inventory.IsItem(_selectedSlot))
        {
            var itemId = _inventory.GetItem(_selectedSlot);
            _weaponRenderer.SetCurrentWeapon(itemId);
        }
        else
        {
            _weaponRenderer.SetCurrentWeapon(ItemId.None);
        }

        _weaponRenderer.Update(deltaTime);
    }

    private void HandleInventoryClick(float mouseX, float mouseY, int screenW, int screenH)
    {
        if (_inventory == null) return;

        float nx = (mouseX / screenW) * 2f - 1f;
        float ny = 1f - (mouseY / screenH) * 2f;

        float slotW = 0.08f;
        float slotH = slotW * 8f / 5f;
        float gap = 0.006f;

        float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
        float gridX = -gridWidth / 2f;

        if (_gameMode == GameMode.Survival)
        {
            float gridY = -0.448f;

            for (int row = 0; row < Inventory.GridRows; row++)
            {
                for (int col = 0; col < Inventory.GridCols; col++)
                {
                    int slot = (Inventory.GridRows - 1 - row) * Inventory.GridCols + col;
                    float x = gridX + col * (slotW + gap);
                    float y = gridY - row * (slotH + gap);

                    if (nx >= x && nx <= x + slotW && ny >= y && ny <= y + slotH)
                    {
                        _inventory.PickUpSlot(slot);
                        return;
                    }
                }
            }
        }
        else if (_gameMode == GameMode.Creative)
        {
            float startY = 0.6f + _creativeScrollOffset * (slotH + gap);

            var entries = Inventory.GetAllCreativeEntries();

            for (int i = 0; i < entries.Count; i++)
            {
                int col = i % Inventory.GridCols;
                int row = i / Inventory.GridCols;

                float x = gridX + col * (slotW + gap);
                float y = startY - row * (slotH + gap);

                if (y < -1.1f || y > 0.9f) continue;

                if (nx >= x && nx <= x + slotW && ny >= y && ny <= y + slotH)
                {
                    if (entries[i].IsItem)
                        _inventory.SetHeldItem(entries[i].Item, ItemRegistry.Get(entries[i].Item).MaxStack);
                    else
                        _inventory.SetHeld(entries[i].Block, Inventory.MaxStackSize);
                    return;
                }
            }

            float playerGridY = -0.448f;
            for (int row = 0; row < Inventory.GridRows; row++)
            {
                for (int col = 0; col < Inventory.GridCols; col++)
                {
                    int slot = (Inventory.GridRows - 1 - row) * Inventory.GridCols + col;
                    float x = gridX + col * (slotW + gap);
                    float y = playerGridY - row * (slotH + gap);

                    if (nx >= x && nx <= x + slotW && ny >= y && ny <= y + slotH)
                    {
                        _inventory.PickUpSlot(slot);
                        return;
                    }
                }
            }
        }
    }

    private void OnRender(double dt)
    {
        if (!_initialized) return;

        try
        {
            if (_menu != null)
                _gameState = _menu.State;

            if (_gameState != GameState.Playing)
            {
                _gl!.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                _menu?.Render((float)_totalTime);
                return;
            }

            if (_ecs == null || _renderer == null || _world == null) return;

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
            float fogDistance = DefaultFogDistance;
            if (isUnderwater)
            {
                fogColor = new Vector3(0.15f, 0.35f, 0.60f);
                fogDistance = UnderwaterFogDistance;
            }

            _renderer.Render(
                matrices.View,
                matrices.Projection,
                new Vector3(0.5f, 1.0f, 0.3f),
                fogColor,
                fogDistance,
                _totalTime);

            if (_targetedBlock.HasValue && _targetedWireframe.Length > 0)
            {
                _renderer.RenderBlockHighlight(
                    matrices.View,
                    matrices.Projection,
                    new Vector3(_targetedBlock.Value.X, _targetedBlock.Value.Y, _targetedBlock.Value.Z),
                    _targetedWireframe);
            }

            _renderer.RenderCrosshair();

            _weaponRenderer?.Render(matrices.View, matrices.Projection);

            float miningTime = 0f;
            float miningProgress = 0f;
            if (_miningTarget.HasValue && _world != null)
            {
                if (_gameMode == GameMode.Creative)
                {
                    miningTime = 0.01f;
                }
                else
                {
                    miningTime = _world.GetBlockMiningTime(_miningTarget.Value.X, _miningTarget.Value.Y, _miningTarget.Value.Z, _ecs.GetPlayerToolSpeedMultiplier());
                }
                miningProgress = _miningProgress;
            }
            _renderer.RenderHotbar(_inventory?.GetHotbarBlocks() ?? new BlockId[HotbarSize], _selectedSlot, miningProgress, miningTime, _inventory?.GetHotbarCounts(), _inventory?.GetHotbarItems());

            if (isUnderwater)
            {
                _renderer.RenderWaterOverlay(WaterOverlayAlpha);
            }

            if (_inventoryOpen)
            {
                _renderer.RenderInventory(
                    _inventory?.GetGridBlocks() ?? new BlockId[Inventory.GridSize],
                    _inventory?.GetGridCounts() ?? new int[Inventory.GridSize],
                    _gameMode,
                    _totalTime,
                    _creativeScrollOffset,
                    _inventory?.HeldBlock ?? BlockId.Air,
                    _inventory?.HeldItem ?? ItemId.None,
                    _inventory?.HeldCount ?? 0,
                    _lastMousePos.X,
                    _lastMousePos.Y,
                    _window.Size.X,
                    _window.Size.Y);
            }

            if (_showFps)
            {
                _renderer!.RenderFps(_currentFps, _ecs!.GetPlayerPosition(), _world!.LoadedChunkCount);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Game] Render error: {ex.Message}");
        }
    }

    private void OnClose()
    {
        Dispose();
    }

    public void Dispose()
    {
        _ecs?.Dispose();
        _world?.Dispose();
        _renderer?.Dispose();
        _weaponRenderer?.Dispose();
        _menu?.Dispose();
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
            _aspectRatio = (float)size.X / size.Y;
    }
}
