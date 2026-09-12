using System.Numerics;
using Arch.Core;
using Factoryzation.Common.Ecs;
using Factoryzation.Game.Ecs;
using Factoryzation.Common.Items;
using Factoryzation.Common.Math;
using Factoryzation.Client.Models;
using Factoryzation.Common.Networking;
using Factoryzation.Server.Networking;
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

	private bool IsHoldingWeapon()
	{
		if (_inventory == null || !_inventory.IsItem(_selectedSlot))
		{
			return false;
		}
		ItemId heldItem = _inventory.GetItem(_selectedSlot);
		ItemCategory category = ItemRegistry.Get(heldItem).Category;
		return category == ItemCategory.Weapon || category == ItemCategory.Gun;
	}

	private bool IsHoldingPortalGun()
	{
		if (_inventory == null || !_inventory.IsItem(_selectedSlot))
			return false;
		return _inventory.GetItem(_selectedSlot) == ItemId.PortalGun;
	}

    private float GetHeldWeaponAttackSpeed()
    {
        if (_inventory == null || !_inventory.IsItem(_selectedSlot))
        {
            return 4f;
        }
        return ItemRegistry.Get(_inventory.GetItem(_selectedSlot)).AttackSpeed;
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
		int magazineSize = ((heldWeaponId != ItemId.None) ? ItemRegistry.GetMagazineSize(heldWeaponId) : 0);
		int ammoCount = ((heldWeaponId != ItemId.None) ? GetAmmo(heldWeaponId) : 0);
		_fireCooldown -= deltaTime;
		if (leftDown && !_isReloading)
		{
			if (magazineSize > 0 && ammoCount <= 0)
			{
				StartReload();
			}
			else if (magazineSize > 0 && _fireCooldown <= 0f && ammoCount > 0)
			{
				FireWeapon(heldWeaponId);
			}
			else if (magazineSize == 0 && _fireCooldown <= 0f)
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
        Vector3 forward = effectiveOrientation.Forward;
        Vector3 right = effectiveOrientation.Right;
        Vector3 up = effectiveOrientation.Up;
        Vector3 start = playerEyePosition.Value + forward * 0.6f + right * 0.22f - up * 0.18f;
        Ray ray = new Ray(playerEyePosition.Value, forward, 1000f);
        Vector3 end;

        // Client-side block raycast is only used for the local visual tracer and
        // bullet holes. Player hit detection is done authoritatively on the host.
        if (_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out var hitNormal, out var hitPoint))
        {
            end = hitPoint;
            BlockId block = _world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z);
            if (block != BlockId.Air && !BlockClassifier.IsFluid(block) && block != BlockId.Glass)
            {
                BulletHoles.Add(normal: new Vector3(hitNormal.X, hitNormal.Y, hitNormal.Z), position: hitPoint);
            }
        }
        else
        {
            end = playerEyePosition.Value + forward * 1000f;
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
		int shotIndex = _recoilShots;
		float kickScale = (CameraSyncSystem.AimActive ? (RecoilAimKick / RecoilKick) : 1f) * sprayFactor * sprayPattern.RecoilScale;
		Vector2 sprayOffset = sprayPattern.GetShotOffset(shotIndex, _sprayRng);
		_recoilPitch = sprayOffset.Y * kickScale;
		_recoilYaw = sprayOffset.X * kickScale;
		_recoilShots++;
		_recoilHold = RecoilHoldTime;
		_timeSinceLastShot = 0f;
	}

	private SprayPattern GetSprayPattern(ItemId id)
	{
		if (_sprayPatterns != null && _sprayPatterns.Weapons.TryGetValue(id.ToString(), out var pattern))
		{
			return pattern;
		}
		return SprayPattern.Default;
	}

	private int GetAmmo(ItemId id)
	{
		if (!_magAmmo.TryGetValue(id, out var ammo))
		{
			ammo = ItemRegistry.GetMagazineSize(id);
			_magAmmo[id] = ammo;
		}
		return ammo;
	}

	private void SetAmmo(ItemId id, int ammo)
	{
		_magAmmo[id] = ammo;
	}

	private ItemId GetHeldWeaponId()
	{
		if (_inventory == null || !_inventory.IsItem(_selectedSlot))
		{
			return ItemId.None;
		}
		ItemId heldItem = _inventory.GetItem(_selectedSlot);
		ItemCategory category = ItemRegistry.Get(heldItem).Category;
		return (category == ItemCategory.Weapon || category == ItemCategory.Gun) ? heldItem : ItemId.None;
	}

	private (Vector3 Forward, Vector3 Right, Vector3 Up) GetEffectiveOrientation()
	{
		float yaw = _yaw + _recoilYaw;
		float pitch = _pitch + _recoilPitch;
		return CameraSyncSystem.GetOrientation(new CMoveInput
		{
			Yaw = yaw,
			Pitch = pitch
		}, -_ecs.GetPlayerGravity().Dir);
	}

	private void BreakBlockWithTreeFall(int x, int y, int z)
	{
		BlockId block = _world.GetBlock(x, y, z);
		if (IsRemoteClient())
		{
			// Клиент: предсказание. Блок (и вторая половина двери) уходит в Air
			// немедленно; серверное эхо потом лишь подтвердит тем же Air
			// (ApplyRemoteBlockChange идемпотентен). Falling tree / дроп —
			// только на хосте, клиент ничего сам не спавнит.
			RequestBlockChange(x, y, z, BlockId.Air, 0, false);
			if (BlockClassifier.IsDoor(block))
			{
				BlockId blockId = ((block == BlockId.DoorDown) ? BlockId.DoorUp : BlockId.DoorDown);
				int wy = ((block == BlockId.DoorDown) ? (y + 1) : (y - 1));
				if (_world.GetBlock(x, wy, z) == blockId)
				{
					RequestBlockChange(x, wy, z, BlockId.Air, 0, false);
				}
			}
			return;
		}
		if (BlockClassifier.IsDoor(block))
		{
			RequestBlockChange(x, y, z, BlockId.Air, 0, false);
			BlockId blockId = ((block == BlockId.DoorDown) ? BlockId.DoorUp : BlockId.DoorDown);
			int wy = ((block == BlockId.DoorDown) ? (y + 1) : (y - 1));
			if (_world.GetBlock(x, wy, z) == blockId)
			{
				RequestBlockChange(x, wy, z, BlockId.Air, 0, false);
			}
		}
		else if (BlockClassifier.IsRoot(block))
		{
			RequestBlockChange(x, y, z, BlockId.Air, 0, false);
		}
		else if (!BlockClassifier.IsTreeWood(block) || !HasAdjacentRoots(x, y, z))
		{
			if (BlockClassifier.IsTreeWood(block))
			{
				_fallingTree.TriggerTreeFall(x, y, z, _world);
			}
			else
			{
				RequestBlockChange(x, y, z, BlockId.Air, 0, false);
			}
		}
	}

	private void HandleDropKey()
	{
		if (_inventory == null || _ecs == null)
		{
			return;
		}
		bool dropAll = _keyboard != null && (_keyboard.IsKeyPressed(Key.ControlLeft) || _keyboard.IsKeyPressed(Key.ControlRight));
		if (_inventoryOpen)
		{
			if (TryGetInventorySlotAt(_lastMousePos.X, _lastMousePos.Y, _window.Size.X, _window.Size.Y, out Storage storage, out int slot) && storage != null && storage.HasContent(slot))
			{
				int slotCount = storage.GetCount(slot);
				int dropCount = ((!dropAll) ? 1 : slotCount);
				(BlockId, ItemId, int) removed = storage.RemoveFromSlot(slot, dropCount);
				DropToWorld(removed.Item1, removed.Item2, removed.Item3);
			}
			else
			{
				int dropCount = ((!dropAll) ? 1 : _inventory.HeldCount);
				var (block, item, itemCount) = _inventory.TakeFromHeld(dropCount);
				DropToWorld(block, item, itemCount);
			}
		}
		else
		{
			int selectedSlot = _selectedSlot;
			if (_inventory.HasContent(selectedSlot))
			{
				int slotCount = _inventory.GetCount(selectedSlot);
				int dropCount = ((!dropAll) ? 1 : slotCount);
				(BlockId, ItemId, int) removed = _inventory.Grid.RemoveFromSlot(selectedSlot, dropCount);
				DropToWorld(removed.Item1, removed.Item2, removed.Item3);
			}
		}
	}

	private void DropToWorld(BlockId block, ItemId item, int count)
	{
		if (count <= 0 || _ecs == null || (block == BlockId.Air && item == ItemId.None))
		{
			return;
		}
		Vector3 eyePos = _ecs.GetPlayerEyePosition().Value;
		Vector3 playerForward = GetPlayerForward();
		Vector3 position = eyePos + playerForward * 0.8f;
		float x = playerForward.X * 2.5f + (float)(Random.Shared.NextDouble() - 0.5) * 1.5f;
		float z = playerForward.Z * 2.5f + (float)(Random.Shared.NextDouble() - 0.5) * 1.5f;
		float y = 3.5f;
		Vector3 velocity = new Vector3(x, y, z);
		if (_isMultiplayer && _multiplayer != null && !_isHost)
		{
			// Клиент: ПРЕДСКАЗАНИЕ (спавн без сетевого id) + заявка серверу.
			// Сервер проверит авторитетный инвентарь, спишет предметы и
			// разошлёт эхо спавна с настоящим id — по нему мы «усыновим»
			// это существо. Отказ (дюп-попытка) — эха не будет, призрак
			// вычистится через PurgeExpiredPendingDrops.
			Entity predicted = SpawnNetworkedItem(position, block, item, count, velocity, -1);
			_pendingOwnDrops.Add((position, block, item, count, predicted, _totalTime));
			_multiplayer.SendItemDrop(new ItemDropPacket(position, block, item, count, velocity));
			return;
		}
		int netId = 0;
		if (_isMultiplayer && _multiplayer != null && _isHost)
		{
			// Хост: его дроп уже авторитетен — списывать нечего (его
			// локальный инвентарь и есть серверная копия), выдаём id
			// и рассылаем клиентам.
			netId = _multiplayer.NextNetItemId();
			SpawnNetworkedItem(position, block, item, count, velocity, netId);
			_multiplayer.SendItemDrop(new ItemDropPacket(position, block, item, count, velocity, netId));
			return;
		}
		SpawnNetworkedItem(position, block, item, count, velocity, netId);
	}

	private Vector3 GetPlayerForward()
	{
		if (_ecs == null)
		{
			return new Vector3(0f, 0f, -1f);
		}
		CMoveInput playerInput = _ecs.GetPlayerInput();
		Vector3 forward = CameraSyncSystem.GetOrientation(playerInput, -_ecs.GetPlayerGravity().Dir).Forward;
		return Vector3.Normalize(forward);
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
		Vector3 forward = CameraSyncSystem.GetOrientation(playerInput, -_ecs.GetPlayerGravity().Dir).Forward;
		Ray ray = new Ray(playerEyePosition.Value, forward, 6f);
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
				ItemId heldItem = _inventory.GetItem(_selectedSlot);
				_weaponRenderer.SetCurrentWeapon(heldItem);
			}
			else
			{
				_weaponRenderer.SetCurrentWeapon(ItemId.None);
			}
			_weaponRenderer.SetCameraRotation(_yaw + _recoilYaw, _pitch + _recoilPitch);
			_weaponRenderer.Update(deltaTime);
		}
	}
}
