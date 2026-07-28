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
}
