using System;
using System.Numerics;
using Arch.Core;
using Arch.Core.Extensions;
using Factoryzation.Common.Ecs;
using Factoryzation.Game.Ecs;
using Factoryzation.Common.Items;
using Factoryzation.Common.Math;
using Factoryzation.Common.Networking;
using Factoryzation.Common.World;
using Factoryzation.Client.Models;
using Factoryzation.Game.World;

namespace Factoryzation.Client;

using Factoryzation.Common;

public partial class Game
{
	private Vector3? _portalBlue;
	private Vector3? _portalOrange;
	private Vector3 _portalBlueNormal;
	private Vector3 _portalOrangeNormal;
	private float _portalCooldownTimer;
	private const float PortalCooldown = 0.3f;
	private const float PortalWidth = 1.0f;
	private const float PortalHeight = 2.0f;
	private const float PortalThickness = 0.3f;

	private PortalRenderer? _portalRenderer;

	private static readonly Vector4 PortalBlueColor = new(0.2f, 0.5f, 1.0f, 0.85f);
	private static readonly Vector4 PortalOrangeColor = new(1.0f, 0.5f, 0.1f, 0.85f);

	private void HandlePortalGunLeftClick()
	{
		ShootPortal(isBlue: true);
	}

	private void HandlePortalGunRightClick()
	{
		ShootPortal(isBlue: false);
	}

	private void ShootPortal(bool isBlue)
	{
		if (_ecs == null || _world == null) return;
		CEyePosition eye = _ecs.GetPlayerEyePosition();
		CMoveInput input = _ecs.GetPlayerInput();
		CGravity grav = _ecs.GetPlayerGravity();
		Vector3 forward = CameraSyncSystem.GetOrientation(input, -grav.Dir).Forward;
		Ray ray = new Ray(eye.Value, forward, 64f);
		if (!_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out var hitNormal, out var hitPoint))
			return;
		Vector3 normal = new Vector3(hitNormal.X, hitNormal.Y, hitNormal.Z);
		Vector3 portalPos = hitPoint + normal * 0.01f;

		CEyePosition eyePos = _ecs.GetPlayerEyePosition();
		Vector3 tracerStart = eyePos.Value + forward * 0.6f;
		_tracerRenderer?.Spawn(tracerStart, hitPoint, isBlue ? PortalBlueColor : PortalOrangeColor, 0.15f);

