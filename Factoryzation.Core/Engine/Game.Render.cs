using System.Numerics;
using Arch.Core;
using Arch.Core.Extensions;
using Factoryzation.Core.Ecs;
using Factoryzation.Core.Items;
using Factoryzation.Core.Math;
using Factoryzation.Core.Models;
using Factoryzation.Core.Networking;
using Factoryzation.Core.World;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

namespace Factoryzation.Core.Engine;

public partial class Game
{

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
				_profiler.BeginRender();
				if (_ecs == null || _renderer == null || _world == null)
				{
					_profiler.EndFrame();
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
				bool flag = BlockClassifier.IsFluid(_world.GetBlock(wx, wy, wz));
				bool inLava = _world.GetBlock(wx, wy, wz) == BlockId.Lava;
				float dayFactor = SkyMath.ComputeDayFactor(_sunDir.Y);
				Vector3 vector = SkyMath.ComputeSkyColor(dayFactor);
				Vector3 vector2 = SkyMath.ComputeSunsetColor(dayFactor);
				Vector3 vector3 = SkyMath.ComputeZenithColor(dayFactor);
				Vector3 vector4 = SkyMath.ComputeFogColor(dayFactor);
				float num = 200f;
				float num2 = SkyMath.ComputeAmbient(dayFactor);
				float num3 = SkyMath.ComputeDiffuse(dayFactor);
				if (flag)
				{
					if (inLava)
					{
						vector4 = new Vector3(0.5f, 0.12f, 0.04f);
						num = 60f;
					}
					else
					{
						vector4 = new Vector3(0.15f, 0.35f, 0.6f);
						num = 80f;
					}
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
						Vector3 color = SkyMath.PlayerColor(kv.Key);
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
				if (flag && !inLava)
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
			string[] array = ((_chat.IsOpen && _chat.Input.StartsWith("/")) ? ChatCommands.GetSuggestions(_chat.Input) : Array.Empty<string>());
			int selectedIndex = ((array.Length != 0) ? System.Math.Clamp(_chatSuggestionIndex, 0, array.Length - 1) : 0);
			_renderer.RenderChat(_chat.Messages, _chat.IsOpen, _chat.Input, _totalTime, array, selectedIndex);
			}
			_profiler.EndRenderFrame();
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine("[Game] Render error: " + ex.Message);
		}
	}

}
