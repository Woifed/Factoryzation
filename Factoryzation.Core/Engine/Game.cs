using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Arch.Core;
using Arch.Core.Extensions;
using Factoryzation.Core.Ecs;
using Factoryzation.Core.Networking;
using Factoryzation.Core.Items;
using Factoryzation.Core.Math;
using Factoryzation.Core.Models;
using Factoryzation.Core.World;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

namespace Factoryzation.Core.Engine;

public class Game : IDisposable
{
	private enum WeatherType
	{
		Clear,
		Rain,
		Thunder,
		SuperRain
	}

	private IWindow _window = null;

	private GL? _gl;

	private GLRenderer? _renderer;

	private MenuUI? _menu;

	private readonly Profiler _profiler = new Profiler();

	private VoxelWorld? _world;
	private bool _applyingRemoteBlockChange;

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

	private Vector3[] _targetedWireframe = Array.Empty<Vector3>();

	private bool _lastLeftButton;

	private bool _lastRightButton;

	private float _fireCooldown;

	private WeaponRenderer? _weaponRenderer;

	private TracerRenderer? _tracerRenderer;

	private readonly Dictionary<ItemId, int> _magAmmo = new Dictionary<ItemId, int>();

	private bool _isReloading;

	private float _reloadTimer;

	private const float ReloadDuration = 2.5f;

	private ItemId _reloadWeaponId = ItemId.None;

	private float _recoilPitch;

	private float _recoilYaw;

	private int _recoilShots;

	private float _recoilHold;

	private float _timeSinceLastShot = 1e9f;

	private const float RecoilKick = 1.3f;

	private const float RecoilAimKick = 0.75f;

	private const float RecoilHoriz = 0.35f;

	private const float RecoilRecover = 9f;

	private const float RecoilHoldTime = 0.18f;

	private const float RecoilSprayFloor = 0.3f;

	private const float RecoilBurstReset = 4f;

	private SprayPatternSet? _sprayPatterns;
	private readonly Random _sprayRng = new();

	private const float TracerLife = 0.09f;

	private Vector3Int? _miningTarget;

	private float _miningProgress;

	private readonly List<(Vector3Int Coord, ChunkMeshData Mesh)> _meshUpdateBuffer = new List<(Vector3Int, ChunkMeshData)>();

	private bool _showFps;

	private bool _wireframeMode;

	private int _frameCount;

	private double _fpsTimer;

	private int _currentFps;

	private float _totalTime;

	private Vector3 _lastSpeedPos;

	private float _playerSpeed;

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

	private bool _isDragging;

	private Storage? _dragStorage;

	private readonly List<int> _dragSlots = new List<int>();

	private GameMode _gameMode = GameMode.Survival;

	private Chat _chat = new Chat();

	private bool _chatSuppressNextChar;

	private int _chatSuggestionIndex;

	private readonly List<string> _chatHistory = new List<string>();

	private int _chatHistoryIndex = -1;

	private string _chatHistoryDraft = "";

	private bool _chatPlayerTyping;

	private float _doubleSpaceTimer;

	private const float DoubleSpaceWindow = 0.3f;

	private const int DefaultWindowWidth = 1280;

	private const int DefaultWindowHeight = 720;

	private const float MaxDeltaTime = 0.1f;

	private const float FixedStep = 1f / 60f;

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

	private float _simAccumulator;

	private GameState _gameState = GameState.MainMenu;

	private MultiplayerPeer? _multiplayer;
	private bool _isMultiplayer;
	private bool _isHost;
	private readonly Dictionary<int, bool> _knownPlayers = new();
	private readonly ConcurrentQueue<DamagePacket> _incomingDamageLocal = new();
	private readonly HashSet<int> _pendingRemoteJumps = new();
	private float _stateSyncTimer;
	private const float StateSyncInterval = 0.1f;
	private const float StateSyncLerp = 12f;
	private readonly Dictionary<int, PlayerStatePacket> _targetStates = new();
	private bool _pendingLocalJump;

	// Server-side position history for shot lag compensation. Each snapshot
	// records a player's feet position and bounding-box size at a given host
	// time so the host can rewind victims to where the shooter saw them.
	private readonly Dictionary<int, List<(float Time, Vector3 Pos, float Height, float Width)>> _playerHistory = new();
	private const float MaxHistorySeconds = 1.0f;

	private DroppedItemRenderer? _droppedItemRenderer;

	private FallingTreeManager? _fallingTree;

	private RainRenderer? _rainRenderer;

	private WeatherType _weather = WeatherType.Clear;

	private float _rainSpeed = 38f;

	private float _rainDensity = 0.8f;

	private Vector2 _rainWind = Vector2.Zero;

	private float _superRainBlur;

	private float _lightningFlash;

	private float _lightningTimer;

	private WeatherType _prevWeather = WeatherType.Clear;

	private float _aspectRatio = 1.7777778f;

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

	private float _dayTime = 8f;

	private const float DayTimeScale = 1f / 60f;

	private float _dayTimeMultiplier = 1f;

	private const float MaxRainParticles = 20000f;

	private static readonly (string Name, string[] Args)[] CommandDefs = new(string, string[])[4]
	{
		("/weather", new string[4] { "clear", "rain", "thunder", "superrain" }),
		("/time", new string[2] { "speed", "set" }),
		("/gm", new string[2] { "0", "1" }),
		("/scale", new string[1] { "set" })
	};

	private const float PlayerBaseHeightCm = 180f;

	public Game(bool enableProfiler = false)
	{
		if (enableProfiler)
		{
			_profiler.Enable();
			Console.WriteLine("[Profiler] enabled. Press F9 to toggle. Reports print every 1s.");
		}
	}

