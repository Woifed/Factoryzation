using System;
using System.Collections.Generic;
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
    private float _fireCooldown;

    private Vector3Int? _miningTarget;
    private float _miningProgress;

    private readonly List<(Vector3Int Coord, World.ChunkMeshData Mesh)> _meshUpdateBuffer = new();

    private bool _showFps;
    private bool _wireframeMode;
    private int _frameCount;
    private double _fpsTimer;
    private int _currentFps;
    private float _totalTime;

    private const int HotbarSize = 9;
    private const float OpenStorageTopY = 0.6f;
    private Inventory? _inventory;
    private Storage? _openStorage;
    private int _selectedSlot;
    private bool _inventoryOpen;
    private int _openScrollOffset;
    private float _lastInventoryClickTime = -1f;
    private bool _lastClickStartedEmptyHanded;
    private const float DoubleClickThreshold = 0.25f;

    // Left-drag to evenly distribute the held stack across the slots it is dragged
    // over (Minecraft-style split). _dragStorage is the grid the drag started on so
    // slots from other panels are ignored while dragging.
    private bool _isDragging;
    private Storage? _dragStorage;
    private readonly List<int> _dragSlots = new();

    private GameMode _gameMode = GameMode.Survival;

    private Chat _chat = new();
    private bool _chatSuppressNextChar;
    private int _chatSuggestionIndex;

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
    private DroppedItemRenderer? _droppedItemRenderer;
    private FallingTreeManager? _fallingTree;
    private RainRenderer? _rainRenderer;

    private enum WeatherType { Clear, Rain, Thunder, SuperRain }
    private WeatherType _weather = WeatherType.Clear;
    private float _rainSpeed = 38f;
    private float _rainDensity = 0.8f;
    private Vector2 _rainWind = Vector2.Zero;
    private float _superRainBlur;
    private float _lightningFlash;
    private float _lightningTimer;
    private WeatherType _prevWeather = WeatherType.Clear;

    private float _aspectRatio = CameraSyncSystem.DefaultAspectRatio;

    private float _sunExposure;
    private float _totalSunGazeTime;
    private float _permanentBurnIntensity;
    private Vector3 _sunDir;
    private const float SunGazeDotThreshold = 0.995f;
    private const float SunExposureRate = 0.4f;
    private const float SunExposureDecay = 0.04f;
    private const float SunMaxExposure = 2.5f;
    private const float PermanentBurnSmall = 0.3f;
    private const float PermanentBurnMax = 2.5f;
    private const float PermanentBurnSmallTime = 10f;
    private const float PermanentBurnMaxTime = 60f;

    private float _dayTime = 8.0f;
    private const float DayTimeScale = 1.0f / 60.0f;
    private float _dayTimeMultiplier = 1.0f;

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
            _renderer.Resize(size.X, size.Y);

            _rainRenderer = new RainRenderer();
            _rainRenderer.Initialize(_gl);

            _weaponRenderer = new WeaponRenderer(new ResourceLocator());
            _weaponRenderer.Initialize(_gl);

            _droppedItemRenderer = new DroppedItemRenderer(new ResourceLocator());
            _droppedItemRenderer.Initialize(_gl);
            foreach (var item in ItemRegistry.GetAllItems())
                _droppedItemRenderer.LoadItem(item.Id, item.ModelPath);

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
                _keyboard.KeyChar += OnKeyChar;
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

        // Chat is open: only chat-related keys are handled here, everything else is
        // captured as text via the KeyChar event and must NOT affect the game.
        if (_chat != null && _chat.IsOpen)
        {
            if (key == Key.Escape)
            {
                _chat.Close();
                _mouseCaptured = true;
                if (_mouse != null)
                {
                    _lastMousePos = _mouse.Position;
                    _mouse.Cursor.CursorMode = CursorMode.Disabled;
                }
            }
            else if (key == Key.Enter || key == Key.KeypadEnter)
            {
                string submitted = _chat.Submit();
                _mouseCaptured = true;
                if (_mouse != null)
                {
                    _lastMousePos = _mouse.Position;
                    _mouse.Cursor.CursorMode = CursorMode.Disabled;
                }
                if (!string.IsNullOrWhiteSpace(submitted))
                    ExecuteChatCommand(submitted);
            }
            else if (key == Key.Backspace)
            {
                _chat.Backspace();
                _chatSuggestionIndex = 0;
            }
            else if (key == Key.Tab)
            {
                InsertSelectedSuggestion();
            }
            else if (key == Key.Up)
            {
                string[] s = GetSuggestions(_chat.Input);
                if (s.Length > 0)
                {
                    _chatSuggestionIndex--;
                    if (_chatSuggestionIndex < 0) _chatSuggestionIndex = s.Length - 1;
                }
            }
            else if (key == Key.Down)
            {
                string[] s = GetSuggestions(_chat.Input);
                if (s.Length > 0)
                {
                    _chatSuggestionIndex++;
                    if (_chatSuggestionIndex >= s.Length) _chatSuggestionIndex = 0;
                }
            }
            return;
        }

        if (key == Key.Escape)
        {
            if (_inventoryOpen)
            {
                CancelDrag();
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
                CancelDrag();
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

        if (key == Key.Q)
        {
            HandleDropKey();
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
            if (_keyboard.IsKeyPressed(Key.V))
            {
                _wireframeMode = !_wireframeMode;
                _renderer?.SetWireframeMode(_wireframeMode);
                _weaponRenderer?.WireframeMode = _wireframeMode;
            }
            else
            {
                _showFps = !_showFps;
            }
        }
        else if (key == Key.V && _keyboard.IsKeyPressed(Key.F3))
        {
            _wireframeMode = !_wireframeMode;
            _renderer?.SetWireframeMode(_wireframeMode);
            _weaponRenderer?.WireframeMode = _wireframeMode;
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
            if (IsHoldingWeapon())
                _weaponRenderer?.TriggerReload();
        }

        if (key == Key.F)
        {
            if (IsHoldingWeapon())
                _weaponRenderer?.TriggerInspect();
        }

        if (key == Key.T)
        {
            _chat.Open();
            _chatSuggestionIndex = 0;
            _chatSuppressNextChar = true;
            _mouseCaptured = false;
            if (_mouse != null)
                _mouse.Cursor.CursorMode = CursorMode.Normal;
            return;
        }
    }

    private void OnKeyChar(IKeyboard keyboard, char c)
    {
        if (_gameState != GameState.Playing) return;
        if (_chat == null || !_chat.IsOpen) return;
        if (_chatSuppressNextChar)
        {
            _chatSuppressNextChar = false;
            return;
        }
        if (c >= 32 && c != 0xFFFF)
        {
            _chat.AppendChar(c);
            _chatSuggestionIndex = 0;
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

        if (_inventoryOpen && button == MouseButton.Left)
        {
            var pos = mouse.Position;
            bool startedEmptyHanded = _inventory != null && !_inventory.HasHeldItem;
            bool isDouble = _lastInventoryClickTime >= 0f
                && (_totalTime - _lastInventoryClickTime) <= DoubleClickThreshold;
            bool doGather = isDouble && _lastClickStartedEmptyHanded;
            _lastInventoryClickTime = _totalTime;
            _lastClickStartedEmptyHanded = startedEmptyHanded;

            // Double-click (started empty-handed) sweeps matching items into the cursor.
            if (doGather && _inventory.HasHeldItem)
            {
                _inventory.GatherHeld();
                if (_openStorage != null) _inventory.GatherFromOther(_openStorage);
                return;
            }

            // Holding an item over a slot that can accept it: start a left-drag so the
            // stack can be distributed evenly across every slot it is dragged over.
            if (_inventory != null && _inventory.HasHeldItem
                && TryGetInventorySlotAt(pos.X, pos.Y, _window.Size.X, _window.Size.Y, out var dragStorage, out int dragSlot)
                && dragStorage != null
                && dragStorage.CanAccept(dragSlot, _inventory.HeldBlock, _inventory.HeldItem))
            {
                _isDragging = true;
                _dragStorage = dragStorage;
                _dragSlots.Clear();
                _dragSlots.Add(dragSlot);
                return;
            }

            HandleInventoryClick(pos.X, pos.Y, _window.Size.X, _window.Size.Y, false, doGather);
        }
        else if (_inventoryOpen && button == MouseButton.Right)
        {
            var pos = mouse.Position;
            HandleInventoryClick(pos.X, pos.Y, _window.Size.X, _window.Size.Y, true);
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

        // Release after a left-drag: distribute the held stack across the slots it
        // was dragged over. A single slot just receives the whole stack (normal click).
        if (_isDragging && button == MouseButton.Left && _inventory != null && _dragStorage != null)
        {
            FinalizeDrag();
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

        // While left-dragging, collect every slot (from the same storage the drag
        // started on) that can accept the held item into the distribution list.
        if (_isDragging && _inventory != null && _dragStorage != null && _inventory.HasHeldItem)
        {
            if (TryGetInventorySlotAt(position.X, position.Y, _window.Size.X, _window.Size.Y, out var st, out int s)
                && st == _dragStorage
                && _dragStorage.CanAccept(s, _inventory.HeldBlock, _inventory.HeldItem)
                && !_dragSlots.Contains(s))
            {
                _dragSlots.Add(s);
            }
        }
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

        if (_chat != null && _chat.IsOpen) return;

        if (_inventoryOpen && _openStorage != null)
        {
            int scrollDelta = scroll.Y > 0 ? -1 : scroll.Y < 0 ? 1 : 0;
            _openScrollOffset += scrollDelta;
            if (_openScrollOffset < 0) _openScrollOffset = 0;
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

        _fallingTree?.Clear();
        _fallingTree = new FallingTreeManager();

        _ecs?.Dispose();
        _ecs = new WorldFacade();
        var spawnPos = FindSpawnPosition();
        _ecs.CreatePlayer(spawnPos);
        _yaw = -90f;
        _pitch = 0f;

        _inventory = new Inventory(mode);
        _openStorage = mode == GameMode.Creative ? CreativeStorage.Create() : null;
        _openScrollOffset = 0;

        _weaponRenderer?.LoadWeapon(ItemId.MP5, "Models/mp5_bb.bbmodel");
        _weaponRenderer?.LoadWeapon(ItemId.Spear, "Models/Spear.bbmodel");

        _weaponRenderer?.SetWeaponOffset(ItemId.MP5, new ModelOffset
        {
            Position = new Vector3(0.37000006f, -0.57000005f, -0.95999956f),
            Rotation = new Vector3(72f, -48f, 78f),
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
                BlockId.Sand, BlockId.Glass, BlockId.Water, BlockId.DoorDown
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

    private static Vector3 ComputeSunDirection(float timeHours)
    {
        float angle = timeHours / 24.0f * 2.0f * MathF.PI - MathF.PI / 2.0f;
        float sunY = MathF.Sin(angle);
        float sunX = MathF.Cos(angle);
        return Vector3.Normalize(new Vector3(sunX, sunY, 0.3f));
    }

    private static float ComputeDayFactor(float sunY)
    {
        return MathHelper.Clamp(sunY * 2.0f + 0.5f, 0.0f, 1.0f);
    }

    private static Vector3 ComputeSkyColor(float dayFactor)
    {
        Vector3 daySky = new(0.74f, 0.86f, 0.96f);
        Vector3 sunsetSky = new(0.85f, 0.55f, 0.35f);
        Vector3 nightSky = new(0.02f, 0.02f, 0.08f);

        if (dayFactor > 0.6f)
            return Vector3.Lerp(sunsetSky, daySky, (dayFactor - 0.6f) / 0.4f);
        if (dayFactor > 0.2f)
            return Vector3.Lerp(nightSky, sunsetSky, (dayFactor - 0.2f) / 0.4f);
        return nightSky;
    }

    private static Vector3 ComputeZenithColor(float dayFactor)
    {
        Vector3 dayZenith = new(0.35f, 0.55f, 0.92f);
        Vector3 sunsetZenith = new(0.15f, 0.10f, 0.25f);
        Vector3 nightZenith = new(0.005f, 0.005f, 0.03f);

        if (dayFactor > 0.6f)
            return Vector3.Lerp(sunsetZenith, dayZenith, (dayFactor - 0.6f) / 0.4f);
        if (dayFactor > 0.2f)
            return Vector3.Lerp(nightZenith, sunsetZenith, (dayFactor - 0.2f) / 0.4f);
        return nightZenith;
    }

    private static Vector3 ComputeSunsetColor(float dayFactor)
    {
        Vector3 dayMid = new(0.55f, 0.72f, 0.92f);
        Vector3 sunsetMid = new(0.45f, 0.25f, 0.55f);
        Vector3 nightMid = new(0.01f, 0.01f, 0.05f);

        if (dayFactor > 0.6f)
            return Vector3.Lerp(sunsetMid, dayMid, (dayFactor - 0.6f) / 0.4f);
        if (dayFactor > 0.2f)
            return Vector3.Lerp(nightMid, sunsetMid, (dayFactor - 0.2f) / 0.4f);
        return nightMid;
    }

    private static Vector3 ComputeFogColor(float dayFactor)
    {
        Vector3 dayFog = new(0.52f, 0.73f, 0.92f);
        Vector3 sunsetFog = new(0.75f, 0.45f, 0.30f);
        Vector3 nightFog = new(0.01f, 0.01f, 0.05f);

        if (dayFactor > 0.6f)
            return Vector3.Lerp(sunsetFog, dayFog, (dayFactor - 0.6f) / 0.4f);
        if (dayFactor > 0.2f)
            return Vector3.Lerp(nightFog, sunsetFog, (dayFactor - 0.2f) / 0.4f);
        return nightFog;
    }

    private static float ComputeAmbient(float dayFactor)
    {
        return MathHelper.Lerp(0.03f, 0.4f, dayFactor);
    }

    private static float ComputeDiffuse(float dayFactor)
    {
        return MathHelper.Lerp(0.02f, 0.6f, dayFactor);
    }

    private void OnUpdate(double dt)
    {
        if (!_initialized) return;

        try
        {
            float deltaTime = MathF.Min((float)dt, MaxDeltaTime);
            _totalTime += deltaTime;
            _dayTime += deltaTime * DayTimeScale * _dayTimeMultiplier;
            if (_dayTime >= 24.0f) _dayTime -= 24.0f;

            _sunDir = ComputeSunDirection(_dayTime);

            UpdateRainWeather(deltaTime);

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

            Vector3 moveInput = Vector3.Zero;
            if (!_chat.IsOpen && _keyboard != null)
            {
                if (_keyboard.IsKeyPressed(Key.W)) moveInput.Z += 1;
                if (_keyboard.IsKeyPressed(Key.S)) moveInput.Z -= 1;
                if (_keyboard.IsKeyPressed(Key.A)) moveInput.X -= 1;
                if (_keyboard.IsKeyPressed(Key.D)) moveInput.X += 1;
            }

            bool spaceHeld = !_chat.IsOpen && (_keyboard?.IsKeyPressed(Key.Space) ?? false);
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

            bool sprintHeld = !_chat.IsOpen && (_keyboard?.IsKeyPressed(Key.ControlLeft) ?? false);
            bool crouchHeld = !_chat.IsOpen && (_keyboard?.IsKeyPressed(Key.ShiftLeft) ?? false);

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
            Vector2 weatherWind = _weather == WeatherType.SuperRain
                ? _rainWind
                : Vector2.Zero;

            // Don't push the player with weather wind while underground / under
            // a roof: cast upward and cancel the wind if the sky is blocked.
            if (weatherWind != Vector2.Zero)
            {
                var pEye = _ecs.GetPlayerEyePosition();
                bool skyBlocked = _world.Raycast(pEye.Value, Vector3.UnitY, 64f, out _, out _, out _);
                if (skyBlocked)
                    weatherWind = Vector2.Zero;
            }
            float moveSpeedScale = _weather == WeatherType.Thunder ? 0.8f : 1.0f;
            _ecs.UpdateSystems(deltaTime, _world!, _aspectRatio, weatherWind, moveSpeedScale);
            _ecs.UpdateItems(deltaTime, _world!, _ecs.GetPlayerPosition(), _inventory!);

            float yawRad = _yaw * MathHelper.Deg2Rad;
            float pitchRad = _pitch * MathHelper.Deg2Rad;
            Vector3 forward = Vector3.Normalize(new Vector3(
                MathF.Cos(pitchRad) * MathF.Cos(yawRad),
                MathF.Sin(pitchRad),
                MathF.Cos(pitchRad) * MathF.Sin(yawRad)));
            float sunDot = Vector3.Dot(forward, _sunDir);
            var eye = _ecs.GetPlayerEyePosition();
            bool eyeUnderwater = _world.GetBlock((int)MathF.Floor(eye.Value.X), (int)MathF.Floor(eye.Value.Y), (int)MathF.Floor(eye.Value.Z)) == BlockId.Water;
            bool sunBlocked = _world.Raycast(eye.Value, _sunDir, 200f, out _, out _, out _);
            bool sunAboveHorizon = _sunDir.Y > 0.05f;
            if (sunDot > SunGazeDotThreshold && !eyeUnderwater && !sunBlocked && sunAboveHorizon)
            {
                float heightFactor = MathHelper.Clamp((_sunDir.Y - 0.05f) / 0.5f, 0.0f, 1.0f);
                _sunExposure = MathF.Min(SunMaxExposure * heightFactor, _sunExposure + SunExposureRate * heightFactor * deltaTime);
                _totalSunGazeTime += deltaTime * heightFactor;
                if (_totalSunGazeTime < PermanentBurnSmallTime)
                    _permanentBurnIntensity = 0f;
                else if (_totalSunGazeTime >= PermanentBurnMaxTime)
                    _permanentBurnIntensity = PermanentBurnMax;
                else
                {
                    float t = (_totalSunGazeTime - PermanentBurnSmallTime) / (PermanentBurnMaxTime - PermanentBurnSmallTime);
                    _permanentBurnIntensity = PermanentBurnSmall + t * (PermanentBurnMax - PermanentBurnSmall);
                }
            }
            else
            {
                _sunExposure *= MathF.Exp(-SunExposureDecay * deltaTime);
            }

            _world.UpdateChunksAroundPlayer(_ecs.GetPlayerPosition());
            _world.UpdateTreeGrowth(deltaTime);
            int wasActive = _fallingTree?.ActiveCount ?? 0;
            _fallingTree?.Update(deltaTime, _world);
            if (wasActive > 0 && (_fallingTree == null || _fallingTree.ActiveCount == 0) && _gameMode == GameMode.Survival)
            {
                int trunkDrops = _fallingTree?.ConsumeTrunkDrops() ?? 0;
                if (trunkDrops > 0)
                {
                    Vector3 pivot = _fallingTree!.BreakPivot;
                    Vector3 center = new Vector3(pivot.X, pivot.Y, pivot.Z);
                    while (trunkDrops > 0)
                    {
                        int stack = System.Math.Min(trunkDrops, Inventory.MaxStackSize);
                        SpawnItemDrop(BlockId.Wood, center, stack);
                        trunkDrops -= stack;
                    }
                }
            }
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

        bool holdingWeapon = IsHoldingWeapon();
        CameraSyncSystem.AimActive = holdingWeapon && rightDown;

        if (holdingWeapon && _weaponRenderer != null)
        {
            HandleWeaponActions(deltaTime, leftDown, leftClicked, rightDown, rightClicked);
            return;
        }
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

                BlockId targetBlock = _world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z);
                if (BlockClassifier.IsTreeWood(targetBlock) && HasAdjacentRoots(hitBlock.X, hitBlock.Y, hitBlock.Z))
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
                        BreakBlockWithTreeFall(hitBlock.X, hitBlock.Y, hitBlock.Z);
                        _miningProgress = 0f;
                    }
                    else
                    {
                        _miningProgress += deltaTime;
                        if (_miningProgress >= CreativeInstantMineTime)
                        {
                            BreakBlockWithTreeFall(hitBlock.X, hitBlock.Y, hitBlock.Z);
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
                        BlockId coverMat = _world.GetMaterial(hitBlock.X, hitBlock.Y, hitBlock.Z);
                        BreakBlockWithTreeFall(hitBlock.X, hitBlock.Y, hitBlock.Z);
                        if (_fallingTree == null || _fallingTree.ActiveCount == 0)
                        {
                            Vector3 center = new Vector3(hitBlock.X + 0.5f, hitBlock.Y + 0.5f, hitBlock.Z + 0.5f);
                            SpawnItemDrop(minedBlock, center, 1);
                            if (BlockClassifier.IsCoverTarget(minedBlock) && coverMat != BlockId.Air)
                                SpawnItemDrop(coverMat, center, 1);
                        }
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
                BlockId targetedBlock = _world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z);
                if (BlockClassifier.IsDoor(targetedBlock))
                {
                    ushort curVariant = _world.GetVariant(hitBlock.X, hitBlock.Y, hitBlock.Z);
                    ushort newVariant = (ushort)(curVariant ^ 2);
                    _world.SetBlockWithVariant(hitBlock.X, hitBlock.Y, hitBlock.Z, targetedBlock, newVariant);

                    BlockId otherHalf = targetedBlock == BlockId.DoorDown ? BlockId.DoorUp : BlockId.DoorDown;
                    int otherY = targetedBlock == BlockId.DoorDown ? hitBlock.Y + 1 : hitBlock.Y - 1;
                    BlockId existingOther = _world.GetBlock(hitBlock.X, otherY, hitBlock.Z);
                    if (existingOther == otherHalf)
                    {
                        ushort otherVariant = _world.GetVariant(hitBlock.X, otherY, hitBlock.Z);
                        ushort newOtherVariant = (ushort)(otherVariant ^ 2);
                        _world.SetBlockWithVariant(hitBlock.X, otherY, hitBlock.Z, otherHalf, newOtherVariant);
                    }
                    return;
                }

                // Cover mechanic: right-clicking a stair / half-block / vertical half-block
                // while holding a normal block overrides its texture with the held block's
                // texture. In survival this spends 1 block from the stack.
                // A stair/half-block held in hand places normally (like shift); an
                // inappropriate block does nothing.
                if (BlockClassifier.IsCoverTarget(targetedBlock))
                {
                    bool shiftHeld = _keyboard?.IsKeyPressed(Key.ShiftLeft) ?? false;
                    if (!shiftHeld)
                    {
                        if (!_inventory.HasBlock(_selectedSlot))
                            return;

                        BlockId held = _inventory.GetBlock(_selectedSlot);
                        if (BlockClassifier.IsCoverTarget(held))
                        {
                            // placing a stair/half-block/vertical half-block onto one of these
                            // falls through to normal block placement below.
                        }
                        else if (BlockClassifier.IsCoverMaterial(held))
                        {
                            BlockId existing = _world.GetMaterial(hitBlock.X, hitBlock.Y, hitBlock.Z);
                            if (existing == BlockId.Air)
                            {
                                _world.SetBlockMaterial(hitBlock.X, hitBlock.Y, hitBlock.Z, held);
                                _inventory.ConsumeBlock(_selectedSlot);
                            }
                            return;
                        }
                        else
                        {
                            return;
                        }
                    }
                }

                int px = hitBlock.X + hitNormal.X;
                int py = hitBlock.Y + hitNormal.Y;
                int pz = hitBlock.Z + hitNormal.Z;

                var playerBox = _ecs.GetPlayerBoundingBox();
                bool overlaps = false;

                BlockId blockToPlace = _inventory.GetBlock(_selectedSlot);
                if (blockToPlace != BlockId.Air && _inventory.HasBlock(_selectedSlot))
                {
                    var placeHitbox = BlockRegistry.GetHitbox(blockToPlace);
                    ushort placeVariant = 0;
                    if (blockToPlace == BlockId.DoorDown)
                    {
                        if (hitNormal.X > 0.5f || hitNormal.X < -0.5f)
                            placeVariant = 0;
                        else if (hitNormal.Z > 0.5f || hitNormal.Z < -0.5f)
                            placeVariant = 1;
                        else
                        {
                            float offsetX = hitPoint.X - (hitBlock.X + 0.5f);
                            float offsetZ = hitPoint.Z - (hitBlock.Z + 0.5f);
                            placeVariant = MathF.Abs(offsetX) >= MathF.Abs(offsetZ) ? (ushort)0 : (ushort)1;
                        }
                    }
                    else if (blockToPlace == BlockId.HorizontalPlate)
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
                    else if (blockToPlace == BlockId.Stair)
                    {
                        bool upsideDown = DetermineStairUpsideDown(hitNormal, hitPoint, hitBlock);
                        ushort stairDir = DetermineStairDirection(_world, px, py, pz, moveInput.Yaw, upsideDown);
                        placeVariant = (ushort)(stairDir | (upsideDown ? 0x10 : 0));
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

                    if (!overlaps && blockToPlace == BlockId.DoorDown)
                    {
                        Vector3 placePosTop = new Vector3(px, py + 1, pz);
                        var topAABBs = BlockRegistry.GetHitbox(BlockId.DoorUp).GetLocalAABBs(placeVariant);
                        foreach (var localAABB in topAABBs)
                        {
                            AABB blockBox = new(placePosTop + localAABB.Min, placePosTop + localAABB.Max);
                            if (playerBox.Intersects(blockBox))
                            {
                                overlaps = true;
                                break;
                            }
                        }
                    }
                }

                if (!overlaps && blockToPlace != BlockId.Air && _inventory.HasBlock(_selectedSlot))
                {
                    if (!BlockClassifier.IsReplaceable(_world.GetBlock(px, py, pz)))
                        goto skipPlace;

                    if (blockToPlace == BlockId.DoorDown)
                    {
                        if (!BlockClassifier.IsReplaceable(_world.GetBlock(px, py + 1, pz)))
                            goto skipPlace;

                        ushort doorVariant;
                        if (hitNormal.X > 0.5f)
                            doorVariant = 0;
                        else if (hitNormal.X < -0.5f)
                            doorVariant = 0;
                        else if (hitNormal.Z > 0.5f)
                            doorVariant = 1;
                        else if (hitNormal.Z < -0.5f)
                            doorVariant = 1;
                        else
                        {
                            float offsetX = hitPoint.X - (hitBlock.X + 0.5f);
                            float offsetZ = hitPoint.Z - (hitBlock.Z + 0.5f);
                            doorVariant = MathF.Abs(offsetX) >= MathF.Abs(offsetZ) ? (ushort)0 : (ushort)1;
                        }

                        _world.SetBlockWithVariant(px, py, pz, BlockId.DoorDown, doorVariant);
                        _world.SetBlockWithVariant(px, py + 1, pz, BlockId.DoorUp, doorVariant);
                    }
                    else if (blockToPlace == BlockId.HorizontalPlate)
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
                    else if (blockToPlace == BlockId.Stair)
                    {
                        bool upsideDown = DetermineStairUpsideDown(hitNormal, hitPoint, hitBlock);
                        ushort stairDir = DetermineStairDirection(_world, px, py, pz, moveInput.Yaw, upsideDown);
                        ushort variant = (ushort)(stairDir | (upsideDown ? 0x10 : 0));
                        _world.SetBlockWithVariant(px, py, pz, blockToPlace, variant);
                    }
                    else
                    {
                        _world.SetBlock(px, py, pz, blockToPlace);
                    }

                    _inventory.ConsumeBlock(_selectedSlot);
                }

            skipPlace:
                ;
            }
        }
    }

    private bool IsHoldingWeapon()
    {
        if (_inventory == null || !_inventory.IsItem(_selectedSlot)) return false;
        var id = _inventory.GetItem(_selectedSlot);
        return ItemRegistry.Get(id).Category == ItemCategory.Weapon;
    }

    private float GetHeldWeaponAttackSpeed()
    {
        if (_inventory == null || !_inventory.IsItem(_selectedSlot)) return 4f;
        return ItemRegistry.Get(_inventory.GetItem(_selectedSlot)).AttackSpeed;
    }

    private void HandleWeaponActions(float deltaTime, bool leftDown, bool leftClicked, bool rightDown, bool rightClicked)
    {
        var wr = _weaponRenderer!;

        wr.TriggerAim(rightDown);

        _fireCooldown -= deltaTime;
        if (leftDown && _fireCooldown <= 0f)
        {
            wr.TriggerShoot();
            float attackSpeed = GetHeldWeaponAttackSpeed();
            _fireCooldown = attackSpeed > 0f ? 1f / attackSpeed : 0.25f;
        }
    }

    private static bool DetermineStairUpsideDown(Vector3Int hitNormal, Vector3 hitPoint, Vector3Int hitBlock)
    {
        if (hitNormal.Y > 0.5f)
            return false;
        if (hitNormal.Y < -0.5f)
            return true;

        float localY = hitPoint.Y - hitBlock.Y;
        return localY > 0.5f;
    }

    private static ushort DetermineStairDirection(VoxelWorld world, int px, int py, int pz, float yaw, bool upsideDown)
    {
        float yawRad = yaw * MathHelper.Deg2Rad;
        float dirX = MathF.Cos(yawRad);
        float dirZ = MathF.Sin(yawRad);

        ushort baseDir;
        if (MathF.Abs(dirX) >= MathF.Abs(dirZ))
            baseDir = dirX > 0 ? (ushort)StairDirection.West : (ushort)StairDirection.East;
        else
            baseDir = dirZ > 0 ? (ushort)StairDirection.North : (ushort)StairDirection.South;

        // asc = direction we ascend toward (the high side). facing = opposite (the low side).
        (int dx, int dz) asc = AscendVector(baseDir);

        // --- Step 1: two perpendicular straight stairs on ADJACENT sides. ---
        // A square frame (or any 90° turn) meets the placed block on its side faces, not on
        // its low/high axis. The raised quadrant points to (armA + armB). Outer vs inner is
        // decided geometrically: if both runs continue toward the frame interior (same
        // diagonal as the corner) it is an OUTER corner, otherwise an INNER one.
        (int, int, int)[] sides =
        [
            (0, -1, 0), // North
            (1, 0, 1),  // East
            (0, 1, 2),  // South
            (-1, 0, 3), // West
        ];
        int[] nDirAt = new int[4];
        for (int i = 0; i < 4; i++)
        {
            int nx = px + sides[i].Item1, nz = pz + sides[i].Item2;
            nDirAt[i] = -1;
            if (world.GetBlock(nx, py, nz) != BlockId.Stair)
                continue;
            ushort nv = world.GetVariant(nx, py, nz);
            if (((nv & 0x10) != 0) != upsideDown)
                continue;
            ushort d = (ushort)(nv & 0x0F);
            if (d > 3)
                continue; // neighbor must itself be a straight stair
            nDirAt[i] = d;
        }

        // adjacent side pairs: (N,E), (E,S), (S,W), (W,N)
        (int, int)[] adjPairs = [(0, 1), (1, 2), (2, 3), (3, 0)];
        foreach (var p in adjPairs)
        {
            int da = nDirAt[p.Item1], db = nDirAt[p.Item2];
            if (da < 0 || db < 0)
                continue;
            if ((da <= 1) == (db <= 1))
                continue; // the two runs must be perpendicular

            int cx = sides[p.Item1].Item1 + sides[p.Item2].Item1;
            int cz = sides[p.Item1].Item2 + sides[p.Item2].Item2;

            // Direction each run continues away from the corner (its ascend vector).
            var va = AscendVector((ushort)da);
            var vb = AscendVector((ushort)db);
            bool isOuter = (va.Item1 + vb.Item1) * cx + (va.Item2 + vb.Item2) * cz < 0;

            StairDirection baseCorner;
            if (cx < 0 && cz < 0) baseCorner = StairDirection.NorthWest;
            else if (cx > 0 && cz < 0) baseCorner = StairDirection.NorthEast;
            else if (cx < 0 && cz > 0) baseCorner = StairDirection.SouthWest;
            else baseCorner = StairDirection.SouthEast;

            if (isOuter)
                return (ushort)baseCorner;

            // Inner corner: the paired inner variant of the same corner (raised L
            // shape), offset by 4 from the outer variant.
            return (ushort)((ushort)baseCorner + 4);
        }

        // --- Step 2: single straight stair on low/high side (original behaviour). ---
        // side 0 = low side  -> OUTER corner
        // side 1 = high side -> INNER corner
        for (int side = 0; side < 2; side++)
        {
            int sx = side == 0 ? -asc.dx : asc.dx;
            int sz = side == 0 ? -asc.dz : asc.dz;
            int nx = px + sx, nz = pz + sz;
            if (world.GetBlock(nx, py, nz) != BlockId.Stair)
                continue;
            ushort nv = world.GetVariant(nx, py, nz);
            if (((nv & 0x10) != 0) != upsideDown)
                continue;
            ushort nDir = (ushort)(nv & 0x0F);
            if (nDir > 3)
                continue; // neighbor must itself be a straight stair
            if (!IsPerpendicular(baseDir, nDir))
                continue; // the two stairs must turn 90°
            if (!IsCornerConnectionValid(world, px, py, pz, baseDir, upsideDown, nDir))
                continue; // second neighbor forbids a corner here

            // For an OUTER corner (side 0) the convex tip sits on the opposite
            // corner from the inner one, so invert the directions first.
            ushort ca = side == 0 ? OppositeDir(baseDir) : baseDir;
            ushort cb = side == 0 ? OppositeDir(nDir) : nDir;
            StairDirection corner = CombineCorner(ca, cb);
            ushort result = (ushort)corner;
            if (side == 1)
                result += 4; // inner corner variants are offset by 4
            return result;
        }

        return baseDir;
    }

    private static (int dx, int dz) AscendVector(ushort dir) => dir switch
    {
        0 => (0, -1), // North ascends toward -z
        1 => (0, 1),  // South ascends toward +z
        2 => (1, 0),  // East ascends toward +x
        3 => (-1, 0), // West ascends toward -x
        _ => (0, 0)
    };

    private static bool IsPerpendicular(ushort a, ushort b)
    {
        // North/South lie on the z-axis (<=1), East/West on the x-axis (>1).
        bool aOnZ = a <= 1;
        bool bOnZ = b <= 1;
        return aOnZ != bOnZ;
    }

    private static ushort OppositeDir(ushort dir) => dir switch
    {
        0 => 1, // North <-> South
        1 => 0,
        2 => 3, // East  <-> West
        3 => 2,
        _ => dir
    };

    private static StairDirection CombineCorner(ushort a, ushort b)
    {
        bool north = a == 0 || b == 0;
        bool south = a == 1 || b == 1;
        bool east = a == 2 || b == 2;
        bool west = a == 3 || b == 3;
        if (north && east) return StairDirection.NorthEast;
        if (north && west) return StairDirection.NorthWest;
        if (south && east) return StairDirection.SouthEast;
        if (south && west) return StairDirection.SouthWest;
        return (StairDirection)a;
    }

    private static bool IsCornerConnectionValid(VoxelWorld world, int px, int py, int pz,
        ushort baseDir, bool upsideDown, ushort neighborDir)
    {
        // The corner is only valid when the block on the neighbor's facing side is
        // NOT a straight stair continuing our own run. This is the second neighbor
        // that must be present in the correct configuration for a genuine corner.
        (int dx, int dz) nAsc = AscendVector(neighborDir);
        int bx = px - nAsc.dx;
        int bz = pz - nAsc.dz;
        if (world.GetBlock(bx, py, bz) != BlockId.Stair)
            return true;
        ushort v = world.GetVariant(bx, py, bz);
        if (((v & 0x10) != 0) != upsideDown)
            return true;
        ushort bDir = (ushort)(v & 0x0F);
        // Same ascent as us -> the neighbor is part of a straight continuation -> no corner.
        return bDir != baseDir;
    }

    private void BreakBlockWithTreeFall(int x, int y, int z)
    {
        BlockId block = _world!.GetBlock(x, y, z);

        if (BlockClassifier.IsDoor(block))
        {
            _world.SetBlock(x, y, z, BlockId.Air);
            BlockId otherHalf = block == BlockId.DoorDown ? BlockId.DoorUp : BlockId.DoorDown;
            int otherY = block == BlockId.DoorDown ? y + 1 : y - 1;
            if (_world.GetBlock(x, otherY, z) == otherHalf)
                _world.SetBlock(x, otherY, z, BlockId.Air);
            return;
        }

        if (BlockClassifier.IsRoot(block))
        {
            _world.SetBlock(x, y, z, BlockId.Air);
            return;
        }

        if (BlockClassifier.IsTreeWood(block) && HasAdjacentRoots(x, y, z))
        {
            return;
        }

        if (BlockClassifier.IsTreeWood(block))
        {
            _fallingTree!.TriggerTreeFall(x, y, z, _world!);
        }
        else
        {
            _world.SetBlock(x, y, z, BlockId.Air);
        }
    }

    private void SpawnItemDrop(BlockId block, Vector3 center, int count)
    {
        if (block == BlockId.Air || _ecs == null) return;
        float vx = (float)(Random.Shared.NextDouble() - 0.5) * 2.5f;
        float vz = (float)(Random.Shared.NextDouble() - 0.5) * 2.5f;
        float vy = 3.0f + (float)Random.Shared.NextDouble() * 1.5f;
        _ecs.CreateItem(center, block, count, new Vector3(vx, vy, vz));
    }

    private void HandleDropKey()
    {
        if (_inventory == null || _ecs == null) return;

        bool shift = _keyboard != null
            && (_keyboard.IsKeyPressed(Key.ShiftLeft) || _keyboard.IsKeyPressed(Key.ShiftRight));

        if (_inventoryOpen)
        {
            // Drop the item under the cursor: prefer the hovered slot, otherwise the
            // held (cursor) stack. No shift drops a single item, shift drops the whole
            // stack.
            if (TryGetInventorySlotAt(_lastMousePos.X, _lastMousePos.Y, _window.Size.X, _window.Size.Y,
                    out var hoveredStorage, out int hoveredSlot)
                && hoveredStorage != null
                && hoveredStorage.HasContent(hoveredSlot))
            {
                int available = hoveredStorage.GetCount(hoveredSlot);
                int take = shift ? available : 1;
                var removed = hoveredStorage.RemoveFromSlot(hoveredSlot, take);
                DropToWorld(removed.Block, removed.Item, removed.Count);
                return;
            }

            // Fallback: drop the held (cursor) stack.
            int takeHeld = shift ? _inventory.HeldCount : 1;
            var (block, item, count) = _inventory.TakeFromHeld(takeHeld);
            DropToWorld(block, item, count);
            return;
        }

        // Inventory closed: drop the selected hotbar slot's content.
        int slot = _selectedSlot;
        if (!_inventory.HasContent(slot)) return;
        // In creative mode the hotbar blocks are effectively infinite sources, so
        // dropping them would just empty the slot with nothing to refill it.
        if (_inventory.IsCreative && !_inventory.IsItem(slot)) return;
        int avail = _inventory.GetCount(slot);
        int takeCount = shift ? avail : 1;
        var removedClosed = _inventory.Grid.RemoveFromSlot(slot, takeCount);
        DropToWorld(removedClosed.Block, removedClosed.Item, removedClosed.Count);
    }

    private void DropToWorld(BlockId block, ItemId item, int count)
    {
        if (count <= 0 || _ecs == null) return;
        if (block == BlockId.Air && item == ItemId.None) return;

        Vector3 basePos = _ecs.GetPlayerPosition() + new Vector3(0f, 1.2f, 0f);
        Vector3 forward = GetPlayerForward();
        Vector3 spawn = basePos + forward * 0.8f;

        float vx = forward.X * 2.5f + (float)(Random.Shared.NextDouble() - 0.5f) * 1.5f;
        float vz = forward.Z * 2.5f + (float)(Random.Shared.NextDouble() - 0.5f) * 1.5f;
        float vy = 3.5f;
        Vector3 velocity = new Vector3(vx, vy, vz);

        if (block != BlockId.Air)
            _ecs.CreateItem(spawn, block, count, velocity);
        else
            _ecs.CreateItem(spawn, item, count, velocity);
    }

    private Vector3 GetPlayerForward()
    {
        if (_ecs == null) return new Vector3(0f, 0f, -1f);
        var moveInput = _ecs.GetPlayerInput();
        var (forward, _, _) = CameraSyncSystem.GetOrientation(moveInput);
        return Vector3.Normalize(forward);
    }

    private bool HasAdjacentRoots(int x, int y, int z)
    {
        for (int dx = -1; dx <= 1; dx++)
        for (int dz = -1; dz <= 1; dz++)
        {
            if (dx == 0 && dz == 0) continue;
            BlockId neighbor = _world!.GetBlock(x + dx, y, z + dz);
            if (BlockClassifier.IsRoot(neighbor))
                return true;
        }
        return false;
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

            var hitbox = BlockRegistry.GetHitbox(_targetedBlockId);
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

        _weaponRenderer.SetCameraRotation(_yaw, _pitch);
        _weaponRenderer.Update(deltaTime);
    }

    private void HandleInventoryClick(float mouseX, float mouseY, int screenW, int screenH, bool rightClick, bool doubleClick = false)
    {
        if (_inventory == null) return;

        // Double-click with a partial held stack: sweep every matching item from all
        // open storages into the cursor. Items are only ever moved, never created, so
        // this cannot duplicate or lose anything.
        if (doubleClick && _inventory.HasHeldItem)
        {
            _inventory.GatherHeld();
            if (_openStorage != null) _inventory.GatherFromOther(_openStorage);
            return;
        }

        float nx = (mouseX / screenW) * 2f - 1f;
        float ny = 1f - (mouseY / screenH) * 2f;

        float slotW = 0.08f;
        float slotH = slotW * 8f / 5f;
        float gap = 0.006f;

        float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
        float gridX = -gridWidth / 2f;

        if (_openStorage != null)
        {
            if (_openStorage.Kind == StorageKind.Creative)
            {
                float startY = OpenStorageTopY + _openScrollOffset * (slotH + gap);

                for (int i = 0; i < _openStorage.Size; i++)
                {
                    if (!_openStorage.HasContent(i)) continue;

                    int col = i % Inventory.GridCols;
                    int row = i / Inventory.GridCols;

                    float x = gridX + col * (slotW + gap);
                    float y = startY - row * (slotH + gap);

                    if (y < -1.1f || y > 0.9f) continue;

                    if (nx >= x && nx <= x + slotW && ny >= y && ny <= y + slotH)
                    {
                        if (_inventory.HasHeldItem)
                        {
                            _inventory.ClearHeld();
                            return;
                        }
                        _inventory.TakeFromStorage(_openStorage, i, rightClick);
                        return;
                    }
                }
            }
            else
            {
                float startY = OpenStorageTopY;
                for (int row = 0; row < _openStorage.Rows; row++)
                {
                    for (int col = 0; col < Inventory.GridCols; col++)
                    {
                        int slot = (_openStorage.Rows - 1 - row) * Inventory.GridCols + col;
                        float x = gridX + col * (slotW + gap);
                        float y = startY - row * (slotH + gap);

                        if (nx >= x && nx <= x + slotW && ny >= y && ny <= y + slotH)
                        {
                            if (rightClick) _inventory.TakeFromStorage(_openStorage, slot, true);
                            else _inventory.TakeFromStorage(_openStorage, slot, false);
                            return;
                        }
                    }
                }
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
                    if (rightClick) _inventory.PickUpSlotRight(slot);
                    else _inventory.PickUpSlot(slot);
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Returns the inventory slot currently under the mouse cursor, together with the
    /// storage it belongs to. Only placeable storages are considered: the player grid
    /// and any open, non-read-only container (e.g. a chest). The creative menu is an
    /// infinite source and can never receive items, so it is ignored.
    /// </summary>
    private bool TryGetInventorySlotAt(float mouseX, float mouseY, int screenW, int screenH, out Storage? storage, out int slot)
    {
        storage = null;
        slot = -1;

        float nx = (mouseX / screenW) * 2f - 1f;
        float ny = 1f - (mouseY / screenH) * 2f;

        float slotW = 0.08f;
        float slotH = slotW * 8f / 5f;
        float gap = 0.006f;

        float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
        float gridX = -gridWidth / 2f;

        if (_openStorage != null && !_openStorage.IsReadOnly)
        {
            float startY = OpenStorageTopY;
            for (int row = 0; row < _openStorage.Rows; row++)
            {
                for (int col = 0; col < Inventory.GridCols; col++)
                {
                    int s = (_openStorage.Rows - 1 - row) * Inventory.GridCols + col;
                    float x = gridX + col * (slotW + gap);
                    float y = startY - row * (slotH + gap);
                    if (nx >= x && nx <= x + slotW && ny >= y && ny <= y + slotH)
                    {
                        storage = _openStorage;
                        slot = s;
                        return true;
                    }
                }
            }
        }

        float playerGridY = -0.448f;
        for (int row = 0; row < Inventory.GridRows; row++)
        {
            for (int col = 0; col < Inventory.GridCols; col++)
            {
                int s = (Inventory.GridRows - 1 - row) * Inventory.GridCols + col;
                float x = gridX + col * (slotW + gap);
                float y = playerGridY - row * (slotH + gap);
                if (nx >= x && nx <= x + slotW && ny >= y && ny <= y + slotH)
                {
                    storage = _inventory!.Grid;
                    slot = s;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Finish a left-drag by splitting the held stack evenly across every slot it was
    /// dragged over. The base amount is <c>held / n</c>; any remainder is given to the
    /// last slots so e.g. 64 over 3 slots becomes 21 / 21 / 22. A single slot (a plain
    /// click) simply receives the whole stack.
    /// </summary>
    private void FinalizeDrag()
    {
        if (_inventory == null || _dragStorage == null) return;

        int n = _dragSlots.Count;
        if (n == 1)
        {
            _inventory.PlaceHeld(_dragSlots[0]);
        }
        else if (n > 1)
        {
            int total = _inventory.HeldCount;
            int baseCount = total / n;
            int remainder = total % n;
            for (int i = 0; i < n; i++)
            {
                // Even split with the remainder on the last slots. When there are
                // fewer items than slots, front-fill (first cells get 1, rest stay
                // empty) instead of cancelling the whole drag.
                int give = baseCount == 0
                    ? (i < total ? 1 : 0)
                    : baseCount + (i >= n - remainder ? 1 : 0);
                if (give <= 0) continue;
                _inventory.PlaceDrag(_dragStorage, _dragSlots[i], give);
            }
        }

        _isDragging = false;
        _dragStorage = null;
        _dragSlots.Clear();
    }

    private void CancelDrag()
    {
        _isDragging = false;
        _dragStorage = null;
        _dragSlots.Clear();
    }

    private const float MaxRainParticles = 20000f;

    // Evolving weather: speed, density and wind vary smoothly over time (gusts)
    // so the rain never looks perfectly uniform or static.
    private void UpdateRainWeather(float dt)
    {
        float t = _totalTime;

        // Speed gusts: layered sines give irregular but smooth variation.
        float speedGust = 0.5f + 0.5f * MathF.Sin(t * 0.27f) * MathF.Sin(t * 0.13f + 1.3f);

        // Density gusts: weaker/denser rain alternating.
        float densGust = 0.5f + 0.5f * MathF.Sin(t * 0.19f + 0.7f);

        // Wind: slowly rotating direction with a pulsing strength.
        float windAngle = t * 0.05f;
        float windStrength = 5f + 11f * (0.5f + 0.5f * MathF.Sin(t * 0.11f + 2.1f));

        if (_weather == WeatherType.Thunder)
        {
            // Thunderstorm: rain falls faster and denser, wind blows much harder.
            _rainSpeed = 50f + 34f * speedGust;
            _rainDensity = (13000f + 2000f * densGust) / MaxRainParticles;
            _rainWind = new Vector2(MathF.Cos(windAngle), MathF.Sin(windAngle)) * (windStrength + 28f + 16f * densGust);

            // Random lightning: strikes roughly every few minutes, like real storms.
            // On entering the storm, schedule the first strike after a delay.
            if (_prevWeather != WeatherType.Thunder)
                _lightningTimer = 120f + (float)Random.Shared.NextDouble() * 120f;
            if (_lightningTimer <= 0f && _lightningFlash <= 0f)
            {
                _lightningFlash = 1f;
                _lightningTimer = 120f + (float)Random.Shared.NextDouble() * 120f;
            }
            _lightningTimer -= dt;
            _lightningFlash = MathF.Max(0f, _lightningFlash - dt * 4f);
        }
        else if (_weather == WeatherType.SuperRain)
        {
            // Rainworld-style super rain: extremely fast and dense, hard wind, no lightning.
            _rainSpeed = 110f + 60f * speedGust;
            _rainDensity = 1f;
            _rainWind = new Vector2(MathF.Cos(windAngle), MathF.Sin(windAngle)) * (windStrength + 40f + 20f * densGust);
            _lightningFlash = 0f;
            _lightningTimer = 0f;
        }
        else if (_weather == WeatherType.Rain)
        {
            _rainSpeed = 28f + 26f * speedGust;
            _rainDensity = (6000f + 2000f * densGust) / MaxRainParticles;
            _rainWind = new Vector2(MathF.Cos(windAngle), MathF.Sin(windAngle)) * windStrength;
            _lightningFlash = 0f;
            _lightningTimer = 0f;
        }
        else
        {
            _lightningFlash = 0f;
            _lightningTimer = 0f;
        }

        _prevWeather = _weather;
    }

    private static readonly (string Name, string[] Args)[] CommandDefs =
    {
        ("/weather", new[] { "clear", "rain", "thunder", "superrain" }),
        ("/time", new[] { "speed", "set" }),
        ("/gm", new[] { "0", "1" }),
        ("/scale", new[] { "set" }),
    };

    private static string[] GetSuggestions(string input)
    {
        int lastSpace = input.LastIndexOf(' ');
        string current = lastSpace >= 0 ? input.Substring(lastSpace + 1) : input;

        if (lastSpace < 0)
        {
            return CommandDefs
                .Select(c => c.Name)
                .Where(n => n.StartsWith(current, StringComparison.OrdinalIgnoreCase) && n.Length > current.Length)
                .ToArray();
        }

        // Only suggest the first argument of a command; deeper values have no fixed options.
        string[] before = input.Substring(0, lastSpace)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (before.Length != 1) return Array.Empty<string>();

        var def = CommandDefs.FirstOrDefault(c => c.Name.Equals(before[0], StringComparison.OrdinalIgnoreCase));
        if (def.Name == null) return Array.Empty<string>();
        return def.Args
            .Where(a => a.StartsWith(current, StringComparison.OrdinalIgnoreCase) && a.Length > current.Length)
            .ToArray();
    }

    private void InsertSelectedSuggestion()
    {
        string input = _chat.Input;
        string[] matches = GetSuggestions(input);
        if (matches.Length == 0) return;

        int idx = _chatSuggestionIndex;
        if (idx < 0 || idx >= matches.Length) idx = 0;
        string selected = matches[idx];

        int lastSpace = input.LastIndexOf(' ');
        string baseText = lastSpace >= 0 ? input.Substring(0, lastSpace + 1) : "";
        _chat.SetInput(baseText + selected);
        _chatSuggestionIndex = 0;
    }

    private static string CommonPrefix(string[] values)
    {
        if (values.Length == 0) return "";
        string prefix = values[0];
        for (int v = 1; v < values.Length; v++)
        {
            int i = 0;
            while (i < prefix.Length && i < values[v].Length &&
                   char.ToLowerInvariant(prefix[i]) == char.ToLowerInvariant(values[v][i]))
                i++;
            prefix = prefix.Substring(0, i);
        }
        return prefix;
    }

    private void ExecuteChatCommand(string raw)
    {
        string text = raw.Trim();
        if (text.Length == 0) return;

        float time = _totalTime;
        Vector3 echoColor = new(0.7f, 0.7f, 0.35f);
        Vector3 okColor = new(0.4f, 1f, 0.4f);
        Vector3 errColor = new(1f, 0.35f, 0.35f);
        Vector3 chatColor = new(0.85f, 0.85f, 0.85f);

        if (!text.StartsWith('/'))
        {
            _chat.AddMessage(text, chatColor, time);
            return;
        }

        _chat.AddMessage(text, echoColor, time);

        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return;

        string cmd = parts[0].ToLowerInvariant();

        try
        {
            switch (cmd)
            {
                case "/weather":
                    HandleWeatherCommand(parts, okColor, errColor, time);
                    break;
                case "/time":
                    HandleTimeCommand(parts, okColor, errColor, time);
                    break;
                case "/gm":
                    HandleGmCommand(parts, okColor, errColor, time);
                    break;
                case "/scale":
                    HandleScaleCommand(parts, okColor, errColor, time);
                    break;
                default:
                    _chat.AddMessage($"Unknown command: {cmd}", errColor, time);
                    break;
            }
        }
        catch (Exception ex)
        {
            _chat.AddMessage($"Error: {ex.Message}", errColor, time);
        }
    }

    private void HandleWeatherCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
    {
        if (parts.Length < 2)
        {
            _chat.AddMessage("Usage: /weather <clear|rain|thunder>", errColor, time);
            return;
        }

        string w = parts[1].ToLowerInvariant();
        if (w == "clear")
        {
            _weather = WeatherType.Clear;
            _chat.AddMessage("Weather set to clear", okColor, time);
        }
        else if (w == "rain")
        {
            _weather = WeatherType.Rain;
            _chat.AddMessage("Weather set to rain", okColor, time);
        }
        else if (w == "thunder")
        {
            _weather = WeatherType.Thunder;
            _chat.AddMessage("Weather set to thunder", okColor, time);
        }
        else if (w == "superrain")
        {
            _weather = WeatherType.SuperRain;
            _chat.AddMessage("Weather set to super rain", okColor, time);
        }
        else
        {
            _chat.AddMessage($"Unknown weather: {w}", errColor, time);
        }
    }

    private void HandleTimeCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
    {
        if (parts.Length < 3)
        {
            _chat.AddMessage("Usage: /time <speed|set> <value>", errColor, time);
            return;
        }

        string sub = parts[1].ToLowerInvariant();

        if (sub == "speed")
        {
            if (!float.TryParse(parts[2], System.Globalization.CultureInfo.InvariantCulture, out float speed) || speed <= 0f)
            {
                _chat.AddMessage("Invalid speed. Use a positive number, e.g. /time speed 2", errColor, time);
                return;
            }

            _dayTimeMultiplier = speed;
            _chat.AddMessage($"Time speed set to {speed}x", okColor, time);
        }
        else if (sub == "set")
        {
            string value = parts[2];
            if (value.Length != 4 || !int.TryParse(value, out int packed) || packed < 0 || packed > 2359)
            {
                _chat.AddMessage("Invalid time. Use HHMM, e.g. /time set 1000 or /time set 0300", errColor, time);
                return;
            }

            int hh = packed / 100;
            int mm = packed % 100;
            if (hh >= 24 || mm >= 60)
            {
                _chat.AddMessage("Invalid time. Hours must be 00-23, minutes 00-59", errColor, time);
                return;
            }

            _dayTime = hh + mm / 60f;
            _chat.AddMessage($"Time set to {hh:D2}:{mm:D2}", okColor, time);
        }
        else
        {
            _chat.AddMessage($"Unknown time subcommand: {sub}", errColor, time);
        }
    }

    private void HandleGmCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
    {
        if (parts.Length < 2)
        {
            _chat.AddMessage("Usage: /gm <0|1>", errColor, time);
            return;
        }

        string m = parts[1].ToLowerInvariant();
        if (m == "1" || m == "creative")
        {
            SetGameMode(GameMode.Creative);
            _chat.AddMessage("Game mode set to creative", okColor, time);
        }
        else if (m == "0" || m == "survival")
        {
            SetGameMode(GameMode.Survival);
            _chat.AddMessage("Game mode set to survival", okColor, time);
        }
        else
        {
            _chat.AddMessage($"Unknown game mode: {m}", errColor, time);
        }
    }

    private void SetGameMode(GameMode mode)
    {
        if (_gameMode == mode) return;

        _gameMode = mode;
        _inventory.SetMode(mode);

        if (mode == GameMode.Creative)
        {
            _inventory.SetHotbarBlocks([
                BlockId.Dustone, BlockId.Dirt, BlockId.Grass, BlockId.Wood, BlockId.Leaves,
                BlockId.Sand, BlockId.Glass, BlockId.Water, BlockId.DoorDown
            ]);
            _inventory.SetSlotItem(0, ItemId.MP5, 1);
            _openStorage = CreativeStorage.Create();
        }
        else
        {
            _openStorage = null;
        }
    }

    private const float PlayerBaseHeightCm = 180f;

    private void HandleScaleCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
    {
        if (parts.Length < 3 || !parts[1].Equals("set", StringComparison.OrdinalIgnoreCase))
        {
            _chat.AddMessage("Usage: /scale set <value>  (cm, e.g. 180  |  multiplier, e.g. 2x)", errColor, time);
            return;
        }

        string raw = parts[2];
        float scale;

        if (raw.EndsWith("x", StringComparison.OrdinalIgnoreCase))
        {
            string num = raw.Substring(0, raw.Length - 1);
            if (!float.TryParse(num, System.Globalization.CultureInfo.InvariantCulture, out float mult) || mult <= 0f)
            {
                _chat.AddMessage("Invalid multiplier. Use e.g. /scale set 2x", errColor, time);
                return;
            }
            scale = mult;
        }
        else
        {
            if (!float.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, out float cm) || cm <= 0f)
            {
                _chat.AddMessage("Invalid height. Use cm (e.g. /scale set 180) or multiplier (e.g. /scale set 2x)", errColor, time);
                return;
            }
            scale = cm / PlayerBaseHeightCm;
        }

        var entity = _ecs!.GetPlayerEntity();
        if (entity.IsAlive())
        {
            var s = entity.Get<CPlayerScale>();
            s.Value = scale;
            entity.Set(s);
            _chat.AddMessage($"Scale set to {scale:F2}x ({scale * PlayerBaseHeightCm:F0} cm)", okColor, time);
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

            float dayFactor = ComputeDayFactor(_sunDir.Y);
            Vector3 skyColor = ComputeSkyColor(dayFactor);
            Vector3 sunsetColor = ComputeSunsetColor(dayFactor);
            Vector3 zenithColor = ComputeZenithColor(dayFactor);
            Vector3 fogColor = ComputeFogColor(dayFactor);
            float fogDistance = DefaultFogDistance;
            float ambient = ComputeAmbient(dayFactor);
            float diffuse = ComputeDiffuse(dayFactor);
            if (isUnderwater)
            {
                fogColor = new Vector3(0.15f, 0.35f, 0.60f);
                fogDistance = UnderwaterFogDistance;
            }

            if (_weather != WeatherType.Clear)
            {
                bool heavy = _weather == WeatherType.Thunder || _weather == WeatherType.SuperRain;
                Vector3 rainTint = new Vector3(0.42f, 0.46f, 0.50f);
                float tintAmount = heavy ? 0.85f : 0.7f;
                skyColor = Vector3.Lerp(skyColor, rainTint, tintAmount);
                fogColor = Vector3.Lerp(fogColor, rainTint, tintAmount);
                sunsetColor = Vector3.Lerp(sunsetColor, rainTint, tintAmount);
                zenithColor = Vector3.Lerp(zenithColor, rainTint, tintAmount);
                ambient *= heavy ? 0.55f : 0.7f;
                diffuse *= heavy ? 0.55f : 0.7f;
                // Super rain keeps distant objects visible and lets the post-process
                // blur do the "haze" work; thunder stays heavily fogged.
                if (_weather == WeatherType.SuperRain)
                    fogDistance *= 0.85f;
                else
                    fogDistance *= heavy ? 0.5f : 0.6f;

                // Lightning flash briefly brightens the whole sky (thunder only).
                if (_lightningFlash > 0f)
                {
                    Vector3 flash = new Vector3(_lightningFlash);
                    skyColor = Vector3.Lerp(skyColor, flash, _lightningFlash);
                    fogColor = Vector3.Lerp(fogColor, flash, _lightningFlash * 0.8f);
                    zenithColor = Vector3.Lerp(zenithColor, flash, _lightningFlash);
                    ambient += _lightningFlash * 0.6f;
                    diffuse += _lightningFlash * 0.6f;
                }
            }

            _renderer.SetClearColor(skyColor.X, skyColor.Y, skyColor.Z);

            // Ease the super-rain blur in/out so distant objects soften gradually
            // instead of snapping into the hazy state.
            float blurTarget = _weather == WeatherType.SuperRain ? 1f : 0f;
            _superRainBlur += (blurTarget - _superRainBlur) * (1f - MathF.Exp(-(float)dt * 2f));

            _renderer.Render(
                matrices.View,
                matrices.Projection,
                _sunDir,
                fogColor,
                fogDistance,
                _totalTime,
                ambient,
                diffuse,
                skyColor,
                sunsetColor,
                zenithColor,
                _weather != WeatherType.Thunder && _weather != WeatherType.SuperRain,
                _superRainBlur);

            _renderer.PresentBlur(_superRainBlur, CameraSyncSystem.NearPlane, CameraSyncSystem.FarPlane, (float)_totalTime);

            if (_weather != WeatherType.Clear && _rainRenderer != null)
            {
                float streakScale = _weather == WeatherType.SuperRain ? 2.4f : 1f;
                _rainRenderer.Render(
                    matrices.View,
                    matrices.Projection,
                    eye.Value,
                    fogDistance,
                    (float)dt,
                    _rainSpeed,
                    _rainDensity,
                    _rainWind,
                    _world,
                    streakScale);
            }

            if (_fallingTree != null && _fallingTree.ActiveCount > 0)
            {
                _renderer.RenderFallingBlocks(
                    matrices.View,
                    matrices.Projection,
                    _sunDir,
                    fogColor,
                    fogDistance,
                    _totalTime,
                _fallingTree.Blocks,
                ambient,
                diffuse,
                _superRainBlur);
            }

            if (_ecs != null)
            {
                var droppedItems = _ecs.GetDroppedItems();
                if (droppedItems.Count > 0)
                {
                    var blockDrops = droppedItems.FindAll(d => d.Block != BlockId.Air);
                    var itemDrops = droppedItems.FindAll(d => d.Block == BlockId.Air && d.Item != ItemId.None);

                    if (blockDrops.Count > 0)
                    {
                        _renderer.RenderDroppedItems(
                            matrices.View,
                            matrices.Projection,
                            _sunDir,
                            fogColor,
                            fogDistance,
                            _totalTime,
                            blockDrops,
                            ambient,
                            diffuse,
                            _superRainBlur);
                    }

                    if (itemDrops.Count > 0 && _droppedItemRenderer != null)
                    {
                        _droppedItemRenderer.RenderItems(itemDrops, matrices.View, matrices.Projection);
                    }
                }
            }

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
            _renderer.RenderHotbar(_inventory?.GetHotbarBlocks() ?? new BlockId[HotbarSize], _selectedSlot, miningProgress, miningTime, _inventory?.GetHotbarCounts(), _inventory?.GetHotbarItems(), _inventoryOpen ? _lastMousePos.X : -1f, _inventoryOpen ? _lastMousePos.Y : -1f, _window.Size.X, _window.Size.Y);

            if (isUnderwater)
            {
                _renderer.RenderWaterOverlay(WaterOverlayAlpha);
            }

            _renderer.RenderAfterimage(MathF.Max(_sunExposure, _permanentBurnIntensity), _aspectRatio);

            if (_inventoryOpen && _inventory != null)
            {
                // While left-dragging across more than one slot, build a preview of how
                // the held stack will be split so the renderer can show ghost items in
                // the target slots. A plain single click (one slot) shows no ghost.
                System.Collections.Generic.Dictionary<int, int>? dragPreview = null;
                if (_isDragging && _dragStorage != null && _inventory.HasHeldItem && _dragSlots.Count > 1)
                {
                    int total = _inventory.HeldCount;
                    int n = _dragSlots.Count;
                    int baseCount = total / n;
                    int remainder = total % n;
                    dragPreview = new System.Collections.Generic.Dictionary<int, int>(n);
                    for (int i = 0; i < n; i++)
                    {
                        int give = baseCount == 0
                            ? (i < total ? 1 : 0)
                            : baseCount + (i >= n - remainder ? 1 : 0);
                        dragPreview[_dragSlots[i]] = give;
                    }
                }

                _renderer.RenderInventory(
                    _inventory.Grid,
                    _openStorage,
                    _totalTime,
                    _openScrollOffset,
                    _inventory.HeldBlock,
                    _inventory.HeldItem,
                    _inventory.HeldCount,
                    _lastMousePos.X,
                    _lastMousePos.Y,
                    _window.Size.X,
                    _window.Size.Y,
                    _dragStorage,
                    dragPreview);
            }

            if (_showFps)
            {
                _renderer!.RenderFps(_currentFps, _ecs!.GetPlayerPosition(), _world!.LoadedChunkCount, _dayTime);
            }

            string[] suggestions = (_chat.IsOpen && _chat.Input.StartsWith("/"))
                ? GetSuggestions(_chat.Input)
                : Array.Empty<string>();
            int selIndex = suggestions.Length > 0
                ? System.Math.Clamp(_chatSuggestionIndex, 0, suggestions.Length - 1)
                : 0;
            _renderer.RenderChat(_chat.Messages, _chat.IsOpen, _chat.Input, _totalTime, suggestions, selIndex);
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
        _rainRenderer?.Dispose();
        _weaponRenderer?.Dispose();
        _droppedItemRenderer?.Dispose();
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

        _renderer?.Resize(size.X, size.Y);
    }
}
