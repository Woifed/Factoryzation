using System.Numerics;
using Arch.Core;
using Arch.Core.Extensions;
using Factoryzation.Core.Ecs;
using Factoryzation.Core.Items;
using Factoryzation.Core.Math;
using Factoryzation.Core.Networking;
using Factoryzation.Core.World;
using Silk.NET.Input;

namespace Factoryzation.Core.Engine;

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
				_chunksBroadcastState.Remove(request.PlayerId);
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
		if (_ecs == null) return;
		foreach (var kv in _ecs.Players)
		{
			if (_ecs.IsPlayerDead(kv.Key)) continue;
			var playerPos = kv.Value.Get<CPosition>().Value;
			var input = kv.Value.Get<CMoveInput>();
			var scale = kv.Value.Get<CPlayerScale>();
			float scaleFactor = scale.Value;
			float height = (input.CrouchHeld ? CollisionSystem.CrouchHeight : CollisionSystem.DefaultHeight) * scaleFactor;
			float width = CollisionSystem.DefaultWidth * scaleFactor;
			if (!_playerHistory.TryGetValue(kv.Key, out var history))
			{
				history = new List<(float, Vector3, float, float)>();
				_playerHistory[kv.Key] = history;
			}
			history.Add(((float Time, Vector3 Pos, float Height, float Width))(time, playerPos, height, width));
			// Drop snapshots older than the rewind window.
			while (history.Count > 0 && time - history[0].Time > MaxHistorySeconds)
				history.RemoveAt(0);
		}
	}

	// Reconstruct a victim's AABB as it was at `time` using the recorded
	// server-side history, so hits are tested against the position the shooter
	// actually saw (lag compensation) rather than the live, desynced box.
	private AABB GetHistoricalHitbox(int playerId, float time)
	{
		if (_playerHistory.TryGetValue(playerId, out var history) && history.Count > 0)
		{
			(float t, Vector3 pos, float height, float width) best = history[0];
			foreach (var snap in history)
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
				Vector3 serverDir = WorldFacade.GetAimDirection(shooterInput.Yaw, shooterInput.Pitch, -_ecs.GetPlayerGravity(shot.ShooterId).Dir);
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
			// Рассылаем только локальные изменения мира на хосте
			// (падающие деревья, взрывы, рост саженцев и т.д.).
			// Блоки, сломанные по запросу клиента, уже были отправлены ему
			// через SendBlockChange внутри ApplyClientBlockChange — не дублируем.
			if (_suppressNextBlockBroadcast.Remove(new Vector3Int(x, y, z)))
				return;
			_multiplayer.SendBlockChange(new BlockChangePacket(_multiplayer.LocalPlayerId, x, y, z, block, variant, isMaterial));
		}
	}

	// ХОСТ: применить BlockChange от клиента (server-authoritative).
	// Применяет в серверных координатах (клиент в этом протоколе шлёт свои
	// обфусцированные — но сервер сам решает, где реально менять мир).
	// Затем рассылает всем остальным через SendBlockChange (который
	// индивидуально для каждого клиента прибавит его offset при отправке).
	private void ApplyClientBlockChange(BlockChangePacket block)
	{
		if (_world == null || _multiplayer == null) return;
		BlockId oldBlock = _world.GetBlock(block.X, block.Y, block.Z);
		BlockId oldMaterial = _world.GetMaterial(block.X, block.Y, block.Z);
		_applyingRemoteBlockChange = true;
		_suppressNextBlockBroadcast.Add(new Vector3Int(block.X, block.Y, block.Z));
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
			_suppressNextBlockBroadcast.Remove(new Vector3Int(block.X, block.Y, block.Z));
		}
		_pendingBlockChanges.Remove(new Vector3Int(block.X, block.Y, block.Z));
		// Retransmit: все остальные клиенты должны увидеть изменение у себя
		// (SendBlockChange per-recipient прибавит их offset).
		_multiplayer.SendBlockChange(new BlockChangePacket(block.PlayerId, block.X, block.Y, block.Z, block.Block, block.Variant, block.IsMaterial));

		// Дроп сломанного блока: только для реального «слома» (Air, не материал).
		if (block.Block == BlockId.Air && !block.IsMaterial)
		{
			Vector3 center = new Vector3((float)block.X + 0.5f, (float)block.Y + 0.5f, (float)block.Z + 0.5f);
			ServerSpawnItemDrop(oldBlock, center, 1);
			if (BlockClassifier.IsCoverTarget(oldBlock) && oldMaterial != BlockId.Air)
				ServerSpawnItemDrop(oldMaterial, center, 1);
		}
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
		_pendingBlockChanges.Remove(new Vector3Int(block.X, block.Y, block.Z));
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
			TrackPendingBlockChange(x, y, z);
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
	}

	private void TrackPendingBlockChange(int x, int y, int z)
	{
		// Короткий TTL — достаточно на ping + один broadcast-тик; если эха нет —
		// сервер отказал, и слот надо освободить (иначе вечная «дыра»).
		_pendingBlockChanges[new Vector3Int(x, y, z)] = _totalTime + 2f;
	}

	private bool HasPendingBlockChange(int x, int y, int z)
	{
		if (!_pendingBlockChanges.TryGetValue(new Vector3Int(x, y, z), out float expiry))
			return false;
		if (_totalTime > expiry)
		{
			_pendingBlockChanges.Remove(new Vector3Int(x, y, z));
			return false;
		}
		return true;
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
		_multiplayer.OnPlayerJoinedCallback = id =>
		{
			lock (_pendingConfigSends)
			{
				_pendingConfigSends.Add(id);
			}
		};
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
	/// СЕРВЕР — АВТОРИТЕТ режимов. Единственная точка изменения режима
	/// игрока на хосте: обновляет серверный реестр, применяет физические
	/// следствия (полёт/ноклип) к симулируемой копии и рассылает
	/// авторитетный GameModeSet всем клиентам.
	/// </summary>
	private void SetPlayerGameMode(int playerId, GameMode mode)
	{
		if (_multiplayer == null || _ecs == null) return;
		if (!_ecs.PlayerExists(playerId)) return;
		if (GetPlayerGameMode(playerId) == mode) return;
		_playerGameModes[playerId] = mode;

		bool canFly = AllowsFlight(mode);
		if (!canFly)
		{
			// Лишаем полёта немедленно (иначе «зависший» в воздухе игрок на
			// сервере продолжал бы летать против нового режима).
			_ecs.SetPlayerFlying(playerId, false);
		}
		else if (mode == GameMode.Spectator)
		{
			// Наблюдатель обязан летать: без этого упал бы сквозь мир.
			_ecs.SetPlayerFlying(playerId, true);
		}
		_ecs.SetPlayerNoClip(playerId, mode == GameMode.Spectator);
		// Инвентарь подчиняется режиму: SetMode + (при первом креативе)
		// стандартный набор, затем снапшот клиенту.
		SetupPlayerInventory(playerId, mode);

		_multiplayer.SendGameModeSet(playerId, mode);
	}

	// Режим игрока с точки зрения ЭТОЙ машины. На хосте это авторитетное
	// значение; на клиенте — справочная копия для тех же проверок.
	private GameMode GetPlayerGameMode(int playerId)
	{
		if (_multiplayer == null || playerId == _multiplayer.LocalPlayerId) return _gameMode;
		return _playerGameModes.TryGetValue(playerId, out var m) ? m : GameMode.Survival;
	}

	private static bool AllowsFlight(GameMode mode)
		=> mode == GameMode.Creative || mode == GameMode.Spectator;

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
		if (_ecs == null || _world == null) return;
		// Сервер валидирует ломание по СВОЕЙ позиции/прицелу игрока и по
		// СЕРВЕРНОМУ режиму актёра (не по режиму хоста и не по словам клиента).
		CEyePosition eye = _ecs.GetPlayerEyePosition(playerId);
		CMoveInput input = _ecs.GetPlayerInput(playerId);
		CGravity gravity = _ecs.GetPlayerGravity(playerId);
		Vector3 aimDir = CameraSyncSystem.GetOrientation(input, -gravity.Dir).Forward;
		Ray ray = new Ray(eye.Value, aimDir, 6f);
		if (!_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out var _, out var _))
			return;
		Vector3 playerPos = _ecs.GetPlayerPosition(playerId);
		Vector3 blockCenter = new Vector3(hitBlock.X + 0.5f, hitBlock.Y + 0.5f, hitBlock.Z + 0.5f);
		if (Vector3.Distance(playerPos, blockCenter) > 8f)
			return;
		BlockId block = _world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z);
		if (!BlockRegistry.IsBreakable(block))
			return;
		GameMode actorMode = GetPlayerGameMode(playerId);
		if (IsBlockProtectedForPlayer(block, hitBlock.X, hitBlock.Y, hitBlock.Z, actorMode))
			return;
		BlockId brokenBlock = block;
		BlockId material = _world.GetMaterial(hitBlock.X, hitBlock.Y, hitBlock.Z);
		BreakBlockWithTreeFall(hitBlock.X, hitBlock.Y, hitBlock.Z);
		// Креатив не создаёт дропы — как и в одиночной игре.
		if (actorMode == GameMode.Creative)
			return;
		if (_fallingTree == null || _fallingTree.ActiveCount == 0)
		{
			Vector3 center = new Vector3((float)hitBlock.X + 0.5f, (float)hitBlock.Y + 0.5f, (float)hitBlock.Z + 0.5f);
			ServerSpawnItemDrop(brokenBlock, center, 1);
			if (BlockClassifier.IsCoverTarget(brokenBlock) && material != BlockId.Air)
			{
				ServerSpawnItemDrop(material, center, 1);
			}
		}
	}
}