		if (isBlue)
		{
			_portalBlue = portalPos;
			_portalBlueNormal = normal;
		}
		else
		{
			_portalOrange = portalPos;
			_portalOrangeNormal = normal;
		}
		SyncPortalsToRenderer();
	}

	private void SyncPortalsToRenderer()
	{
		if (_portalRenderer == null) return;
		_portalRenderer.ClearAll();
		if (_portalBlue.HasValue)
			_portalRenderer.SetPortal(0, _portalBlue.Value, _portalBlueNormal, PortalBlueColor);
		if (_portalOrange.HasValue)
			_portalRenderer.SetPortal(1, _portalOrange.Value, _portalOrangeNormal, PortalOrangeColor);
	}

	private void CheckPortalWalkthrough()
	{
		if (_ecs == null || _portalCooldownTimer > 0f) return;
		if (!_portalBlue.HasValue || !_portalOrange.HasValue) return;
		int localId = _isMultiplayer && _multiplayer != null ? _multiplayer.LocalPlayerId : 0;
		Vector3 velocity = _ecs.GetPlayerVelocity(localId);
		Vector3 gravityDir = _ecs.GetPlayerGravity().Dir;
		AABB playerBox = _ecs.GetPlayerBoundingBox();
		AABB blueBox = GetPortalAABB(_portalBlue.Value, _portalBlueNormal);
		AABB orangeBox = GetPortalAABB(_portalOrange.Value, _portalOrangeNormal);
		if (playerBox.Intersects(blueBox) && (Vector3.Dot(velocity, _portalBlueNormal) < 0f || Vector3.Dot(gravityDir, _portalBlueNormal) < 0f))
		{
			TeleportToPortal(_portalOrange.Value, _portalOrangeNormal, _portalBlue.Value, _portalBlueNormal);
			_portalCooldownTimer = PortalCooldown;
		}
		else if (playerBox.Intersects(orangeBox) && (Vector3.Dot(velocity, _portalOrangeNormal) < 0f || Vector3.Dot(gravityDir, _portalOrangeNormal) < 0f))
		{
			TeleportToPortal(_portalBlue.Value, _portalBlueNormal, _portalOrange.Value, _portalOrangeNormal);
			_portalCooldownTimer = PortalCooldown;
		}
	}

	private void TeleportToPortal(Vector3 destination, Vector3 destNormal, Vector3 sourcePortalPos, Vector3 sourceNormal)
	{
		if (_ecs == null) return;
		int localId = _isMultiplayer && _multiplayer != null ? _multiplayer.LocalPlayerId : 0;
		Vector3 currentPos = _ecs.GetPlayerPosition();
		Vector3 velocity = _ecs.GetPlayerVelocity(localId);
		float eyeHeight = CameraSyncSystem.EyeHeight;
		Vector3 eyePos = currentPos + Vector3.UnitY * eyeHeight;
		Vector3 toSource = eyePos - sourcePortalPos;
		float distFromSource = Vector3.Dot(toSource, sourceNormal);
		float minExitDist = PortalThickness / 2f + 0.2f;
		float exitDist = MathF.Max(distFromSource, minExitDist);
		Vector3 exitDir = destNormal * exitDist;
		Vector3 newEyePos = destination + exitDir;
		Vector3 newFeetPos = newEyePos - Vector3.UnitY * eyeHeight;
		_ecs.SetPlayerPosition(localId, newFeetPos);
		float exitSpeed = velocity.Length();
		_ecs.SetPlayerVelocity(localId, destNormal * exitSpeed);
		float yawRad = _yaw * MathHelper.Deg2Rad;
		float pitchRad = _pitch * MathHelper.Deg2Rad;
		Vector3 forward = CameraSyncSystem.OrientationForwardFromYawPitch(yawRad, pitchRad, Vector3.UnitY);
		Vector3 newForward = ReflectVelocity(forward, sourceNormal, destNormal);
		var (newYaw, newPitch) = CameraSyncSystem.YawPitchFromDirection(newForward, Vector3.UnitY);
		_yaw = newYaw;
		_pitch = newPitch;
		if (_isMultiplayer && _multiplayer != null && !_isHost)
		{
			_multiplayer.SendPortalTeleport(new PortalTeleportPacket(localId, newFeetPos, destNormal * exitSpeed));
		}
	}

	private static Vector3 ReflectVelocity(Vector3 velocity, Vector3 srcNormal, Vector3 destNormal)
	{
		float srcDot = Vector3.Dot(velocity, srcNormal);
		Vector3 srcComponent = srcNormal * srcDot;
		Vector3 srcTangent = velocity - srcComponent;
		return srcTangent + destNormal * (-srcDot);
	}

	private static AABB GetPortalAABB(Vector3 center, Vector3 normal)
	{
		float hw = PortalWidth / 2f;
		float hh = PortalHeight / 2f;
		float ht = PortalThickness / 2f;
		Vector3 absN = new Vector3(MathF.Abs(normal.X), MathF.Abs(normal.Y), MathF.Abs(normal.Z));
		Vector3 min, max;
		if (absN.Y > 0.5f)
		{
			min = new Vector3(center.X - hw, center.Y - ht, center.Z - hw);
			max = new Vector3(center.X + hw, center.Y + ht, center.Z + hw);
		}
		else if (absN.X > 0.5f)
		{
			min = new Vector3(center.X - ht, center.Y - hh, center.Z - hw);
			max = new Vector3(center.X + ht, center.Y + hh, center.Z + hw);
		}
		else
		{
			min = new Vector3(center.X - hw, center.Y - hh, center.Z - ht);
			max = new Vector3(center.X + hw, center.Y + hh, center.Z + ht);
		}
		return new AABB(min, max);
	}

	private void UpdatePortalCooldown(float deltaTime)
	{
		if (_portalCooldownTimer > 0f)
			_portalCooldownTimer -= deltaTime;
		_portalRenderer?.Update(deltaTime);
	}

	private void ProcessPortalTeleports()
	{
		if (_multiplayer == null || _ecs == null) return;
		while (_multiplayer.TryDequeuePortalTeleport(out var teleport))
		{
			if (_isHost)
			{
				int localId = _multiplayer.LocalPlayerId;
				if (teleport.PlayerId == localId) continue;
				if (!_ecs.PlayerExists(teleport.PlayerId)) continue;
				if (_ecs.IsPlayerDead(teleport.PlayerId)) continue;
				_ecs.SetPlayerPosition(teleport.PlayerId, teleport.Destination);
				_ecs.SetPlayerVelocity(teleport.PlayerId, teleport.Velocity);
			}
			else
			{
				if (teleport.PlayerId == (_multiplayer?.LocalPlayerId ?? -1))
				{
					_ecs.SetPlayerPosition(teleport.PlayerId, teleport.Destination);
					_ecs.SetPlayerVelocity(teleport.PlayerId, teleport.Velocity);
				}
			}
		}
	}
}
