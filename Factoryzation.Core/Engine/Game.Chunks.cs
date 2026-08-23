using System.Numerics;
using System.Collections.Generic;
using Factoryzation.Core.Ecs;
using Factoryzation.Core.Math;
using Factoryzation.Core.Networking;
using Factoryzation.Core.World;

namespace Factoryzation.Core.Engine;

// Стриминг чанков в мультиплеере.
//
// Модель: сервер (хост) — единственный генератор и рассылающий. Клиент НЕ
// генерирует чанки сам и НЕ запрашивает их у сервера: сервер сам следит за
// позициями всех игроков и шлёт им все чанки в радиусе хостового
// SimulationDistance + LodDistance (в локальных координатах каждого клиента,
// обфусцированных персональным offset). Клиент просто складывает пришедшие
// чанки в мир (ApplyServerChunk). Дальние LOD-чанки (за пределом того, что
// сервер прислал) клиент может экстраполировать из уже загруженных соседей
// (GenerateNeighborLodChunk) — это предсказание НЕ использует seed мира, он
// клиенту недоступен.
// SimulationDistance на клиенте — только видимость: серверное значение
// авторитетно, клиентское влияет лишь на то, как много клиент отрисует из
// того, что ему прислали (всегда ≤ серверного).
	public partial class Game
	{
		// Сессионная папка клиентского кэша чанков (вычисляется в
		// StartMultiplayer из ip:port). Создаётся в StartGame на клиенте.
		private string? _worldCacheSessionId;

		// Сколько чанков хост пересылает одному клиенту за один кадр.
		private const int ChunkSendsPerPlayerPerFrame = 16;
	// Каждые столько секунд хост повторно рассылает чанки игрокам (ловит
	// новые чанки, которые догенерировались с прошлого прохода).
	private const float ChunkBroadcastTickInterval = 0.10f;

	private float _chunkBroadcastTimer;
	// Ближайшая зона (кольца r <= 2) шлём в первую очередь: она видна сразу.
	private const int NearChunkRings = 2;

	// Хост: per-player фингерпринт "что уже отправлено". Ключ — серверная
	// координата чанка, значение — (chunkDataVersion, version обфускации).
	// Чанк уходит клиенту, только если его воксельные данные изменились или
	// у клиента свежее смещение координат. Без этого каждые 100 мс все чанки
	// пересылаются заново → клиент в бесконечном цикле ремешит и перезаливает
	// GPU-буферы (мир «моргает»). Переиспользуется _chunksBroadcastState, она
	// очищается, когда игрок уходит/рендерится всё заново.
	private readonly Dictionary<int, Dictionary<Vector3Int, (int Dataver, int OffVer)>> _chunksBroadcastState = new();

	// Хост: для каждого подключённого клиента идём по Евклид-кольцам вокруг
	// его позиции (в серверных координатах) и шлём те чанки, которые уже
	// есть в мире. Отсутствующие догреет мир своим стримингом — следующая
	// волна (раз в 0.10 с) их подхватит. Клиенту ничего запрашивать не нужно.
	private void HostBroadcastChunks(float deltaTime)
	{
		if (!_isHost || _multiplayer == null || _world == null || _ecs == null) return;

		_chunkBroadcastTimer -= deltaTime;
		if (_chunkBroadcastTimer > 0f) return;
		_chunkBroadcastTimer = ChunkBroadcastTickInterval;

		// Радиус, который хост гарантированно держит вокруг каждого игрока.
		// Серверное LOD нарочно НЕ участвует: сервер отдаёт только рабочую
		// зону (SimulationDistance); дальние LOD-чанки клиент соберёт сам из
		// своего кэша сохранённых чанков.
		int maxR = _world.SimulationDistance;

		// Обфусцированный offset (в чанках), на который сдвигаются координаты
		// при отправке: у каждого клиента свой.
		foreach (var kv in _knownPlayers)
		{
			int playerId = kv.Key;
			if (playerId == (_multiplayer.LocalPlayerId)) continue; // хосту не шлём самому себе
			if (!_ecs.PlayerExists(playerId)) continue;

			Vector3 playerPos = _ecs.GetPlayerPosition(playerId);
			Vector3Int playerChunk = playerPos.ToChunkCoords(VoxelWorld.ChunkSize);
			int minY = System.Math.Max(VoxelWorld.MinChunkY, playerChunk.Y - 2);
			int maxY = System.Math.Min(VoxelWorld.MaxChunkY, playerChunk.Y + 2);

			Vector3 offset = _multiplayer.GetChunkSendOffset(playerId);
			int ox = (int)MathF.Round(offset.X / VoxelWorld.ChunkSize);
			int oy = (int)MathF.Round(offset.Y / VoxelWorld.ChunkSize);
			int oz = (int)MathF.Round(offset.Z / VoxelWorld.ChunkSize);

			int sent = 0;
			// Центр (0,0) + близкие кольца — в приоритете, чтобы игрок сразу
			// оказался хоть над чем-то, пока дальние кольца подъезжают.
			for (int y = minY; y <= maxY && sent < ChunkSendsPerPlayerPerFrame; y++)
			{
				var coord = new Vector3Int(playerChunk.X, y, playerChunk.Z);
				sent += TrySendChunkTo(playerId, coord, ox, oy, oz);
			}
			for (int r = 1; r <= maxR && sent < ChunkSendsPerPlayerPerFrame; r++)
			{
				int ringBudget = sent;
				for (int dx = -r; dx <= r && sent < ChunkSendsPerPlayerPerFrame; dx++)
				for (int dz = -r; dz <= r && sent < ChunkSendsPerPlayerPerFrame; dz++)
				{
					// Периметр кольца (избегаем внутренние точки, они были на r-1).
					if (System.Math.Max(System.Math.Abs(dx), System.Math.Abs(dz)) != r) continue;
					if (dx * dx + dz * dz > r * r + r) continue; // Евклид-диск
					for (int y = minY; y <= maxY && sent < ChunkSendsPerPlayerPerFrame; y++)
					{
						var coord = new Vector3Int(playerChunk.X + dx, y, playerChunk.Z + dz);
						sent += TrySendChunkTo(playerId, coord, ox, oy, oz);
					}
				}
			// Кольца сканируются полностью (без раннего break): в отличие от
			// старого кода, который пересылал всё подряд (самовосстановление
			// дыр «само собой»), с per-player дедупом выход из цикла означал бы
			// «эти чанки уже отправлены» → дальний радиус больше никогда не
			// досканируется → новые чанки не приходят → игрок проваливается.
			// Сейчас бюджет ограничивает только фактическую отправку (новые/
			// изменённые игроком блоки), скан всегда доходит до maxR.
		}
		}
	}

	// Возвращает 1, если чанк реально отправлен. Шлём только при изменении:
	// новый воксельный DataVersion или сменился offset-пространство клиента.
	private int TrySendChunkTo(int playerId, Vector3Int serverCoord, int ox, int oy, int oz)
	{
		var chunk = _world!.GetChunk(serverCoord);
		if (chunk == null) return 0;

		if (!_chunksBroadcastState.TryGetValue(playerId, out var seen))
		{
			seen = new Dictionary<Vector3Int, (int, int)>();
			_chunksBroadcastState[playerId] = seen;
		}
		int currentOffVer = _multiplayer!.CoordOffsetVersion;
		if (seen.TryGetValue(serverCoord, out var last)
			&& last.Dataver == chunk.DataVersion
			&& last.OffVer == currentOffVer)
		{
			return 0; // не изменилось, повтор не нужен
		}

		_multiplayer!.SendChunkData(playerId, serverCoord, chunk.GetVoxelData());
		seen[serverCoord] = (chunk.DataVersion, currentOffVer);
		// ox/oy/oz не используется: сдвиг делает SendChunkData сам (на своей
		// стороне через GetCoordOffset). Аргументы осознанно выброшены для
		// симметрии интерфейса — их удаление ничего не меняет.
		_ = (ox, oy, oz);
		return 1;
	}

	// Клиент: last-принятый хэш воксельных данных по координате. Сервер может
	// переслать тот самый чанк (перемещение между кольцами, повторные волны),
	// и если содержимое не изменилось — весь pipeline (EnqueueMesh + ремеш
	// 6 соседей + перезалив VBO) идёт впустую. Именно это давало постоянное
	// «моргание» при стабильном мире. При ротации offset'а мир/кэш
	// сбрасываются, поэтому гейт просто сбрасывается вместе.
	//
	// ВАЖНО: гейт действует только если слот в мире уже занят настоящим
	// полным чанком (IsModified = true). Если там пустышка-заглушка
	// (IsModified = false, ждёт сервер) или LOD-чанк, синтезированный из
	// кэша с тем же содержимым — повтор всё равно пропускаем, иначе игрок
	// навсегда останется на «фейковом» ландшафте (без физики/дропа).
	private readonly Dictionary<Vector3Int, int> _clientChunkHashGate = new();

	// Клиент: раскладывает пришедшие с сервера чанки по своему миру.
	// Координаты в пакете уже обфусцированы (хост сдвинул их на наш offset),
	// поэтому они сразу ложатся в локальное пространство мира.
	private void DrainChunkDataPackets()
	{
		if (!_isMultiplayer || _isHost || _multiplayer == null || _world == null) return;

		while (_multiplayer.TryDequeueChunkData(out var packet))
		{
			int hash = ComputeVoxelHash(packet.VoxelData);
			if (_clientChunkHashGate.TryGetValue(packet.Coord, out int lastHash) && lastHash == hash)
			{
				var existing = _world.GetChunk(packet.Coord);
				if (existing != null && existing.IsModified)
					continue; // настоящий серверный чанк идентичен — дубликат
				// Пустышка или LOD-подъём из кэша: пропускаем, чтобы настоящий
				// серверный чанк встал на место (рядовое поведение при рывках).
			}
			_clientChunkHashGate[packet.Coord] = hash;
			_world.ApplyServerChunk(packet.Coord, packet.VoxelData);
		}
	}

	private static int ComputeVoxelHash(uint[] data)
	{
		unchecked
		{
			uint h = 2166136261u;
			for (int i = 0; i < data.Length; i++)
			{
				h ^= data[i];
				h *= 16777619u;
			}
			return (int)h;
		}
	}

	// Хост: абонентская доставка ServerConfig. Хост отправляет его каждому
	// игроку при входе, а также всем при изменении настроек симуляции на хосте.
	// Клиент ИСПОЛЬЗУЕТ это, чтобы понять, какую область мира сервер реально
	// для него генерирует/рассылает — свою собственную SimulationDistance он
	// больше не применяет за исключением верхней границы GrassDistance.
	private void TickServerConfigBroadcast()
	{
		if (!_isHost || _multiplayer == null) return;
		// Подписчики добавляются с сетевого потока (OnPeerConnected) —
		// снимаем снимок под локом, чтобы не итерировать чужую мутацию.
		int[] snapshot;
		lock (_pendingConfigSends)
		{
			if (_pendingConfigSends.Count == 0) return;
			snapshot = _pendingConfigSends.ToArray();
			_pendingConfigSends.Clear();
		}
		foreach (int id in snapshot)
		{
			// Стартовый режим клиента — решение сервера (режим мира хоста).
			// Клиент применит его из ServerConfig, полёт/ноклип валидируются
			// на хосте по этому же значению.
			_playerGameModes[id] = _gameMode;
			_multiplayer.SendServerConfig(id, new ServerConfigPacket(_gameSettings.SimulationDistance, _gameMode));
		}

		// Только что подключился новый клиент. Дельта-сжатие ServerState держит
		// ОДНУ общую историю последних отправленных позиций (_lastSentServerState),
		// и для нового получателя она врёт: если хост стоит на месте, ни один
		// игрок не превысил пороги изменения, список пуст — SendServerState
		// вообще не вызывается. Чанки тоже не уходят (сущность клиента на хосте
		// ещё не создана), Respawn уходит лишь в ответ на SpawnRequest. Итог —
		// клиент навечно висит на «Assigned id», так и не получив первый
		// авторитетный пакет мира (JoinWorldReady). Сброс дельта-истории
		// заставляет следующий тик синхронизации уйти ПОЛНЫЙ снимок всем.
		_lastSentServerState.Clear();
	}

	private readonly List<int> _pendingConfigSends = new();
}
