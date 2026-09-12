using System.Numerics;
using Arch.Core;
using Arch.Core.Extensions;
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
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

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
		if (_gameState != GameState.Playing && _gameState != GameState.Paused && _gameState != GameState.Settings)
		{
				_gl.Clear(ClearBufferMask.DepthBufferBit | ClearBufferMask.ColorBufferBit);
				_menu?.Render(_totalTime);
			}
			else
			{
			_profiler.BeginRender();
			_gpuProfiler?.BeginFrame();
			if (_ecs == null || _renderer == null || _world == null)
			{
				_profiler.EndFrame();
				return;
			}
		_gpuProfiler?.Begin("Gpu.PrePass");
		// Временной лимит вместо лимита по количеству: BufferData на 128 мешей
		// может занять 2–10 мс (см. profiler.log), что даёт резкие спайки.
		// Останавливаемся после первого меша, когда бюджет исчерпан — так хотя бы
		// один новый меш появляется каждый кадр, но мы не съедаем frame-time.
		const double MeshUploadBudgetMs = 3.0;
		int meshUploadLimit = MaxMeshUploadsPerFrameCap;
		if (_world.ConsumeMeshesUpdated() && _world.ConsumeUpdatedMeshes(_meshUpdateBuffer, meshUploadLimit))
		{
			var uploadSw = System.Diagnostics.Stopwatch.StartNew();
			int uploadedCount = 0;
			foreach (var (coord, mesh) in _meshUpdateBuffer)
			{
				if (uploadedCount > 0 && uploadSw.Elapsed.TotalMilliseconds > MeshUploadBudgetMs)
					break;
				if (mesh.IsValid)
				{
					_renderer.UploadChunkMesh(coord, mesh);
				}
				else
				{
					_renderer.DestroyChunkBuffer(coord);
				}
				if (_blockModelRenderer != null)
				{
					var chunk = _world.GetChunk(coord);
					if (chunk != null) _blockModelRenderer.ScanChunk(chunk);
				}
				uploadedCount++;
			}
			// Возвращаем не загруженные меши обратно в начало очереди, чтобы обработать их на следующем кадре.
			for (int i = _meshUpdateBuffer.Count - 1; i >= uploadedCount; i--)
			{
				_world.RequeueMeshUpload(_meshUpdateBuffer[i]);
			}
			_profiler.MarkRender($"Render.UploadMeshes(x{uploadedCount}, backlog {_world.PendingUploadCount}, {uploadSw.Elapsed.TotalMilliseconds:F1}ms)");

		CEyePosition grassEyePos = _ecs.GetPlayerEyePosition();
		int grassPX = (int)MathF.Floor(grassEyePos.Value.X);
		int grassPZ = (int)MathF.Floor(grassEyePos.Value.Z);
		_renderer.RebuildGrass((wx2, wy2, wz2) => _world.GetBlock(wx2, wy2, wz2), _totalTime, grassPX, grassPZ, grassEyePos.Value);
		_profiler.MarkRender("Render.Grass");
		}
			else
			{
				_profiler.MarkRender($"Render.NoMeshUpload(pending {_world.PendingMeshCount})");
			}
			_gpuProfiler?.End();
				CCameraMatrices playerMatrices = _ecs.GetPlayerMatrices();
				CEyePosition playerEyePosition = _ecs.GetPlayerEyePosition();
				int wx = (int)MathF.Floor(playerEyePosition.Value.X);
				int wy = (int)MathF.Floor(playerEyePosition.Value.Y);
				int wz = (int)MathF.Floor(playerEyePosition.Value.Z);
			bool inFluid = BlockClassifier.IsFluid(_world.GetBlock(wx, wy, wz));
			bool inLava = _world.GetBlock(wx, wy, wz) == BlockId.Lava;
			float dayFactor = SkyMath.ComputeDayFactor(_sunDir.Y);
			Vector3 skyColor = SkyMath.ComputeSkyColor(dayFactor);
			Vector3 sunsetColor = SkyMath.ComputeSunsetColor(dayFactor);
			Vector3 zenithColor = SkyMath.ComputeZenithColor(dayFactor);
			Vector3 atmosphereColor = SkyMath.ComputeAtmosphereColor(dayFactor);
			float atmosphereDistance = 200f;
			float ambient = SkyMath.ComputeAmbient(dayFactor);
			float diffuse = SkyMath.ComputeDiffuse(dayFactor);
			if (inFluid)
			{
				if (inLava)
				{
					atmosphereColor = new Vector3(0.5f, 0.12f, 0.04f);
					atmosphereDistance = 60f;
				}
				else
				{
					atmosphereColor = new Vector3(0.15f, 0.35f, 0.6f);
					atmosphereDistance = 80f;
				}
			}
			if (_weather != WeatherType.Clear)
			{
				bool isStorm = _weather == WeatherType.Thunder || _weather == WeatherType.SuperRain;
				Vector3 overcastColor = new Vector3(0.42f, 0.46f, 0.5f);
				float amount = (isStorm ? 0.85f : 0.7f);
				skyColor = Vector3.Lerp(skyColor, overcastColor, amount);
				atmosphereColor = Vector3.Lerp(atmosphereColor, overcastColor, amount);
				sunsetColor = Vector3.Lerp(sunsetColor, overcastColor, amount);
				zenithColor = Vector3.Lerp(zenithColor, overcastColor, amount);
				ambient *= (isStorm ? 0.55f : 0.7f);
				diffuse *= (isStorm ? 0.55f : 0.7f);
				atmosphereDistance = ((_weather != WeatherType.SuperRain) ? (atmosphereDistance * (isStorm ? 0.5f : 0.6f)) : (atmosphereDistance * 0.85f));
				if (_lightningFlash > 0f)
				{
					Vector3 lightningColor = new Vector3(_lightningFlash);
					skyColor = Vector3.Lerp(skyColor, lightningColor, _lightningFlash);
					atmosphereColor = Vector3.Lerp(atmosphereColor, lightningColor, _lightningFlash * 0.8f);
					zenithColor = Vector3.Lerp(zenithColor, lightningColor, _lightningFlash);
					ambient += _lightningFlash * 0.6f;
					diffuse += _lightningFlash * 0.6f;
				}
			}

			// Fog: denser during rain/storm, zero in clear weather
			float fogDensity = 0f;
			Vector3 fogColor = atmosphereColor;
			float fogStart = 20f;
			if (_weather == WeatherType.Rain)
			{
				fogDensity = 0.012f;
				fogColor = new Vector3(0.55f, 0.58f, 0.62f);
			}
			else if (_weather == WeatherType.Thunder)
			{
				fogDensity = 0.022f;
				fogColor = new Vector3(0.38f, 0.40f, 0.44f);
			}
			else if (_weather == WeatherType.SuperRain)
			{
				fogDensity = 0.03f;
				fogColor = new Vector3(0.48f, 0.50f, 0.54f);
			}
			if (inFluid)
			{
				fogDensity = 0f;
			}
			_renderer.SetClearColor(skyColor.X, skyColor.Y, skyColor.Z);
			float superRainTarget = ((_weather == WeatherType.SuperRain) ? 1f : 0f);
			_superRainBlur += (superRainTarget - _superRainBlur) * (1f - MathF.Exp((0f - (float)dt) * 2f));

			if (_ecs != null)
			{
				Vector3 localPos = _ecs.GetPlayerPosition();
				Vector3 localVel = _ecs.GetPlayerEntity().Get<CVelocity>().Value;
				var localInput = _ecs.GetPlayerEntity().Get<CMoveInput>();
				var localScale = _ecs.GetPlayerEntity().Get<CPlayerScale>();
				var localPhys = _ecs.GetPlayerEntity().Get<CPhysics>();
				float ls = localScale.Value;
				float localH = (localInput.CrouchHeld ? CollisionSystem.CrouchHeight : CollisionSystem.DefaultHeight) * ls;
				float localW = CollisionSystem.DefaultWidth * ls;

				int trailCount = 1;
				if (_isMultiplayer)
				{
					int localId = _multiplayer?.LocalPlayerId ?? 0;
					foreach (var kv in _ecs.Players)
					{
						if (kv.Key == localId) continue;
						if (_ecs.IsPlayerDead(kv.Key)) continue;
						trailCount++;
					}
				}

				Span<EntityTrailEntry> trailEntries = stackalloc EntityTrailEntry[trailCount];
				trailEntries[0] = new EntityTrailEntry(localPos, localVel, localW, localH, localPhys.IsGrounded);
				int trailIdx = 1;

				if (_isMultiplayer)
				{
					int localId = _multiplayer?.LocalPlayerId ?? 0;
					foreach (var kv in _ecs.Players)
					{
						if (kv.Key == localId) continue;
						if (_ecs.IsPlayerDead(kv.Key)) continue;
						Vector3 pPos = kv.Value.Get<CPosition>().Value;
						Vector3 pVel = kv.Value.Get<CVelocity>().Value;
						var pInput = kv.Value.Get<CMoveInput>();
						var pScale = kv.Value.Get<CPlayerScale>();
						var pPhys = kv.Value.Get<CPhysics>();
						float ps = pScale.Value;
						float pH = (pInput.CrouchHeld ? CollisionSystem.CrouchHeight : CollisionSystem.DefaultHeight) * ps;
						float pW = CollisionSystem.DefaultWidth * ps;
						trailEntries[trailIdx++] = new EntityTrailEntry(pPos, pVel, pW, pH, pPhys.IsGrounded);
					}
				}

				_renderer.UpdateGrassTrail(trailEntries, localPos, (float)dt);
			}

			Vector3 renderPlayerPos = _ecs != null ? _ecs.GetPlayerPosition() : Vector3.Zero;
			// Lantern lights are static: the (cached) light list is only re-queried
			// when lanterns are placed/broken or the player moved enough to change
			// which of the nearest lights are selected.
			if (_blockModelRenderer != null)
			{
				float moveDx = playerEyePosition.Value.X - _lastLightQueryPos.X;
				float moveDy = playerEyePosition.Value.Y - _lastLightQueryPos.Y;
				float moveDz = playerEyePosition.Value.Z - _lastLightQueryPos.Z;
				if (_blockModelRenderer.LightsVersion != _lastLightsVersion
					|| moveDx * moveDx + moveDy * moveDy + moveDz * moveDz > 9f)
				{
					_lastLightsVersion = _blockModelRenderer.LightsVersion;
					_lastLightQueryPos = playerEyePosition.Value;
					_lanternLightCount = _blockModelRenderer.GetLanternLights(playerEyePosition.Value, 48f, _lanternLightPositions, _lanternLightRadii, _lanternLightColors);
					_renderer.SetPointLights(_lanternLightPositions.AsSpan(0, _lanternLightCount), _lanternLightRadii.AsSpan(0, _lanternLightCount), _lanternLightColors.AsSpan(0, _lanternLightCount));
				}
			}
			_gpuProfiler?.Begin("Gpu.World");
			_renderer.Render(playerMatrices.View, playerMatrices.Projection, _sunDir, atmosphereColor, atmosphereDistance, _totalTime, ambient, diffuse, skyColor, sunsetColor, zenithColor, _weather != WeatherType.Thunder && _weather != WeatherType.SuperRain, _superRainBlur, renderPlayerPos, fogDensity, fogColor, fogStart);
			_gpuProfiler?.End();
				_profiler.MarkRender("Render.World");
				_gpuProfiler?.Begin("Gpu.PostProcess");
				_renderer.PresentBlur(_superRainBlur, 0.1f, 500f, _totalTime);
				_gpuProfiler?.End();
				if (_weather != WeatherType.Clear && _rainRenderer != null && _rainDensity > 0.001f)
				{
					float streakScale = ((_weather == WeatherType.SuperRain) ? 2.4f : 1f);
					_gpuProfiler?.Begin("Gpu.Rain");
					_rainRenderer.Render(playerMatrices.View, playerMatrices.Projection, playerEyePosition.Value, atmosphereDistance, (float)dt, _rainSpeed, _rainDensity, _rainWind, _world, streakScale);
					_gpuProfiler?.End();
				}
				if (_fallingTree != null && _fallingTree.ActiveCount > 0)
				{
					_renderer.RenderFallingBlocks(playerMatrices.View, playerMatrices.Projection, _sunDir, atmosphereColor, atmosphereDistance, _totalTime, _fallingTree.Blocks, ambient, diffuse, _superRainBlur);
				}
				if (_ecs != null)
				{
					List<CDroppedItemRender> droppedItems = _ecs.GetDroppedItems(_totalTime);
					if (droppedItems.Count > 0)
					{
						List<CDroppedItemRender> blockDrops = droppedItems.FindAll((CDroppedItemRender d) => d.Block != BlockId.Air);
						List<CDroppedItemRender> itemDrops = droppedItems.FindAll((CDroppedItemRender d) => d.Block == BlockId.Air && d.Item != ItemId.None);
						if (blockDrops.Count > 0)
						{
							_renderer.RenderDroppedItems(playerMatrices.View, playerMatrices.Projection, _sunDir, atmosphereColor, atmosphereDistance, _totalTime, blockDrops, ambient, diffuse, _superRainBlur);
						}
						if (itemDrops.Count > 0 && _droppedItemRenderer != null)
						{
							_droppedItemRenderer.RenderItems(itemDrops, playerMatrices.View, playerMatrices.Projection);
						}
					}
					if (_world != null)
					{
						_blockModelRenderer?.Render(playerMatrices.View, playerMatrices.Projection, playerEyePosition.Value);
					}
				}
				_gpuProfiler?.Begin("Gpu.Entities");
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
						Vector3 playerPos = kv.Value.Get<CPosition>().Value;
						float healthFrac = MathHelper.Clamp(_ecs.GetPlayerHealth(kv.Key) / 100f, 0f, 1f);
						Vector3 playerColor = SkyMath.PlayerColor(kv.Key);
						playerColor = new Vector3(playerColor.X * (0.4f + 0.6f * healthFrac), playerColor.Y * (0.4f + 0.6f * healthFrac), playerColor.Z * (0.4f + 0.6f * healthFrac));
						_renderer.RenderPlayer(playerMatrices.View, playerMatrices.Projection,
							new Vector3(playerPos.X, playerPos.Y + height * 0.5f, playerPos.Z),
							new Vector3(width, height, width), playerColor);
					}
				}
				_renderer.RenderCrosshair();
				if (_isMultiplayer && _ecs != null && _ecs.IsPlayerDead())
				{
					_renderer.RenderDeathVignette(0.55f);
				}
				_tracerRenderer?.Render(playerMatrices.View, playerMatrices.Projection);
				_portalRenderer?.Render(playerMatrices.View, playerMatrices.Projection);
				_weaponRenderer?.Render(playerMatrices.View, playerMatrices.Projection);
				_gpuProfiler?.End();
				float miningTime = 0f;
				float miningProgress = 0f;
				if (_miningTarget.HasValue && _world != null)
				{
					miningTime = ((_gameMode != GameMode.Creative) ? _world.GetBlockMiningTime(_miningTarget.Value.X, _miningTarget.Value.Y, _miningTarget.Value.Z, _ecs.GetPlayerToolSpeedMultiplier()) : 0.01f);
					miningProgress = _miningProgress;
				}
				_gpuProfiler?.Begin("Gpu.Hud");
				_renderer.RenderHotbar(_inventory?.GetHotbarBlocks() ?? new BlockId[9], _selectedSlot, miningProgress, miningTime, _inventory?.GetHotbarCounts(), _inventory?.GetHotbarItems(), _inventoryOpen ? _lastMousePos.X : (-1f), _inventoryOpen ? _lastMousePos.Y : (-1f), _window.Size.X, _window.Size.Y);
				_profiler.MarkRender("Render.Hud");
			if (inFluid && !inLava)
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
						int perSlot = heldCount / count;
						int remainder = heldCount % count;
						dictionary = new Dictionary<int, int>(count);
						for (int i = 0; i < count; i++)
						{
							int slotCount = ((perSlot == 0) ? ((i < heldCount) ? 1 : 0) : (perSlot + ((i >= count - remainder) ? 1 : 0)));
							dictionary[_dragSlots[i]] = slotCount;
						}
					}
					_renderer.RenderInventory(_inventory.Grid, _openStorage, _totalTime, _openScrollOffset, _inventory.HeldBlock, _inventory.HeldItem, _inventory.HeldCount, _lastMousePos.X, _lastMousePos.Y, _window.Size.X, _window.Size.Y, _dragStorage, dictionary);
				}
			if (_showFps)
			{
				_renderer.RenderFps(_currentFps, _ecs.GetPlayerPosition(), _world.LoadedChunkCount, _dayTime, _playerSpeed);
			}
		string[] suggestions = ((_chat.IsOpen && _chat.Input.StartsWith("/")) ? ChatCommands.GetSuggestions(_chat.Input) : Array.Empty<string>());
		int selectedIndex = ((suggestions.Length != 0) ? System.Math.Clamp(_chatSuggestionIndex, 0, suggestions.Length - 1) : 0);
		_renderer.RenderChat(_chat.Messages, _chat.IsOpen, _chat.Input, _totalTime, _chat.CursorPos, suggestions, selectedIndex);
		_gpuProfiler?.End();
		if (_gameState == GameState.Paused || _gameState == GameState.Settings)
		{
			_menu?.Render(_totalTime);
			_profiler.MarkRender("Render.MenuOverlay");
		}
		_profiler.MarkRender("Render.Other");
		}
			_gpuProfiler?.EndFrame();
			_profiler.EndRenderFrame();
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine("[Game] Render error: " + ex.Message);
		}
	}

}
