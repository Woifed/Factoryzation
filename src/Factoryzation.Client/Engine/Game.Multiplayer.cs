using System.Numerics;
using Arch.Core;
using Arch.Core.Extensions;
using Factoryzation.Common.Ecs;
using Factoryzation.Game.Ecs;
using Factoryzation.Common.Items;
using Factoryzation.Common.Math;
using Factoryzation.Common.Networking;
using Factoryzation.Server.Networking;
using Factoryzation.Server.Hosting;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
using Silk.NET.Input;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public partial class Game
{

	private void TickRespawn(float deltaTime)
	{
		if (_ecs == null) return;

		// Обработка запросов на спавн от клиентов (хост только)
		if (_isHost && _multiplayer != null)
		{
			while (_multiplayer.TryDequeueSpawnRequest(out var request))
			{
				Vector3 spawn = GetDeterministicSpawn(request.PlayerId);
				if (!_ecs.PlayerExists(request.PlayerId))
				{
					_ecs.CreatePlayer(spawn, request.PlayerId);
					// Авторитетная инициализация инвентаря нового игрока
					// (режим по умолчанию / креатив-набор) + снапшот клиенту.
					SetupPlayerInventory(request.PlayerId, GetPlayerGameMode(request.PlayerId));
				}
				_ecs.RespawnPlayer(request.PlayerId, spawn);
				_multiplayer.SendRespawn(request.PlayerId, spawn);
				// Игрок в новом месте: мир хоста мог ещё не иметь там чанков
				// (gen-стриминг крутился вокруг старой позиции). Сбрасываем его
				// «уже всё отослано» фингерпринт и кэш «весь круг загружен» —
				// иначе поток чанков не рестартнёт и клиент упадёт в пустоту.
				_chunkBroadcast.ResetPlayer(request.PlayerId);
				_world?.ResetStreamingCursors();
			}
		}

		foreach (var kv in _ecs.Players)
		{
			int id = kv.Key;
			var playerEntity = kv.Value;
			if (!playerEntity.IsAlive()) continue;
			var h = playerEntity.Get<CHealth>();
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
				playerEntity.Set(h);
			}
		}
	}

	private void RecordPlayerHistory(float time)
	{
		if (_ecs == null || _shotResolver == null) return;
		foreach (var kv in _ecs.Players)
		{
			if (_ecs.IsPlayerDead(kv.Key)) continue;
			var playerPos = kv.Value.Get<CPosition>().Value;
			var input = kv.Value.Get<CMoveInput>();
			var scale = kv.Value.Get<CPlayerScale>();
			float scaleFactor = scale.Value;
			float height = (input.CrouchHeld ? CollisionSystem.CrouchHeight : CollisionSystem.DefaultHeight) * scaleFactor;
			float width = CollisionSystem.DefaultWidth * scaleFactor;
			_shotResolver.Record(kv.Key, time, playerPos, height, width);
		}
	}

	private void ResolveShots()
	{
		if (_ecs == null || _multiplayer == null) return;
		while (_multiplayer.TryDequeueShot(out var shot))
		{
			if (_isHost)
			{
				if (_shotResolver == null) continue;
				// Авторитетное разрешение: сервер строит луч из своего состояния
				// стрелка, отматывает жертв на момент выстрела и применяет урон.
				var resolution = _shotResolver.Resolve(shot, _totalTime);
				if (!resolution.Alive) continue;
				Vector3 start = resolution.Origin + resolution.Direction * 0.6f;

				// Don't redraw the local shooter's own tracer (already drawn in SpawnShotTracer).
				int localId = _multiplayer.LocalPlayerId;
				if (_tracerRenderer != null && shot.ShooterId != localId)
					_tracerRenderer.Spawn(start, resolution.TraceEnd, new Vector4(1f, 0.85f, 0.35f, 0.9f), 0.09f);
				continue;
			}

			// Клиент: рисуем трассер по присланному выстрелу для всех наблюдателей.
			Vector3 clientStart = shot.Origin + shot.Direction * 0.6f;
			Vector3 clientEnd = shot.Origin + shot.Direction * 1000f;
			int local = _multiplayer.LocalPlayerId;
			if (_tracerRenderer != null && shot.ShooterId != local)
				_tracerRenderer.Spawn(clientStart, clientEnd, new Vector4(1f, 0.85f, 0.35f, 0.9f), 0.09f);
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
			// Рассылаем только локальные изменения мира на хосте
			// (падающие деревья, взрывы, рост саженцев и т.д.).
			// Блоки, сломанные по запросу клиента, уже были отправлены ему
			// через SendBlockChange внутри ApplyClientBlockChange — не дублируем.
			if (_broadcastSuppressor.TryConsume(x, y, z))
				return;
			_multiplayer.SendBlockChange(new BlockChangePacket(_multiplayer.LocalPlayerId, x, y, z, block, variant, isMaterial));
		}
	}

	// ХОСТ: применить BlockChange от клиента — вся авторитетная логика
	// (валидация координат, подавление эха, ретрансляция, дропы) живёт в
	// Factoryzation.Server.Hosting.HostBlockChangeService.
	private void ApplyClientBlockChange(BlockChangePacket block)
	{
		if (_hostBlockChanges == null) return;
		_pendingBlocks.Clear(new Vector3Int(block.X, block.Y, block.Z));
		_hostBlockChanges.Apply(block);
	}

	private void ApplyRemoteBlockChange(BlockChangePacket block)
	{
		if (_world == null) return;
		// Клиент: применяет пакет от хоста. Хост: применяет своё локальное
		// изменение (fallback для кода, который не различает направление).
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
		_pendingBlocks.Clear(new Vector3Int(block.X, block.Y, block.Z));
	}

	private void RequestBlockChange(int x, int y, int z, BlockId block, ushort variant, bool isMaterial, sbyte consumeSlot = -1)
	{
		if (_isMultiplayer && _multiplayer != null && !_isHost)
		{
			// Клиент → хост: предсказание локально (чтобы блок не «моргал» в
			// ожидании эха) + надёжный запрос серверу в нашем обфусцированном
			// пространстве. Если сервер отклонит — придёт новый чанк и
			// перезапишет слот (ApplyServerChunk идемпотентен). consumeSlot
			// заставит сервер списать предмет из АВТОРИТЕТНОГО инвентаря
			// при принятии; локальное потребление — лишь предсказание.
			ApplyBlockChangeDirect(x, y, z, block, variant, isMaterial);
			_pendingBlocks.Track(new Vector3Int(x, y, z), _totalTime);
			_multiplayer.SendBlockChangeRequest(new BlockChangePacket(_multiplayer.LocalPlayerId, x, y, z, block, variant, isMaterial, consumeSlot));
			return;
		}
		ApplyBlockChangeDirect(x, y, z, block, variant, isMaterial);
	}

	private void ApplyBlockChangeDirect(int x, int y, int z, BlockId block, ushort variant, bool isMaterial)
	{
		if (_world == null) return;
		if (isMaterial)
			_world.SetBlockMaterial(x, y, z, block);
		else if (variant != 0 || block == BlockId.Air)
			_world.SetBlockWithVariant(x, y, z, block, variant);
		else
			_world.SetBlock(x, y, z, block);

		// Обвал кристаллов, крепившихся к удалённому блоку (локальные пути:
		// сингл, сам хост, предсказание клиента). В мультиплеере хост дополнительно
		// каскадирует у себя авторитетно через HostBlockChangeService.
		if (!isMaterial && block == BlockId.Air)
		{
			bool spawnDrops = (!_isMultiplayer || _isHost) && _gameMode != GameMode.Creative;
			var pending = new Queue<Vector3Int>();
			pending.Enqueue(new Vector3Int(x, y, z));
			while (pending.Count > 0)
			{
				var removedCell = pending.Dequeue();
				foreach (var c in CrystalAttachment.FindSupportedCrystals(
					removedCell.X, removedCell.Y, removedCell.Z, _world.GetBlock, _world.GetVariant))
				{
					BlockId oldCrystal = _world.GetBlock(c.X, c.Y, c.Z);
					_world.SetBlock(c.X, c.Y, c.Z, BlockId.Air);
					if (spawnDrops)
					{
						Vector3 center = new Vector3((float)c.X + 0.5f, (float)c.Y + 0.5f, (float)c.Z + 0.5f);
						ServerSpawnItemDrop(oldCrystal, center, 1);
					}
					pending.Enqueue(c);
				}
			}
		}
	}

	private void StartMultiplayer(bool host, string ip, int port)
	{
		_multiplayer?.Dispose();
		_isMultiplayer = true;
		_isHost = host;
		_knownPlayers.Clear();
		// Реестр режимов и серверный дефолт — на новую сессию.
		_playerGameModes.Clear();
		_serverDefaultGameMode = GameMode.Survival;
		if (host)
			_knownPlayers[0] = true;
		_pendingRemoteJumps.Clear();
		_pendingLocalJump = false;
		_clientWaitingForWorld = false;
		_multiplayer = new MultiplayerPeer(host);
		_multiplayer.IsPlayerDeadCallback = id => _ecs != null && _ecs.PlayerExists(id) && _ecs.IsPlayerDead(id);
		// Сервер раздаёт SimulationDistance каждому подключившемуся клиенту.
		// OnPeerConnected работает на сетевом потоке — только кладём в очередь,
		// реальную отправку делает TickServerConfigBroadcast с главного.
		_multiplayer.OnPlayerJoinedCallback = id => _newPlayers.Enqueue(id);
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
			StartGame(42, GameMode.Survival);
			return;
		}

		// КЛИЕНТ: мир НЕ запускаем сразу — до получения реального ID и первой
		// позиции от хоста любые наши локальные координаты будут в пространстве
		// «(0,0,0)+нет offset'а», и игрок провалится в бесконечное падение,
		// пока хост стримит чанки вокруг фантомного игрока с ID 0.
		_multiplayer.Connect(ip, port);
		// Клиент: мир приходит с сервера, а чанки сбрасываем на диск, чтобы
		// LOD-экстраполяция бралась из реальных полученных данных (без seed).
		_worldCacheSessionId = $"{ip}:{port}";
		_clientWaitingForWorld = true;
	}

	private void ReturnToMenuFromDisconnect()
	{
		string status = _multiplayer?.Status ?? "Disconnected from host";
		_multiplayer?.Dispose();
		_multiplayer = null;
		_isMultiplayer = false;
		_isHost = false;
		_knownPlayers.Clear();
		_playerGameModes.Clear();
		_pendingRemoteJumps.Clear();
		_pendingLocalJump = false;
		_audio?.StopPlaylist();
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

	private void ProcessPlayerActions()
	{
		if (_multiplayer == null || !_isHost || _ecs == null || _world == null) return;
		while (_multiplayer.TryDequeueAction(out var action))
		{
			if (!_ecs.PlayerExists(action.PlayerId)) continue;
			if (_ecs.IsPlayerDead(action.PlayerId)) continue;
			switch (action.Action)
			{
				case PlayerActionType.Break:
					ServerProcessBreak(action.PlayerId);
					break;
			}
		}
	}

	// Клиент → хост: обработать просьбы о смене режима. Сервер единственный,
	// кто РЕШАЕТ: здесь позже добавляются права/политики (сейчас режим может
	// запросить любой живой игрок). Клиент применяет только ответный
	// GameModeSet — локальная смена режима у клиента не допускается.
	private void ProcessGameModeRequests()
	{
		if (_multiplayer == null || !_isHost) return;
		while (_multiplayer.TryDequeueGameModeRequest(out var request))
		{
			if (!_ecs.PlayerExists(request.PlayerId)) continue;
			if (_ecs.IsPlayerDead(request.PlayerId)) continue;
			SetPlayerGameMode(request.PlayerId, request.Mode);
		}
	}

	/// <summary>
	/// СЕРВЕР — АВТОРИТЕТ режимов: делегирует в
	/// Factoryzation.Server.Hosting.HostGameModeAuthority.
	/// </summary>
	private void SetPlayerGameMode(int playerId, GameMode mode)
	{
		if (_multiplayer == null || _gameModeAuthority == null) return;
		int localId = _multiplayer.LocalPlayerId;
		_gameModeAuthority.Change(playerId, mode, _gameMode, localId);
	}

	// Режим игрока с точки зрения ЭТОЙ машины. На хосте это авторитетное
	// значение; на клиенте — справочная копия для тех же проверок.
	private GameMode GetPlayerGameMode(int playerId)
	{
		if (_multiplayer == null) return _gameMode;
		return _gameModeAuthority != null
			? _gameModeAuthority.Resolve(playerId, _gameMode, _multiplayer.LocalPlayerId)
			: GameMode.Survival;
	}

	// Защита «мировых» блоков (корни/дерево с корнями) — общая для пути
	// Action(Break) и прямых BlockChange-пакетов, чтобы клиент не мог
	// обойти её обходным каналом.
	private bool IsBlockProtectedForPlayer(BlockId block, int x, int y, int z, GameMode actorMode)
	{
		if (actorMode == GameMode.Creative) return false;
		if (BlockClassifier.IsRoot(block)) return true;
		return BlockClassifier.IsTreeWood(block) && HasAdjacentRoots(x, y, z);
	}

	private void ServerProcessBreak(int playerId)
	{
		if (_hostBreaks == null) return;
		// Сервер валидирует ломание по СВОЕЙ позиции/прицелу игрока и по
		// СЕРВЕРНОМУ режиму актёра (HostBreakValidator в Factoryzation.Server).
		var result = _hostBreaks.ValidateAndBreak(playerId);
		if (!result.Allowed) return;
		// Креатив не создаёт дропы — как и в одиночной игре.
		if (_fallingTree == null || _fallingTree.ActiveCount == 0)
		{
			Vector3 center = new Vector3((float)result.X + 0.5f, (float)result.Y + 0.5f, (float)result.Z + 0.5f);
			ServerSpawnItemDrop(result.Block, center, 1);
			if (BlockClassifier.IsCoverTarget(result.Block) && result.Material != BlockId.Air)
			{
				ServerSpawnItemDrop(result.Material, center, 1);
			}
		}
	}
}