	public void Run()
	{
		WindowOptions windowOptions = WindowOptions.Default;
		windowOptions.Size = new Vector2D<int>(1280, 720);
		windowOptions.Title = "Factoryzation";
		windowOptions.API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.Default, new APIVersion(4, 1));
		windowOptions.VSync = true;
		windowOptions.WindowState = WindowState.Normal;
		WindowOptions options = windowOptions;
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
			Vector2D<int> size = _window.Size;
			_gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);
			if (size.Y > 0)
			{
				_aspectRatio = (float)size.X / (float)size.Y;
			}
			_renderer = new GLRenderer();
			_renderer.Initialize(_gl);
			_renderer.Resize(size.X, size.Y);
			_rainRenderer = new RainRenderer();
			_rainRenderer.Initialize(_gl);
			_weaponRenderer = new WeaponRenderer(new ResourceLocator());
			_weaponRenderer.Initialize(_gl);
			_tracerRenderer = new TracerRenderer();
			_tracerRenderer.Initialize(_gl);
			_droppedItemRenderer = new DroppedItemRenderer(new ResourceLocator());
			_droppedItemRenderer.Initialize(_gl);
			ItemData[] allItems = ItemRegistry.GetAllItems();
			for (int i = 0; i < allItems.Length; i++)
			{
				ItemData itemData = allItems[i];
				_droppedItemRenderer.LoadItem(itemData.Id, itemData.ModelPath);
			}
			_menu = new MenuUI(_gl);
			_sprayPatterns = SprayPatternSet.Load();
			_inputContext = _window.CreateInput();
			_keyboard = ((_inputContext.Keyboards.Count > 0) ? _inputContext.Keyboards[0] : null);
			_mouse = ((_inputContext.Mice.Count > 0) ? _inputContext.Mice[0] : null);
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
		catch (Exception value)
		{
			Console.Error.WriteLine($"[Game] INIT FAILED: {value}");
			throw;
		}
	}

	private void OnKeyDown(IKeyboard keyboard, Key key, int code)
	{
		if (_menu != null)
		{
			_gameState = _menu.State;
		}
		if (key == Key.F9)
		{
			if (_profiler.Enabled)
			{
				_profiler.Disable();
				Console.WriteLine("[Profiler] disabled.");
			}
			else
			{
				_profiler.Enable();
				Console.WriteLine("[Profiler] enabled.");
			}
		}
		if (_gameState != GameState.Playing)
		{
			if (key == Key.Escape && (_gameState == GameState.CreateWorld || _gameState == GameState.WorldSelect || _gameState == GameState.MultiplayerConnect))
			{
				_gameState = GameState.MainMenu;
				_menu.State = GameState.MainMenu;
			}
			if (_gameState == GameState.MultiplayerConnect && _menu != null && key == Key.Backspace)
			{
				if (_menu.ConnectIpFocused && _menu.ConnectIp.Length > 0)
					_menu.ConnectIp = _menu.ConnectIp.Substring(0, _menu.ConnectIp.Length - 1);
				else if (_menu.ConnectPortFocused && _menu.ConnectPort.Length > 0)
					_menu.ConnectPort = _menu.ConnectPort.Substring(0, _menu.ConnectPort.Length - 1);
			}
			return;
		}
		if (_chat != null && _chat.IsOpen)
		{
			switch (key)
			{
			case Key.Escape:
				_chat.Close();
				_mouseCaptured = true;
				if (_mouse != null)
				{
					_lastMousePos = _mouse.Position;
					_mouse.Cursor.CursorMode = CursorMode.Disabled;
				}
				break;
			default:
				if (key != Key.KeypadEnter)
				{
					switch (key)
					{
					case Key.Backspace:
						_chat.Backspace();
						_chatSuggestionIndex = 0;
						break;
					case Key.Tab:
						InsertSelectedSuggestion();
						break;
					case Key.Up:
					{
						if (!_chatPlayerTyping)
						{
							if (_chatHistory.Count > 0)
							{
								if (_chatHistoryIndex == -1)
								{
									_chatHistoryDraft = _chat.Input;
									_chatHistoryIndex = _chatHistory.Count - 1;
								}
								else if (_chatHistoryIndex > 0)
								{
									_chatHistoryIndex--;
								}
								_chat.SetInput(_chatHistory[_chatHistoryIndex]);
								_chatPlayerTyping = false;
							}
							break;
						}
						string[] suggestions2 = GetSuggestions(_chat.Input);
						if (suggestions2.Length != 0)
						{
							_chatSuggestionIndex--;
							if (_chatSuggestionIndex < 0)
							{
								_chatSuggestionIndex = suggestions2.Length - 1;
							}
						}
						break;
					}
					case Key.Down:
					{
						if (!_chatPlayerTyping)
						{
							if (_chatHistoryIndex != -1)
							{
								if (_chatHistoryIndex < _chatHistory.Count - 1)
								{
									_chatHistoryIndex++;
									_chat.SetInput(_chatHistory[_chatHistoryIndex]);
								}
								else
								{
									_chatHistoryIndex = -1;
									_chat.SetInput(_chatHistoryDraft);
								}
								_chatPlayerTyping = false;
							}
							break;
						}
						string[] suggestions = GetSuggestions(_chat.Input);
						if (suggestions.Length != 0)
						{
							_chatSuggestionIndex++;
							if (_chatSuggestionIndex >= suggestions.Length)
							{
								_chatSuggestionIndex = 0;
							}
						}
						break;
					}
					}
					break;
				}
				goto case Key.Enter;
			case Key.Enter:
			{
				string text = _chat.Submit();
				_mouseCaptured = true;
				if (_mouse != null)
				{
					_lastMousePos = _mouse.Position;
					_mouse.Cursor.CursorMode = CursorMode.Disabled;
				}
				if (!string.IsNullOrWhiteSpace(text))
				{
					AddChatHistory(text);
					ExecuteChatCommand(text);
				}
				_chatHistoryIndex = -1;
				break;
			}
			}
			return;
		}
		switch (key)
		{
		case Key.Escape:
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
			}
			else
			{
				_gameState = GameState.MainMenu;
				_menu.State = GameState.MainMenu;
				_mouseCaptured = false;
				if (_mouse != null)
				{
					_mouse.Cursor.CursorMode = CursorMode.Normal;
				}
			}
			return;
		case Key.E:
			_inventoryOpen = !_inventoryOpen;
			if (_inventoryOpen)
			{
				_mouseCaptured = false;
				if (_mouse != null)
				{
					_mouse.Cursor.CursorMode = CursorMode.Normal;
				}
				return;
			}
			CancelDrag();
			_inventory?.DropHeld();
			_mouseCaptured = true;
			if (_mouse != null)
			{
				_lastMousePos = _mouse.Position;
				_mouse.Cursor.CursorMode = CursorMode.Disabled;
			}
			return;
		case Key.Q:
			HandleDropKey();
			return;
		}
		if (_inventoryOpen)
		{
			return;
		}
		if (key == Key.F1)
		{
			_mouseCaptured = !_mouseCaptured;
			if (_mouse != null)
			{
				if (_mouseCaptured)
				{
					_lastMousePos = _mouse.Position;
				}
				_mouse.Cursor.CursorMode = (_mouseCaptured ? CursorMode.Disabled : CursorMode.Normal);
			}
		}
		if (key == Key.F11)
		{
			ToggleFullscreen();
		}
		switch (key)
		{
		case Key.F3:
			if (_keyboard.IsKeyPressed(Key.V))
			{
				_wireframeMode = !_wireframeMode;
				_renderer?.SetWireframeMode(_wireframeMode);
				WeaponRenderer? weaponRenderer2 = _weaponRenderer;
				if (weaponRenderer2 != null)
				{
					weaponRenderer2.WireframeMode = _wireframeMode;
				}
			}
			else
			{
				_showFps = !_showFps;
			}
			break;
		case Key.V:
			if (_keyboard.IsKeyPressed(Key.F3))
			{
				_wireframeMode = !_wireframeMode;
				_renderer?.SetWireframeMode(_wireframeMode);
				WeaponRenderer? weaponRenderer = _weaponRenderer;
				if (weaponRenderer != null)
				{
					weaponRenderer.WireframeMode = _wireframeMode;
				}
			}
			break;
		}
		if (1 == 0)
		{
		}
		int num = key switch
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
			_ => -1, 
		};
		if (1 == 0)
		{
		}
		int num2 = num;
		if (num2 >= 0)
		{
			_selectedSlot = num2;
		}
		if (key == Key.R && IsHoldingWeapon())
		{
			StartReload();
		}
		if (key == Key.F && IsHoldingWeapon())
		{
			_weaponRenderer?.TriggerInspect();
		}
		if (key == Key.T)
		{
			_chat.Open();
			_chatSuggestionIndex = 0;
			_chatHistoryIndex = -1;
			_chatPlayerTyping = false;
			_chatSuppressNextChar = true;
			_mouseCaptured = false;
			if (_mouse != null)
			{
				_mouse.Cursor.CursorMode = CursorMode.Normal;
			}
		}
	}

	private void OnKeyChar(IKeyboard keyboard, char c)
	{
		if (_gameState == GameState.Playing && _chat != null && _chat.IsOpen)
		{
			if (_chatSuppressNextChar)
			{
				_chatSuppressNextChar = false;
			}
			else if (c >= ' ' && c != '\uffff')
			{
				_chat.AppendChar(c);
				_chatSuggestionIndex = 0;
				_chatHistoryIndex = -1;
				_chatPlayerTyping = true;
			}
		}
		else if (_gameState == GameState.MultiplayerConnect && _menu != null)
		{
			if (c >= ' ' && c != '\uffff')
			{
				if (_menu.ConnectIpFocused)
					_menu.ConnectIp += c;
				else if (_menu.ConnectPortFocused)
					_menu.ConnectPort += c;
			}
		}
	}

	private void OnMouseDown(IMouse mouse, MouseButton button)
	{
		if (_menu != null)
		{
			_gameState = _menu.State;
		}
		if (_gameState != GameState.Playing)
		{
			if (button != MouseButton.Left)
			{
				return;
			}
			Vector2 position = mouse.Position;
			_menu?.HandleMouseDown(position.X, position.Y, _window.Size.X, _window.Size.Y);
			MenuUI? menu = _menu;
			if (menu != null && menu.QuitRequested)
			{
				_window.Close();
				return;
			}
		MenuUI? menu2 = _menu;
		if (menu2 != null && menu2.StartGameRequested)
		{
			_menu.StartGameRequested = false;
			StartGame(_menu.StartGameSeed ?? 42, _menu.SelectedGameMode);
		}
		MenuUI? menu3 = _menu;
		if (menu3 != null && menu3.MultiplayerRequested)
		{
			_menu.MultiplayerRequested = false;
			StartMultiplayer(false, _menu.ConnectIp, ParsePort(_menu.ConnectPort));
		}
		if (menu3 != null && menu3.HostGameRequested)
		{
			_menu.HostGameRequested = false;
			StartMultiplayer(true, _menu.ConnectIp, ParsePort(_menu.ConnectPort));
		}
	}
		else if (_inventoryOpen && button == MouseButton.Left)
		{
			Vector2 position2 = mouse.Position;
			bool lastClickStartedEmptyHanded = _inventory != null && !_inventory.HasHeldItem;
			bool flag = _lastInventoryClickTime >= 0f && _totalTime - _lastInventoryClickTime <= 0.25f && _lastClickStartedEmptyHanded;
			_lastInventoryClickTime = _totalTime;
			_lastClickStartedEmptyHanded = lastClickStartedEmptyHanded;
			Storage storage;
			int slot;
			if (flag && _inventory.HasHeldItem)
			{
				_inventory.GatherHeld();
				if (_openStorage != null)
				{
					_inventory.GatherFromOther(_openStorage);
				}
			}
			else if (_inventory != null && _inventory.HasHeldItem && TryGetInventorySlotAt(position2.X, position2.Y, _window.Size.X, _window.Size.Y, out storage, out slot) && storage != null && storage.CanAccept(slot, _inventory.HeldBlock, _inventory.HeldItem))
			{
				_isDragging = true;
				_dragStorage = storage;
				_dragSlots.Clear();
				_dragSlots.Add(slot);
			}
			else
			{
				HandleInventoryClick(position2.X, position2.Y, _window.Size.X, _window.Size.Y, rightClick: false, flag);
			}
		}
		else if (_inventoryOpen && button == MouseButton.Right)
		{
			Vector2 position3 = mouse.Position;
			HandleInventoryClick(position3.X, position3.Y, _window.Size.X, _window.Size.Y, rightClick: true);
		}
	}

	private void OnMouseUp(IMouse mouse, MouseButton button)
	{
		if (_menu != null)
		{
			_gameState = _menu.State;
		}
		if (_gameState != GameState.Playing)
		{
			_menu?.HandleMouseUp();
		}
		else if (_isDragging && button == MouseButton.Left && _inventory != null && _dragStorage != null)
		{
			FinalizeDrag();
		}
	}

	private void OnMouseMove(IMouse mouse, Vector2 position)
	{
		if (_menu != null)
		{
			_gameState = _menu.State;
		}
		if (_gameState != GameState.Playing)
		{
			_menu?.HandleMouseMove(position.X, position.Y, _window.Size.X, _window.Size.Y);
			return;
		}
		if (_mouseCaptured)
		{
			float num = position.X - _lastMousePos.X;
			float num2 = position.Y - _lastMousePos.Y;
			_yaw += num * 0.2f;
			_pitch -= num2 * 0.2f;
			_pitch = MathHelper.Clamp(_pitch, -89f, 89f);
		}
		_lastMousePos = position;
		if (_isDragging && _inventory != null && _dragStorage != null && _inventory.HasHeldItem && TryGetInventorySlotAt(position.X, position.Y, _window.Size.X, _window.Size.Y, out Storage storage, out int slot) && storage == _dragStorage && _dragStorage.CanAccept(slot, _inventory.HeldBlock, _inventory.HeldItem) && !_dragSlots.Contains(slot))
		{
			_dragSlots.Add(slot);
		}
	}

	private void OnMouseScroll(IMouse mouse, ScrollWheel scroll)
	{
		if (_menu != null)
		{
			_gameState = _menu.State;
		}
		if (_gameState != GameState.Playing)
		{
			_menu?.HandleScroll(scroll.Y);
		}
		else
		{
			if (_chat != null && _chat.IsOpen)
			{
				return;
			}
			if (_inventoryOpen && _openStorage != null)
			{
				int num = ((scroll.Y > 0f) ? (-1) : ((scroll.Y < 0f) ? 1 : 0));
				_openScrollOffset += num;
				if (_openScrollOffset < 0)
				{
					_openScrollOffset = 0;
				}
			}
			else
			{
				int num2 = ((scroll.Y > 0f) ? 1 : ((scroll.Y < 0f) ? (-1) : 0));
				if (num2 != 0)
				{
					_selectedSlot = ((_selectedSlot - num2) % 9 + 9) % 9;
				}
			}
		}
	}

	private void StartGame(int seed, GameMode mode)
	{
		_gameMode = mode;
		_world?.Dispose();
		_world = new VoxelWorld(new WorldGeneratorSettings { Seed = seed }, _profiler);
		_world.OnChunkUnloaded += delegate(Vector3Int coord)
		{
			_renderer?.DestroyChunkBuffer(coord);
		};
		_world.BlockChanged += OnWorldBlockChanged;
		_world.UpdateChunksAroundPlayer(Vector3.Zero);
		_fallingTree?.Clear();
		_fallingTree = new FallingTreeManager();
		_ecs?.Dispose();
		_ecs = new WorldFacade();
		_simAccumulator = 0f;
		_ecs.SetCurrentTick(0);
		int localId = _isMultiplayer ? (_multiplayer?.LocalPlayerId ?? 0) : 0;
		Vector3 spawnPosition = GetDeterministicSpawn(localId);
		_ecs.CreatePlayer(spawnPosition, localId);
		_ecs.SetLocalPlayer(localId);
		_knownPlayers.Clear();
		_knownPlayers[localId] = true;
		_pendingRemoteJumps.Clear();
		_pendingLocalJump = false;
		_yaw = -90f;
		_pitch = 0f;
		_inventory = new Inventory(mode);
		_openStorage = ((mode == GameMode.Creative) ? CreativeStorage.Create() : null);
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
			_inventory.SetHotbarBlocks(new BlockId[9]
			{
				BlockId.Dustone,
				BlockId.Dirt,
				BlockId.Grass,
				BlockId.Wood,
				BlockId.Leaves,
				BlockId.Sand,
				BlockId.Glass,
				BlockId.Water,
				BlockId.DoorDown
			});
			_inventory.SetSlotItem(0, ItemId.MP5);
		}
		else
		{
			_inventory.SetHotbarBlocks(new BlockId[9]);
		}
		_selectedSlot = 0;
		_gameState = GameState.Playing;
		_menu.State = GameState.Playing;
		_mouseCaptured = true;
		if (_mouse != null)
		{
			_lastMousePos = _mouse.Position;
			_mouse.Cursor.CursorMode = CursorMode.Disabled;
		}
	}

	private Vector3 FindSpawnPosition()
	{
		int x = (int)MathF.Floor(0f);
		int z = (int)MathF.Floor(0f);
		for (int num = 128; num >= 0; num--)
		{
			int y = (int)MathF.Floor((float)num / 32f);
			_world.GetOrCreateChunk(new Vector3Int(x, y, z));
			BlockId block = _world.GetBlock(0, num, 0);
			if (block != BlockId.Air && block != BlockId.Water)
			{
				return new Vector3(0.5f, (float)num + 2f, 0.5f);
			}
		}
		return new Vector3(0.5f, 80f, 0.5f);
	}

	private Vector3 GetDeterministicSpawn(int playerId)
	{
		Vector3 baseSpawn = FindSpawnPosition();
		if (playerId <= 0) return baseSpawn;
		const float ringStep = 2f;
		float ring = (float)System.Math.Floor(0.5f * (MathF.Sqrt(8f * playerId + 1f) - 1f));
		float indexInRing = playerId - ring * (ring + 1f) * 0.5f;
		float angle = indexInRing / (ring + 1f) * 2f * (float)System.Math.PI;
		float radius = (ring + 1f) * ringStep;
		return baseSpawn + new Vector3(MathF.Cos(angle) * radius, 0f, MathF.Sin(angle) * radius);
	}

	private void TickRespawn(float deltaTime)
	{
		if (_ecs == null) return;
		foreach (var kv in _ecs.Players)
		{
			int id = kv.Key;
			var e = kv.Value;
			if (!e.IsAlive()) continue;
			var h = e.Get<CHealth>();
			if (!h.Dead) continue;
			h.RespawnTimer -= deltaTime;
			if (h.RespawnTimer <= 0f)
			{
				Vector3 spawn = GetDeterministicSpawn(id);
				_ecs.RespawnPlayer(id, spawn);
				_multiplayer.SendRespawn(id, spawn);
			}
			else
			{
				e.Set(h);
			}
		}
	}

	private void RecordPlayerHistory(float time)
	{
		if (_ecs == null) return;
		foreach (var kv in _ecs.Players)
		{
			if (_ecs.IsPlayerDead(kv.Key)) continue;
			var pos = kv.Value.Get<CPosition>().Value;
			var input = kv.Value.Get<CMoveInput>();
			var scale = kv.Value.Get<CPlayerScale>();
			float s = scale.Value;
			float height = (input.CrouchHeld ? CollisionSystem.CrouchHeight : CollisionSystem.DefaultHeight) * s;
			float width = CollisionSystem.DefaultWidth * s;
			if (!_playerHistory.TryGetValue(kv.Key, out var list))
			{
				list = new List<(float, Vector3, float, float)>();
				_playerHistory[kv.Key] = list;
			}
			list.Add((time, pos, height, width));
			// Drop snapshots older than the rewind window.
			while (list.Count > 0 && time - list[0].Time > MaxHistorySeconds)
				list.RemoveAt(0);
		}
	}

	// Reconstruct a victim's AABB as it was at `time` using the recorded
	// server-side history, so hits are tested against the position the shooter
	// actually saw (lag compensation) rather than the live, desynced box.
	private AABB GetHistoricalHitbox(int playerId, float time)
	{
		if (_playerHistory.TryGetValue(playerId, out var list) && list.Count > 0)
		{
			(float t, Vector3 pos, float height, float width) best = list[0];
			foreach (var snap in list)
			{
				if (snap.Time <= time)
					best = snap;
				else
					break;
			}
			return CollisionSystem.GetBoundingBox(best.pos, best.width, best.height);
		}
		return _ecs!.GetPlayerHitbox(playerId);
	}

	private void ResolveShots()
	{
		if (_ecs == null || _multiplayer == null) return;
		while (_multiplayer.TryDequeueShot(out var shot))
		{
			// Authoritative player hit detection (host only).
			if (_isHost)
			{
				if (_ecs.IsPlayerDead(shot.ShooterId))
					continue;

				// Server-authoritative ray: ignore the client-supplied origin and
				// direction entirely and rebuild the shot from the server's own
				// state of the shooter (eye position + aim). This guarantees hits
				// are resolved against server hitboxes, never the client's local
				// (interpolated / desynced) view of other players.
				CEyePosition shooterEye = _ecs.GetPlayerEyePosition(shot.ShooterId);
				CMoveInput shooterInput = _ecs.GetPlayerInput(shot.ShooterId);
				Vector3 serverOrigin = shooterEye.Value;
				Vector3 serverDir = WorldFacade.GetAimDirection(shooterInput.Yaw, shooterInput.Pitch);
				shot = new ShotPacket(shot.ShooterId, serverOrigin, serverDir, shot.WeaponId, shot.Rtt);
			}

			// Render a tracer for every shot so all observers see incoming fire.
			Vector3 start = shot.Origin + shot.Direction * 0.6f;
			Vector3 end = shot.Origin + shot.Direction * 1000f;

			if (_isHost)
			{
				// Rewind victims to the moment the shooter fired. The shooter's
				// render time is the current host time minus half their RTT
				// (time for the shot to travel to the server).
				float shotTime = _totalTime - (shot.Rtt * 0.0005f);
				if (shotTime < 0f) shotTime = 0f;

				float bestT = float.PositiveInfinity;
				int hitId = -1;
				foreach (var kv in _ecs.Players)
				{
					if (kv.Key == shot.ShooterId) continue;
					if (_ecs.IsPlayerDead(kv.Key)) continue;
					AABB box = GetHistoricalHitbox(kv.Key, shotTime);
					if (box.Min == box.Max) continue;
					if (box.Raycast(shot.Origin, shot.Direction, 1000f, out float t, out _))
					{
						// Walls block shots: ignore players behind solid blocks.
						if (_world.Raycast(shot.Origin, shot.Direction, t - 0.01f, out _, out _, out _))
							continue;
						if (t < bestT)
						{
							bestT = t;
							hitId = kv.Key;
						}
					}
				}
				if (hitId >= 0)
				{
					end = shot.Origin + shot.Direction * bestT;
					float dmg = ItemRegistry.Get(shot.WeaponId).Damage;
					bool wasAlive = !_ecs.IsPlayerDead(hitId);
					_ecs.ApplyPlayerDamage(hitId, dmg);
					_multiplayer.SendDamage(hitId, dmg, shot.ShooterId);
					// The host applies damage locally but SendDamage only reaches
					// remote peers, so enqueue it locally too so the host shows
					// its own "You were killed by ..." message.
					if (hitId == _multiplayer.LocalPlayerId)
						_incomingDamageLocal.Enqueue(new DamagePacket(hitId, dmg, shot.ShooterId));
					if (wasAlive && _ecs.IsPlayerDead(hitId))
						_multiplayer.SendDeath(hitId, shot.ShooterId);
				}
			}

			// Don't redraw the local shooter's own tracer (already drawn in SpawnShotTracer).
			int localId = _multiplayer.LocalPlayerId;
			if (_tracerRenderer != null && shot.ShooterId != localId)
				_tracerRenderer.Spawn(start, end, new Vector4(1f, 0.85f, 0.35f, 0.9f), 0.09f);
		}
	}

	private static int ParsePort(string port)
	{
		if (int.TryParse(port, out int p) && p > 0 && p <= 65535)
			return p;
		return 7777;
	}

	private void OnWorldBlockChanged(int x, int y, int z, BlockId block, ushort variant, bool isMaterial)
	{
		if (_applyingRemoteBlockChange) return;
		if (_isMultiplayer && _multiplayer != null && _isHost)
		{
			_multiplayer.SendBlockChange(new BlockChangePacket(x, y, z, block, variant, isMaterial));
		}
	}

	private void ApplyRemoteBlockChange(BlockChangePacket block)
	{
		if (_world == null) return;
		_applyingRemoteBlockChange = true;
		try
		{
			if (block.IsMaterial)
				_world.SetBlockMaterial(block.X, block.Y, block.Z, block.Block);
			else if (block.Variant != 0 || block.Block == BlockId.Air)
				_world.SetBlockWithVariant(block.X, block.Y, block.Z, block.Block, block.Variant);
			else
				_world.SetBlock(block.X, block.Y, block.Z, block.Block);
		}
		finally
		{
			_applyingRemoteBlockChange = false;
		}
	}

	private static Vector3 PlayerColor(int playerId)
	{
		float h = (playerId * 0.37f) % 1f;
		float r = MathF.Abs(h * 3f - 1.5f) - 0.5f;
		float g = 1f - MathF.Abs(h * 3f - 1f);
		float b = 1f - MathF.Abs(h * 3f - 2f);
		return new Vector3(MathHelper.Clamp(r, 0.2f, 1f), MathHelper.Clamp(g, 0.2f, 1f), MathHelper.Clamp(b, 0.2f, 1f));
	}

	private void StartMultiplayer(bool host, string ip, int port)
	{
		_multiplayer?.Dispose();
		_isMultiplayer = true;
		_isHost = host;
		_knownPlayers.Clear();
		_knownPlayers[0] = true;
		_pendingRemoteJumps.Clear();
		_pendingLocalJump = false;
		_multiplayer = new MultiplayerPeer(host);
		_multiplayer.IsPlayerDeadCallback = id => _ecs != null && _ecs.PlayerExists(id) && _ecs.IsPlayerDead(id);
		if (host)
		{
			if (!_multiplayer.StartHost(port))
			{
				_menu.MultiplayerStatus = _multiplayer.Status;
				_isMultiplayer = false;
				_multiplayer.Dispose();
				_multiplayer = null;
				return;
			}
		}
		else
		{
			_multiplayer.Connect(ip, port);
		}
		StartGame(42, GameMode.Survival);
	}

	private void ReturnToMenuFromDisconnect()
	{
		string status = _multiplayer?.Status ?? "Disconnected from host";
		_multiplayer?.Dispose();
		_multiplayer = null;
		_isMultiplayer = false;
		_isHost = false;
		_knownPlayers.Clear();
		_pendingRemoteJumps.Clear();
		_pendingLocalJump = false;
		_gameState = GameState.MainMenu;
		if (_menu != null)
		{
			_menu.State = GameState.MainMenu;
			_menu.MultiplayerStatus = status;
		}
		_mouseCaptured = false;
		if (_mouse != null)
		{
			_mouse.Cursor.CursorMode = CursorMode.Normal;
		}
	}

	private static Vector3 ComputeSunDirection(float timeHours)
	{
		float x = timeHours / 24f * 2f * (float)System.Math.PI - (float)System.Math.PI / 2f;
		float y = MathF.Sin(x);
		float x2 = MathF.Cos(x);
		return Vector3.Normalize(new Vector3(x2, y, 0.3f));
	}

	private static float ComputeDayFactor(float sunY)
	{
		return MathHelper.Clamp(sunY * 2f + 0.5f, 0f, 1f);
	}

	private static Vector3 ComputeSkyColor(float dayFactor)
	{
		Vector3 value = new Vector3(0.74f, 0.86f, 0.96f);
		Vector3 vector = new Vector3(0.85f, 0.55f, 0.35f);
		Vector3 vector2 = new Vector3(0.02f, 0.02f, 0.08f);
		if (dayFactor > 0.6f)
		{
			return Vector3.Lerp(vector, value, (dayFactor - 0.6f) / 0.4f);
		}
		if (dayFactor > 0.2f)
		{
			return Vector3.Lerp(vector2, vector, (dayFactor - 0.2f) / 0.4f);
		}
		return vector2;
	}

	private static Vector3 ComputeZenithColor(float dayFactor)
	{
		Vector3 value = new Vector3(0.35f, 0.55f, 0.92f);
		Vector3 vector = new Vector3(0.15f, 0.1f, 0.25f);
		Vector3 vector2 = new Vector3(0.005f, 0.005f, 0.03f);
		if (dayFactor > 0.6f)
		{
			return Vector3.Lerp(vector, value, (dayFactor - 0.6f) / 0.4f);
		}
		if (dayFactor > 0.2f)
		{
			return Vector3.Lerp(vector2, vector, (dayFactor - 0.2f) / 0.4f);
		}
		return vector2;
	}

	private static Vector3 ComputeSunsetColor(float dayFactor)
	{
		Vector3 value = new Vector3(0.55f, 0.72f, 0.92f);
		Vector3 vector = new Vector3(0.45f, 0.25f, 0.55f);
		Vector3 vector2 = new Vector3(0.01f, 0.01f, 0.05f);
		if (dayFactor > 0.6f)
		{
			return Vector3.Lerp(vector, value, (dayFactor - 0.6f) / 0.4f);
		}
		if (dayFactor > 0.2f)
		{
			return Vector3.Lerp(vector2, vector, (dayFactor - 0.2f) / 0.4f);
		}
		return vector2;
	}

	private static Vector3 ComputeFogColor(float dayFactor)
	{
		Vector3 value = new Vector3(0.52f, 0.73f, 0.92f);
		Vector3 vector = new Vector3(0.75f, 0.45f, 0.3f);
		Vector3 vector2 = new Vector3(0.01f, 0.01f, 0.05f);
		if (dayFactor > 0.6f)
		{
			return Vector3.Lerp(vector, value, (dayFactor - 0.6f) / 0.4f);
		}
		if (dayFactor > 0.2f)
		{
			return Vector3.Lerp(vector2, vector, (dayFactor - 0.2f) / 0.4f);
		}
		return vector2;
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
		if (!_initialized)
		{
			return;
		}
		_profiler.BeginFrame();
		try
		{
			_multiplayer?.PollEvents();
			if (_isMultiplayer && _multiplayer != null && _menu != null)
			{
				_menu.MultiplayerStatus = _multiplayer.Status;
			}
			_profiler.Mark("Update.PollEvents");
			float num = MathF.Min((float)dt, 0.1f);
			_totalTime += num;
			_dayTime += num * (1f / 60f) * _dayTimeMultiplier;
			if (_dayTime >= 24f)
			{
				_dayTime -= 24f;
			}
			_sunDir = ComputeSunDirection(_dayTime);
			UpdateRainWeather(num);
			_frameCount++;
			_fpsTimer += dt;
			if (_fpsTimer >= 1.0)
			{
				_currentFps = _frameCount;
				_frameCount = 0;
				_fpsTimer -= 1.0;
			}
			if (_menu != null)
			{
				_gameState = _menu.State;
			}
			_profiler.Mark("Update.PreGame");
			if (_gameState != GameState.Playing || _ecs == null || _world == null)
			{
				_profiler.EndFrame();
				return;
			}
			Vector3 zero = Vector3.Zero;

			// A dead local player cannot act: skip movement, jump, shooting and
			// any outbound command packets. Inbound packets (respawn) are still
			// processed below so the client revives when the server says so.
			bool localDead = _isMultiplayer && _multiplayer != null && _ecs.IsPlayerDead();
			if (localDead)
			{
				if (_isMultiplayer && _multiplayer != null)
				{
					while (_multiplayer.TryDequeueCommand(out _)) { }
					while (_multiplayer.TryDequeueJump(out _)) { }
				}
			}

			if (!_chat.IsOpen && _keyboard != null)
			{
				if (_keyboard.IsKeyPressed(Key.W))
				{
					zero.Z += 1f;
				}
				if (_keyboard.IsKeyPressed(Key.S))
				{
					zero.Z -= 1f;
				}
				if (_keyboard.IsKeyPressed(Key.A))
				{
					zero.X -= 1f;
				}
				if (_keyboard.IsKeyPressed(Key.D))
				{
					zero.X += 1f;
				}
			}
			bool flag = !_chat.IsOpen && (_keyboard?.IsKeyPressed(Key.Space) ?? false);
			bool flag2 = flag && !_lastSpaceState;
			_lastSpaceState = flag;
			bool flyHeld = false;
			if (_gameMode == GameMode.Creative && _ecs != null)
			{
				if (flag2)
				{
					if (_doubleSpaceTimer > 0f)
					{
						bool flag3 = _ecs.IsPlayerFlying();
						_ecs.SetPlayerFlying(!flag3);
						_doubleSpaceTimer = 0f;
					}
					else
					{
						_doubleSpaceTimer = 0.3f;
					}
				}
				_doubleSpaceTimer = MathF.Max(0f, _doubleSpaceTimer - num);
				if (_ecs.IsPlayerFlying())
				{
					flyHeld = true;
				}
			}
			bool sprintHeld = !_chat.IsOpen && (_keyboard?.IsKeyPressed(Key.ControlLeft) ?? false);
			bool flag4 = !_chat.IsOpen && (_keyboard?.IsKeyPressed(Key.ShiftLeft) ?? false);
			bool flyUpHeld = false;
			bool flyDownHeld = false;
			if (_gameMode == GameMode.Creative && _ecs != null && _ecs.IsPlayerFlying())
			{
				flyUpHeld = flag;
				flyDownHeld = flag4;
			}
			if (flag2 && !flyHeld && !localDead)
			{
				_pendingLocalJump = true;
			}
			CMoveInput playerInput = new CMoveInput
			{
				MoveDirection = zero,
				JumpPressed = false,
				SprintHeld = sprintHeld,
				CrouchHeld = flag4,
				FlyHeld = flyHeld,
				FlyUpHeld = flyUpHeld,
				FlyDownHeld = flyDownHeld,
				Yaw = _yaw + _recoilYaw,
				Pitch = _pitch + _recoilPitch
			};
			if (!localDead)
				_ecs.SetPlayerInput(playerInput);
			int localId = _isMultiplayer && _multiplayer != null ? _multiplayer.LocalPlayerId : 0;
			if (_isMultiplayer && _multiplayer != null)
			{
				if (!localDead)
				{
					if (flag2 && !flyHeld)
					{
						_multiplayer.SendJump();
					}
					_multiplayer.SendCommand(new PlayerCommand(localId, playerInput));
				}
				while (_multiplayer.TryDequeueCommand(out var remoteCmd))
				{
					if (!_knownPlayers.ContainsKey(remoteCmd.PlayerId))
					{
						Vector3 remoteSpawn = GetDeterministicSpawn(remoteCmd.PlayerId);
						_ecs.CreatePlayer(remoteSpawn, remoteCmd.PlayerId);
						_knownPlayers[remoteCmd.PlayerId] = true;
					}
					var remoteInput = remoteCmd.Input;
					remoteInput.JumpPressed = false;
					if (!_ecs.IsPlayerDead(remoteCmd.PlayerId))
						_ecs.SetPlayerInput(remoteCmd.PlayerId, remoteInput);
				}
				while (_multiplayer.TryDequeueJump(out int jumpPlayerId))
				{
					if (jumpPlayerId != localId)
					{
						if (!_knownPlayers.ContainsKey(jumpPlayerId))
						{
							Vector3 remoteSpawn = GetDeterministicSpawn(jumpPlayerId);
							_ecs.CreatePlayer(remoteSpawn, jumpPlayerId);
							_knownPlayers[jumpPlayerId] = true;
						}
						_pendingRemoteJumps.Add(jumpPlayerId);
					}
				}
				while (_multiplayer.TryDequeueDisconnectedPlayer(out int leftId))
				{
					if (leftId != localId)
					{
						_ecs.RemovePlayer(leftId);
						_knownPlayers.Remove(leftId);
						_pendingRemoteJumps.Remove(leftId);
					}
				}
				while (_multiplayer.TryDequeueChat(out var chat))
				{
					string name = chat.PlayerId == localId ? "You" : "Player" + chat.PlayerId;
					_chat.AddMessage("<" + name + "> " + chat.Text, new Vector3(0.6f, 0.8f, 1f), _totalTime);
				}
				while (_multiplayer.TryDequeueBlockChange(out var blockChange))
				{
					ApplyRemoteBlockChange(blockChange);
				}
				ResolveShots();
				while (_multiplayer.TryDequeueDamage(out var dmg) || _incomingDamageLocal.TryDequeue(out dmg))
				{
					_ecs.SetPlayerHealth(dmg.TargetId, _ecs.GetPlayerHealth(dmg.TargetId) - dmg.Amount);
					if (_ecs.IsPlayerDead(dmg.TargetId) && dmg.TargetId == localId)
					{
						string killer = dmg.AttackerId == localId ? "yourself" : "Player" + dmg.AttackerId;
						_chat.AddMessage("You were killed by " + killer, new Vector3(1f, 0.4f, 0.4f), _totalTime);
					}
				}
				while (_multiplayer.TryDequeueDeath(out var death))
				{
					if (death.PlayerId == localId) continue;
					if (_ecs.IsPlayerDead(death.PlayerId)) continue;
					_ecs.SetPlayerHealth(death.PlayerId, 0f);
					string victim = death.PlayerId == localId ? "You" : "Player" + death.PlayerId;
					string killer = death.AttackerId == localId ? "you" : (death.AttackerId == death.PlayerId ? "themselves" : "Player" + death.AttackerId);
					_chat.AddMessage(victim + " was killed by " + killer, new Vector3(1f, 0.4f, 0.4f), _totalTime);
				}
				while (_multiplayer.TryDequeueRespawn(out var respawn))
				{
					_ecs.RespawnPlayer(respawn.PlayerId, respawn.Spawn);
				}
				while (_multiplayer.TryDequeuePlayerState(out var state))
				{
					if (state.PlayerId == localId) continue;
					_targetStates[state.PlayerId] = state;
				}
				_stateSyncTimer += num;
				if (_stateSyncTimer >= StateSyncInterval)
				{
					_stateSyncTimer = 0f;
					if (_isHost)
					{
						foreach (var kv in _ecs.Players)
							_multiplayer.SendPlayerState(kv.Key, kv.Value.Get<CPosition>().Value, kv.Value.Get<CVelocity>().Value);
					}
					else
					{
						var localPos = _ecs.GetPlayerPosition();
						var localVel = _ecs.GetPlayerEntity().Get<CVelocity>().Value;
						_multiplayer.SendPlayerState(localId, localPos, localVel);
					}
				}
			if (_isHost)
			{
				TickRespawn(num);
			}
			if (_multiplayer.HostLost)
			{
				ReturnToMenuFromDisconnect();
			}

		{
			float t = 1f - MathF.Exp(-StateSyncLerp * num);
			foreach (var kv in _targetStates)
			{
				int id = kv.Key;
				if (id == localId) continue;
				if (!_knownPlayers.ContainsKey(id)) continue;
				var entity = _ecs.GetPlayerEntity(id);
				if (entity == null || !entity.Value.IsAlive()) continue;
				var current = entity.Value.Get<CPosition>().Value;
				var target = kv.Value.Position;
				entity.Value.Set<CPosition>(new CPosition(Vector3.Lerp(current, target, t)));
			}
		}
		}

			_simAccumulator += num;
			int maxSteps = 240;
			int steps = 0;

			// Environment values are derived only from synchronized state
			// (weather + world), so they are identical on every peer for a
			// given tick. Compute them once before stepping.
			Vector2 windVector = ((_weather == WeatherType.SuperRain) ? _rainWind : Vector2.Zero);
			if (windVector != Vector2.Zero)
			{
				CEyePosition playerEyePosition = _ecs.GetPlayerEyePosition();
				if (_world.Raycast(playerEyePosition.Value, Vector3.UnitY, 64f, out _, out _, out _))
				{
					windVector = Vector2.Zero;
				}
			}
			float moveSpeedScale = ((_weather == WeatherType.Thunder) ? 0.8f : 1f);

			while (_simAccumulator >= FixedStep && steps < maxSteps)
			{
				_simAccumulator -= FixedStep;

				// Buffer jump requests on the exact tick they are consumed so
				// every peer resolves them deterministically inside the step.
				if (_pendingLocalJump)
				{
					if (!(_isMultiplayer && _multiplayer != null && _ecs.IsPlayerDead()))
						_ecs.BufferJump(localId);
					_pendingLocalJump = false;
				}
				if (_pendingRemoteJumps.Count > 0)
				{
					foreach (int jumpId in _pendingRemoteJumps)
						_ecs.BufferJump(jumpId);
					_pendingRemoteJumps.Clear();
				}

			_ecs.UpdateSystems(FixedStep, _world, _aspectRatio, windVector, moveSpeedScale);
			if (_isHost)
				RecordPlayerHistory(_totalTime);
			steps++;
		}
		_profiler.Mark("Update.SimSteps(" + steps + ")");
		Vector3 playerPosition = _ecs.GetPlayerPosition();
			Vector3Int hitBlock;
			Vector3Int hitNormal;
			Vector3 hitPoint;
			if (FixedStep > 0f)
			{
				float num2 = Vector3.Distance(playerPosition, _lastSpeedPos);
				float num3 = num2 / FixedStep;
				_playerSpeed = _playerSpeed * 0.9f + num3 * 0.1f;
			}
			_lastSpeedPos = playerPosition;
			_ecs.UpdateItems(num, _world, _ecs.GetPlayerPosition(), _inventory);
		_profiler.Mark("Update.Items");
			float x = _yaw * ((float)System.Math.PI / 180f);
			float x2 = _pitch * ((float)System.Math.PI / 180f);
			Vector3 vector2 = Vector3.Normalize(new Vector3(MathF.Cos(x2) * MathF.Cos(x), MathF.Sin(x2), MathF.Cos(x2) * MathF.Sin(x)));
			float num4 = Vector3.Dot(vector2, _sunDir);
			CEyePosition playerEyePosition2 = _ecs.GetPlayerEyePosition();
			bool flag5 = _world.GetBlock((int)MathF.Floor(playerEyePosition2.Value.X), (int)MathF.Floor(playerEyePosition2.Value.Y), (int)MathF.Floor(playerEyePosition2.Value.Z)) == BlockId.Water;
			bool flag6 = _world.Raycast(playerEyePosition2.Value, _sunDir, 200f, out hitNormal, out hitBlock, out hitPoint);
			bool flag7 = _sunDir.Y > 0.05f;
			if (num4 > 0.995f && !flag5 && !flag6 && flag7)
			{
				float num5 = MathHelper.Clamp((_sunDir.Y - 0.05f) / 0.5f, 0f, 1f);
				_sunExposure = MathF.Min(2.5f * num5, _sunExposure + 0.4f * num5 * num);
				_totalSunGazeTime += num * num5;
				if (_totalSunGazeTime < 10f)
				{
					_permanentBurnIntensity = 0f;
				}
				else if (_totalSunGazeTime >= 60f)
				{
					_permanentBurnIntensity = 2.5f;
				}
				else
				{
					float num6 = (_totalSunGazeTime - 10f) / 50f;
					_permanentBurnIntensity = 0.3f + num6 * 2.2f;
				}
			}
			else
			{
				_sunExposure *= MathF.Exp(-0.04f * num);
			}
		_world.UpdateChunksAroundPlayer(_ecs.GetPlayerPosition(), vector2);
		_world.UpdateTreeGrowth(num, _ecs.GetPlayerPosition());
		_profiler.Mark($"Update.WorldChunks(pending gen {_world.PendingGenCount}, mesh {_world.PendingMeshCount})");
			int num7 = _fallingTree?.ActiveCount ?? 0;
			_fallingTree?.Update(num, _world);
			if (num7 > 0 && (_fallingTree == null || _fallingTree.ActiveCount == 0) && _gameMode == GameMode.Survival)
			{
				int num8 = _fallingTree?.ConsumeTrunkDrops() ?? 0;
				if (num8 > 0)
				{
					Vector3 breakPivot = _fallingTree.BreakPivot;
					Vector3 center = new Vector3(breakPivot.X, breakPivot.Y, breakPivot.Z);
					while (num8 > 0)
					{
						int num9 = System.Math.Min(num8, 64);
						SpawnItemDrop(BlockId.Wood, center, num9);
						num8 -= num9;
					}
				}
			}
			ProcessMining(num);
			UpdateTargetedBlock();
			UpdateWeapon(num);
			UpdateCombatState(num);
			_profiler.Mark("Update.MiningWeaponCombat");
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine("[Game] Update error: " + ex.Message);
		}
		_profiler.EndFrame();
	}

	private void ProcessMining(float deltaTime)
	{
		if (_mouse == null || !_mouseCaptured || _ecs == null || _world == null)
		{
			return;
		}
		bool flag = _mouse.IsButtonPressed(MouseButton.Left);
		bool flag2 = flag && !_lastLeftButton;
		_lastLeftButton = flag;
		bool flag3 = _mouse.IsButtonPressed(MouseButton.Right);
		bool flag4 = flag3 && !_lastRightButton;
		_lastRightButton = flag3;
		bool flag5 = IsHoldingWeapon();
		CameraSyncSystem.AimActive = flag5 && flag3;
		if (flag5 && _weaponRenderer != null)
		{
			HandleWeaponActions(deltaTime, flag, flag2, flag3, flag4);
			return;
		}
		CEyePosition playerEyePosition = _ecs.GetPlayerEyePosition();
		CMoveInput playerInput = _ecs.GetPlayerInput();
		Vector3 item = CameraSyncSystem.GetOrientation(playerInput).Forward;
		if (flag)
		{
			Ray ray = new Ray(playerEyePosition.Value, item, 6f);
			if (_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out var _, out var _))
			{
				if (!BlockRegistry.IsBreakable(_world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z)))
				{
					_miningTarget = null;
					_miningProgress = 0f;
					return;
				}
				BlockId block = _world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z);
				if (BlockClassifier.IsTreeWood(block) && HasAdjacentRoots(hitBlock.X, hitBlock.Y, hitBlock.Z))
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
					if (flag2)
					{
						BreakBlockWithTreeFall(hitBlock.X, hitBlock.Y, hitBlock.Z);
						_miningProgress = 0f;
					}
					else
					{
						_miningProgress += deltaTime;
						if (_miningProgress >= 0.25f)
						{
							BreakBlockWithTreeFall(hitBlock.X, hitBlock.Y, hitBlock.Z);
							_miningProgress = 0f;
						}
					}
				}
				else
				{
					float num = _world.GetBlockMiningTime(hitBlock.X, hitBlock.Y, hitBlock.Z, _ecs.GetPlayerToolSpeedMultiplier());
					if (num <= 0f)
					{
						num = 0.1f;
					}
					_miningProgress += deltaTime;
					if (_miningProgress >= num)
					{
						BlockId block2 = _world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z);
						BlockId material = _world.GetMaterial(hitBlock.X, hitBlock.Y, hitBlock.Z);
						BreakBlockWithTreeFall(hitBlock.X, hitBlock.Y, hitBlock.Z);
						if (_fallingTree == null || _fallingTree.ActiveCount == 0)
						{
							Vector3 center = new Vector3((float)hitBlock.X + 0.5f, (float)hitBlock.Y + 0.5f, (float)hitBlock.Z + 0.5f);
							SpawnItemDrop(block2, center, 1);
							if (BlockClassifier.IsCoverTarget(block2) && material != BlockId.Air)
							{
								SpawnItemDrop(material, center, 1);
							}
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
		if (!flag4 || _inventory == null)
		{
			return;
		}
		Ray ray2 = new Ray(playerEyePosition.Value, item, 6f);
		if (!_world.Raycast(ray2.Origin, ray2.Direction, ray2.MaxDistance, out var hitBlock2, out var hitNormal2, out var hitPoint2))
		{
			return;
		}
		BlockId block3 = _world.GetBlock(hitBlock2.X, hitBlock2.Y, hitBlock2.Z);
		if (BlockClassifier.IsDoor(block3))
		{
			ushort variant = _world.GetVariant(hitBlock2.X, hitBlock2.Y, hitBlock2.Z);
			ushort variant2 = (ushort)(variant ^ 2);
			_world.SetBlockWithVariant(hitBlock2.X, hitBlock2.Y, hitBlock2.Z, block3, variant2);
			BlockId blockId = ((block3 == BlockId.DoorDown) ? BlockId.DoorUp : BlockId.DoorDown);
			int wy = ((block3 == BlockId.DoorDown) ? (hitBlock2.Y + 1) : (hitBlock2.Y - 1));
			BlockId block4 = _world.GetBlock(hitBlock2.X, wy, hitBlock2.Z);
			if (block4 == blockId)
			{
				ushort variant3 = _world.GetVariant(hitBlock2.X, wy, hitBlock2.Z);
				ushort variant4 = (ushort)(variant3 ^ 2);
				_world.SetBlockWithVariant(hitBlock2.X, wy, hitBlock2.Z, blockId, variant4);
			}
			return;
		}
		if (BlockClassifier.IsCoverTarget(block3))
		{
			IKeyboard? keyboard = _keyboard;
			if (keyboard == null || !keyboard.IsKeyPressed(Key.ShiftLeft))
			{
				if (!_inventory.HasBlock(_selectedSlot))
				{
					return;
				}
				BlockId block5 = _inventory.GetBlock(_selectedSlot);
				if (!BlockClassifier.IsCoverTarget(block5))
				{
					if (BlockClassifier.IsCoverMaterial(block5) && _world.GetMaterial(hitBlock2.X, hitBlock2.Y, hitBlock2.Z) == BlockId.Air)
					{
						_world.SetBlockMaterial(hitBlock2.X, hitBlock2.Y, hitBlock2.Z, block5);
						_inventory.ConsumeBlock(_selectedSlot);
					}
					return;
				}
			}
		}
		int num2 = hitBlock2.X + hitNormal2.X;
		int num3 = hitBlock2.Y + hitNormal2.Y;
		int num4 = hitBlock2.Z + hitNormal2.Z;
		AABB playerBoundingBox = _ecs.GetPlayerBoundingBox();
		bool flag6 = false;
		BlockId block6 = _inventory.GetBlock(_selectedSlot);
		if (block6 != BlockId.Air && _inventory.HasBlock(_selectedSlot))
		{
			BlockHitbox hitbox = BlockRegistry.GetHitbox(block6);
			ushort variant5 = 0;
			switch (block6)
			{
			case BlockId.DoorDown:
			{
				if ((float)hitNormal2.X > 0.5f || (float)hitNormal2.X < -0.5f)
				{
					variant5 = 0;
					break;
				}
				if ((float)hitNormal2.Z > 0.5f || (float)hitNormal2.Z < -0.5f)
				{
					variant5 = 1;
					break;
				}
				float x = hitPoint2.X - ((float)hitBlock2.X + 0.5f);
				float x2 = hitPoint2.Z - ((float)hitBlock2.Z + 0.5f);
				variant5 = ((!(MathF.Abs(x) >= MathF.Abs(x2))) ? ((ushort)1) : ((ushort)0));
				break;
			}
			case BlockId.HorizontalPlate:
			{
				if ((float)hitNormal2.Y > 0.5f)
				{
					variant5 = 0;
					break;
				}
				if ((float)hitNormal2.Y < -0.5f)
				{
					variant5 = 1;
					break;
				}
				float num6 = hitPoint2.Y - (float)hitBlock2.Y;
				variant5 = ((num6 > 0.5f) ? ((ushort)1) : ((ushort)0));
				break;
			}
			case BlockId.VerticalPlate:
			{
				if ((float)hitNormal2.X > 0.5f)
				{
					variant5 = 0;
					break;
				}
				if ((float)hitNormal2.X < -0.5f)
				{
					variant5 = 1;
					break;
				}
				if ((float)hitNormal2.Z > 0.5f)
				{
					variant5 = 2;
					break;
				}
				if ((float)hitNormal2.Z < -0.5f)
				{
					variant5 = 3;
					break;
				}
				float num7 = hitPoint2.X - ((float)hitBlock2.X + 0.5f);
				float num8 = hitPoint2.Z - ((float)hitBlock2.Z + 0.5f);
				variant5 = ((!(MathF.Abs(num7) >= MathF.Abs(num8))) ? ((ushort)((num8 < 0f) ? 2 : 3)) : ((!(num7 < 0f)) ? ((ushort)1) : ((ushort)0)));
				break;
			}
			case BlockId.Stair:
			{
				bool flag7 = DetermineStairUpsideDown(hitNormal2, hitPoint2, hitBlock2);
				ushort num5 = DetermineStairDirection(_world, num2, num3, num4, playerInput.Yaw, flag7);
				variant5 = (ushort)(num5 | (flag7 ? 16 : 0));
				break;
			}
			}
			IReadOnlyList<AABB> localAABBs = hitbox.GetLocalAABBs(variant5);
			Vector3 vector = new Vector3(num2, num3, num4);
			foreach (AABB item2 in localAABBs)
			{
				AABB other = new AABB(vector + item2.Min, vector + item2.Max);
				if (playerBoundingBox.Intersects(other))
				{
					flag6 = true;
					break;
				}
			}
			if (!flag6 && block6 == BlockId.DoorDown)
			{
				Vector3 vector2 = new Vector3(num2, num3 + 1, num4);
				IReadOnlyList<AABB> localAABBs2 = BlockRegistry.GetHitbox(BlockId.DoorUp).GetLocalAABBs(variant5);
				foreach (AABB item3 in localAABBs2)
				{
					AABB other2 = new AABB(vector2 + item3.Min, vector2 + item3.Max);
					if (playerBoundingBox.Intersects(other2))
					{
						flag6 = true;
						break;
					}
				}
			}
		}
		if (flag6 || block6 == BlockId.Air || !_inventory.HasBlock(_selectedSlot) || !BlockClassifier.IsReplaceable(_world.GetBlock(num2, num3, num4)))
		{
			return;
		}
		switch (block6)
		{
		case BlockId.DoorDown:
		{
			if (!BlockClassifier.IsReplaceable(_world.GetBlock(num2, num3 + 1, num4)))
			{
				return;
			}
			ushort variant7;
			if ((float)hitNormal2.X > 0.5f)
			{
				variant7 = 0;
			}
			else if ((float)hitNormal2.X < -0.5f)
			{
				variant7 = 0;
			}
			else if ((float)hitNormal2.Z > 0.5f)
			{
				variant7 = 1;
			}
			else if ((float)hitNormal2.Z < -0.5f)
			{
				variant7 = 1;
			}
			else
			{
				float x3 = hitPoint2.X - ((float)hitBlock2.X + 0.5f);
				float x4 = hitPoint2.Z - ((float)hitBlock2.Z + 0.5f);
				variant7 = ((!(MathF.Abs(x3) >= MathF.Abs(x4))) ? ((ushort)1) : ((ushort)0));
			}
			_world.SetBlockWithVariant(num2, num3, num4, BlockId.DoorDown, variant7);
			_world.SetBlockWithVariant(num2, num3 + 1, num4, BlockId.DoorUp, variant7);
			break;
		}
		case BlockId.HorizontalPlate:
		{
			ushort variant8;
			if ((float)hitNormal2.Y > 0.5f)
			{
				variant8 = 0;
			}
			else if ((float)hitNormal2.Y < -0.5f)
			{
				variant8 = 1;
			}
			else
			{
				float num10 = hitPoint2.Y - (float)hitBlock2.Y;
				variant8 = ((num10 > 0.5f) ? ((ushort)1) : ((ushort)0));
			}
			_world.SetBlockWithVariant(num2, num3, num4, block6, variant8);
			break;
		}
		case BlockId.VerticalPlate:
		{
			ushort variant9;
			if ((float)hitNormal2.X > 0.5f)
			{
				variant9 = 0;
			}
			else if ((float)hitNormal2.X < -0.5f)
			{
				variant9 = 1;
			}
			else if ((float)hitNormal2.Z > 0.5f)
			{
				variant9 = 2;
			}
			else if ((float)hitNormal2.Z < -0.5f)
			{
				variant9 = 3;
			}
			else
			{
				float num11 = hitPoint2.X - ((float)hitBlock2.X + 0.5f);
				float num12 = hitPoint2.Z - ((float)hitBlock2.Z + 0.5f);
				variant9 = ((!(MathF.Abs(num11) >= MathF.Abs(num12))) ? ((ushort)((num12 < 0f) ? 2 : 3)) : ((!(num11 < 0f)) ? ((ushort)1) : ((ushort)0)));
			}
			_world.SetBlockWithVariant(num2, num3, num4, block6, variant9);
			break;
		}
		case BlockId.Stair:
		{
			bool flag8 = DetermineStairUpsideDown(hitNormal2, hitPoint2, hitBlock2);
			ushort num9 = DetermineStairDirection(_world, num2, num3, num4, playerInput.Yaw, flag8);
			ushort variant6 = (ushort)(num9 | (flag8 ? 16 : 0));
			_world.SetBlockWithVariant(num2, num3, num4, block6, variant6);
			break;
		}
		default:
			_world.SetBlock(num2, num3, num4, block6);
			break;
		}
		_inventory.ConsumeBlock(_selectedSlot);
	}

	private bool IsHoldingWeapon()
	{
		if (_inventory == null || !_inventory.IsItem(_selectedSlot))
		{
			return false;
		}
		ItemId item = _inventory.GetItem(_selectedSlot);
		ItemCategory category = ItemRegistry.Get(item).Category;
		return category == ItemCategory.Weapon || category == ItemCategory.Gun;
	}

    private float GetHeldWeaponAttackSpeed()
    {
        if (_inventory == null || !_inventory.IsItem(_selectedSlot))
        {
            return 4f;
        }
        return ItemRegistry.Get(_inventory.GetItem(_selectedSlot)).AttackSpeed;
    }

    private float GetHeldWeaponDamage()
    {
        if (_inventory == null || !_inventory.IsItem(_selectedSlot))
        {
            return 10f;
        }
        return ItemRegistry.Get(_inventory.GetItem(_selectedSlot)).Damage;
    }

	private void HandleWeaponActions(float deltaTime, bool leftDown, bool leftClicked, bool rightDown, bool rightClicked)
	{
		WeaponRenderer weaponRenderer = _weaponRenderer;
		weaponRenderer.TriggerAim(rightDown);
		if (_isReloading && GetHeldWeaponId() != _reloadWeaponId)
		{
			_isReloading = false;
		}
		ItemId heldWeaponId = GetHeldWeaponId();
		int num = ((heldWeaponId != ItemId.None) ? ItemRegistry.GetMagazineSize(heldWeaponId) : 0);
		int num2 = ((heldWeaponId != ItemId.None) ? GetAmmo(heldWeaponId) : 0);
		_fireCooldown -= deltaTime;
		if (leftDown && !_isReloading)
		{
			if (num > 0 && num2 <= 0)
			{
				StartReload();
			}
			else if (num > 0 && _fireCooldown <= 0f && num2 > 0)
			{
				FireWeapon(heldWeaponId);
			}
			else if (num == 0 && _fireCooldown <= 0f)
			{
				weaponRenderer.TriggerShoot();
				float heldWeaponAttackSpeed = GetHeldWeaponAttackSpeed();
				_fireCooldown = ((heldWeaponAttackSpeed > 0f) ? (1f / heldWeaponAttackSpeed) : 0.25f);
			}
		}
	}

	private void FireWeapon(ItemId weaponId)
	{
		if (_isMultiplayer && _multiplayer != null && _ecs.IsPlayerDead())
			return;
		WeaponRenderer weaponRenderer = _weaponRenderer;
		weaponRenderer.TriggerShoot();
		SetAmmo(weaponId, GetAmmo(weaponId) - 1);
		ApplyRecoil();
		SpawnShotTracer();
		float heldWeaponAttackSpeed = GetHeldWeaponAttackSpeed();
		_fireCooldown = ((heldWeaponAttackSpeed > 0f) ? (1f / heldWeaponAttackSpeed) : 0.25f);
		if (GetAmmo(weaponId) <= 0)
		{
			StartReload();
		}
	}

    private void SpawnShotTracer()
    {
        if (_ecs == null || _world == null || _tracerRenderer == null)
        {
            return;
        }
        CEyePosition playerEyePosition = _ecs.GetPlayerEyePosition();
        (Vector3 Forward, Vector3 Right, Vector3 Up) effectiveOrientation = GetEffectiveOrientation();
        Vector3 item = effectiveOrientation.Forward;
        Vector3 item2 = effectiveOrientation.Right;
        Vector3 item3 = effectiveOrientation.Up;
        Vector3 start = playerEyePosition.Value + item * 0.6f + item2 * 0.22f - item3 * 0.18f;
        Ray ray = new Ray(playerEyePosition.Value, item, 1000f);
        Vector3 end;

        // Client-side block raycast is only used for the local visual tracer and
        // bullet holes. Player hit detection is done authoritatively on the host.
        if (_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out var hitNormal, out var hitPoint))
        {
            end = hitPoint;
            BlockId block = _world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z);
            if (block != BlockId.Air && block != BlockId.Water && block != BlockId.Glass)
            {
                BulletHoles.Add(normal: new Vector3(hitNormal.X, hitNormal.Y, hitNormal.Z), position: hitPoint);
            }
        }
        else
        {
            end = playerEyePosition.Value + item * 1000f;
        }

        _tracerRenderer.Spawn(start, end, new Vector4(1f, 0.85f, 0.35f, 0.9f), 0.09f);

        // Send the shot to the server so it can resolve player hits authoritatively.
			if (_isMultiplayer && _multiplayer != null)
			{
				int shooterId = _multiplayer.LocalPlayerId;
				_multiplayer.SendShot(new ShotPacket(shooterId, ray.Origin, ray.Direction, GetHeldWeaponId()));
			}
    }

	private void StartReload()
	{
		if (_isReloading)
		{
			return;
		}
		ItemId heldWeaponId = GetHeldWeaponId();
		if (heldWeaponId != ItemId.None)
		{
			int magazineSize = ItemRegistry.GetMagazineSize(heldWeaponId);
			if (magazineSize > 0 && GetAmmo(heldWeaponId) < magazineSize)
			{
				_isReloading = true;
				_reloadTimer = 2.5f;
				_reloadWeaponId = heldWeaponId;
				_recoilShots = 0;
				_weaponRenderer?.TriggerReload();
			}
		}
	}

	private void UpdateCombatState(float deltaTime)
	{
		_timeSinceLastShot += deltaTime;
		if (_isReloading)
		{
			_reloadTimer -= deltaTime;
			if (_reloadTimer <= 0f)
			{
				_isReloading = false;
				if (_reloadWeaponId != ItemId.None)
				{
					int magazineSize = ItemRegistry.GetMagazineSize(_reloadWeaponId);
					if (magazineSize > 0)
					{
						SetAmmo(_reloadWeaponId, magazineSize);
					}
				}
			}
		}
		if (_recoilHold > 0f)
		{
			_recoilHold -= deltaTime;
		}
		else if (_recoilPitch != 0f || _recoilYaw != 0f)
		{
			float t = 1f - MathF.Exp(-9f * deltaTime);
			_recoilPitch = MathHelper.Lerp(_recoilPitch, 0f, t);
			_recoilYaw = MathHelper.Lerp(_recoilYaw, 0f, t);
			if (MathF.Abs(_recoilPitch) < 0.01f && MathF.Abs(_recoilYaw) < 0.01f)
			{
				_recoilPitch = 0f;
				_recoilYaw = 0f;
				_recoilShots = 0;
			}
		}
		_tracerRenderer?.Update(deltaTime);
	}

	private void ApplyRecoil()
	{
		float attackSpeed = GetHeldWeaponAttackSpeed();
		float autoInterval = (attackSpeed > 0f) ? (1f / attackSpeed) : 0.25f;
		// The longer the pause since the previous shot, the less the spray pattern
		// applies. Continuous (full-auto) fire stays at full strength; slow
		// (semi-auto) clicks are scaled down but still kick. Only a very long
		// pause fully recovers the muzzle and restarts the pattern from the top.
		if (_timeSinceLastShot > autoInterval * RecoilBurstReset)
		{
			_recoilShots = 0;
		}
		float over = MathF.Max(0f, _timeSinceLastShot - autoInterval);
		float sprayFactor = RecoilSprayFloor + (1f - RecoilSprayFloor) * MathF.Exp(-over / (autoInterval * 1.5f));

		SprayPattern sprayPattern = GetSprayPattern(GetHeldWeaponId());
		int recoilShots = _recoilShots;
		float num = (CameraSyncSystem.AimActive ? (RecoilAimKick / RecoilKick) : 1f) * sprayFactor * sprayPattern.RecoilScale;
		Vector2 vector = sprayPattern.GetShotOffset(recoilShots, _sprayRng);
		_recoilPitch = vector.Y * num;
		_recoilYaw = vector.X * num;
		_recoilShots++;
		_recoilHold = RecoilHoldTime;
		_timeSinceLastShot = 0f;
	}

	private SprayPattern GetSprayPattern(ItemId id)
	{
		if (_sprayPatterns != null && _sprayPatterns.Weapons.TryGetValue(id.ToString(), out var value))
		{
			return value;
		}
		return SprayPattern.Default;
	}

	private int GetAmmo(ItemId id)
	{
		if (!_magAmmo.TryGetValue(id, out var value))
		{
			value = ItemRegistry.GetMagazineSize(id);
			_magAmmo[id] = value;
		}
		return value;
	}

	private void SetAmmo(ItemId id, int value)
	{
		_magAmmo[id] = value;
	}

	private ItemId GetHeldWeaponId()
	{
		if (_inventory == null || !_inventory.IsItem(_selectedSlot))
		{
			return ItemId.None;
		}
		ItemId item = _inventory.GetItem(_selectedSlot);
		ItemCategory category = ItemRegistry.Get(item).Category;
		return (category == ItemCategory.Weapon || category == ItemCategory.Gun) ? item : ItemId.None;
	}

	private (Vector3 Forward, Vector3 Right, Vector3 Up) GetEffectiveOrientation()
	{
		float yaw = _yaw + _recoilYaw;
		float pitch = _pitch + _recoilPitch;
		return CameraSyncSystem.GetOrientation(new CMoveInput
		{
			Yaw = yaw,
			Pitch = pitch
		});
	}

	private static bool DetermineStairUpsideDown(Vector3Int hitNormal, Vector3 hitPoint, Vector3Int hitBlock)
	{
		if ((float)hitNormal.Y > 0.5f)
		{
			return false;
		}
		if ((float)hitNormal.Y < -0.5f)
		{
			return true;
		}
		float num = hitPoint.Y - (float)hitBlock.Y;
		return num > 0.5f;
	}

	private static ushort DetermineStairDirection(VoxelWorld world, int px, int py, int pz, float yaw, bool upsideDown)
	{
		float x = yaw * ((float)System.Math.PI / 180f);
		float num = MathF.Cos(x);
		float num2 = MathF.Sin(x);
		ushort num3 = ((!(MathF.Abs(num) >= MathF.Abs(num2))) ? ((!(num2 > 0f)) ? ((ushort)1) : ((ushort)0)) : ((ushort)((num > 0f) ? 3 : 2)));
		(int, int) tuple = AscendVector(num3);
		(int, int, int)[] array = new(int, int, int)[4]
		{
			(0, -1, 0),
			(1, 0, 1),
			(0, 1, 2),
			(-1, 0, 3)
		};
		int[] array2 = new int[4];
		for (int i = 0; i < 4; i++)
		{
			int wx = px + array[i].Item1;
			int wz = pz + array[i].Item2;
			array2[i] = -1;
			if (world.GetBlock(wx, py, wz) != BlockId.Stair)
			{
				continue;
			}
			ushort variant = world.GetVariant(wx, py, wz);
			if ((variant & 0x10) != 0 == upsideDown)
			{
				ushort num4 = (ushort)(variant & 0xF);
				if (num4 <= 3)
				{
					array2[i] = num4;
				}
			}
		}
		(int, int)[] array3 = new(int, int)[4]
		{
			(0, 1),
			(1, 2),
			(2, 3),
			(3, 0)
		};
		(int, int)[] array4 = array3;
		for (int j = 0; j < array4.Length; j++)
		{
			(int, int) tuple2 = array4[j];
			int num5 = array2[tuple2.Item1];
			int num6 = array2[tuple2.Item2];
			if (num5 >= 0 && num6 >= 0 && num5 <= 1 != num6 <= 1)
			{
				int num7 = array[tuple2.Item1].Item1 + array[tuple2.Item2].Item1;
				int num8 = array[tuple2.Item1].Item2 + array[tuple2.Item2].Item2;
				(int, int) tuple3 = AscendVector((ushort)num5);
				(int, int) tuple4 = AscendVector((ushort)num6);
				bool flag = (tuple3.Item1 + tuple4.Item1) * num7 + (tuple3.Item2 + tuple4.Item2) * num8 < 0;
				StairDirection stairDirection = ((num7 < 0 && num8 < 0) ? StairDirection.NorthWest : ((num7 > 0 && num8 < 0) ? StairDirection.NorthEast : ((num7 >= 0 || num8 <= 0) ? StairDirection.SouthEast : StairDirection.SouthWest)));
				if (flag)
				{
					return (ushort)stairDirection;
				}
				return (ushort)(stairDirection + 4);
			}
		}
		for (int k = 0; k < 2; k++)
		{
			int num9;
			if (k != 0)
			{
				(num9, _) = tuple;
			}
			else
			{
				num9 = -tuple.Item1;
			}
			int num10 = num9;
			int num11 = ((k == 0) ? (-tuple.Item2) : tuple.Item2);
			int wx2 = px + num10;
			int wz2 = pz + num11;
			if (world.GetBlock(wx2, py, wz2) != BlockId.Stair)
			{
				continue;
			}
			ushort variant2 = world.GetVariant(wx2, py, wz2);
			if ((variant2 & 0x10) != 0 != upsideDown)
			{
				continue;
			}
			ushort num12 = (ushort)(variant2 & 0xF);
			if (num12 <= 3 && IsPerpendicular(num3, num12) && IsCornerConnectionValid(world, px, py, pz, num3, upsideDown, num12))
			{
				ushort a = ((k == 0) ? OppositeDir(num3) : num3);
				ushort b = ((k == 0) ? OppositeDir(num12) : num12);
				StairDirection stairDirection2 = CombineCorner(a, b);
				ushort num13 = (ushort)stairDirection2;
				if (k == 1)
				{
					num13 += 4;
				}
				return num13;
			}
		}
		return num3;
	}

	private static (int dx, int dz) AscendVector(ushort dir)
	{
		if (1 == 0)
		{
		}
		(int, int) result = dir switch
		{
			0 => (0, -1), 
			1 => (0, 1), 
			2 => (1, 0), 
			3 => (-1, 0), 
			_ => (0, 0), 
		};
		if (1 == 0)
		{
		}
		return result;
	}

	private static bool IsPerpendicular(ushort a, ushort b)
	{
		bool flag = a <= 1;
		bool flag2 = b <= 1;
		return flag != flag2;
	}

	private static ushort OppositeDir(ushort dir)
	{
		if (1 == 0)
		{
		}
		ushort result = dir switch
		{
			0 => 1, 
			1 => 0, 
			2 => 3, 
			3 => 2, 
			_ => dir, 
		};
		if (1 == 0)
		{
		}
		return result;
	}

	private static StairDirection CombineCorner(ushort a, ushort b)
	{
		bool flag = a == 0 || b == 0;
		bool flag2 = a == 1 || b == 1;
		bool flag3 = a == 2 || b == 2;
		bool flag4 = a == 3 || b == 3;
		if (flag && flag3)
		{
			return StairDirection.NorthEast;
		}
		if (flag && flag4)
		{
			return StairDirection.NorthWest;
		}
		if (flag2 && flag3)
		{
			return StairDirection.SouthEast;
		}
		if (flag2 && flag4)
		{
			return StairDirection.SouthWest;
		}
		return (StairDirection)a;
	}

	private static bool IsCornerConnectionValid(VoxelWorld world, int px, int py, int pz, ushort baseDir, bool upsideDown, ushort neighborDir)
	{
		(int, int) tuple = AscendVector(neighborDir);
		int wx = px - tuple.Item1;
		int wz = pz - tuple.Item2;
		if (world.GetBlock(wx, py, wz) != BlockId.Stair)
		{
			return true;
		}
		ushort variant = world.GetVariant(wx, py, wz);
		if ((variant & 0x10) != 0 != upsideDown)
		{
			return true;
		}
		ushort num = (ushort)(variant & 0xF);
		return num != baseDir;
	}

	private void BreakBlockWithTreeFall(int x, int y, int z)
	{
		BlockId block = _world.GetBlock(x, y, z);
		if (BlockClassifier.IsDoor(block))
		{
			_world.SetBlock(x, y, z, BlockId.Air);
			BlockId blockId = ((block == BlockId.DoorDown) ? BlockId.DoorUp : BlockId.DoorDown);
			int wy = ((block == BlockId.DoorDown) ? (y + 1) : (y - 1));
			if (_world.GetBlock(x, wy, z) == blockId)
			{
				_world.SetBlock(x, wy, z, BlockId.Air);
			}
		}
		else if (BlockClassifier.IsRoot(block))
		{
			_world.SetBlock(x, y, z, BlockId.Air);
		}
		else if (!BlockClassifier.IsTreeWood(block) || !HasAdjacentRoots(x, y, z))
		{
			if (BlockClassifier.IsTreeWood(block))
			{
				_fallingTree.TriggerTreeFall(x, y, z, _world);
			}
			else
			{
				_world.SetBlock(x, y, z, BlockId.Air);
			}
		}
	}

	private void SpawnItemDrop(BlockId block, Vector3 center, int count)
	{
		if (block != BlockId.Air && _ecs != null)
		{
			float x = (float)(Random.Shared.NextDouble() - 0.5) * 2.5f;
			float z = (float)(Random.Shared.NextDouble() - 0.5) * 2.5f;
			float y = 3f + (float)Random.Shared.NextDouble() * 1.5f;
			SpawnDroppedItem(center, block, ItemId.None, count, new Vector3(x, y, z));
		}
	}

	private void SpawnDroppedItem(Vector3 position, BlockId block, ItemId item, int count, Vector3 velocity)
	{
		if (_ecs != null && count > 0)
		{
			if (block != BlockId.Air)
			{
				_ecs.CreateItem(position, block, count, velocity);
			}
			else if (item != ItemId.None)
			{
				_ecs.CreateItem(position, item, count, velocity);
			}
		}
	}

	private void HandleDropKey()
	{
		if (_inventory == null || _ecs == null)
		{
			return;
		}
		bool flag = _keyboard != null && (_keyboard.IsKeyPressed(Key.ControlLeft) || _keyboard.IsKeyPressed(Key.ControlRight));
		if (_inventoryOpen)
		{
			if (TryGetInventorySlotAt(_lastMousePos.X, _lastMousePos.Y, _window.Size.X, _window.Size.Y, out Storage storage, out int slot) && storage != null && storage.HasContent(slot))
			{
				int count = storage.GetCount(slot);
				int count2 = ((!flag) ? 1 : count);
				(BlockId, ItemId, int) tuple = storage.RemoveFromSlot(slot, count2);
				DropToWorld(tuple.Item1, tuple.Item2, tuple.Item3);
			}
			else
			{
				int count3 = ((!flag) ? 1 : _inventory.HeldCount);
				var (block, item, count4) = _inventory.TakeFromHeld(count3);
				DropToWorld(block, item, count4);
			}
		}
		else
		{
			int selectedSlot = _selectedSlot;
			if (_inventory.HasContent(selectedSlot))
			{
				int count5 = _inventory.GetCount(selectedSlot);
				int count6 = ((!flag) ? 1 : count5);
				(BlockId, ItemId, int) tuple3 = _inventory.Grid.RemoveFromSlot(selectedSlot, count6);
				DropToWorld(tuple3.Item1, tuple3.Item2, tuple3.Item3);
			}
		}
	}

	private void DropToWorld(BlockId block, ItemId item, int count)
	{
		if (count > 0 && _ecs != null && (block != BlockId.Air || item != ItemId.None))
		{
			Vector3 value = _ecs.GetPlayerEyePosition().Value;
			Vector3 playerForward = GetPlayerForward();
			Vector3 position = value + playerForward * 0.8f;
			float x = playerForward.X * 2.5f + (float)(Random.Shared.NextDouble() - 0.5) * 1.5f;
			float z = playerForward.Z * 2.5f + (float)(Random.Shared.NextDouble() - 0.5) * 1.5f;
			float y = 3.5f;
			Vector3 velocity = new Vector3(x, y, z);
			SpawnDroppedItem(position, block, item, count, velocity);
		}
	}

	private Vector3 GetPlayerForward()
	{
		if (_ecs == null)
		{
			return new Vector3(0f, 0f, -1f);
		}
		CMoveInput playerInput = _ecs.GetPlayerInput();
		Vector3 item = CameraSyncSystem.GetOrientation(playerInput).Forward;
		return Vector3.Normalize(item);
	}

	private bool HasAdjacentRoots(int x, int y, int z)
	{
		for (int i = -1; i <= 1; i++)
		{
			for (int j = -1; j <= 1; j++)
			{
				if (i != 0 || j != 0)
				{
					BlockId block = _world.GetBlock(x + i, y, z + j);
					if (BlockClassifier.IsRoot(block))
					{
						return true;
					}
				}
			}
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
		CEyePosition playerEyePosition = _ecs.GetPlayerEyePosition();
		CMoveInput playerInput = _ecs.GetPlayerInput();
		Vector3 item = CameraSyncSystem.GetOrientation(playerInput).Forward;
		Ray ray = new Ray(playerEyePosition.Value, item, 6f);
		if (_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out var _, out var _))
		{
			_targetedBlock = hitBlock;
			_targetedBlockId = _world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z);
			_targetedBlockVariant = _world.GetVariant(hitBlock.X, hitBlock.Y, hitBlock.Z);
			BlockHitbox hitbox = BlockRegistry.GetHitbox(_targetedBlockId);
			Vector3[] wireframeVertices = hitbox.GetWireframeVertices(_world.GetBlock, hitBlock.X, hitBlock.Y, hitBlock.Z, _targetedBlockVariant);
			_targetedWireframe = wireframeVertices.ToArray();
		}
		else
		{
			_targetedBlock = null;
			_targetedWireframe = Array.Empty<Vector3>();
		}
	}

	private void UpdateWeapon(float deltaTime)
	{
		if (_inventory != null && _weaponRenderer != null)
		{
			if (_inventory.IsItem(_selectedSlot))
			{
				ItemId item = _inventory.GetItem(_selectedSlot);
				_weaponRenderer.SetCurrentWeapon(item);
			}
			else
			{
				_weaponRenderer.SetCurrentWeapon(ItemId.None);
			}
			_weaponRenderer.SetCameraRotation(_yaw + _recoilYaw, _pitch + _recoilPitch);
			_weaponRenderer.Update(deltaTime);
		}
	}

	private void HandleInventoryClick(float mouseX, float mouseY, int screenW, int screenH, bool rightClick, bool doubleClick = false)
	{
		if (_inventory == null)
		{
			return;
		}
		if (doubleClick && _inventory.HasHeldItem)
		{
			_inventory.GatherHeld();
			if (_openStorage != null)
			{
				_inventory.GatherFromOther(_openStorage);
			}
			return;
		}
		float num = mouseX / (float)screenW * 2f - 1f;
		float num2 = 1f - mouseY / (float)screenH * 2f;
		float num3 = 0.08f;
		float num4 = num3 * 8f / 5f;
		float num5 = 0.006f;
		float num6 = 9f * num3 + 8f * num5;
		float num7 = (0f - num6) / 2f;
		if (_openStorage != null)
		{
			if (_openStorage.Kind == StorageKind.Creative)
			{
				float num8 = 0.6f + (float)_openScrollOffset * (num4 + num5);
				for (int i = 0; i < _openStorage.Size; i++)
				{
					if (!_openStorage.HasContent(i))
					{
						continue;
					}
					int num9 = i % 9;
					int num10 = i / 9;
					float num11 = num7 + (float)num9 * (num3 + num5);
					float num12 = num8 - (float)num10 * (num4 + num5);
					if (!(num12 < -1.1f) && !(num12 > 0.9f) && num >= num11 && num <= num11 + num3 && num2 >= num12 && num2 <= num12 + num4)
					{
						if (_inventory.HasHeldItem)
						{
							_inventory.ClearHeld();
						}
						else
						{
							_inventory.TakeFromStorage(_openStorage, i, rightClick);
						}
						return;
					}
				}
			}
			else
			{
				float num13 = 0.6f;
				for (int j = 0; j < _openStorage.Rows; j++)
				{
					for (int k = 0; k < 9; k++)
					{
						int slot = (_openStorage.Rows - 1 - j) * 9 + k;
						float num14 = num7 + (float)k * (num3 + num5);
						float num15 = num13 - (float)j * (num4 + num5);
						if (num >= num14 && num <= num14 + num3 && num2 >= num15 && num2 <= num15 + num4)
						{
							if (rightClick)
							{
								_inventory.TakeFromStorage(_openStorage, slot, rightClick: true);
							}
							else
							{
								_inventory.TakeFromStorage(_openStorage, slot, rightClick: false);
							}
							return;
						}
					}
				}
			}
		}
		float num16 = -0.448f;
		for (int l = 0; l < 4; l++)
		{
			for (int m = 0; m < 9; m++)
			{
				int slot2 = (3 - l) * 9 + m;
				float num17 = num7 + (float)m * (num3 + num5);
				float num18 = num16 - (float)l * (num4 + num5);
				if (num >= num17 && num <= num17 + num3 && num2 >= num18 && num2 <= num18 + num4)
				{
					if (rightClick)
					{
						_inventory.PickUpSlotRight(slot2);
					}
					else
					{
						_inventory.PickUpSlot(slot2);
					}
					return;
				}
			}
		}
	}

	private bool TryGetInventorySlotAt(float mouseX, float mouseY, int screenW, int screenH, out Storage? storage, out int slot)
	{
		storage = null;
		slot = -1;
		float num = mouseX / (float)screenW * 2f - 1f;
		float num2 = 1f - mouseY / (float)screenH * 2f;
		float num3 = 0.08f;
		float num4 = num3 * 8f / 5f;
		float num5 = 0.006f;
		float num6 = 9f * num3 + 8f * num5;
		float num7 = (0f - num6) / 2f;
		if (_openStorage != null && !_openStorage.IsReadOnly)
		{
			float num8 = 0.6f;
			for (int i = 0; i < _openStorage.Rows; i++)
			{
				for (int j = 0; j < 9; j++)
				{
					int num9 = (_openStorage.Rows - 1 - i) * 9 + j;
					float num10 = num7 + (float)j * (num3 + num5);
					float num11 = num8 - (float)i * (num4 + num5);
					if (num >= num10 && num <= num10 + num3 && num2 >= num11 && num2 <= num11 + num4)
					{
						storage = _openStorage;
						slot = num9;
						return true;
					}
				}
			}
		}
		float num12 = -0.448f;
		for (int k = 0; k < 4; k++)
		{
			for (int l = 0; l < 9; l++)
			{
				int num13 = (3 - k) * 9 + l;
				float num14 = num7 + (float)l * (num3 + num5);
				float num15 = num12 - (float)k * (num4 + num5);
				if (num >= num14 && num <= num14 + num3 && num2 >= num15 && num2 <= num15 + num4)
				{
					storage = _inventory.Grid;
					slot = num13;
					return true;
				}
			}
		}
		return false;
	}

	private void FinalizeDrag()
	{
		if (_inventory == null || _dragStorage == null)
		{
			return;
		}
		int count = _dragSlots.Count;
		if (count == 1)
		{
			_inventory.PlaceHeld(_dragSlots[0]);
		}
		else if (count > 1)
		{
			int heldCount = _inventory.HeldCount;
			int num = heldCount / count;
			int num2 = heldCount % count;
			for (int i = 0; i < count; i++)
			{
				int num3 = ((num != 0) ? (num + ((i >= count - num2) ? 1 : 0)) : ((i < heldCount) ? 1 : 0));
				if (num3 > 0)
				{
					_inventory.PlaceDrag(_dragStorage, _dragSlots[i], num3);
				}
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

	private void UpdateRainWeather(float dt)
	{
		float totalTime = _totalTime;
		float num = 0.5f + 0.5f * MathF.Sin(totalTime * 0.27f) * MathF.Sin(totalTime * 0.13f + 1.3f);
		float num2 = 0.5f + 0.5f * MathF.Sin(totalTime * 0.19f + 0.7f);
		float x = totalTime * 0.05f;
		float num3 = 5f + 11f * (0.5f + 0.5f * MathF.Sin(totalTime * 0.11f + 2.1f));
		if (_weather == WeatherType.Thunder)
		{
			_rainSpeed = 50f + 34f * num;
			_rainDensity = (13000f + 2000f * num2) / 20000f;
			_rainWind = new Vector2(MathF.Cos(x), MathF.Sin(x)) * (num3 + 28f + 16f * num2);
			if (_prevWeather != WeatherType.Thunder)
			{
				_lightningTimer = 120f + (float)Random.Shared.NextDouble() * 120f;
			}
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
			_rainSpeed = 110f + 60f * num;
			_rainDensity = 1f;
			_rainWind = new Vector2(MathF.Cos(x), MathF.Sin(x)) * (num3 + 40f + 20f * num2);
			_lightningFlash = 0f;
			_lightningTimer = 0f;
		}
		else if (_weather == WeatherType.Rain)
		{
			_rainSpeed = 28f + 26f * num;
			_rainDensity = (6000f + 2000f * num2) / 20000f;
			_rainWind = new Vector2(MathF.Cos(x), MathF.Sin(x)) * num3;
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

	private static string[] GetSuggestions(string input)
	{
		int num = input.LastIndexOf(' ');
		string current = ((num >= 0) ? input.Substring(num + 1) : input);
		if (num < 0)
		{
			return (from c in CommandDefs
				select c.Name into n
				where n.StartsWith(current, StringComparison.OrdinalIgnoreCase) && n.Length > current.Length
				select n).ToArray();
		}
		string[] before = input.Substring(0, num).Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (before.Length != 1)
		{
			return Array.Empty<string>();
		}
		(string, string[]) tuple = CommandDefs.FirstOrDefault(((string Name, string[] Args) c) => c.Name.Equals(before[0], StringComparison.OrdinalIgnoreCase));
		if (tuple.Item1 == null)
		{
			return Array.Empty<string>();
		}
		return tuple.Item2.Where((string a) => a.StartsWith(current, StringComparison.OrdinalIgnoreCase) && a.Length > current.Length).ToArray();
	}

	private void AddChatHistory(string command)
	{
		if (_chatHistory.Count != 0)
		{
			List<string> chatHistory = _chatHistory;
			if (!(chatHistory[chatHistory.Count - 1] != command))
			{
				return;
			}
		}
		_chatHistory.Add(command);
	}

	private void InsertSelectedSuggestion()
	{
		string input = _chat.Input;
		string[] suggestions = GetSuggestions(input);
		if (suggestions.Length != 0)
		{
			int num = _chatSuggestionIndex;
			if (num < 0 || num >= suggestions.Length)
			{
				num = 0;
			}
			string text = suggestions[num];
			int num2 = input.LastIndexOf(' ');
			string text2 = ((num2 >= 0) ? input.Substring(0, num2 + 1) : "");
			_chat.SetInput(text2 + text);
			_chatSuggestionIndex = 0;
		}
	}

	private static string CommonPrefix(string[] values)
	{
		if (values.Length == 0)
		{
			return "";
		}
		string text = values[0];
		for (int i = 1; i < values.Length; i++)
		{
			int j;
			for (j = 0; j < text.Length && j < values[i].Length && char.ToLowerInvariant(text[j]) == char.ToLowerInvariant(values[i][j]); j++)
			{
			}
			text = text.Substring(0, j);
		}
		return text;
	}

	private void ExecuteChatCommand(string raw)
	{
		string text = raw.Trim();
		if (text.Length == 0)
		{
			return;
		}
		float totalTime = _totalTime;
		Vector3 color = new Vector3(0.7f, 0.7f, 0.35f);
		Vector3 okColor = new Vector3(0.4f, 1f, 0.4f);
		Vector3 vector = new Vector3(1f, 0.35f, 0.35f);
		Vector3 color2 = new Vector3(0.85f, 0.85f, 0.85f);
		if (!text.StartsWith('/'))
		{
			_chat.AddMessage(text, color2, totalTime);
			if (_isMultiplayer && _multiplayer != null)
				_multiplayer.SendChat(text, _multiplayer.LocalPlayerId);
			return;
		}
		_chat.AddMessage(text, color, totalTime);
		string[] array = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (array.Length == 0)
		{
			return;
		}
		string text2 = array[0].ToLowerInvariant();
		try
		{
			switch (text2)
			{
			case "/weather":
				HandleWeatherCommand(array, okColor, vector, totalTime);
				break;
			case "/time":
				HandleTimeCommand(array, okColor, vector, totalTime);
				break;
			case "/gm":
				HandleGmCommand(array, okColor, vector, totalTime);
				break;
			case "/scale":
				HandleScaleCommand(array, okColor, vector, totalTime);
				break;
			default:
				_chat.AddMessage("Unknown command: " + text2, vector, totalTime);
				break;
			}
		}
		catch (Exception ex)
		{
			_chat.AddMessage("Error: " + ex.Message, vector, totalTime);
		}
	}

	private void HandleWeatherCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (parts.Length < 2)
		{
			_chat.AddMessage("Usage: /weather <clear|rain|thunder>", errColor, time);
			return;
		}
		string text = parts[1].ToLowerInvariant();
		switch (text)
		{
		case "clear":
			_weather = WeatherType.Clear;
			_chat.AddMessage("Weather set to clear", okColor, time);
			break;
		case "rain":
			_weather = WeatherType.Rain;
			_chat.AddMessage("Weather set to rain", okColor, time);
			break;
		case "thunder":
			_weather = WeatherType.Thunder;
			_chat.AddMessage("Weather set to thunder", okColor, time);
			break;
		case "superrain":
			_weather = WeatherType.SuperRain;
			_chat.AddMessage("Weather set to super rain", okColor, time);
			break;
		default:
			_chat.AddMessage("Unknown weather: " + text, errColor, time);
			break;
		}
	}

	private void HandleTimeCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (parts.Length < 3)
		{
			_chat.AddMessage("Usage: /time <speed|set> <value>", errColor, time);
			return;
		}
		string text = parts[1].ToLowerInvariant();
		if (text == "speed")
		{
			if (!float.TryParse(parts[2], CultureInfo.InvariantCulture, out var result) || result <= 0f)
			{
				_chat.AddMessage("Invalid speed. Use a positive number, e.g. /time speed 2", errColor, time);
				return;
			}
			_dayTimeMultiplier = result;
			_chat.AddMessage($"Time speed set to {result}x", okColor, time);
		}
		else if (text == "set")
		{
			string text2 = parts[2];
			if (text2.Length != 4 || !int.TryParse(text2, out var result2) || result2 < 0 || result2 > 2359)
			{
				_chat.AddMessage("Invalid time. Use HHMM, e.g. /time set 1000 or /time set 0300", errColor, time);
				return;
			}
			int num = result2 / 100;
			int num2 = result2 % 100;
			if (num >= 24 || num2 >= 60)
			{
				_chat.AddMessage("Invalid time. Hours must be 00-23, minutes 00-59", errColor, time);
				return;
			}
			_dayTime = (float)num + (float)num2 / 60f;
			_chat.AddMessage($"Time set to {num:D2}:{num2:D2}", okColor, time);
		}
		else
		{
			_chat.AddMessage("Unknown time subcommand: " + text, errColor, time);
		}
	}

	private void HandleGmCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (parts.Length < 2)
		{
			_chat.AddMessage("Usage: /gm <0|1>", errColor, time);
			return;
		}
		string text = parts[1].ToLowerInvariant();
		if (text == "1" || text == "creative")
		{
			SetGameMode(GameMode.Creative);
			_chat.AddMessage("Game mode set to creative", okColor, time);
		}
		else if (text == "0" || text == "survival")
		{
			SetGameMode(GameMode.Survival);
			_chat.AddMessage("Game mode set to survival", okColor, time);
		}
		else
		{
			_chat.AddMessage("Unknown game mode: " + text, errColor, time);
		}
	}

	private void SetGameMode(GameMode mode)
	{
		if (_gameMode != mode)
		{
			_gameMode = mode;
			_inventory.SetMode(mode);
			if (mode == GameMode.Creative)
			{
				_inventory.SetHotbarBlocks(new BlockId[9]
				{
					BlockId.Dustone,
					BlockId.Dirt,
					BlockId.Grass,
					BlockId.Wood,
					BlockId.Leaves,
					BlockId.Sand,
					BlockId.Glass,
					BlockId.Water,
					BlockId.DoorDown
				});
				_inventory.SetSlotItem(0, ItemId.MP5);
				_openStorage = CreativeStorage.Create();
			}
			else
			{
				_openStorage = null;
			}
		}
	}

	private void HandleScaleCommand(string[] parts, Vector3 okColor, Vector3 errColor, float time)
	{
		if (parts.Length < 3 || !parts[1].Equals("set", StringComparison.OrdinalIgnoreCase))
		{
			_chat.AddMessage("Usage: /scale set <value>  (cm, e.g. 180  |  multiplier, e.g. 2x)", errColor, time);
			return;
		}
		string text = parts[2];
		float num;
		if (text.EndsWith("x", StringComparison.OrdinalIgnoreCase))
		{
			string s = text.Substring(0, text.Length - 1);
			if (!float.TryParse(s, CultureInfo.InvariantCulture, out var result) || result <= 0f)
			{
				_chat.AddMessage("Invalid multiplier. Use e.g. /scale set 2x", errColor, time);
				return;
			}
			num = result;
		}
		else
		{
			if (!float.TryParse(text, CultureInfo.InvariantCulture, out var result2) || result2 <= 0f)
			{
				_chat.AddMessage("Invalid height. Use cm (e.g. /scale set 180) or multiplier (e.g. /scale set 2x)", errColor, time);
				return;
			}
			num = result2 / 180f;
		}
		Entity entity = _ecs.GetPlayerEntity();
		if (entity.IsAlive())
		{
			CPlayerScale component = entity.Get<CPlayerScale>()with
			{
				Value = num
			};
			entity.Set(in component);
			_chat.AddMessage($"Scale set to {num:F2}x ({num * 180f:F0} cm)", okColor, time);
		}
	}

	private void OnRender(double dt)
	{
		if (!_initialized)
		{
			return;
		}
		try
		{
		if (_menu != null)
		{
			_gameState = _menu.State;
		}
		if (_gameState != GameState.Playing)
		{
				_gl.Clear(ClearBufferMask.DepthBufferBit | ClearBufferMask.ColorBufferBit);
				_menu?.Render(_totalTime);
			}
			else
			{
				if (_ecs == null || _renderer == null || _world == null)
				{
					return;
				}
				_profiler.Mark("Render.PrePass");
				if (_world.ConsumeMeshesUpdated() && _world.ConsumeUpdatedMeshes(_meshUpdateBuffer))
				{
					foreach (var (coord, mesh) in _meshUpdateBuffer)
					{
						if (mesh.IsValid)
						{
							_renderer.UploadChunkMesh(coord, mesh);
						}
						else
						{
							_renderer.DestroyChunkBuffer(coord);
						}
					}
					_profiler.Mark($"Render.UploadMeshes(x{_meshUpdateBuffer.Count},pending {_world.PendingMeshCount})");
				}
				else
				{
					_profiler.Mark($"Render.NoMeshUpload(pending {_world.PendingMeshCount})");
				}
				CCameraMatrices playerMatrices = _ecs.GetPlayerMatrices();
				CEyePosition playerEyePosition = _ecs.GetPlayerEyePosition();
				int wx = (int)MathF.Floor(playerEyePosition.Value.X);
				int wy = (int)MathF.Floor(playerEyePosition.Value.Y);
				int wz = (int)MathF.Floor(playerEyePosition.Value.Z);
				bool flag = _world.GetBlock(wx, wy, wz) == BlockId.Water;
				float dayFactor = ComputeDayFactor(_sunDir.Y);
				Vector3 vector = ComputeSkyColor(dayFactor);
				Vector3 vector2 = ComputeSunsetColor(dayFactor);
				Vector3 vector3 = ComputeZenithColor(dayFactor);
				Vector3 vector4 = ComputeFogColor(dayFactor);
				float num = 200f;
				float num2 = ComputeAmbient(dayFactor);
				float num3 = ComputeDiffuse(dayFactor);
				if (flag)
				{
					vector4 = new Vector3(0.15f, 0.35f, 0.6f);
					num = 80f;
				}
				if (_weather != WeatherType.Clear)
				{
					bool flag2 = _weather == WeatherType.Thunder || _weather == WeatherType.SuperRain;
					Vector3 value = new Vector3(0.42f, 0.46f, 0.5f);
					float amount = (flag2 ? 0.85f : 0.7f);
					vector = Vector3.Lerp(vector, value, amount);
					vector4 = Vector3.Lerp(vector4, value, amount);
					vector2 = Vector3.Lerp(vector2, value, amount);
					vector3 = Vector3.Lerp(vector3, value, amount);
					num2 *= (flag2 ? 0.55f : 0.7f);
					num3 *= (flag2 ? 0.55f : 0.7f);
					num = ((_weather != WeatherType.SuperRain) ? (num * (flag2 ? 0.5f : 0.6f)) : (num * 0.85f));
					if (_lightningFlash > 0f)
					{
						Vector3 value2 = new Vector3(_lightningFlash);
						vector = Vector3.Lerp(vector, value2, _lightningFlash);
						vector4 = Vector3.Lerp(vector4, value2, _lightningFlash * 0.8f);
						vector3 = Vector3.Lerp(vector3, value2, _lightningFlash);
						num2 += _lightningFlash * 0.6f;
						num3 += _lightningFlash * 0.6f;
					}
				}
				_renderer.SetClearColor(vector.X, vector.Y, vector.Z);
				float num4 = ((_weather == WeatherType.SuperRain) ? 1f : 0f);
				_superRainBlur += (num4 - _superRainBlur) * (1f - MathF.Exp((0f - (float)dt) * 2f));
				_renderer.Render(playerMatrices.View, playerMatrices.Projection, _sunDir, vector4, num, _totalTime, num2, num3, vector, vector2, vector3, _weather != WeatherType.Thunder && _weather != WeatherType.SuperRain, _superRainBlur);
				_profiler.Mark("Render.World");
				_renderer.PresentBlur(_superRainBlur, 0.1f, 500f, _totalTime);
				if (_weather != WeatherType.Clear && _rainRenderer != null)
				{
					float streakScale = ((_weather == WeatherType.SuperRain) ? 2.4f : 1f);
					_rainRenderer.Render(playerMatrices.View, playerMatrices.Projection, playerEyePosition.Value, num, (float)dt, _rainSpeed, _rainDensity, _rainWind, _world, streakScale);
				}
				if (_fallingTree != null && _fallingTree.ActiveCount > 0)
				{
					_renderer.RenderFallingBlocks(playerMatrices.View, playerMatrices.Projection, _sunDir, vector4, num, _totalTime, _fallingTree.Blocks, num2, num3, _superRainBlur);
				}
				if (_ecs != null)
				{
					List<CDroppedItemRender> droppedItems = _ecs.GetDroppedItems(_totalTime);
					if (droppedItems.Count > 0)
					{
						List<CDroppedItemRender> list = droppedItems.FindAll((CDroppedItemRender d) => d.Block != BlockId.Air);
						List<CDroppedItemRender> list2 = droppedItems.FindAll((CDroppedItemRender d) => d.Block == BlockId.Air && d.Item != ItemId.None);
						if (list.Count > 0)
						{
							_renderer.RenderDroppedItems(playerMatrices.View, playerMatrices.Projection, _sunDir, vector4, num, _totalTime, list, num2, num3, _superRainBlur);
						}
						if (list2.Count > 0 && _droppedItemRenderer != null)
						{
							_droppedItemRenderer.RenderItems(list2, playerMatrices.View, playerMatrices.Projection);
						}
					}
				}
				if (_targetedBlock.HasValue && _targetedWireframe.Length != 0)
				{
					_renderer.RenderBlockHighlight(playerMatrices.View, playerMatrices.Projection, new Vector3(_targetedBlock.Value.X, _targetedBlock.Value.Y, _targetedBlock.Value.Z), _targetedWireframe);
				}
				if (_isMultiplayer && _ecs != null)
				{
					int localId = _multiplayer?.LocalPlayerId ?? 0;
					foreach (var kv in _ecs.Players)
					{
						if (kv.Key == localId) continue;
						if (_ecs.IsPlayerDead(kv.Key)) continue;
						float height = kv.Value.Get<CMoveInput>().CrouchHeld ? CollisionSystem.CrouchHeight : CollisionSystem.DefaultHeight;
						float width = CollisionSystem.DefaultWidth;
						Vector3 pos = kv.Value.Get<CPosition>().Value;
						float healthFrac = MathHelper.Clamp(_ecs.GetPlayerHealth(kv.Key) / 100f, 0f, 1f);
						Vector3 color = PlayerColor(kv.Key);
						color = new Vector3(color.X * (0.4f + 0.6f * healthFrac), color.Y * (0.4f + 0.6f * healthFrac), color.Z * (0.4f + 0.6f * healthFrac));
						_renderer.RenderPlayer(playerMatrices.View, playerMatrices.Projection,
							new Vector3(pos.X, pos.Y + height * 0.5f, pos.Z),
							new Vector3(width, height, width), color);
					}
				}
				_renderer.RenderCrosshair();
				if (_isMultiplayer && _ecs != null && _ecs.IsPlayerDead())
				{
					_renderer.RenderDeathVignette(0.55f);
				}
				_tracerRenderer?.Render(playerMatrices.View, playerMatrices.Projection);
				_weaponRenderer?.Render(playerMatrices.View, playerMatrices.Projection);
				float miningTime = 0f;
				float miningProgress = 0f;
				if (_miningTarget.HasValue && _world != null)
				{
					miningTime = ((_gameMode != GameMode.Creative) ? _world.GetBlockMiningTime(_miningTarget.Value.X, _miningTarget.Value.Y, _miningTarget.Value.Z, _ecs.GetPlayerToolSpeedMultiplier()) : 0.01f);
					miningProgress = _miningProgress;
				}
				_renderer.RenderHotbar(_inventory?.GetHotbarBlocks() ?? new BlockId[9], _selectedSlot, miningProgress, miningTime, _inventory?.GetHotbarCounts(), _inventory?.GetHotbarItems(), _inventoryOpen ? _lastMousePos.X : (-1f), _inventoryOpen ? _lastMousePos.Y : (-1f), _window.Size.X, _window.Size.Y);
				_profiler.Mark("Render.Hud");
				if (flag)
				{
					_renderer.RenderWaterOverlay(0.35f);
				}
				_renderer.RenderAfterimage(MathF.Max(_sunExposure, _permanentBurnIntensity), _aspectRatio);
				if (_inventoryOpen && _inventory != null)
				{
					Dictionary<int, int> dictionary = null;
					if (_isDragging && _dragStorage != null && _inventory.HasHeldItem && _dragSlots.Count > 1)
					{
						int heldCount = _inventory.HeldCount;
						int count = _dragSlots.Count;
						int num5 = heldCount / count;
						int num6 = heldCount % count;
						dictionary = new Dictionary<int, int>(count);
						for (int num7 = 0; num7 < count; num7++)
						{
							int value3 = ((num5 == 0) ? ((num7 < heldCount) ? 1 : 0) : (num5 + ((num7 >= count - num6) ? 1 : 0)));
							dictionary[_dragSlots[num7]] = value3;
						}
					}
					_renderer.RenderInventory(_inventory.Grid, _openStorage, _totalTime, _openScrollOffset, _inventory.HeldBlock, _inventory.HeldItem, _inventory.HeldCount, _lastMousePos.X, _lastMousePos.Y, _window.Size.X, _window.Size.Y, _dragStorage, dictionary);
				}
				if (_showFps)
				{
					_renderer.RenderFps(_currentFps, _ecs.GetPlayerPosition(), _world.LoadedChunkCount, _dayTime, _playerSpeed);
				}
				string[] array = ((_chat.IsOpen && _chat.Input.StartsWith("/")) ? GetSuggestions(_chat.Input) : Array.Empty<string>());
				int selectedIndex = ((array.Length != 0) ? System.Math.Clamp(_chatSuggestionIndex, 0, array.Length - 1) : 0);
				_renderer.RenderChat(_chat.Messages, _chat.IsOpen, _chat.Input, _totalTime, array, selectedIndex);
			}
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine("[Game] Render error: " + ex.Message);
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
		_tracerRenderer?.Dispose();
		_droppedItemRenderer?.Dispose();
		_menu?.Dispose();
		_inputContext?.Dispose();
	}

	private void ToggleFullscreen()
	{
		_isFullscreen = !_isFullscreen;
		_window.WindowState = (_isFullscreen ? WindowState.Fullscreen : WindowState.Normal);
		UpdateViewport();
	}

	private void OnResize(Vector2D<int> size)
	{
		UpdateViewport();
	}

	private void UpdateViewport()
	{
		if (_gl != null)
		{
			Vector2D<int> size = _window.Size;
			_gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);
			if (size.Y > 0)
			{
				_aspectRatio = (float)size.X / (float)size.Y;
			}
			_renderer?.Resize(size.X, size.Y);
		}
	}
}
