using System.Numerics;
using Arch.Core;
using Arch.Core.Extensions;
using Factoryzation.Core.Ecs;
using Factoryzation.Core.Items;
using Factoryzation.Core.Math;
using Factoryzation.Core.Networking;
using Factoryzation.Core.World;
using Silk.NET.Input;
using Silk.NET.Maths;

namespace Factoryzation.Core.Engine;

public partial class Game
{

	private void TickRespawn(float deltaTime)
	{
		if (_ecs == null) return;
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
			_multiplayer.SendBlockChange(new BlockChangePacket(_multiplayer.LocalPlayerId, x, y, z, block, variant, isMaterial));
		}
	}

	private void ApplyRemoteBlockChange(BlockChangePacket block)
	{
		if (_world == null) return;
		if (_isHost && block.Block == BlockId.Air && !block.IsMaterial)
		{
			BlockId oldBlock = _world.GetBlock(block.X, block.Y, block.Z);
			BlockId oldMaterial = _world.GetMaterial(block.X, block.Y, block.Z);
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
			Vector3 center = new Vector3((float)block.X + 0.5f, (float)block.Y + 0.5f, (float)block.Z + 0.5f);
			ServerSpawnItemDrop(oldBlock, center, 1);
			if (BlockClassifier.IsCoverTarget(oldBlock) && oldMaterial != BlockId.Air)
			{
				ServerSpawnItemDrop(oldMaterial, center, 1);
			}
			return;
		}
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

	private void RequestBlockChange(int x, int y, int z, BlockId block, ushort variant, bool isMaterial)
	{
		if (_isMultiplayer && _multiplayer != null && !_isHost)
			return;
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

	private bool HasPendingBlockChange(int x, int y, int z)
	{
		return _pendingBlockChanges.Contains(new Vector3Int(x, y, z));
	}

	private void StartMultiplayer(bool host, string ip, int port)
	{
		_multiplayer?.Dispose();
		_isMultiplayer = true;
		_isHost = host;
		_knownPlayers.Clear();
		if (host)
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
				case PlayerActionType.Use:
					ServerProcessUse(action.PlayerId, action.SelectedSlot);
					break;
			}
		}
	}

	private void ServerProcessBreak(int playerId)
	{
		if (_ecs == null || _world == null) return;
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
		if (BlockClassifier.IsRoot(block) && _gameMode != GameMode.Creative)
			return;
		if (_gameMode != GameMode.Creative && BlockClassifier.IsTreeWood(block) && HasAdjacentRoots(hitBlock.X, hitBlock.Y, hitBlock.Z))
			return;
		BlockId brokenBlock = _world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z);
		BlockId material = _world.GetMaterial(hitBlock.X, hitBlock.Y, hitBlock.Z);
		BreakBlockWithTreeFall(hitBlock.X, hitBlock.Y, hitBlock.Z);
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

	private void ServerProcessUse(int playerId, int selectedSlot)
	{
		if (_ecs == null || _world == null) return;
		CEyePosition eye = _ecs.GetPlayerEyePosition(playerId);
		CMoveInput input = _ecs.GetPlayerInput(playerId);
		CGravity gravity = _ecs.GetPlayerGravity(playerId);
		Vector3 aimDir = CameraSyncSystem.GetOrientation(input, -gravity.Dir).Forward;
		Ray ray = new Ray(eye.Value, aimDir, 6f);
		if (!_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var placeHit, out var placeNormal, out var placePoint))
			return;
		Vector3 playerPos = _ecs.GetPlayerPosition(playerId);
		Vector3 blockCenter = new Vector3(placeHit.X + 0.5f, placeHit.Y + 0.5f, placeHit.Z + 0.5f);
		if (Vector3.Distance(playerPos, blockCenter) > 8f)
			return;
		Entity? entity = _ecs.GetPlayerEntity(playerId);
		if (entity == null) return;
		Inventory inventory = entity.Value.Get<CInventory>().Value;
		if (inventory == null) return;
		BlockId hitBlockType = _world.GetBlock(placeHit.X, placeHit.Y, placeHit.Z);
		if (BlockClassifier.IsDoor(hitBlockType))
		{
			ushort variant = _world.GetVariant(placeHit.X, placeHit.Y, placeHit.Z);
			ushort toggledVariant = (ushort)(variant ^ 2);
			RequestBlockChange(placeHit.X, placeHit.Y, placeHit.Z, hitBlockType, toggledVariant, false);
			BlockId otherDoorBlock = ((hitBlockType == BlockId.DoorDown) ? BlockId.DoorUp : BlockId.DoorDown);
			int wy = ((hitBlockType == BlockId.DoorDown) ? (placeHit.Y + 1) : (placeHit.Y - 1));
			BlockId adjacentBlock = _world.GetBlock(placeHit.X, wy, placeHit.Z);
			if (adjacentBlock == otherDoorBlock)
			{
				ushort adjacentVariant = _world.GetVariant(placeHit.X, wy, placeHit.Z);
				ushort toggledAdjacentVariant = (ushort)(adjacentVariant ^ 2);
				RequestBlockChange(placeHit.X, wy, placeHit.Z, otherDoorBlock, toggledAdjacentVariant, false);
			}
			return;
		}
		BlockId selectedBlock = inventory.GetBlock(selectedSlot);
		if (BlockClassifier.IsCoverTarget(hitBlockType))
		{
			if (!input.CrouchHeld)
			{
				if (!inventory.HasBlock(selectedSlot))
					return;
				if (!BlockClassifier.IsCoverTarget(selectedBlock))
				{
					if (BlockClassifier.IsCoverMaterial(selectedBlock) && _world.GetMaterial(placeHit.X, placeHit.Y, placeHit.Z) == BlockId.Air)
					{
						RequestBlockChange(placeHit.X, placeHit.Y, placeHit.Z, selectedBlock, 0, true);
						inventory.ConsumeBlock(selectedSlot);
					}
					return;
				}
			}
		}
		int placeX = placeHit.X + placeNormal.X;
		int placeY = placeHit.Y + placeNormal.Y;
		int placeZ = placeHit.Z + placeNormal.Z;
		bool wouldIntersectPlayer = false;
		if (selectedBlock != BlockId.Air && inventory.HasBlock(selectedSlot))
		{
			BlockHitbox hitbox = BlockRegistry.GetHitbox(selectedBlock);
			ushort variant = 0;
			switch (selectedBlock)
			{
				case BlockId.DoorDown:
				{
					if ((float)placeNormal.X > 0.5f || (float)placeNormal.X < -0.5f)
					{
						variant = 0;
						break;
					}
					if ((float)placeNormal.Z > 0.5f || (float)placeNormal.Z < -0.5f)
					{
						variant = 1;
						break;
					}
					float offsetX = placePoint.X - ((float)placeHit.X + 0.5f);
					float offsetZ = placePoint.Z - ((float)placeHit.Z + 0.5f);
					variant = ((!(MathF.Abs(offsetX) >= MathF.Abs(offsetZ))) ? ((ushort)1) : ((ushort)0));
					break;
				}
				case BlockId.HorizontalPlate:
				{
					if ((float)placeNormal.Y > 0.5f)
					{
						variant = 0;
						break;
					}
					if ((float)placeNormal.Y < -0.5f)
					{
						variant = 1;
						break;
					}
					float topOffset = placePoint.Y - (float)placeHit.Y;
					variant = ((topOffset > 0.5f) ? ((ushort)1) : ((ushort)0));
					break;
				}
				case BlockId.VerticalPlate:
				{
					if ((float)placeNormal.X > 0.5f)
					{
						variant = 0;
						break;
					}
					if ((float)placeNormal.X < -0.5f)
					{
						variant = 1;
						break;
					}
					if ((float)placeNormal.Z > 0.5f)
					{
						variant = 2;
						break;
					}
					if ((float)placeNormal.Z < -0.5f)
					{
						variant = 3;
						break;
					}
					float offsetX = placePoint.X - ((float)placeHit.X + 0.5f);
					float offsetZ = placePoint.Z - ((float)placeHit.Z + 0.5f);
					variant = ((!(MathF.Abs(offsetX) >= MathF.Abs(offsetZ))) ? ((ushort)((offsetZ < 0f) ? 2 : 3)) : ((!(offsetX < 0f)) ? ((ushort)1) : ((ushort)0)));
					break;
				}
				case BlockId.Stair:
				{
					bool stairUpsideDown = StairHelper.DetermineStairUpsideDown(placeNormal, placePoint, placeHit);
					ushort stairDir = StairHelper.DetermineStairDirection(_world, placeX, placeY, placeZ, aimDir, stairUpsideDown);
					variant = (ushort)(stairDir | (stairUpsideDown ? 16 : 0));
					break;
				}
			}
			IReadOnlyList<AABB> subBoxes = hitbox.GetLocalAABBs(variant);
			Vector3 placedCenter = new Vector3(placeX, placeY, placeZ);
			AABB playerBoundingBox = GetPlayerBoundingBoxForPlayer(playerId);
			foreach (AABB subBox in subBoxes)
			{
				AABB other = new AABB(placedCenter + subBox.Min, placedCenter + subBox.Max);
				if (playerBoundingBox.Intersects(other))
				{
					wouldIntersectPlayer = true;
					break;
				}
			}
			if (!wouldIntersectPlayer && selectedBlock == BlockId.DoorDown)
			{
				Vector3 placedCenterUp = new Vector3(placeX, placeY + 1, placeZ);
				IReadOnlyList<AABB> upperSubBoxes = BlockRegistry.GetHitbox(BlockId.DoorUp).GetLocalAABBs(variant);
				foreach (AABB subBox in upperSubBoxes)
				{
					AABB adjacentBlockAabb = new AABB(placedCenterUp + subBox.Min, placedCenterUp + subBox.Max);
					if (playerBoundingBox.Intersects(adjacentBlockAabb))
					{
						wouldIntersectPlayer = true;
						break;
					}
				}
			}
		}
		if (wouldIntersectPlayer || selectedBlock == BlockId.Air || !inventory.HasBlock(selectedSlot) || !BlockClassifier.IsReplaceable(_world.GetBlock(placeX, placeY, placeZ)))
			return;
		switch (selectedBlock)
		{
			case BlockId.DoorDown:
			{
				if (!BlockClassifier.IsReplaceable(_world.GetBlock(placeX, placeY + 1, placeZ)))
					return;
				ushort doorVariant;
				if ((float)placeNormal.X > 0.5f)
					doorVariant = 0;
				else if ((float)placeNormal.X < -0.5f)
					doorVariant = 0;
				else if ((float)placeNormal.Z > 0.5f)
					doorVariant = 1;
				else if ((float)placeNormal.Z < -0.5f)
					doorVariant = 1;
				else
				{
					float offsetX = placePoint.X - ((float)placeHit.X + 0.5f);
					float offsetZ = placePoint.Z - ((float)placeHit.Z + 0.5f);
					doorVariant = ((!(MathF.Abs(offsetX) >= MathF.Abs(offsetZ))) ? ((ushort)1) : ((ushort)0));
				}
				RequestBlockChange(placeX, placeY, placeZ, BlockId.DoorDown, doorVariant, false);
				RequestBlockChange(placeX, placeY + 1, placeZ, BlockId.DoorUp, doorVariant, false);
				break;
			}
			case BlockId.HorizontalPlate:
			{
				ushort plateVariant;
				if ((float)placeNormal.Y > 0.5f)
					plateVariant = 0;
				else if ((float)placeNormal.Y < -0.5f)
					plateVariant = 1;
				else
				{
					float topOffset = placePoint.Y - (float)placeHit.Y;
					plateVariant = ((topOffset > 0.5f) ? ((ushort)1) : ((ushort)0));
				}
				RequestBlockChange(placeX, placeY, placeZ, selectedBlock, plateVariant, false);
				break;
			}
			case BlockId.VerticalPlate:
			{
				ushort plateVariant;
				if ((float)placeNormal.X > 0.5f)
					plateVariant = 0;
				else if ((float)placeNormal.X < -0.5f)
					plateVariant = 1;
				else if ((float)placeNormal.Z > 0.5f)
					plateVariant = 2;
				else if ((float)placeNormal.Z < -0.5f)
					plateVariant = 3;
				else
				{
					float offsetX = placePoint.X - ((float)placeHit.X + 0.5f);
					float offsetZ = placePoint.Z - ((float)placeHit.Z + 0.5f);
					plateVariant = ((!(MathF.Abs(offsetX) >= MathF.Abs(offsetZ))) ? ((ushort)((offsetZ < 0f) ? 2 : 3)) : ((!(offsetX < 0f)) ? ((ushort)1) : ((ushort)0)));
				}
				RequestBlockChange(placeX, placeY, placeZ, selectedBlock, plateVariant, false);
				break;
			}
			case BlockId.Stair:
			{
				bool stairUpsideDown = StairHelper.DetermineStairUpsideDown(placeNormal, placePoint, placeHit);
				ushort stairDir = StairHelper.DetermineStairDirection(_world, placeX, placeY, placeZ, aimDir, stairUpsideDown);
				ushort stairVariant = (ushort)(stairDir | (stairUpsideDown ? 16 : 0));
				RequestBlockChange(placeX, placeY, placeZ, selectedBlock, stairVariant, false);
				break;
			}
			default:
				RequestBlockChange(placeX, placeY, placeZ, selectedBlock, 0, false);
				break;
		}
		inventory.ConsumeBlock(selectedSlot);
	}

	private AABB GetPlayerBoundingBoxForPlayer(int playerId)
	{
		if (_ecs == null) return new AABB(Vector3.Zero, Vector3.Zero);
		Entity? entity = _ecs.GetPlayerEntity(playerId);
		if (entity == null) return new AABB(Vector3.Zero, Vector3.Zero);
		var pos = entity.Value.Get<CPosition>();
		var moveInput = entity.Value.Get<CMoveInput>();
		var scale = entity.Value.Get<CPlayerScale>();
		var gravity = entity.Value.Get<CGravity>();
		float s = scale.Value;
		float height = (moveInput.CrouchHeld ? CollisionSystem.CrouchHeight : CollisionSystem.DefaultHeight) * s;
		float width = CollisionSystem.DefaultWidth * s;
		return CollisionSystem.GetBoundingBox(pos.Value, width, height, gravity.Dir);
	}
}
