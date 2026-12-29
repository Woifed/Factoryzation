using System.Numerics;
using Arch.Core;
using Arch.Core.Extensions;
using Factoryzation.Common.Ecs;
using Factoryzation.Game.Ecs;
using Factoryzation.Common.Items;
using Factoryzation.Common.Math;
using Factoryzation.Common.Networking;
using Factoryzation.Server.Networking;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public partial class Game
{
	// Реестр сетевых предметов: netId → сущность. На хосте — авторитетный
	// (по нему валидируются заявки подбора), на клиенте — для применения
	// ItemRemove от сервера.
	private readonly Dictionary<int, Entity> _netItems = new();
	// Клиент: свои недавние предсказанные дропы в ожидании «усыновления»
	// (эхо спавна от хоста придёт с настоящим netId).
	private readonly List<(Vector3 Pos, BlockId Block, ItemId Item, int Count, Entity Entity, float Time)> _pendingOwnDrops = new();
	private const float PendingDropAdoptSeconds = 5f;
	// Каталог креатива на хосте — детерминированная копия клиентского
	// (_openStorage строится из того же GetAllCreativeEntries), поэтому
	// индексы записей совпадают.
	private Storage? _serverCreativeCatalog;

	// ===================== ИНВЕНТАРЬ: СЕРВЕР — АВТОРИТЕТ =====================
	// Клиент не имеет права добавлять/убирать предметы напрямую. Любая его
	// правка — ПРЕДСКАЗАНИЕ, которое живёт до прихода InventorySnapshot от
	// сервера (перезаписывает всё содержимое). Все реальные изменения
	// (операции UI, списание при установке блоков, дропы, подбор) выполняет
	// только хост над своей копией инвентаря игрока.

	private void ProcessInventoryAuthority()
	{
		if (_multiplayer == null || !_isHost) return;
		ProcessInventoryActions();
		ProcessItemDropRequests();
		ProcessItemPickupClaims();
	}

	// Операции UI клиента над СВОИМ инвентарём. Сервер исполняет те же
	// методы на своей копии (детерминизм Storage гарантирует одинаковый
	// результат), затем всегда высылает снапшот — он же является откатом,
	// если операция была невалидна.
	private void ProcessInventoryActions()
	{
		while (_multiplayer.TryDequeueInventoryAction(out int playerId, out var action))
		{
			Inventory? inv = _ecs.GetPlayerInventory(playerId);
			if (inv == null) continue;
			GameMode mode = GetPlayerGameMode(playerId);
			bool creative = mode == GameMode.Creative;
			switch (action.Op)
			{
				case InventoryOpType.ClickSlot:
					if (action.Right) inv.PickUpSlotRight(action.Slot);
					else inv.PickUpSlot(action.Slot);
					break;
				case InventoryOpType.TakeCreative:
					if (!creative) break; // каталог открыт только в креативе
					_serverCreativeCatalog ??= CreativeStorage.Create();
					inv.TakeFromStorage(_serverCreativeCatalog, action.Slot, action.Right);
					break;
				case InventoryOpType.DragPlace:
					inv.PlaceDrag(inv.Grid, action.Slot, action.Count);
					break;
				case InventoryOpType.Gather:
					inv.GatherHeld();
					if (creative)
					{
						_serverCreativeCatalog ??= CreativeStorage.Create();
						inv.GatherFromOther(_serverCreativeCatalog);
					}
					break;
				case InventoryOpType.ClearHeld:
					if (creative) inv.ClearHeld();
					break;
			}
			SendPlayerInventorySnapshot(playerId);
		}
	}

	// Клиентская ЗАЯВКА на выброс предметов: проверяем по авторитетному
	// инвентарю, что игрок реально ими располагает, списываем ровно столько,
	// сколько есть, и только потом спавним предмет в мире.
	private void ProcessItemDropRequests()
	{
		while (_multiplayer.TryDequeueItemDropRequest(out int dropperId, out var request))
		{
			if (!_ecs.PlayerExists(dropperId)) continue;
			int count = System.Math.Clamp(request.Count, 1, 64);
			Inventory? inv = _ecs.GetPlayerInventory(dropperId);
			if (inv == null) continue;
			bool creative = GetPlayerGameMode(dropperId) == GameMode.Creative;
			if (creative)
			{
				// Креатив: предметы бесконечны, списывать нечего — но и дропать
				// бесконечные стеки в мир запрещаем (как и в одиночке).
				continue;
			}
			int available = inv.CountOf(request.Block, request.Item);
			if (available <= 0)
				continue; // дюп-атака: предмета нет — отказ, эха не будет
			int granted = System.Math.Min(count, available);
			inv.DeductItems(request.Block, request.Item, granted);
			SendPlayerInventorySnapshot(dropperId);

			Vector3 velocity = request.Velocity;
			float rx = (float)(Random.Shared.NextDouble() - 0.5) * 0.3f;
			float rz = (float)(Random.Shared.NextDouble() - 0.5) * 0.3f;
			velocity = new Vector3(velocity.X + rx, velocity.Y, velocity.Z + rz);
			int netId = _multiplayer.NextNetItemId();
			SpawnNetworkedItem(request.Position, request.Block, request.Item, granted, velocity, netId);
			_multiplayer.SendItemDrop(new ItemDropPacket(request.Position, request.Block, request.Item, granted, velocity, netId));
		}
	}

	// Заявка на подбор: предмет должен ещё существовать и лежать рядом с
	// СЕРВЕРНОЙ позицией подобравшего. Начисление делается в авторитетную
	// копию, всем рассылается удаление, подобравшему — свежий снапшот.
	private void ProcessItemPickupClaims()
	{
		while (_multiplayer.TryDequeueItemPickupClaim(out int claimerId, out int netId))
		{
			Inventory? inv = _ecs.GetPlayerInventory(claimerId);
			if (inv == null) continue;
			if (!_netItems.TryGetValue(netId, out Entity entity) || !entity.IsAlive())
			{
				SendPlayerInventorySnapshot(claimerId); // откат предсказания
				continue;
			}
			var item = entity.Get<CItem>();
			var pos = entity.Get<CPosition>().Value;
			const float maxClaimDist = ItemSystem.PickupRange * 2.5f;
			Vector3 playerPos = _ecs.GetPlayerPosition(claimerId);
			float dy = pos.Y - (playerPos.Y + 0.9f);
			float distSq = Vector3.DistanceSquared(pos, playerPos);
			// Дистанция по горизонтали + допуск по вертикали (у клиента центр
			// подбора поднят на 0.9 м, а предмет мог уже сдвинуться физикой).
			bool close = distSq < maxClaimDist * maxClaimDist && MathF.Abs(dy) < maxClaimDist;
			if (!close || item.Age < ItemSystem.PickupDelay)
			{
				SendPlayerInventorySnapshot(claimerId); // слишком далеко — отказ
				continue;
			}
			_netItems.Remove(netId);
			if (entity.IsAlive()) _ecs.ArchWorld.Destroy(entity);
			if (item.Item != ItemId.None)
				inv.AddItem(item.Item, item.Count);
			else
				inv.AddBlock(item.Block, item.Count);
			SendPlayerInventorySnapshot(claimerId);
			_multiplayer.SendItemRemove(netId);
		}
	}

	/// <summary>Выслать игроку авторитетное состояние его инвентаря.</summary>
	private void SendPlayerInventorySnapshot(int playerId)
	{
		if (_multiplayer == null || !_isHost) return;
		Inventory? inv = _ecs.GetPlayerInventory(playerId);
		if (inv == null) return;
		var snapshot = new InventorySnapshotPacket(
			inv.GetGridBlocks(), inv.GetGridItems(), inv.GetGridCounts(),
			inv.HeldBlock, inv.HeldItem, inv.HeldCount);
		_multiplayer.SendInventorySnapshot(playerId, snapshot);
	}

	/// <summary>
	/// Инициализация/пересоздание инвентаря игрока на сервере при смене
	/// режима или первом спавне. Зеркалит то, что StartGame делает
	/// локальному игроку в одиночной игре.
	/// </summary>
	private void SetupPlayerInventory(int playerId, GameMode mode)
	{
		Inventory? inv = _ecs.GetPlayerInventory(playerId);
		if (inv == null) return;
		inv.SetMode(mode);
		if (mode == GameMode.Creative && !inv.HasContent(0))
		{
			// Первый вход в креатив с пустой сеткой — стандартный набор.
			inv.SetHotbarBlocks(new BlockId[9]
			{
				BlockId.Dustone, BlockId.Dirt, BlockId.Grass,
				BlockId.Wood, BlockId.Leaves, BlockId.Sand,
				BlockId.Glass, BlockId.Water, BlockId.DoorDown
			});
			inv.SetSlotItem(0, ItemId.MP5);
		}
		SendPlayerInventorySnapshot(playerId);
	}

	// ========================= ПРЕДМЕТЫ В МИРЕ =========================

	/// <summary>
	/// Спавн предмета с сетевым id. Хост: регистрирует в реестре. Клиент:
	/// предсказанный спавн без id — настоящий придёт эхом от хоста.
	/// Возвращает созданную сущность (для отслеживания предсказаний).
	/// </summary>
	private Entity SpawnNetworkedItem(Vector3 position, BlockId block, ItemId item, int count, Vector3 velocity, int netId)
	{
		if (_ecs == null || count <= 0) return default;
		Entity e;
		if (block != BlockId.Air) e = _ecs.CreateItem(position, block, count, velocity);
		else if (item != ItemId.None) e = _ecs.CreateItem(position, item, count, velocity);
		else return default;
		e.Add<CNetItemId>(new CNetItemId { Value = netId });
		if (netId > 0) _netItems[netId] = e;
		return e;
	}

	/// <summary>Хост-версия блочного дропа (поломанные блоки, деревья).</summary>
	private void ServerSpawnItemDrop(BlockId block, Vector3 center, int count)
	{
		if (block == BlockId.Air || _ecs == null) return;
		float x = (float)(Random.Shared.NextDouble() - 0.5) * 2.5f;
		float z = (float)(Random.Shared.NextDouble() - 0.5) * 2.5f;
		float y = 3f + (float)Random.Shared.NextDouble() * 1.5f;
		Vector3 velocity = new Vector3(x, y, z);
		if (_isMultiplayer && _multiplayer != null && !_isHost)
			return; // клиенты никогда не спавнят дропы сами
		int netId = 0;
		if (_isMultiplayer && _multiplayer != null)
		{
			netId = _multiplayer.NextNetItemId();
			SpawnNetworkedItem(center, block, ItemId.None, count, velocity, netId);
			_multiplayer.SendItemDrop(new ItemDropPacket(center, block, ItemId.None, count, velocity, netId));
			return;
		}
		SpawnNetworkedItem(center, block, ItemId.None, count, velocity, netId);
	}

	/// <summary>Клиент: применить авторитетный спавн предмета — «усыновить»
	/// своё предсказанное существо или создать новое.</summary>
	private void AdoptOrSpawnAuthoritativeItem(ItemDropPacket drop)
	{
		if (_ecs == null) return;
		if (drop.NetId <= 0) return;
		if (_netItems.ContainsKey(drop.NetId)) return; // дубль пакета

		for (int i = _pendingOwnDrops.Count - 1; i >= 0; i--)
		{
			var p = _pendingOwnDrops[i];
			if (_totalTime - p.Time > PendingDropAdoptSeconds) { _pendingOwnDrops.RemoveAt(i); continue; }
			if (p.Block != drop.Block || p.Item != drop.Item || p.Count != drop.Count) continue;
			if (Vector3.DistanceSquared(p.Pos, drop.Position) > 1.5f * 1.5f) continue;
			if (!p.Entity.IsAlive()) { _pendingOwnDrops.RemoveAt(i); continue; }
			p.Entity.Add<CNetItemId>(new CNetItemId { Value = drop.NetId });
			_netItems[drop.NetId] = p.Entity;
			_pendingOwnDrops.RemoveAt(i);
			return;
		}
		SpawnNetworkedItem(drop.Position, drop.Block, drop.Item, drop.Count, drop.Velocity, drop.NetId);
	}

	/// <summary>Клиент: отправить операцию над своим инвентарём серверу.
	/// Локальная правка уже сделана как предсказание; снапшот от сервера
	/// подтвердит её или откатит. Хост/одиночка ничего не шлют — его копия
	/// и так авторитетна.</summary>
	private void SendInventoryOp(InventoryActionPacket action)
	{
		if (_multiplayer == null || _isHost) return;
		_multiplayer.SendInventoryAction(action);
	}

	/// <summary>Удалить сетевой предмет по id (эхо чужого подбора).</summary>
	private void DestroyNetworkedItemEntity(int netId)
	{
		if (!_netItems.TryGetValue(netId, out Entity e)) return;
		_netItems.Remove(netId);
		if (_ecs != null && e.IsAlive()) _ecs.ArchWorld.Destroy(e);
	}

	// ===================== КЛИЕНТ: ПРЕДСКАЗАНИЕ ПОДБОРА =====================

	private readonly List<int> _pickedNetIds = new();

	private List<int>? CollectPickedNetIds()
	{
		if (_multiplayer == null) return null;
		_pickedNetIds.Clear();
		return _pickedNetIds;
	}

	private bool RequireNetIdForPickup()
		=> _multiplayer != null && !_isHost;

	private void ProcessPickedItems(List<int>? picked)
	{
		if (picked == null || _multiplayer == null) return;
		foreach (int netId in picked)
		{
			if (_isHost)
			{
				// Хост подобрал сам — его инвентарь и так авторитетен,
				// остаётся изъять id из реестра и сообщить клиентам.
				if (_netItems.Remove(netId))
					_multiplayer.SendItemRemove(netId);
			}
			else
			{
				// Клиент: начисление уже предсказано локально, шлём заявку.
				// Если сервер отклонит (предмет забрали раньше) — снапшот
				// откатит содержимое инвентаря.
				_multiplayer.SendItemPickupClaim(netId);
			}
		}
	}

	/// <summary>Клиент: чистить предсказанные дропы, которые сервер так и не
	/// подтвердил (отказ по инвентарю/креатив) — иначе «призраки» навсегда
	/// остаются лежать в мире.</summary>
	private void PurgeExpiredPendingDrops()
	{
		if (_pendingOwnDrops.Count == 0 || _ecs == null) return;
		for (int i = _pendingOwnDrops.Count - 1; i >= 0; i--)
		{
			var p = _pendingOwnDrops[i];
			if (_totalTime - p.Time <= PendingDropAdoptSeconds) continue;
			_pendingOwnDrops.RemoveAt(i);
			if (p.Entity.IsAlive()) _ecs.ArchWorld.Destroy(p.Entity);
		}
	}
}
