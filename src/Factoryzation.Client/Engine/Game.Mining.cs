using System.Numerics;
using Factoryzation.Common.Ecs;
using Factoryzation.Game.Ecs;
using Factoryzation.Common.Items;
using Factoryzation.Common.Math;
using Factoryzation.Client.Models;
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

	private void ProcessMining(float deltaTime)
	{
		if (_mouse == null || !_mouseCaptured || _ecs == null || _world == null)
		{
			return;
		}
		if (_gameMode == GameMode.Spectator)
		{
			_miningTarget = null;
			_miningProgress = 0f;
			return;
		}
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
			if (IsHoldingPortalGun())
			{
				if (leftClicked)
				{
					HandlePortalGunLeftClick();
					_fireCooldown = 0.3f;
				}
				if (rightClicked)
				{
					HandlePortalGunRightClick();
					_fireCooldown = 0.3f;
				}
				return;
			}
			HandleWeaponActions(deltaTime, leftDown, leftClicked, rightDown, rightClicked);
			return;
		}
		CEyePosition playerEyePosition = _ecs.GetPlayerEyePosition();
		CMoveInput playerInput = _ecs.GetPlayerInput();
		CGravity playerGravity = _ecs.GetPlayerGravity();
		Vector3 aimDir = CameraSyncSystem.GetOrientation(playerInput, -playerGravity.Dir).Forward;
		if (leftDown)
		{
			Ray ray = new Ray(playerEyePosition.Value, aimDir, 6f);
			if (_world.Raycast(ray.Origin, ray.Direction, ray.MaxDistance, out var hitBlock, out var _, out var _))
			{
				if (_pendingBlocks.IsPending(new Vector3Int(hitBlock.X, hitBlock.Y, hitBlock.Z), _totalTime))
				{
					_miningTarget = null;
					_miningProgress = 0f;
					return;
				}
				if (!BlockRegistry.IsBreakable(_world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z)))
				{
					_miningTarget = null;
					_miningProgress = 0f;
					return;
				}
				BlockId block = _world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z);
				if (BlockClassifier.IsRoot(block) && _gameMode != GameMode.Creative)
				{
					_miningTarget = null;
					_miningProgress = 0f;
					return;
				}
				if (_gameMode != GameMode.Creative && BlockClassifier.IsTreeWood(block) && HasAdjacentRoots(hitBlock.X, hitBlock.Y, hitBlock.Z))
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
					if (IsRemoteClient())
					{
						_multiplayer.SendAction(new PlayerActionPacket(_multiplayer.LocalPlayerId, PlayerActionType.Break, _selectedSlot));
						_pendingBlocks.Track(new Vector3Int(hitBlock.X, hitBlock.Y, hitBlock.Z), _totalTime);
						// Предсказание: блок сразу в Air, серверное эхо лишь
						// подтвердит (тем же Air) — без «моргания» до посылки.
						ApplyBlockChangeDirect(hitBlock.X, hitBlock.Y, hitBlock.Z, BlockId.Air, 0, false);
					}
					else
					{
						BreakBlockWithTreeFall(hitBlock.X, hitBlock.Y, hitBlock.Z);
					}
					_miningProgress = 0f;
				}
				else
				{
					_miningProgress += deltaTime;
					if (_miningProgress >= 0.25f)
					{
						if (IsRemoteClient())
						{
							_multiplayer.SendAction(new PlayerActionPacket(_multiplayer.LocalPlayerId, PlayerActionType.Break, _selectedSlot));
							_pendingBlocks.Track(new Vector3Int(hitBlock.X, hitBlock.Y, hitBlock.Z), _totalTime);
							ApplyBlockChangeDirect(hitBlock.X, hitBlock.Y, hitBlock.Z, BlockId.Air, 0, false);
						}
						else
						{
							BreakBlockWithTreeFall(hitBlock.X, hitBlock.Y, hitBlock.Z);
						}
						_miningProgress = 0f;
					}
				}
			}
				else
				{
					float miningTime = _world.GetBlockMiningTime(hitBlock.X, hitBlock.Y, hitBlock.Z, _ecs.GetPlayerToolSpeedMultiplier());
					if (miningTime <= 0f)
					{
						miningTime = 0.1f;
					}
					_miningProgress += deltaTime;
					if (_miningProgress >= miningTime)
					{
					if (IsRemoteClient())
					{
						_multiplayer.SendAction(new PlayerActionPacket(_multiplayer.LocalPlayerId, PlayerActionType.Break, _selectedSlot));
						_pendingBlocks.Track(new Vector3Int(hitBlock.X, hitBlock.Y, hitBlock.Z), _totalTime);
						ApplyBlockChangeDirect(hitBlock.X, hitBlock.Y, hitBlock.Z, BlockId.Air, 0, false);
					}
						else
						{
							BlockId brokenBlock = _world.GetBlock(hitBlock.X, hitBlock.Y, hitBlock.Z);
							BlockId material = _world.GetMaterial(hitBlock.X, hitBlock.Y, hitBlock.Z);
							BreakBlockWithTreeFall(hitBlock.X, hitBlock.Y, hitBlock.Z);
							if (_fallingTree == null || _fallingTree.ActiveCount == 0)
							{
								Vector3 center = new Vector3((float)hitBlock.X + 0.5f, (float)hitBlock.Y + 0.5f, (float)hitBlock.Z + 0.5f);
								if (!_isMultiplayer || _isHost)
								{
									ServerSpawnItemDrop(brokenBlock, center, 1);
									if (BlockClassifier.IsCoverTarget(brokenBlock) && material != BlockId.Air)
									{
										ServerSpawnItemDrop(material, center, 1);
									}
								}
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
		if (!rightClicked || _inventory == null)
		{
			return;
		}
		// Установка блоков в мультиплеере НЕ отправляется как «Use»-действие:
		// раньше сервер пытался исполнить её через копию инвентаря клиента,
		// которая у него пуста и всегда survival — установка клиентом вообще
		// не работала. Теперь размещение вычисляется здесь и уходит через
		// RequestBlockChange (предсказание + надёжный запрос), а СЕРВЕР
		// валидирует каждое изменение: дистанция ≤8 м от своей позиции
		// игрока, границы мира, тип блока, заменяемость цели, защита корней.
		// Расход инвентаря — локальный по настоящему инвентарю клиента.
		Ray placeRay = new Ray(playerEyePosition.Value, aimDir, 6f);
		if (!_world.Raycast(placeRay.Origin, placeRay.Direction, placeRay.MaxDistance, out var placeHit, out var placeNormal, out var placePoint))
		{
			return;
		}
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
		BlockId selectedBlock = _inventory.GetBlock(_selectedSlot);
		if (BlockClassifier.IsCoverTarget(hitBlockType))
		{
			IKeyboard? keyboard = _keyboard;
			if (keyboard == null || !keyboard.IsKeyPressed(Key.ShiftLeft))
			{
				if (!_inventory.HasBlock(_selectedSlot))
				{
					return;
				}
				if (!BlockClassifier.IsCoverTarget(selectedBlock))
				{
					if (BlockClassifier.IsCoverMaterial(selectedBlock) && _world.GetMaterial(placeHit.X, placeHit.Y, placeHit.Z) == BlockId.Air)
					{
						RequestBlockChange(placeHit.X, placeHit.Y, placeHit.Z, selectedBlock, 0, true, (sbyte)_selectedSlot);
						_inventory.ConsumeBlock(_selectedSlot); // предсказание
					}
					return;
				}
			}
		}
		int placeX = placeHit.X + placeNormal.X;
		int placeY = placeHit.Y + placeNormal.Y;
		int placeZ = placeHit.Z + placeNormal.Z;
		AABB playerBoundingBox = _ecs.GetPlayerBoundingBox();
		bool wouldIntersectPlayer = false;
		if (selectedBlock != BlockId.Air && _inventory.HasBlock(_selectedSlot))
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
		if (wouldIntersectPlayer || selectedBlock == BlockId.Air || !_inventory.HasBlock(_selectedSlot) || !BlockClassifier.IsReplaceable(_world.GetBlock(placeX, placeY, placeZ)))
		{
			return;
		}
		switch (selectedBlock)
		{
		case BlockId.DoorDown:
		{
			if (!BlockClassifier.IsReplaceable(_world.GetBlock(placeX, placeY + 1, placeZ)))
			{
				return;
			}
			ushort doorVariant;
			if ((float)placeNormal.X > 0.5f)
			{
				doorVariant = 0;
			}
			else if ((float)placeNormal.X < -0.5f)
			{
				doorVariant = 0;
			}
			else if ((float)placeNormal.Z > 0.5f)
			{
				doorVariant = 1;
			}
			else if ((float)placeNormal.Z < -0.5f)
			{
				doorVariant = 1;
			}
			else
			{
				float offsetX = placePoint.X - ((float)placeHit.X + 0.5f);
				float offsetZ = placePoint.Z - ((float)placeHit.Z + 0.5f);
				doorVariant = ((!(MathF.Abs(offsetX) >= MathF.Abs(offsetZ))) ? ((ushort)1) : ((ushort)0));
			}
			RequestBlockChange(placeX, placeY, placeZ, BlockId.DoorDown, doorVariant, false, (sbyte)_selectedSlot);
			RequestBlockChange(placeX, placeY + 1, placeZ, BlockId.DoorUp, doorVariant, false);
			break;
		}
		case BlockId.HorizontalPlate:
		{
			ushort plateVariant;
			if ((float)placeNormal.Y > 0.5f)
			{
				plateVariant = 0;
			}
			else if ((float)placeNormal.Y < -0.5f)
			{
				plateVariant = 1;
			}
			else
			{
				float topOffset = placePoint.Y - (float)placeHit.Y;
				plateVariant = ((topOffset > 0.5f) ? ((ushort)1) : ((ushort)0));
			}
			RequestBlockChange(placeX, placeY, placeZ, selectedBlock, plateVariant, false, (sbyte)_selectedSlot);
			break;
		}
		case BlockId.VerticalPlate:
		{
			ushort plateVariant;
			if ((float)placeNormal.X > 0.5f)
			{
				plateVariant = 0;
			}
			else if ((float)placeNormal.X < -0.5f)
			{
				plateVariant = 1;
			}
			else if ((float)placeNormal.Z > 0.5f)
			{
				plateVariant = 2;
			}
			else if ((float)placeNormal.Z < -0.5f)
			{
				plateVariant = 3;
			}
			else
			{
				float offsetX = placePoint.X - ((float)placeHit.X + 0.5f);
				float offsetZ = placePoint.Z - ((float)placeHit.Z + 0.5f);
				plateVariant = ((!(MathF.Abs(offsetX) >= MathF.Abs(offsetZ))) ? ((ushort)((offsetZ < 0f) ? 2 : 3)) : ((!(offsetX < 0f)) ? ((ushort)1) : ((ushort)0)));
			}
			RequestBlockChange(placeX, placeY, placeZ, selectedBlock, plateVariant, false, (sbyte)_selectedSlot);
			break;
		}
		case BlockId.Crystal:
		{
			// Кристалл крепится к той грани, на которую кликнули: вариант =
			// направление нормали (0:+Y пол, 1:-Y потолок, 2/3:±X, 4/5:±Z).
			ushort crystalVariant;
			if (placeNormal.Y > 0.5f) crystalVariant = 0;
			else if (placeNormal.Y < -0.5f) crystalVariant = 1;
			else if (placeNormal.X > 0.5f) crystalVariant = 2;
			else if (placeNormal.X < -0.5f) crystalVariant = 3;
			else if (placeNormal.Z > 0.5f) crystalVariant = 4;
			else if (placeNormal.Z < -0.5f) crystalVariant = 5;
			else
			{
				// Диагональное попадание — грань по ближайшей оси точки клика.
				float offX = placePoint.X - ((float)placeHit.X + 0.5f);
				float offY = placePoint.Y - (float)placeHit.Y;
				float offZ = placePoint.Z - ((float)placeHit.Z + 0.5f);
				float ax = MathF.Abs(offX), ay = MathF.Abs(offY), az = MathF.Abs(offZ);
				crystalVariant = (ay >= ax && ay >= az) ? (ushort)((offY < 0f) ? 1 : 0)
					: (ax >= az) ? (ushort)((offX < 0f) ? 3 : 2)
					: (ushort)((offZ < 0f) ? 5 : 4);
			}
			RequestBlockChange(placeX, placeY, placeZ, selectedBlock, crystalVariant, false, (sbyte)_selectedSlot);
			break;
		}
		case BlockId.Stair:
		{
			bool stairUpsideDown = StairHelper.DetermineStairUpsideDown(placeNormal, placePoint, placeHit);
			ushort stairDir = StairHelper.DetermineStairDirection(_world, placeX, placeY, placeZ, aimDir, stairUpsideDown);
			ushort stairVariant = (ushort)(stairDir | (stairUpsideDown ? 16 : 0));
			RequestBlockChange(placeX, placeY, placeZ, selectedBlock, stairVariant, false, (sbyte)_selectedSlot);
			break;
		}
		default:
			RequestBlockChange(placeX, placeY, placeZ, selectedBlock, 0, false, (sbyte)_selectedSlot);
			break;
		}
		_inventory.ConsumeBlock(_selectedSlot); // предсказание: сервер подтвердит или откатит снапшотом
	}

	private bool IsRemoteClient()
	{
		return _isMultiplayer && _multiplayer != null && !_isHost;
	}

}
