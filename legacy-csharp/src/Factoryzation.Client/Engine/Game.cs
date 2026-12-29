using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Arch.Core;
using Arch.Core.Extensions;
using Factoryzation.Common.Ecs;
using Factoryzation.Game.Ecs;
using Factoryzation.Common.Networking;
using Factoryzation.Server.Networking;
using Factoryzation.Server.Hosting;
using Factoryzation.Common.Items;
using Factoryzation.Common.Math;
using Factoryzation.Client.Models;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public partial class Game : IDisposable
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
	private GpuProfiler? _gpuProfiler;
	private bool _renderFrameOpen;

	private VoxelWorld? _world;
	private bool _applyingRemoteBlockChange;
	// Отправленные клиентом BlockChange-предложения с TTL (см. тип).
	private readonly PendingBlockChangeTracker _pendingBlocks = new();
	// Хост: подавление повторной ретрансляции уже разосланных изменений.
	private readonly BlockBroadcastSuppressor _broadcastSuppressor = new();
	// Хост: дедупликация рассылки чанков per-player.
	private readonly ChunkBroadcastTracker _chunkBroadcast = new();
	// Хост: очередь новых подключений для ServerConfig (сетевой поток → главный).
	private readonly NewPlayerQueue _newPlayers = new();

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

	// Жёсткий потолок защищает от аномальных очередей, но реальный лимит
	// регулируется временем (мс) в Game.Render.cs, чтобы не было спайков.
	private const int MaxMeshUploadsPerFrameCap = 512;
	private readonly List<(Vector3Int Coord, ChunkMeshData Mesh)> _meshUpdateBuffer = new List<(Vector3Int, ChunkMeshData)>(MaxMeshUploadsPerFrameCap);

	private bool _showFps;

	private bool _wireframeMode;

	private int _frameCount;

	private double _fpsTimer;

	private int _currentFps;

	private float _totalTime;

	private Vector3 _lastSpeedPos;

	private float _playerSpeed;

	private readonly float[] _speedBuffer = new float[30];
	private int _speedBufferIndex;
	private bool _speedBufferFilled;

	private float _playerSpeedMultiplier = 1f;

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

	private const float DefaultAtmosphereDistance = 200f;

	private const float UnderwaterAtmosphereDistance = 80f;

	private bool _isFullscreen;

	private bool _wasMinimized;

	private double _minimizedPrevUpdatesPerSecond;

	private double _minimizedPrevFramesPerSecond;

	private bool _minimizedPrevVSync;

	private bool _minimizedPrevLoaded;

	// While minimized, update/render runs at 1 Hz so a background client does
	// not burn CPU/GPU. Simulation, networking and world keep ticking via the
	// remaining 1 update per second.
	private const double MinimizedFps = 1.0;

	private float _simAccumulator;

	private GameState _gameState = GameState.MainMenu;

	private GameSettings _gameSettings = null!;

	private MultiplayerPeer? _multiplayer;
	private bool _isMultiplayer;
	private bool _isHost;
	private readonly Dictionary<int, bool> _knownPlayers = new();
	// Сервер: реестр режимов игроков — АВТОРИТЕТ. Выдаётся сервером через
	// ServerConfig (стартовый) и GameModeSet (после валидации просьб клиента).
	// Полёт/ноклип/защита блоков на хосте проверяются по этому реестру.
	private readonly Dictionary<int, GameMode> _playerGameModes = new();
	// Авторитетный стартовый режим клиента, присланный хостом в ServerConfig.
	private GameMode _serverDefaultGameMode = GameMode.Survival;
	// Хостовые авторитеты (живут в Factoryzation.Server.Hosting), создаются
	// на каждую сессию в InitHostServices; в одиночной игре/на клиенте — null.
	private HostShotResolver? _shotResolver;
	private HostGameModeAuthority? _gameModeAuthority;
	private HostBlockChangeService? _hostBlockChanges;
	private HostBreakValidator? _hostBreaks;

	private static bool AllowsFlight(GameMode mode)
		=> mode == GameMode.Creative || mode == GameMode.Spectator;

	private void InitHostServices()
	{
		if (_ecs == null) return;
		if (_isMultiplayer && _isHost && _multiplayer != null && _world != null)
		{
			_shotResolver = new HostShotResolver(_ecs, () => _world, _multiplayer);
			_shotResolver.LocalDamageApplied = p => _incomingDamageLocal.Enqueue(p);
			_gameModeAuthority = new HostGameModeAuthority(_ecs, _multiplayer, SetupPlayerInventory);
			_hostBlockChanges = new HostBlockChangeService(_world, _multiplayer, _broadcastSuppressor, ServerSpawnItemDrop);
			_hostBreaks = new HostBreakValidator(_ecs, () => _world, GetPlayerGameMode, IsBlockProtectedForPlayer, BreakBlockWithTreeFall);
		}
		else
		{
			_shotResolver = null;
			_gameModeAuthority = null;
			_hostBlockChanges = null;
			_hostBreaks = null;
		}
	}
	private readonly ConcurrentQueue<DamagePacket> _incomingDamageLocal = new();
	private readonly HashSet<int> _pendingRemoteJumps = new();
	private float _stateSyncTimer;
	private const float StateSyncInterval = 0.1f;
	private const float StateSyncLerp = 12f;
	private readonly Dictionary<int, ServerPlayerState> _serverTargetStates = new();
	private readonly ServerStateDeltaHistory _lastSentServerState = new();
	// Порог реконсиляции: пока клиент и сервер расходятся меньше чем на
	// 2 метра — ничего не делаем, локальное предсказание побеждает. Меньшие
	// значения (0.02 и ниже) почти постоянно превышаются обычным движением
	// между сетевыми тиками (0.1 с), и клиент начинает дёргаться, перескакивая
	// между своей траекторией и «зеркалом» с сервера.
	private const float ReconcileThreshold = 2.0f;
	// Трекер ротации обфусцированного offset'а: если сервер сменил сдвиг, мир
	// клиента стал недействителен и нужен полный ресет пространства.
	private int _lastCoordOffsetVersion = -1;
	private bool _pendingLocalJump;

	// Клиент мультиплеера: мир запускаем только после того, как хост дал
	// игроку реальный ID и прислал первый пакет с позицией/чанком (см.
	// MultiplayerPeer.JoinWorldReady). До этого Game сидит в «подключении»:
	// мир не рисуем, физику не тикаем, игрок не в нуле и не падает.
	private bool _clientWaitingForWorld;

	// Клиент мультиплеера: сервер шлёт позиции/чанки в обфусцированных
	// координатах. Этот сдвиг (в чанках) — единственная точка перехода между
	// «серверным» и «клиентским» пространством при чанковом стриминге.
	// Вычисляется после прихода Respawn от хоста; до тех пор нулевой.


	// Server-side position history for shot lag compensation. Each snapshot
	// records a player's feet position and bounding-box size at a given host
	// time so the host can rewind victims to where the shooter saw them.
	private const float StateSyncPositionThreshold = 0.01f;
	private const float StateSyncVelocityThreshold = 0.05f;

	private DroppedItemRenderer? _droppedItemRenderer;

	private BlockModelRenderer? _blockModelRenderer;

	private FallingTreeManager? _fallingTree;

	private RainRenderer? _rainRenderer;

	private string _currentWorldName = "";

	private readonly WeatherManager _weatherManager;

	private WeatherType _weather = WeatherType.Clear;

	private float _rainSpeed = 38f;

	private float _rainDensity = 0.8f;

	private Vector2 _rainWind = Vector2.Zero;

	private float _superRainBlur;

	private float _lightningFlash;

	private readonly Vector3[] _lanternLightPositions = new Vector3[GLRenderer.MaxPointLights];
	private readonly float[] _lanternLightRadii = new float[GLRenderer.MaxPointLights];
	private readonly Vector3[] _lanternLightColors = new Vector3[GLRenderer.MaxPointLights];
	private int _lanternLightCount;
	private int _lastLightsVersion = -1;
	private Vector3 _lastLightQueryPos = new Vector3(float.MaxValue);

	private float _lightningTimer;

	private WeatherType _prevWeather = WeatherType.Clear;

	private AudioManager? _audio;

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

	public Game(bool enableProfiler = false)
	{
		_weatherManager = new WeatherManager(this);
		if (enableProfiler)
		{
			_profiler.Enable();
			Console.WriteLine("[Profiler] enabled. Press F9 to toggle. Reports print every 1s.");
		}
	}

	public void Run()
	{
		_gameSettings = GameSettings.Load();
		_isFullscreen = _gameSettings.Fullscreen;
		CameraSyncSystem.BaseFov = _gameSettings.Fov;
		WindowOptions windowOptions = WindowOptions.Default;
		windowOptions.Size = new Vector2D<int>(1280, 720);
		windowOptions.Title = "Factoryzation";
		windowOptions.API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.Default, new APIVersion(4, 1));
		windowOptions.VSync = _gameSettings.VSync;
		windowOptions.WindowState = _gameSettings.Fullscreen ? WindowState.Fullscreen : WindowState.Normal;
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
			_gpuProfiler = new GpuProfiler(_gl);
			_profiler.Gpu = _gpuProfiler;
			if (_profiler.Enabled) _gpuProfiler.Enable();
			_renderer.Resize(size.X, size.Y);
			_renderer.GrassDistance = _gameSettings.GrassDistance;
			_renderer.WorldSaturation = _gameSettings.WorldSaturation;
			_rainRenderer = new RainRenderer();
			_rainRenderer.Initialize(_gl);

			var textureRegistry = _renderer.TextureRegistry!;
			_weaponRenderer = new WeaponRenderer(textureRegistry);
			_weaponRenderer.Initialize(_gl);
			_tracerRenderer = new TracerRenderer();
			_tracerRenderer.Initialize(_gl);
			_droppedItemRenderer = new DroppedItemRenderer(textureRegistry);
			_droppedItemRenderer.Initialize(_gl);
			_blockModelRenderer = new BlockModelRenderer(textureRegistry);
			_blockModelRenderer.Initialize(_gl);
			_blockModelRenderer.RegisterBlockModel(BlockId.Lantern, "Models/CrystalLanternUp.bbmodel");
			_portalRenderer = new PortalRenderer();
			_portalRenderer.Initialize(_gl);
			ItemData[] allItems = ItemRegistry.GetAllItems();
			for (int i = 0; i < allItems.Length; i++)
			{
				ItemData itemData = allItems[i];
				_droppedItemRenderer.LoadItem(itemData.Id, itemData.ModelPath);
			}
			_menu = new MenuUI(_gl);
			_menu.Settings = _gameSettings;
			_sprayPatterns = SprayPatternSet.Load();
			_audio = new AudioManager();
			_audio.Initialize(_gameSettings.MasterVolume);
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
		catch (Exception initEx)
		{
			Console.Error.WriteLine($"[Game] INIT FAILED: {initEx}");
			throw;
		}
	}

	private void StartGame(int seed, GameMode mode)
		=> StartGame(seed, mode, null);

	private void StartGame(int seed, GameMode mode, SaveHeader? saveHeader)
	{
		_gameMode = mode;
		_world?.Dispose();
		MenuUI? menu = _menu;
		bool isClientMultiplayer = _isMultiplayer && !_isHost;
		if (isClientMultiplayer)
		{
			// Клиент: seed ему неизвестен и не нужен — мир приходит с сервера.
			// Локальный VoxelWorld без генератора: в нём нет даже теоретической
			// возможности самому что-то сгенерировать.
			_world = VoxelWorld.CreateClientWorld(_profiler);
			// И накопитель полученных чанков на диск — LOD-экстраполяция берётся
			// из него, без seed. Пересоздаётся при каждом подключении.
			if (!string.IsNullOrEmpty(_worldCacheSessionId))
			{
				_world.AttachClientChunkCache(new ClientChunkDiskCache(_worldCacheSessionId));
			}
		}
		else
		{
			WorldGeneratorSettings genSettings = new()
			{
				Seed = seed,
				TerrainFrequency = saveHeader?.GenFrequency ?? menu?.GenFrequency ?? 0.005,
				TerrainHeight = saveHeader?.GenHeight ?? menu?.GenHeight ?? 64,
				SeaLevel = saveHeader?.GenSeaLevel ?? menu?.GenSeaLevel ?? 32,
				Octaves = saveHeader?.GenOctaves ?? menu?.GenOctaves ?? 6,
				Persistence = saveHeader?.GenPersistence ?? menu?.GenPersistence ?? 0.5,
				Lacunarity = saveHeader?.GenLacunarity ?? menu?.GenLacunarity ?? 2.0,
				CaveScale = saveHeader?.GenCaveScale ?? menu?.GenCaveScale ?? 1.0,
			};
			_world = new VoxelWorld(genSettings, _profiler);
		}
		_world.LodDistance = _gameSettings.LodDistance;
		// На клиенте SimulationDistance — только видимость (своя настройка,
		// клампится серверным значением из ServerConfig). На хосте/в одиночной
		// — и генерация, и рендер одновременно.
		_world.SimulationDistance = _gameSettings.SimulationDistance;
		_world.RenderDistance = _gameSettings.SimulationDistance;
		_world.OnChunkUnloaded += delegate(Vector3Int coord)
		{
			_renderer?.DestroyChunkBuffer(coord);
		};
		_world.BlockChanged += OnWorldBlockChanged;
		_world.BlockChanged += (x, y, z, block, _, _) => _blockModelRenderer?.OnBlockChanged(x, y, z, block);
		_blockModelRenderer?.SetWorld(_world);

		List<(Vector3Int Coord, uint[] VoxelData)> savedChunks = null;
		if (saveHeader != null)
		{
			// Загрузка существующего мира — имя приходит из списка сохранений
			_currentWorldName = _menu?.WorldName ?? "world";
			WorldSaveManager.LoadWorld(_currentWorldName, out _, out savedChunks);
		}
		else
		{
			// Создание нового мира — гарантируем уникальное имя,
			// чтобы CREATE никогда не перекрывал/не загружал существующий мир
			string baseName = _menu?.WorldName ?? "New World";
			if (string.IsNullOrWhiteSpace(baseName))
				baseName = "New World";
			_currentWorldName = MenuUI.GenerateUniqueWorldName(baseName.Trim());
			if (_menu != null)
				_menu.WorldName = _currentWorldName;
		}

		_fallingTree?.Clear();
		_fallingTree = new FallingTreeManager();
		_ecs?.Dispose();
		_ecs = new WorldFacade();
		InitHostServices();
		_simAccumulator = 0f;
		_ecs.SetCurrentTick(0);
		// Стартуем с текущей версии offset'а — если ротация случилась до
		// подключения, мир создаём сразу в новом пространстве.
		_lastCoordOffsetVersion = _multiplayer?.CoordOffsetVersion ?? -1;
		// Новый мир → хэш-гейт чанков устарел (и на клиенте, и на хосте —
		// либо перезашли, либо просто новая игра).
		_clientChunkHashGate.Clear();
		_chunkBroadcast.Clear();
		int localId = _isMultiplayer ? (_multiplayer?.LocalPlayerId ?? 0) : 0;
		Vector3 spawnPosition;
		if (_isMultiplayer && !_isHost && _multiplayer != null)
		{
			// Клиент: спавна ещё нет — он придёт от сервера через Respawn.
			// Создаём игрока в нуле с poll-задержкой на рендер: камера будет
			// висеть в пустоте до прихода настоящей точки, но мир за это время
			// подтянется стримом чанков вокруг неё.
			spawnPosition = Vector3.Zero;
			_ecs.CreatePlayer(spawnPosition, localId, mode);
			_ecs.SetLocalPlayer(localId);
			_ecs.RespawnPlayer(localId, spawnPosition); // гасим velocity/физику
			_multiplayer.SendSpawnRequest(localId);
		}
		else
		{
			spawnPosition = GetDeterministicSpawn(localId);
			_ecs.CreatePlayer(spawnPosition, localId, mode);
			_ecs.SetLocalPlayer(localId);
		}
		_knownPlayers.Clear();
		_knownPlayers[localId] = true;
		_pendingRemoteJumps.Clear();
		_pendingLocalJump = false;
		_yaw = -90f;
		_pitch = 0f;
		_inventory = _ecs.GetPlayerInventory()!;
		_openStorage = ((mode == GameMode.Creative) ? CreativeStorage.Create() : null);
		_openScrollOffset = 0;
		_weaponRenderer?.LoadWeapon(ItemId.MP5, "Models/mp5_bb.bbmodel");
		_weaponRenderer?.LoadWeapon(ItemId.Spear, "Models/Spear.bbmodel");
		_weaponRenderer?.LoadWeapon(ItemId.PortalGun, "Models/Spear.bbmodel");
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
		_weaponRenderer?.SetWeaponOffset(ItemId.PortalGun, new ModelOffset
		{
			Position = new Vector3(0.25f, -0.25f, -0.5f),
			Rotation = Vector3.Zero,
			Scale = Vector3.One
		});
		if (mode == GameMode.Creative && !isClientMultiplayer)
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
			_inventory.SetSlotItem(1, ItemId.PortalGun);
		}
		else
		{
			_inventory.SetHotbarBlocks(new BlockId[9]);
		}
		if (mode == GameMode.Spectator && _ecs != null)
		{
			_ecs.SetPlayerFlying(true);
		}
		_selectedSlot = 0;

		if (_isMultiplayer && _isHost && _multiplayer != null)
		{
			// Хост является сервером: держит для себя те же конфиг-данные, что
			// рассылает клиентам, чтобы SimulationDistance читался одинаково.
			_newPlayers.Clear();
		}

		if (saveHeader != null)
		{
			spawnPosition = new Vector3(saveHeader.PlayerX, saveHeader.PlayerY, saveHeader.PlayerZ);
			_ecs.RespawnPlayer(localId, spawnPosition);
			_yaw = saveHeader.Yaw;
			_pitch = saveHeader.Pitch;
			_ecs.SetPlayerHealth(localId, saveHeader.Health);
			_selectedSlot = saveHeader.SelectedSlot;

			if (saveHeader.HotbarBlocks != null && saveHeader.HotbarBlocks.Length == Inventory.HotbarSize)
				_inventory.SetHotbarBlocks(saveHeader.HotbarBlocks);
			if (saveHeader.HotbarCounts != null && saveHeader.HotbarItems != null)
			{
				for (int i = 0; i < System.Math.Min(saveHeader.HotbarCounts.Length, Inventory.HotbarSize); i++)
					if (saveHeader.HotbarCounts[i] > 0)
						_inventory.SetSlot(i, saveHeader.HotbarBlocks[i], saveHeader.HotbarCounts[i]);
			}

			if (saveHeader.GridBlocks != null && saveHeader.GridItems != null && saveHeader.GridCounts != null)
				_inventory.RestoreGrid(saveHeader.GridBlocks, saveHeader.GridItems, saveHeader.GridCounts);

			if (saveHeader.IsFlying && _ecs != null)
				_ecs.SetPlayerFlying(true);

			if (savedChunks != null)
			{
				_world.StoreSavedChunks(savedChunks);
			}

			_dayTime = saveHeader.DayTime;
		}

		_gameState = GameState.Playing;
		_menu.State = GameState.Playing;
		_mouseCaptured = true;
		if (_mouse != null)
		{
			_lastMousePos = _mouse.Position;
			_mouse.Cursor.CursorMode = CursorMode.Disabled;
		}
		_audio?.StartPlaylist();
	}

	private void SaveGame()
	{
		if (_world == null || _ecs == null || _inventory == null) return;
		// Клиент мультиплеера не сохраняет мир: seed/ген-настройки ему неизвестны
		// (GeneratorSettings == null), а чанки лежат в локальном обфусцированном
		// пространстве — сохранять их бессмысленно и вредно.
		if (_isMultiplayer && !_isHost) return;

		int localId = _isMultiplayer ? (_multiplayer?.LocalPlayerId ?? 0) : 0;
		Vector3 pos = _ecs.GetPlayerPosition();
		float health = _ecs.GetPlayerHealth(localId);
		var genSettings = _world.GeneratorSettings;
		if (genSettings == null) return; // страховка: клиентский мир

		WorldSaveManager.SaveWorld(
			_currentWorldName,
			_world,
			genSettings,
			pos,
			_yaw,
			_pitch,
			health,
			100f,
			_inventory,
			_dayTime,
			_gameMode,
			_selectedSlot,
			_ecs.IsPlayerFlying());
	}

	private void LoadGame(string worldName)
	{
		if (!WorldSaveManager.LoadWorld(worldName, out var header, out _))
		{
			Console.Error.WriteLine($"[Game] Failed to load world '{worldName}'");
			return;
		}
		if (header == null) return;

		_menu.WorldName = worldName;
		GameMode mode = Enum.TryParse<GameMode>(header.GameMode, true, out var m) ? m : GameMode.Survival;
		StartGame(header.Seed, mode, header);
	}

	private Vector3 FindSpawnPosition()
	{
		// Игрок должен появляться над поверхностью так, чтобы его хитбок не
		// пересекал твёрдые блоки (иначе он застревает / проваливается).
		return FindSafeSpawnAt(0, 0);
	}

	/// <summary>
	/// Проверяем, что позиция спавна полностью безопасна:
	/// 1) Хитбокс игрока не пересекает блоки с коллизией
	/// 2) Хитбокс не пересекает воду/лаву (захлебнётся)
	/// 3) Под ногами есть твёрдый блок (не провалится)
	/// </summary>
	private bool IsSpawnPositionSafe(Vector3 feetPos)
	{
		const float w = CollisionSystem.DefaultWidth / 2f;
		const float h = CollisionSystem.DefaultHeight;

		int minX = (int)MathF.Floor(feetPos.X - w);
		int maxX = (int)MathF.Floor(feetPos.X + w);
		int minY = (int)MathF.Floor(feetPos.Y);
		int maxY = (int)MathF.Floor(feetPos.Y + h);
		int minZ = (int)MathF.Floor(feetPos.Z - w);
		int maxZ = (int)MathF.Floor(feetPos.Z + w);

		for (int bx = minX; bx <= maxX; bx++)
		for (int bz = minZ; bz <= maxZ; bz++)
		for (int by = minY; by <= maxY; by++)
		{
			BlockId block = _world!.GetBlock(bx, by, bz);
			if (BlockRegistry.HasCollision(block))
				return false;
			if (BlockClassifier.IsFluid(block))
				return false;
		}

		// Проверяем, что под ногами есть твёрдая опора
		int groundY = (int)MathF.Floor(feetPos.Y - 0.05f);
		int cx = (int)MathF.Floor(feetPos.X);
		int cz = (int)MathF.Floor(feetPos.Z);
		bool hasGround = false;
		for (int bx = minX; bx <= maxX; bx++)
		for (int bz = minZ; bz <= maxZ; bz++)
		{
			if (BlockRegistry.HasCollision(_world!.GetBlock(bx, groundY, bz)))
			{
				hasGround = true;
				break;
			}
		}
		if (!hasGround)
			return false;

		return true;
	}

	/// <summary>
	/// Ищет безопасную Y-позицию над поверхностью в колонке (x, z), где
	/// хитбок игрока не пересекает твёрдые блоки. Если поверхность
	/// генерируется «внутри» блока (деревья и т.п.) — поднимаемся выше.
	/// </summary>
	private Vector3 FindSafeSpawnAt(int x, int z)
	{
		_world!.PreloadChunksAround(x, z, 2);
		int surface = _world.GetSurfaceHeight(x, z);
		float y = surface + 1.05f;

		Vector3 feetPos = new Vector3(x + 0.5f, y, z + 0.5f);
		int attempts = 0;
		while (!IsSpawnPositionSafe(feetPos) && attempts < 32)
		{
			feetPos += Vector3.UnitY;
			attempts++;
		}
		return feetPos;
	}

	// Спавны вычисляются по генератору (seed) через GetSurfaceHeight — поэтому
	// только хост знает "честный" спавн. Клиент без генератора получает ноль,
	// настоящий спавн приходит от сервера через Respawn.
	private bool HasLocalGenerator => _world != null && !_world.IsClientAuthoritative;

	private Vector3 GetDeterministicSpawn(int playerId)
	{
		if (!HasLocalGenerator)
			return Vector3.Zero;
		Vector3 baseSpawn = FindSpawnPosition();
		if (playerId <= 0) return baseSpawn;
		const float ringStep = 2f;
		float ring = (float)System.Math.Floor(0.5f * (MathF.Sqrt(8f * playerId + 1f) - 1f));
		float indexInRing = playerId - ring * (ring + 1f) * 0.5f;
		float angle = indexInRing / (ring + 1f) * 2f * (float)System.Math.PI;
		float radius = (ring + 1f) * ringStep;

		// Для каждого игрока в мультиплеере пересчитываем безопасный спавн
		// в его точке кольца, а не сдвигаем Y от спавна хоста
		int sx = (int)MathF.Floor(MathF.Cos(angle) * radius);
		int sz = (int)MathF.Floor(MathF.Sin(angle) * radius);
		return FindSafeSpawnAt(sx, sz);
	}



	private void OnUpdate(double dt)
	{
		if (!_initialized)
		{
			return;
		}
		HandleMinimizedThrottle();
		_profiler.BeginFrame();
		try
		{
		_multiplayer?.Update();
			float frameDt = MathF.Min((float)dt, 0.1f);
			if (_isMultiplayer && _multiplayer != null && _menu != null)
			{
				_menu.MultiplayerStatus = _multiplayer.Status;
			}

			// Клиент: ждём, пока хост пришлёт первый пакет мира (ServerState/
			// ChunkData/Respawn) и реальный ID. До этого мира не существует —
			// показываем меню-статус «Подключение», не создаём игрока и не даём
			// ему упасть в пустоту с фантомным ID 0.
			if (_isMultiplayer && !_isHost && _clientWaitingForWorld)
			{
				// Хост мог отвалиться раньше, чем дал первый пакет — высыпаемся
				// обратно в меню, а не висим в подключении вечно.
				if (_multiplayer == null || _multiplayer.HostLost)
				{
					_clientWaitingForWorld = false;
					ReturnToMenuFromDisconnect();
					_profiler.EndFrame();
					return;
				}
				if (!_multiplayer.JoinWorldReady)
				{
					// Дренируем задачи в спокойном состоянии (нет мира/Ecs),
					// чтобы UI/сеть продолжали дышать, пока игрок «парит» в
					// ожидании серверного пространства.
					while (_multiplayer.TryDequeueChat(out var chat))
					{
						string name = chat.PlayerId == (_multiplayer.LocalPlayerId) ? "You" : "Player" + chat.PlayerId;
						_chat.AddMessage("<" + name + "> " + chat.Text, new Vector3(0.6f, 0.8f, 1f), _totalTime);
					}
					_profiler.EndFrame();
					return;
				}
			// Мир «приехал» — можно спавнить локального игрока в реальном
			// пространстве с настоящим ID (от хоста). Стартовый режим —
			// серверное решение из ServerConfig (по умолчанию survival).
			_clientWaitingForWorld = false;
			StartGame(42, _serverDefaultGameMode);
			}
			_profiler.Mark("Update.PollEvents");
			_totalTime += frameDt;
			_dayTime += frameDt * (1f / 60f) * _dayTimeMultiplier;
			if (_dayTime >= 24f)
			{
				_dayTime -= 24f;
			}
			_sunDir = SkyMath.ComputeSunDirection(_dayTime);
			_weatherManager.UpdateRainWeather(frameDt);
			_audio?.Update(frameDt);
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
		bool isPaused = _gameState == GameState.Paused;
		if ((_gameState != GameState.Playing && !isPaused && _gameState != GameState.Settings) || _ecs == null || _world == null)
			{
				_profiler.EndFrame();
				return;
			}
			_renderFrameOpen = true;
			Vector3 moveDir = Vector3.Zero;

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

			if (!isPaused && !_chat.IsOpen && _keyboard != null)
			{
				if (_keyboard.IsKeyPressed(Key.W))
				{
					moveDir.Z += 1f;
				}
				if (_keyboard.IsKeyPressed(Key.S))
				{
					moveDir.Z -= 1f;
				}
				if (_keyboard.IsKeyPressed(Key.A))
				{
					moveDir.X -= 1f;
				}
				if (_keyboard.IsKeyPressed(Key.D))
				{
					moveDir.X += 1f;
				}
			}
			bool spaceHeld = !isPaused && !_chat.IsOpen && (_keyboard?.IsKeyPressed(Key.Space) ?? false);
			bool spacePressed = spaceHeld && !_lastSpaceState;
			_lastSpaceState = spaceHeld;
			bool isSpectator = _gameMode == GameMode.Spectator;
			bool isCreative = _gameMode == GameMode.Creative;
			bool sprintHeld = !isPaused && !_chat.IsOpen && (_keyboard?.IsKeyPressed(Key.ControlLeft) ?? false);
			bool crouchHeld = !isPaused && !_chat.IsOpen && (_keyboard?.IsKeyPressed(Key.ShiftLeft) ?? false);
			// Сырой ввод → ECS: полёт (двойной пробел/наблюдатель), перки брони
			// и итоговый CMoveInput считает PlayerInputSystem.
			var snapshot = new InputSnapshot(
				moveDir,
				spaceHeld,
				spacePressed,
				sprintHeld,
				crouchHeld,
				isCreative,
				isSpectator,
				_yaw + _recoilYaw,
				_pitch + _recoilPitch);
			CMoveInput playerInput = PlayerInputSystem.ApplyLocalInput(_ecs.ArchWorld, snapshot, frameDt, allowWrite: !isPaused && !localDead);
			if (!isPaused && spacePressed && !playerInput.FlyHeld && !localDead)
			{
				_pendingLocalJump = true;
			}
			int localId = _isMultiplayer && _multiplayer != null ? _multiplayer.LocalPlayerId : 0;
			// Локальный noclip-флаг (наблюдатель): коллизии отключаются только
			// у себя, не трогая других игроков (SetPlayerNoClip идемпотентен).
			_ecs.SetPlayerNoClip(localId, isSpectator);
			if (_isMultiplayer && _multiplayer != null)
			{
				if (!isPaused && !localDead)
				{
					if (spacePressed && !playerInput.FlyHeld)
					{
						_multiplayer.SendJump();
					}
					_multiplayer.SendCommand(new PlayerCommand(localId, playerInput));
				}
		// Ротация offset'а: сервер сменил наше обфусцированное пространство.
		// Мир и GPU-меши в старых координатах — надо всё сбросить, иначе
		// рендер показывает наложение двух миров (моргание, двойной ландшафт).
		if (!_isHost && _lastCoordOffsetVersion != _multiplayer.CoordOffsetVersion)
		{
			_lastCoordOffsetVersion = _multiplayer.CoordOffsetVersion;
			_world.ClearClientSpace();
			_renderer?.DestroyAllChunkBuffers();
			_world.InvalidateClientChunkCache();
			// Хэш-гейт живёт в старом пространстве — сбрасываем вместе с миром.
			_clientChunkHashGate.Clear();
			// После ротации все старые чанки выкинуты, и под текущей (ещё
			// старой, затем серверной новой) позицией может ничего не быть —
			// просим у сервера новый спавн в новом пространстве, и заодно
			// сбрасываем у хоста фингерпринт «уже всё отослано» для нас —
			// иначе поток чанков рестартанёт не сразу и игрок провалится
			// в вечное падение (та же болезнь, что и у респавна, был фикс в
			// TickRespawn через _chunkBroadcast.ResetPlayer + ResetStreamingCursors).
			_multiplayer.SendSpawnRequest(localId);
		}
		while (_multiplayer.TryDequeueCommand(out var remoteCmd))
			{
			if (!_knownPlayers.ContainsKey(remoteCmd.PlayerId))
			{
				Vector3 remoteSpawn = GetDeterministicSpawn(remoteCmd.PlayerId);
				_ecs.CreatePlayer(remoteSpawn, remoteCmd.PlayerId);
				if (!_isHost)
					_ecs.TagRemotePlayer(remoteCmd.PlayerId);
				_knownPlayers[remoteCmd.PlayerId] = true;
			}
				var remoteInput = remoteCmd.Input;
				remoteInput.JumpPressed = false;
				if (_isHost)
				{
					// СЕРВЕР — АВТОРИТЕТ. Режим игрока берётся из СЕРВЕРНОГО
					// реестра (_playerGameModes, выдаётся через ProcessGameMode
					// Requests/ServerConfig), а не из слов клиента: взломанный
					// клиент не может «объявить себя креативом» в пакете.
					// Флаги FlyHeld/FlyUp/FlyDown — обычный ввод (как кнопка
					// прыжка), но сервер применяет их только при праве на полёт.
					// Без этой синхронизации сервер считал летящего клиента
					// стоящим на земле: гравитация тянула вниз, FlyUp/FlyDown
					// игнорировались, ServerState возвращал наземную позицию.
					GameMode serverMode = GetPlayerGameMode(remoteCmd.PlayerId);
					bool canFly = AllowsFlight(serverMode);
					if (!canFly)
					{
						remoteInput.FlyHeld = false;
						remoteInput.FlyUpHeld = false;
						remoteInput.FlyDownHeld = false;
					}
					if (!_ecs.IsPlayerDead(remoteCmd.PlayerId))
					{
						_ecs.SetPlayerFlying(remoteCmd.PlayerId, canFly && remoteInput.FlyHeld);
						_ecs.SetPlayerNoClip(remoteCmd.PlayerId, serverMode == GameMode.Spectator);
					}
				}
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
					if (!_isHost)
						_ecs.TagRemotePlayer(jumpPlayerId);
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
				_lastSentServerState.Remove(leftId);
				_serverTargetStates.Remove(leftId);
				_playerGameModes.Remove(leftId);
				_gameModeAuthority?.Remove(leftId);
				_shotResolver?.RemovePlayer(leftId);
				// Хост: сбрасываем дедуп чанков отключившегося игрока, чтобы
				// при ревходе стриминг не считал «всё уже отправлено».
				_chunkBroadcast.ResetPlayer(leftId);
			}
		}
			while (_multiplayer.TryDequeueChat(out var chat))
			{
				string name = chat.PlayerId == localId ? "You" : "Player" + chat.PlayerId;
				_chat.AddMessage("<" + name + "> " + chat.Text, new Vector3(0.6f, 0.8f, 1f), _totalTime);
			}
			// Дистанция симуляции приходит с сервера какинформационная
			// справка: клиентское значение остаётся выбором пользователя,
			// но мир клампит его сверху через ServerSimulationDistance (см.
			// VoxelWorld.EffectiveSimulationDistance). Трава — по реальному
			// серверному радиусу: дальше него мир всё равно не подъедет.
			while (_multiplayer.TryDequeueServerConfig(out var serverConfig))
			{
				int serverSim = serverConfig.SimulationDistance;
				if (!_isHost && serverSim > 0)
				{
					_world.ServerSimulationDistance = serverSim;
					int effRender = System.Math.Min(_gameSettings.SimulationDistance, serverSim);
					_world.RenderDistance = effRender;
					if (_world.SimulationDistance > serverSim)
						_world.SimulationDistance = serverSim;
					if (_renderer != null && _renderer.GrassDistance > effRender)
						_renderer.GrassDistance = effRender;
				}
				if (!_isHost)
				{
					// Стартовый режим — решение сервера. Если он пришёл до
					// старта мира (обычный случай), StartGame возьмёт его;
					// если после — применяем сразу как авторитетный.
					_serverDefaultGameMode = serverConfig.DefaultGameMode;
					if (_gameState == GameState.Playing && _gameMode != _serverDefaultGameMode
						&& !_playerGameModes.ContainsKey(localId))
					{
						SetGameMode(_serverDefaultGameMode);
					}
				}
			}
			// Клиент: сохраняем присланные сервером чанки (источник истины).
			DrainChunkDataPackets();
			ProcessPlayerActions();
			ProcessGameModeRequests();
			// Сервер-авторитет инвентаря/предметов: операции клиентов,
			// заявки на дроп и подбор валидируются и исполняются ТОЛЬКО здесь.
			ProcessInventoryAuthority();
			while (_multiplayer.TryDequeueInventorySnapshot(out int snapPlayerId, out var invSnapshot))
			{
				// Клиент: снапшот — единственный источник истины о содержимом
				// инвентаря. Перезаписывает любые локальные предсказания.
				if (!_isHost && snapPlayerId == localId && _inventory != null)
					_inventory.ApplySnapshot(invSnapshot.Blocks, invSnapshot.Items, invSnapshot.Counts,
						invSnapshot.HeldBlock, invSnapshot.HeldItem, invSnapshot.HeldCount);
			}
			while (_multiplayer.TryDequeueItemRemove(out int removedNetId))
			{
				if (!_isHost) DestroyNetworkedItemEntity(removedNetId);
			}
			while (_multiplayer.TryDequeueGameModeSet(out var modeSet))
			{
				// Справочная копия режима (на хосте уже применена им самим).
				_playerGameModes[modeSet.PlayerId] = modeSet.Mode;
				if (!_isHost && modeSet.PlayerId == localId)
				{
					// СВОЙ режим клиент применяет ТОЛЬКО из авторитетного
					// пакета сервера. /gm у клиента лишь отправляет просьбу.
					SetGameMode(modeSet.Mode);
				}
			}
			while (_multiplayer.TryDequeueBlockChange(out var blockChange))
			{
				if (_isHost)
				{
					// Клиент присылает BlockChange в своём обфусцированном
					// пространстве — переводим в серверное до любых проверок
					// (валидация дистанции сравнивает с серверной позицией —
					// без обратного сдвига она бы фейлилась |offset| ~10000).
					blockChange = _multiplayer.UnobfuscateBlockChange(blockChange, blockChange.PlayerId);
					// ХОСТ: применить клиентское предложение (server-authoritative).
					const float MaxBlockChangeDistance = 8f;
					int minY = VoxelWorld.MinChunkY * VoxelWorld.ChunkSize;
					int maxY = (VoxelWorld.MaxChunkY + 1) * VoxelWorld.ChunkSize;
					if (blockChange.Y < minY || blockChange.Y >= maxY)
						continue;
					// Белый список типов: Lantern — старший валидный id.
					if ((ushort)blockChange.Block > (ushort)BlockId.Lantern)
						continue;
					// Рейт-лимит уже проверен на сетевом слое (MultiplayerPeer).
					if (_ecs.PlayerExists(blockChange.PlayerId))
					{
						Vector3 playerPos = _ecs.GetPlayerPosition(blockChange.PlayerId);
						Vector3 blockCenter = new Vector3(
							blockChange.X + 0.5f,
							blockChange.Y + 0.5f,
							blockChange.Z + 0.5f);
						if (Vector3.Distance(playerPos, blockCenter) > MaxBlockChangeDistance)
							continue;
					}
					// Серверная валидация СОСТОЯНИЯ цели: клиент не может
					// затирать твёрдые блоки «воздухом», ставить блоки внутрь
					// занятых клеток или накладывать материал куда попало.
					BlockId existing = _world.GetBlock(blockChange.X, blockChange.Y, blockChange.Z);
					if (blockChange.IsMaterial)
					{
						if (!BlockClassifier.IsCoverTarget(existing)
							|| _world.GetMaterial(blockChange.X, blockChange.Y, blockChange.Z) != BlockId.Air
							|| !BlockClassifier.IsCoverMaterial(blockChange.Block))
							continue;
					}
					else if (blockChange.Block == BlockId.Air)
					{
						if (!BlockRegistry.IsBreakable(existing))
							continue;
						// Корни/дерево защищены так же, как в Action(Break),
						// иначе обходной канал ломал бы защиту.
						if (IsBlockProtectedForPlayer(existing, blockChange.X, blockChange.Y, blockChange.Z, GetPlayerGameMode(blockChange.PlayerId)))
							continue;
					}
					else
					{
						// Либо установка в заменяемую клетку, либо вариантный
						// апдейт того же блока (дверь: открытa/закрыта).
						if (existing != blockChange.Block && !BlockClassifier.IsReplaceable(existing))
							continue;
					}
					ApplyClientBlockChange(blockChange);
					// Списание установленного блока — ТОЛЬКО здесь, по
					// авторитетной копии инвентаря актёра. Клиентское
					// потребление было предсказанием; если сервер отказал
					// (блок выше), снапшот вернёт предмет на место.
					if (blockChange.ConsumeSlot >= 0 && _ecs.PlayerExists(blockChange.PlayerId))
					{
						Inventory? actorInv = _ecs.GetPlayerInventory(blockChange.PlayerId);
						if (actorInv != null && !actorInv.IsCreative)
						{
							if (actorInv.ConsumeBlock(blockChange.ConsumeSlot))
								SendPlayerInventorySnapshot(blockChange.PlayerId);
						}
					}
					continue;
				}
				// КЛИЕНТ: применить авторитетное изменение от хоста.
				ApplyRemoteBlockChange(blockChange);
			}
				while (_multiplayer.TryDequeueItemDrop(out var itemDrop))
				{
					// Клиент: авторитетный спавн предмета от хоста (со
					// сетевым id). Свои предсказанные дропы «усыновляются»
					// по id, чужие — спавнятся заново.
					if (_isHost) continue;
					AdoptOrSpawnAuthoritativeItem(itemDrop);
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
			// Обфусцированное пространство клиента: spawn/respawn приходит УЖЕ
			// в новых координатах (хост прибавил наш offset). Просто применяем.
			// Ротация самого offset'а обрабатывается выше (через CoordOffsetVersion).
			_ecs.RespawnPlayer(respawn.PlayerId, respawn.Spawn);
		}
		while (_multiplayer.TryDequeueServerState(out var serverState))
		{
			foreach (var p in serverState.Players)
			{
				if (p.PlayerId == localId)
				{
					if (_ecs.IsPlayerDead()) continue;
					// Мягкая реконсиляция: телепортируем, только если расхождение
					// превысило порог. Обычное движение за сетевой тик (0.1 с)
					// само по себе даёт ~40 см — безусловное зеркалирование на
					// каждый ServerState давало постоянные рывки камеры.
					var localPos = _ecs.GetPlayerPosition();
					float dist = Vector3.Distance(localPos, p.Position);
					if (dist > ReconcileThreshold)
					{
						_ecs.SetPlayerPosition(localId, p.Position);
						_ecs.SetPlayerVelocity(localId, p.Velocity);
					}
					continue;
				}
			if (!_knownPlayers.ContainsKey(p.PlayerId))
			{
				_ecs.CreatePlayer(p.Position, p.PlayerId);
				if (!_isHost)
					_ecs.TagRemotePlayer(p.PlayerId);
				_knownPlayers[p.PlayerId] = true;
			}
				_serverTargetStates[p.PlayerId] = p;
				}
			}
		_stateSyncTimer += frameDt;
		if (_isHost)
		{
			// Сервер единолично отвечает за чанки: сам решает, что у каждого
			// клиента должно быть видно, и рассылает нужные чанки без заявок.
			HostBroadcastChunks(frameDt);
			// И раздаёт клиентам актуальную дистанцию симуляции.
			TickServerConfigBroadcast();
		}
		// Клиент ничего не запрашивает: drain/ответы обрабатываются в
		// DrainChunkDataPackets выше (он общий для всех).
		if (_stateSyncTimer >= StateSyncInterval)
		{
			_stateSyncTimer = 0f;
			if (_isHost)
			{
				var playerList = new List<ServerPlayerState>();
					foreach (var kv in _ecs.Players)
					{
						var ent = kv.Value;
						var current = new ServerPlayerState(
							kv.Key,
							ent.Get<CPosition>().Value,
							ent.Get<CVelocity>().Value,
							ent.Get<CPhysics>().IsGrounded,
							ent.Get<CHealth>().Dead
						);
						bool firstSend = !_lastSentServerState.TryGet(kv.Key, out var prev);
						if (firstSend)
						{
							playerList.Add(current);
						}
						else
						{
							bool posChanged = Vector3.Distance(current.Position, prev.Position) > StateSyncPositionThreshold;
							bool velChanged = Vector3.Distance(current.Velocity, prev.Velocity) > StateSyncVelocityThreshold;
							bool groundedChanged = current.IsGrounded != prev.IsGrounded;
							bool deadChanged = current.IsDead != prev.IsDead;
							if (posChanged || velChanged || groundedChanged || deadChanged)
								playerList.Add(current);
						}
						_lastSentServerState.Set(kv.Key, current);
					}
					if (playerList.Count > 0)
						_multiplayer.SendServerState(new ServerStatePacket(playerList.ToArray()));
				}
			}
			if (_isHost)
			{
				TickRespawn(frameDt);
			}
			if (_multiplayer.HostLost)
			{
				ReturnToMenuFromDisconnect();
			}

	{
		// Плавная интерполяция удалённых игроков: каждый кадр подтягиваем к
		// последней серверной позиции. t = 1 - e^(-rate*dt) даёт
		// фреймрейт-независимое схождение без рывков при падении FPS.
		float t = 1f - MathF.Exp(-StateSyncLerp * frameDt);
		foreach (var kv in _serverTargetStates)
		{
			int id = kv.Key;
			if (id == localId) continue;
			if (!_knownPlayers.ContainsKey(id)) continue;
			var entity = _ecs.GetPlayerEntity(id);
			if (entity == null || !entity.Value.IsAlive()) continue;
			var current = entity.Value.Get<CPosition>().Value;
			var target = kv.Value.Position;
			// Для "мертвых" пакетов (нет нового ServerState от хоста) цель не
			// меняется — позиция замирает в последней известной. Это правильно:
			// мы не должны симулировать чужих игроков локально.
			entity.Value.Set<CPosition>(new CPosition(Vector3.Lerp(current, target, t)));
		}
	}
	}

			_simAccumulator += frameDt;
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
			float moveSpeedScale = ((_weather == WeatherType.Thunder) ? 0.8f : 1f) * _playerSpeedMultiplier;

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

			_ecs.UpdateSystems(FixedStep, _world, _aspectRatio, windVector, moveSpeedScale, _playerSpeedMultiplier);
			if (_isHost)
				RecordPlayerHistory(_totalTime);
			steps++;
		}
		_profiler.Mark("Update.SimSteps(" + steps + ")");
		Vector3 playerPosition = _ecs.GetPlayerPosition();
			Vector3Int hitBlock;
			Vector3Int hitNormal;
			Vector3 hitPoint;
			float distanceMoved = Vector3.Distance(playerPosition, _lastSpeedPos);
			float instantSpeed = (steps > 0) ? (distanceMoved / (FixedStep * steps)) : _playerSpeed;
			_speedBuffer[_speedBufferIndex] = instantSpeed;
			_speedBufferIndex = (_speedBufferIndex + 1) % _speedBuffer.Length;
			if (_speedBufferIndex == 0)
			{
				_speedBufferFilled = true;
			}
			int count = _speedBufferFilled ? _speedBuffer.Length : _speedBufferIndex;
			float speedSum = 0f;
			for (int i = 0; i < count; i++)
			{
				speedSum += _speedBuffer[i];
			}
			_playerSpeed = speedSum / count;
			_lastSpeedPos = playerPosition;
			_ecs.UpdateItems(frameDt, _world, _ecs.GetPlayerPosition(), _inventory, CollectPickedNetIds(), RequireNetIdForPickup());
			ProcessPickedItems(_pickedNetIds);
			PurgeExpiredPendingDrops();
		_profiler.Mark("Update.Items");
			float yawRad = _yaw * ((float)System.Math.PI / 180f);
			float pitchRad = _pitch * ((float)System.Math.PI / 180f);
			Vector3 lookDir = CameraSyncSystem.OrientationForwardFromYawPitch(yawRad, pitchRad, Vector3.UnitY);
			float sunDot = Vector3.Dot(lookDir, _sunDir);
			CEyePosition cameraEyePosition = _ecs.GetPlayerEyePosition();
			bool eyeInFluid = BlockClassifier.IsFluid(_world.GetBlock((int)MathF.Floor(cameraEyePosition.Value.X), (int)MathF.Floor(cameraEyePosition.Value.Y), (int)MathF.Floor(cameraEyePosition.Value.Z)));
			bool sunBlocked = _world.Raycast(cameraEyePosition.Value, _sunDir, 200f, out hitNormal, out hitBlock, out hitPoint);
			bool sunUp = _sunDir.Y > 0.05f;
			if (sunDot > 0.995f && !eyeInFluid && !sunBlocked && sunUp)
			{
				float gazeFrac = MathHelper.Clamp((_sunDir.Y - 0.05f) / 0.5f, 0f, 1f);
				_sunExposure = MathF.Min(2.5f * gazeFrac, _sunExposure + 0.4f * gazeFrac * frameDt);
				_totalSunGazeTime += frameDt * gazeFrac;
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
					float burnProgress = (_totalSunGazeTime - 10f) / 50f;
					_permanentBurnIntensity = 0.3f + burnProgress * 2.2f;
				}
			}
			else
			{
				_sunExposure *= MathF.Exp(-0.04f * frameDt);
			}
	_world.UpdateChunksAroundPlayer(_ecs.GetPlayerPosition(), lookDir);
	_world.UpdateTreeGrowth(frameDt, _ecs.GetPlayerPosition());
	_world.UpdateBlockUpdates(frameDt, _ecs.GetPlayerPosition());
	UpdatePregenProgress();
	_profiler.Mark($"Update.WorldChunks(pending gen {_world.PendingGenCount}, mesh {_world.PendingMeshCount})");
			int prevFallingCount = _fallingTree?.ActiveCount ?? 0;
			_fallingTree?.Update(frameDt, _world);
			if (prevFallingCount > 0 && (_fallingTree == null || _fallingTree.ActiveCount == 0) && _gameMode == GameMode.Survival)
			{
				int remainingDrops = _fallingTree?.ConsumeTrunkDrops() ?? 0;
				if (remainingDrops > 0)
				{
					Vector3 breakPivot = _fallingTree.BreakPivot;
					Vector3 center = new Vector3(breakPivot.X, breakPivot.Y, breakPivot.Z);
					while (remainingDrops > 0)
					{
						int batchCount = System.Math.Min(remainingDrops, 64);
						ServerSpawnItemDrop(BlockId.Wood, center, batchCount);
						remainingDrops -= batchCount;
					}
				}
			}
			if (!isPaused)
			{
				ProcessMining(frameDt);
				UpdateTargetedBlock();
				UpdateWeapon(frameDt);
				UpdateCombatState(frameDt);
				BulletHoles.Update(frameDt);
				UpdatePortalCooldown(frameDt);
				CheckPortalWalkthrough();
				ProcessPortalTeleports();
			}
			_profiler.Mark("Update.MiningWeaponCombat");
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine("[Game] Update error: " + ex.Message);
		}
		// Frame is finalized in OnRender (EndRenderFrame) so that the
		// "Render.*" sections are included in the same per-frame breakdown.
		if (!_renderFrameOpen)
		{
			_profiler.EndFrame();
		}
		_renderFrameOpen = false;
	}

	private void OnClose()
	{
		RestoreFromMinimizedThrottle();
		SaveGame();
		Dispose();
	}

	// CPU throttling while minimized: drop update/render to ~1 Hz so a
	// background client does not burn a full core simulating and rendering.
	private void HandleMinimizedThrottle()
	{
		bool minimized = _window.WindowState == WindowState.Minimized;
		if (minimized == _wasMinimized)
		{
			return;
		}
		_wasMinimized = minimized;
		if (minimized)
		{
			_minimizedPrevUpdatesPerSecond = _window.UpdatesPerSecond;
			_minimizedPrevFramesPerSecond = _window.FramesPerSecond;
			_minimizedPrevVSync = _window.VSync;
			_minimizedPrevLoaded = true;
			_window.VSync = false;
			_window.UpdatesPerSecond = MinimizedFps;
			_window.FramesPerSecond = MinimizedFps;
		}
		else
		{
			RestoreFromMinimizedThrottle();
		}
	}

	private void RestoreFromMinimizedThrottle()
	{
		if (!_minimizedPrevLoaded)
		{
			return;
		}
		_minimizedPrevLoaded = false;
		_window.UpdatesPerSecond = _minimizedPrevUpdatesPerSecond;
		_window.FramesPerSecond = _minimizedPrevFramesPerSecond;
		_window.VSync = _minimizedPrevVSync;
	}

	public void Dispose()
	{
		_audio?.Dispose();
		_ecs?.Dispose();
		_world?.Dispose();
		_renderer?.Dispose();
		_rainRenderer?.Dispose();
		_weaponRenderer?.Dispose();
		_tracerRenderer?.Dispose();
		_droppedItemRenderer?.Dispose();
		_blockModelRenderer?.Dispose();
		_portalRenderer?.Dispose();
		_menu?.Dispose();
		_inputContext?.Dispose();
	}

}
