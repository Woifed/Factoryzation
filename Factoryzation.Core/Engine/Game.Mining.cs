using System.Numerics;
using Factoryzation.Core.Ecs;
using Factoryzation.Core.Items;
using Factoryzation.Core.Math;
using Factoryzation.Core.Models;
using Factoryzation.Core.World;
using Silk.NET.Input;
using Silk.NET.Maths;

namespace Factoryzation.Core.Engine;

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
				bool flag7 = StairHelper.DetermineStairUpsideDown(hitNormal2, hitPoint2, hitBlock2);
				ushort num5 = StairHelper.DetermineStairDirection(_world, num2, num3, num4, playerInput.Yaw, flag7);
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
			bool flag8 = StairHelper.DetermineStairUpsideDown(hitNormal2, hitPoint2, hitBlock2);
			ushort num9 = StairHelper.DetermineStairDirection(_world, num2, num3, num4, playerInput.Yaw, flag8);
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

}
