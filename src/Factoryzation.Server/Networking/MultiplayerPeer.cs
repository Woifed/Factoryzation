using System;
using System.Numerics;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using LiteNetLib.Utils;
using Factoryzation.Common.Math;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
using Factoryzation.Engine;
using Factoryzation.Game.Content;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
namespace Factoryzation.Server.Networking;

using Factoryzation.Common.Networking;

public sealed class MultiplayerPeer : IDisposable, INetEventListener
{
    private readonly NetManager _netManager;
    private readonly bool _isHost;
    private NetPeer? _hostPeer;
    private readonly Dictionary<NetPeer, int> _peerIds = new();
    private readonly Dictionary<int, int> _playerRtt = new();
    private int _nextId = 1;

    private const float MinCommandSendInterval = 0.05f;
    private long _lastCommandSendTick;
    private Vector3 _lastSentMoveDir;
    private bool _lastSentSprint;
    private bool _lastSentCrouch;
    private bool _lastSentFly;
    private bool _lastSentFlyUp;
    private bool _lastSentFlyDown;
    private float _lastSentYaw;
    private float _lastSentPitch;
    private bool _hasSentCommand;

	public int LocalPlayerId { get; private set; }
	public bool Connected { get; private set; }
	public bool HostLost { get; private set; }
	public string Status { get; private set; } = "Idle";

	/// <summary>Клиент: true, когда уже пришло хотя бы одно авторитетное
	/// сетевое состояние мира (ServerState или ChunkData). До этого момента
	/// Game не должна запускать мир — без ID/позиции/спавна локальный игрок
	/// появляется в координатах (0,0,0) и проваливается в пустоту, ведь хост
	/// продолжает рассылать старые чанки под старым ID/позицией.</summary>
	public bool JoinWorldReady { get; private set; }

    /// <summary>
    /// Host-only hook letting the server reject packets sent by dead players.
    /// Returns true when the given player id is currently dead.
    /// </summary>
    public Func<int, bool>? IsPlayerDeadCallback { get; set; }

    private readonly ConcurrentQueue<PlayerCommand> _incomingCommands = new();
    private readonly ConcurrentQueue<int> _disconnectedPlayers = new();
    private readonly ConcurrentQueue<ChatPacket> _incomingChat = new();
    private readonly ConcurrentQueue<BlockChangePacket> _incomingBlocks = new();
    private readonly ConcurrentQueue<int> _incomingJumps = new();
    private readonly ConcurrentQueue<DamagePacket> _incomingDamage = new();
    private readonly ConcurrentQueue<DeathPacket> _incomingDeaths = new();
    private readonly ConcurrentQueue<RespawnPacket> _incomingRespawns = new();
    private readonly ConcurrentQueue<ShotPacket> _incomingShots = new();
    private readonly ConcurrentQueue<ServerStatePacket> _incomingServerStates = new();
    private readonly ConcurrentQueue<ItemDropPacket> _incomingItemDrops = new();
    private readonly ConcurrentQueue<PlayerActionPacket> _incomingActions = new();
    private readonly ConcurrentQueue<SpawnRequestPacket> _incomingSpawnRequests = new();
    private readonly ConcurrentQueue<ServerConfigPacket> _incomingServerConfigs = new();
    // Клиент → хост: просьбы сменить режим (валидация на сервере).
    private readonly ConcurrentQueue<GameModeRequestPacket> _incomingGameModeRequests = new();
    // Хост → клиент: авторитетные режимы игроков.
    private readonly ConcurrentQueue<GameModeSetPacket> _incomingGameModeSets = new();
    // Клиент → хост: операции над своим инвентарём (с атрибуцией peer'а).
    private readonly ConcurrentQueue<(int PlayerId, InventoryActionPacket Action)> _incomingInventoryActions = new();
    // Хост → клиент: авторитетные снапшоты инвентаря (персональные).
    private readonly ConcurrentQueue<(int PlayerId, InventorySnapshotPacket Snapshot)> _incomingInventorySnapshots = new();
    // Клиент → хост: заявки на подбор предмета.
    private readonly ConcurrentQueue<(int PlayerId, int NetId)> _incomingItemPickups = new();
    // Хост → всем: предметы, исчезнувшие из мира.
    private readonly ConcurrentQueue<int> _incomingItemRemoves = new();
    // Хост: клиентские заявки на дроп предметов (нужна атрибуция отправителя).
    internal readonly ConcurrentQueue<(int DropperId, ItemDropPacket Packet)> _incomingItemDropRequests = new();

    /// <summary>Хост: выдача сетевых id предметам (монотонный счётчик).</summary>
    public int NextNetItemId() => System.Threading.Interlocked.Increment(ref _nextNetItemId);
    private int _nextNetItemId;

    // --- Антифлуд (только хост): скользящие 1-секундные окна на игрока. ---
    // Инвентарь клиентов серверу неизвестен, поэтому «доказать владение
    // предметом/блоком» нельзя — но флуд этими пакетами упирается в лимиты.
    private readonly Dictionary<int, (long WindowStart, int Count)> _blockChangeBudget = new();
    private const int MaxBlockChangesPerSecond = 40;
    private readonly Dictionary<int, (long WindowStart, int Count)> _itemDropBudget = new();
    private const int MaxItemDropsPerSecond = 10;
    private readonly Dictionary<int, (long WindowStart, int Count)> _spawnRequestBudget = new();
    private const int MaxSpawnRequestsPerSecond = 2;
    private readonly Dictionary<int, (long WindowStart, int Count)> _itemPickupBudget = new();
    private const int MaxItemPickupsPerSecond = 20;

    private bool TryConsumeBudget(Dictionary<int, (long WindowStart, int Count)> budget, int playerId, int maxPerSecond)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (budget.TryGetValue(playerId, out var entry)
            && (now - entry.WindowStart) / (double)System.Diagnostics.Stopwatch.Frequency < 1.0)
        {
            if (entry.Count >= maxPerSecond) return false;
            budget[playerId] = (entry.WindowStart, entry.Count + 1);
            return true;
        }
        budget[playerId] = (now, 1);
        return true;
    }

    private void CleanupBudgets()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        CleanupBudget(_blockChangeBudget, now);
        CleanupBudget(_itemDropBudget, now);
        CleanupBudget(_spawnRequestBudget, now);
        CleanupBudget(_itemPickupBudget, now);
    }

    private static void CleanupBudget(Dictionary<int, (long WindowStart, int Count)> budget, long now)
    {
        List<int> stale = null;
        foreach (var kv in budget)
        {
            if ((now - kv.Value.WindowStart) / (double)System.Diagnostics.Stopwatch.Frequency >= 2.0)
                (stale ??= new List<int>()).Add(kv.Key);
        }
        if (stale == null) return;
        foreach (int id in stale)
            budget.Remove(id);
    }
	// Клиент: полученные от сервера чанки (с локальными координатами).
	private readonly ConcurrentQueue<ChunkDataPacket> _incomingChunks = new();
	// Клиент: состояние обфускации кадра. Хост каждый раз при смене offset'а
	// инкрементирует версию и вкладывает её в ChunkData/ServerState, так что
	// клиент ВСЕГДА узнаёт о ротации (даже если в текущем кадре ему не пришло
	// ни одного чанка — ServerState гарантированно тащит версию).
	private int _remoteCoordOffsetVersion = -1;

    // Обфускация координат, полностью управляемая сервером. Каждому игроку
    // присваивается персональный случайный сдвиг, который ротируется каждые
    // 5 минут. Все позиции, отправляемые клиенту, складываются с его сдвигом,
    // а позиции, приходящие от клиента, симметрично очищаются вычитанием.
    private static readonly TimeSpan CoordObfuscationInterval = TimeSpan.FromMinutes(5);
    private const float CoordOffsetRangeXZ = 10000f;
    private readonly System.Security.Cryptography.RandomNumberGenerator _coordRng = System.Security.Cryptography.RandomNumberGenerator.Create();
    private readonly Dictionary<int, (Vector3 Offset, DateTime NextRotation)> _coordOffsets = new();
    // Увеличивается каждый раз, когда offset игрока ротируется. Game на клиенте
    // следит за ним: при смене offset клиентский мир надо сбросить (иначе
    // чанки из старого пространства останутся в _chunks под чужими
    // координатами и обвалят мир).
    private int _coordOffsetVersion;

    private Vector3 RandomCoordOffset()
    {
        Span<byte> buf = stackalloc byte[4];
        _coordRng.GetBytes(buf);
        float x = ((buf[0] | (buf[1] << 8)) / 65535f) * 2f * CoordOffsetRangeXZ - CoordOffsetRangeXZ;
        float z = ((buf[2] | (buf[3] << 8)) / 65535f) * 2f * CoordOffsetRangeXZ - CoordOffsetRangeXZ;
        // КРИТИЧНО #1: offset должен быть кратен Chunk.Size. Иначе send-сдвиг
        // (Round для чанков в SendChunkData) и recv-сдвиг (сырой offset для
        // блоков/позиций/выстрелов) разойдутся на десятки блоков — клиент
        // будет получать чанки и блоки в разных пространствах.
        float ix = MathF.Round(x / Chunk.Size) * Chunk.Size;
        float iz = MathF.Round(z / Chunk.Size) * Chunk.Size;
        // КРИТИЧНО #2: вертикаль НЕ сдвигаем никогда. Мир жёстко ограничен по
        // Y (MinChunkY..MaxChunkY = 6 слоёв чанков): любой ненулевой сдвиг
        // выносит серверные слои за границу клиентского мира — GetBlock вне
        // диапазона возвращает Air, коллизии исчезают, и клиент проваливается
        // сквозь «незагруженные» чанки (сами чанки при этом приходят и даже
        // мешатся, но рендер/физика их не видят). Вертикальная обфускация
        // бессмысленна: диапазон всего 192 блока.
        return new Vector3(ix, 0f, iz);
    }

    /// <summary>
    /// Возвращает текущий сдвиг координат для игрока (создаёт/ротирует по мере
    /// необходимости). Вызывать только на хосте.
    /// </summary>
    private Vector3 GetCoordOffset(int playerId)
    {
        var now = DateTime.UtcNow;
        if (_coordOffsets.TryGetValue(playerId, out var entry))
        {
            if (now >= entry.NextRotation)
            {
                entry = (Offset: RandomCoordOffset(), NextRotation: now + CoordObfuscationInterval);
                _coordOffsets[playerId] = entry;
                _coordOffsetVersion++;
            }
            return entry.Offset;
        }
        var fresh = (Offset: RandomCoordOffset(), NextRotation: now + CoordObfuscationInterval);
        _coordOffsets[playerId] = fresh;
        return fresh.Offset;
    }

    private void RemoveCoordOffset(int playerId) => _coordOffsets.Remove(playerId);

    /// <summary>Текущий координат-сдвиг игрока (для обфусцированной
    /// доставки позиций/чанков). Только для чтения с главного потока.</summary>
    public Vector3 GetChunkSendOffset(int playerId) => GetCoordOffset(playerId);

	/// <summary>Счётчик ротаций offset'а. На хосте — авторитетное значение,
	/// инкрементируется при каждой ротации. На клиенте — последняя версия,
	/// присланная хостом внутри ChunkData/ServerState пакетов. Если изменился —
	/// мир клиента стал недействителен (координаты съехали) и нужен полный
	/// ресет клиентского пространства (новый spawn от сервера).</summary>
	public int CoordOffsetVersion => _isHost ? _coordOffsetVersion : _remoteCoordOffsetVersion;

    /// <summary>Текущий offset указанного игрока, если он уже выдан.</summary>
    public bool TryGetCoordOffset(int playerId, out Vector3 offset)
    {
        if (_coordOffsets.TryGetValue(playerId, out var entry))
        {
            offset = entry.Offset;
            return true;
        }
        offset = default;
        return false;
    }

    private void DisposeCoordRng() => _coordRng.Dispose();

    public MultiplayerPeer(bool isHost)
    {
        _isHost = isHost;
        if (!_isHost) LocalPlayerId = -1; // unknown until assigned by host
        _netManager = new NetManager(this)
        {
            AutoRecycle = true,
            DisconnectTimeout = 10000
        };
    }

    public bool StartHost(int port)
    {
        LocalPlayerId = 0;
        Status = "Starting server...";
        if (!_netManager.Start(port))
        {
            Status = "Failed to bind port " + port;
            return false;
        }
        Status = "Hosting on port " + port;
        Connected = true;
        return true;
    }

    public bool Connect(string ip, int port)
    {
        Status = "Connecting to " + ip + ":" + port + " ...";
        if (!_netManager.Start())
        {
            Status = "Failed to start network";
            return false;
        }
        _hostPeer = _netManager.Connect(ip, port, "factoryzation");
        if (_hostPeer == null) return false;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (LocalPlayerId < 0 && sw.ElapsedMilliseconds < 5000)
        {
            _netManager.PollEvents();
            System.Threading.Thread.Sleep(10);
        }
        if (LocalPlayerId < 0)
        {
            Status = "Failed to receive player id from host";
            return false;
        }
        return true;
    }

    public void Update()
    {
        _netManager.PollEvents();
        // Периодическая чистка бюджетов антифлуда (лениво, ~раз в секунду).
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if ((now - _lastBudgetCleanup) / (double)System.Diagnostics.Stopwatch.Frequency >= 1.0)
        {
            _lastBudgetCleanup = now;
            CleanupBudgets();
        }
    }

    private long _lastBudgetCleanup;

    public void SendCommand(PlayerCommand command)
    {
        if (LocalPlayerId < 0) return;
        if (_isHost)
        {
            var writer = new NetDataWriter();
            writer.Put((byte)PacketType.Command);
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            command.Serialize(bw);
            writer.Put(ms.ToArray());
            _netManager.SendToAll(writer, DeliveryMethod.Unreliable);
            return;
        }
        var inp = command.Input;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        float elapsed = (float)(now - _lastCommandSendTick) / System.Diagnostics.Stopwatch.Frequency;
        bool intervalExpired = elapsed >= MinCommandSendInterval;
        bool changed = !_hasSentCommand
            || inp.MoveDirection != _lastSentMoveDir
            || inp.SprintHeld != _lastSentSprint
            || inp.CrouchHeld != _lastSentCrouch
            || inp.FlyHeld != _lastSentFly
            || inp.FlyUpHeld != _lastSentFlyUp
            || inp.FlyDownHeld != _lastSentFlyDown
            || inp.Yaw != _lastSentYaw
            || inp.Pitch != _lastSentPitch;
        if (!changed && !intervalExpired)
            return;
        _lastCommandSendTick = now;
        _hasSentCommand = true;
        _lastSentMoveDir = inp.MoveDirection;
        _lastSentSprint = inp.SprintHeld;
        _lastSentCrouch = inp.CrouchHeld;
        _lastSentFly = inp.FlyHeld;
        _lastSentFlyUp = inp.FlyUpHeld;
        _lastSentFlyDown = inp.FlyDownHeld;
        _lastSentYaw = inp.Yaw;
        _lastSentPitch = inp.Pitch;
        var w = new NetDataWriter();
        w.Put((byte)PacketType.Command);
        using var msm = new MemoryStream();
        using var bww = new BinaryWriter(msm);
        command.Serialize(bww);
        w.Put(msm.ToArray());
        if (_hostPeer != null)
            _hostPeer.Send(w, DeliveryMethod.Unreliable);
    }

    public void SendJump()
    {
        if (LocalPlayerId < 0) return;
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.JumpEvent);
        writer.Put(LocalPlayerId);
        if (_isHost)
            _netManager.SendToAll(writer, DeliveryMethod.ReliableUnordered);
        else if (_hostPeer != null)
            _hostPeer.Send(writer, DeliveryMethod.ReliableUnordered);
    }

    public void SendChat(string text, int playerId)
    {
        if (LocalPlayerId < 0) return;
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.Chat);
        writer.Put(playerId);
        writer.Put(text);
        if (_isHost)
            _netManager.SendToAll(writer, DeliveryMethod.ReliableOrdered);
        else if (_hostPeer != null)
            _hostPeer.Send(writer, DeliveryMethod.ReliableOrdered);
    }

	public void SendBlockChange(BlockChangePacket block)
	{
		if (LocalPlayerId < 0 || !_isHost) return;
		// Per-recipient: координаты передаются в пространстве КАЖДОГО клиента
		// (с его персональным offset). Иначе клиент применяет чужое «серверное»
		// изменение в своём обфусцированном мире — и пробивает дыры в своих
		// чанках (мир «моргает» перестройками под ногами).
		foreach (var kv in _peerIds)
		{
			Vector3 offset = GetCoordOffset(kv.Value);
			var writer = new NetDataWriter();
			writer.Put((byte)PacketType.BlockChange);
			writer.Put(block.PlayerId);
			writer.Put(block.X + (int)MathF.Round(offset.X));
			writer.Put(block.Y + (int)MathF.Round(offset.Y));
			writer.Put(block.Z + (int)MathF.Round(offset.Z));
			writer.Put((int)block.Block);
			writer.Put(block.Variant);
			writer.Put(block.IsMaterial);
			writer.Put((sbyte)-1);
			kv.Key.Send(writer, DeliveryMethod.ReliableOrdered);
		}
	}

	/// <summary>Клиент → хост: предложение об изменении блока (в
	/// обфусцированных координатах клиента — хост сам снимет сдвиг).</summary>
	public void SendBlockChangeRequest(BlockChangePacket block)
	{
		if (LocalPlayerId < 0 || _isHost || _hostPeer == null) return;
		var writer = new NetDataWriter();
		writer.Put((byte)PacketType.BlockChange);
		writer.Put(block.PlayerId);
		writer.Put(block.X);
		writer.Put(block.Y);
		writer.Put(block.Z);
		writer.Put((int)block.Block);
		writer.Put(block.Variant);
		writer.Put(block.IsMaterial);
		writer.Put(block.ConsumeSlot);
		_hostPeer.Send(writer, DeliveryMethod.ReliableOrdered);
	}

	/// <summary>Хост: переводит BlockChange из пространства клиента-отправителя
	/// в серверные координаты (вычитает его персональный offset).</summary>
	public BlockChangePacket UnobfuscateBlockChange(BlockChangePacket packet, int playerId)
	{
		Vector3 offset = GetCoordOffset(playerId);
		return new BlockChangePacket(
			packet.PlayerId,
			packet.X - (int)MathF.Round(offset.X),
			packet.Y - (int)MathF.Round(offset.Y),
			packet.Z - (int)MathF.Round(offset.Z),
			packet.Block, packet.Variant, packet.IsMaterial, packet.ConsumeSlot);
	}


    private void BroadcastToClients(PlayerCommand command, NetPeer except)
    {
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.Command);
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        command.Serialize(bw);
        writer.Put(ms.ToArray());
        _netManager.SendToAll(writer, DeliveryMethod.Unreliable, except);
    }

    /// <summary>Колбэк хоста: вызывается, когда подключается новый игрок
    /// (после выдачи ему id). Нужен, чтобы игра отдала ему конфиг мира.
    /// </summary>
    public Action<int>? OnPlayerJoinedCallback { get; set; }

    private void SendIdAssignment(NetPeer peer, int id)
    {
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.AssignId);
        writer.Put(id);
        peer.Send(writer, DeliveryMethod.ReliableOrdered);
    }

    private void BroadcastPlayerLeft(int id)
    {
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.PlayerLeft);
        writer.Put(id);
        _netManager.SendToAll(writer, DeliveryMethod.ReliableOrdered);
    }

    private NetDataWriter EncodeChat(ChatPacket packet)
    {
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.Chat);
        writer.Put(packet.PlayerId);
        writer.Put(packet.Text);
        return writer;
    }

    private NetDataWriter EncodeBlock(BlockChangePacket block)
    {
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.BlockChange);
        writer.Put(block.PlayerId);
        writer.Put(block.X);
        writer.Put(block.Y);
        writer.Put(block.Z);
        writer.Put((int)block.Block);
        writer.Put(block.Variant);
        writer.Put(block.IsMaterial);
        // Ретрансляция другим клиентам: списание инвентаря — дело актёра,
        // им ConsumeSlot не нужен.
        writer.Put((sbyte)-1);
        return writer;
    }

    public bool TryDequeueCommand(out PlayerCommand command) => _incomingCommands.TryDequeue(out command);

    public bool TryDequeueDisconnectedPlayer(out int playerId) => _disconnectedPlayers.TryDequeue(out playerId);

    public bool TryDequeueChat(out ChatPacket chat) => _incomingChat.TryDequeue(out chat);

    public bool TryDequeueBlockChange(out BlockChangePacket block) => _incomingBlocks.TryDequeue(out block);

    public bool TryDequeueJump(out int playerId) => _incomingJumps.TryDequeue(out playerId);

    public bool TryDequeueDamage(out DamagePacket damage) => _incomingDamage.TryDequeue(out damage);

    public bool TryDequeueDeath(out DeathPacket death) => _incomingDeaths.TryDequeue(out death);

    public bool TryDequeueRespawn(out RespawnPacket respawn) => _incomingRespawns.TryDequeue(out respawn);

    public bool TryDequeueShot(out ShotPacket shot) => _incomingShots.TryDequeue(out shot);

    public bool TryDequeueServerState(out ServerStatePacket state) => _incomingServerStates.TryDequeue(out state);

    public bool TryDequeueItemDrop(out ItemDropPacket drop) => _incomingItemDrops.TryDequeue(out drop);

    public void SendItemDrop(ItemDropPacket drop)
    {
        if (LocalPlayerId < 0) return;
        if (_isHost)
        {
            // Хост сам спавнит предмет у себя (его дроп уже авторитетен):
            // выдаём сетевой id и рассылаем ВСЕМ клиентам с этим id.
            // Отправитель-клиент при этом тоже получает эхо со своим id —
            // по нему он «усыновляет» своё предсказанное существо.
            foreach (var kv in _peerIds)
            {
                Vector3 offset = GetCoordOffset(kv.Value);
                var shifted = new ItemDropPacket(drop.Position + offset, drop.Block, drop.Item, drop.Count, drop.Velocity, drop.NetId);
                var writer = new NetDataWriter();
                writer.Put((byte)PacketType.ItemDrop);
                using var ms = new MemoryStream();
                using var bw = new BinaryWriter(ms);
                shifted.Serialize(bw);
                writer.Put(ms.ToArray());
                kv.Key.Send(writer, DeliveryMethod.ReliableOrdered);
            }
            return;
        }
        // Клиент → хост: ЗАЯВКА на дроп (NetId=0). Хост проверит, что у
        // игрока реально есть эти предметы, спишет их и разошлёт спавн
        // с настоящим id.
        var w = new NetDataWriter();
        w.Put((byte)PacketType.ItemDrop);
        using var msw = new MemoryStream();
        using var bww = new BinaryWriter(msw);
        drop.Serialize(bww);
        w.Put(msw.ToArray());
        if (_hostPeer != null)
            _hostPeer.Send(w, DeliveryMethod.ReliableOrdered);
    }

    public void SendAction(PlayerActionPacket action)
    {
        if (LocalPlayerId < 0) return;
        if (_isHost) return;
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.Action);
        writer.Put(action.PlayerId);
        writer.Put((byte)action.Action);
        writer.Put(action.SelectedSlot);
        if (_hostPeer != null)
            _hostPeer.Send(writer, DeliveryMethod.ReliableOrdered);
    }

    public bool TryDequeueAction(out PlayerActionPacket action) => _incomingActions.TryDequeue(out action);

    public void SendGameModeRequest(GameMode mode)
    {
        if (LocalPlayerId < 0 || _isHost || _hostPeer == null) return;
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.GameModeRequest);
        writer.Put(LocalPlayerId);
        writer.Put((byte)mode);
        _hostPeer.Send(writer, DeliveryMethod.ReliableOrdered);
    }

    /// <summary>Хост: рассылает всем авторитетный режим игрока (и себе
    /// локально его не нужно — хост применил его сам).</summary>
    public void SendGameModeSet(int playerId, GameMode mode)
    {
        if (!_isHost || LocalPlayerId < 0) return;
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.GameModeSet);
        writer.Put(playerId);
        writer.Put((byte)mode);
        _netManager.SendToAll(writer, DeliveryMethod.ReliableOrdered);
    }

    public bool TryDequeueGameModeRequest(out GameModeRequestPacket request) => _incomingGameModeRequests.TryDequeue(out request);

    public bool TryDequeueGameModeSet(out GameModeSetPacket set) => _incomingGameModeSets.TryDequeue(out set);

    public void SendInventoryAction(InventoryActionPacket action)
    {
        if (LocalPlayerId < 0 || _isHost || _hostPeer == null) return;
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.InventoryAction);
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        action.Serialize(bw);
        writer.Put(ms.ToArray());
        _hostPeer.Send(writer, DeliveryMethod.ReliableOrdered);
    }

    /// <summary>Хост: персональный авторитетный снапшот инвентаря игроку.</summary>
    public void SendInventorySnapshot(int playerId, InventorySnapshotPacket snapshot)
    {
        if (!_isHost || LocalPlayerId < 0) return;
        foreach (var kv in _peerIds)
        {
            if (kv.Value != playerId) continue;
            var writer = new NetDataWriter();
            writer.Put((byte)PacketType.InventorySnapshot);
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            snapshot.Serialize(bw);
            writer.Put(ms.ToArray());
            kv.Key.Send(writer, DeliveryMethod.ReliableOrdered);
            return;
        }
    }

    public void SendItemPickupClaim(int netId)
    {
        if (LocalPlayerId < 0 || _isHost || _hostPeer == null) return;
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.ItemPickup);
        writer.Put(netId);
        _hostPeer.Send(writer, DeliveryMethod.ReliableOrdered);
    }

    /// <summary>Хост: всем, что предмет netId исчез из мира.</summary>
    public void SendItemRemove(int netId)
    {
        if (!_isHost || LocalPlayerId < 0) return;
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.ItemRemove);
        writer.Put(netId);
        _netManager.SendToAll(writer, DeliveryMethod.ReliableOrdered);
    }

    public bool TryDequeueInventoryAction(out int playerId, out InventoryActionPacket action)
    {
        if (_incomingInventoryActions.TryDequeue(out var entry))
        {
            playerId = entry.PlayerId;
            action = entry.Action;
            return true;
        }
        playerId = -1;
        action = default;
        return false;
    }

    public bool TryDequeueInventorySnapshot(out int playerId, out InventorySnapshotPacket snapshot)
    {
        if (_incomingInventorySnapshots.TryDequeue(out var entry))
        {
            playerId = entry.PlayerId;
            snapshot = entry.Snapshot;
            return true;
        }
        playerId = -1;
        snapshot = default;
        return false;
    }

    public bool TryDequeueItemPickupClaim(out int playerId, out int netId)
    {
        if (_incomingItemPickups.TryDequeue(out var entry))
        {
            playerId = entry.PlayerId;
            netId = entry.NetId;
            return true;
        }
        playerId = -1;
        netId = -1;
        return false;
    }

    public bool TryDequeueItemRemove(out int netId) => _incomingItemRemoves.TryDequeue(out netId);

    /// <summary>Хост: клиентская заявка на дроп предметов.</summary>
    public bool TryDequeueItemDropRequest(out int dropperId, out ItemDropPacket packet)
    {
        if (_incomingItemDropRequests.TryDequeue(out var entry))
        {
            dropperId = entry.DropperId;
            packet = entry.Packet;
            return true;
        }
        dropperId = -1;
        packet = default;
        return false;
    }

    public void SendSpawnRequest(int playerId)
    {
        if (LocalPlayerId < 0) return;
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.SpawnRequest);
        writer.Put(playerId);
        if (_isHost)
        {
            _incomingSpawnRequests.Enqueue(new SpawnRequestPacket(playerId));
        }
        else if (_hostPeer != null)
        {
            _hostPeer.Send(writer, DeliveryMethod.ReliableOrdered);
        }
    }

    public bool TryDequeueSpawnRequest(out SpawnRequestPacket request) => _incomingSpawnRequests.TryDequeue(out request);

    /// <summary>
    /// Round-trip time (ms) to the given player, or 0 for the local/host player.
    /// Used by the host for shot lag compensation.
    /// </summary>
    public int GetRtt(int playerId)
    {
        _playerRtt.TryGetValue(playerId, out int rtt);
        return rtt;
    }

    public void SendShot(ShotPacket shot)
    {
        if (LocalPlayerId < 0) return;
        if (_isHost)
        {
            // Хост обрабатывает свой выстрел локально (server-authoritative)
            // и рассылает трейсер клиентам с ИХ персональными сдвигами.
            _incomingShots.Enqueue(shot);
            BroadcastShot(shot, excludeId: shot.ShooterId);
            return;
        }
        var w = new NetDataWriter();
        w.Put((byte)PacketType.Shot);
        using var msw = new MemoryStream();
        using var bww = new BinaryWriter(msw);
        shot.Serialize(bww);
        w.Put(msw.ToArray());
        if (_hostPeer != null)
            _hostPeer.Send(w, DeliveryMethod.ReliableUnordered);
    }

    /// <summary>
    /// Хост: рассылает выстрел всем подключённым клиентам (кроме стрелка),
    /// сдвигая origin на персональный offset каждого получателя.
    /// </summary>
    private void BroadcastShot(ShotPacket shot, int excludeId)
    {
        foreach (var kv in _peerIds)
        {
            if (kv.Value == excludeId) continue;
            Vector3 offset = GetCoordOffset(kv.Value);
            var shifted = new ShotPacket(shot.ShooterId, shot.Origin + offset, shot.Direction, shot.WeaponId, shot.Rtt);
            var writer = new NetDataWriter();
            writer.Put((byte)PacketType.Shot);
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            shifted.Serialize(bw);
            writer.Put(ms.ToArray());
            kv.Key.Send(writer, DeliveryMethod.ReliableUnordered);
        }
    }

    public void SendDamage(int targetId, float amount, int attackerId)
    {
        if (LocalPlayerId < 0) return;
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.Damage);
        writer.Put(targetId);
        writer.Put(amount);
        writer.Put(attackerId);
        if (_isHost)
            _netManager.SendToAll(writer, DeliveryMethod.ReliableUnordered);
        else if (_hostPeer != null)
            _hostPeer.Send(writer, DeliveryMethod.ReliableUnordered);
    }

    public void SendDeath(int playerId, int attackerId)
    {
        if (LocalPlayerId < 0) return;
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.Death);
        writer.Put(playerId);
        writer.Put(attackerId);
        if (_isHost)
            _netManager.SendToAll(writer, DeliveryMethod.ReliableOrdered);
        else if (_hostPeer != null)
            _hostPeer.Send(writer, DeliveryMethod.ReliableOrdered);
    }

    public void SendRespawn(int playerId, Vector3 spawn)
    {
        if (LocalPlayerId < 0) return;
        if (_isHost)
        {
            // Per-recipient: точка спавна сдвигается на offset получателя.
            foreach (var kv in _peerIds)
            {
                Vector3 offset = GetCoordOffset(kv.Value);
                var writer = new NetDataWriter();
                writer.Put((byte)PacketType.Respawn);
                using var ms = new MemoryStream();
                using var bw = new BinaryWriter(ms);
                new RespawnPacket(playerId, spawn + offset).Serialize(bw);
                writer.Put(ms.ToArray());
                kv.Key.Send(writer, DeliveryMethod.ReliableOrdered);
            }
            return;
        }
        var w = new NetDataWriter();
        w.Put((byte)PacketType.Respawn);
        using var msw = new MemoryStream();
        using var bww = new BinaryWriter(msw);
        new RespawnPacket(playerId, spawn).Serialize(bww);
        w.Put(msw.ToArray());
        if (_hostPeer != null)
            _hostPeer.Send(w, DeliveryMethod.ReliableOrdered);
    }

    public void SendServerState(ServerStatePacket packet)
    {
        if (!_isHost) return;
        // Каждому клиенту отправляем позиции, сдвинутые на ЕГО персональный
        // обфусцированный offset — так клиент (и его F3-экран) видит только
        // обфусцированные координаты, а реальные остаются на сервере.
		foreach (var kv in _peerIds)
		{
			Vector3 offset = GetCoordOffset(kv.Value);
			var shifted = new ServerPlayerState[packet.Players.Length];
			for (int i = 0; i < packet.Players.Length; i++)
			{
				var p = packet.Players[i];
				shifted[i] = new ServerPlayerState(p.PlayerId, p.Position + offset, p.Velocity, p.IsGrounded, p.IsDead);
			}
			var writer = new NetDataWriter();
			writer.Put((byte)PacketType.ServerState);
			using var ms = new MemoryStream();
			using var bw = new BinaryWriter(ms);
			// Версия сдвига: клиент ей отличает пришедший пакет от возможной
			// ротации offset'а, случившейся в полёте (полный ресет пространства).
			new ServerStatePacket(shifted, _coordOffsetVersion).Serialize(bw);
			writer.Put(ms.ToArray());
			kv.Key.Send(writer, DeliveryMethod.Unreliable);
		}
    }

    /// <summary>Хост: сообщает клиенту параметры мира (дистанцию симуляции
    /// и др.), которые тот обязан применить вместо своих настроек.</summary>
    public void SendServerConfig(int playerId, ServerConfigPacket config)
    {
        if (!_isHost || LocalPlayerId < 0) return;
        foreach (var kv in _peerIds)
        {
            if (kv.Value != playerId) continue;
            var writer = new NetDataWriter();
            writer.Put((byte)PacketType.ServerConfig);
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            config.Serialize(bw);
            writer.Put(ms.ToArray());
            kv.Key.Send(writer, DeliveryMethod.ReliableOrdered);
            return;
        }
    }

    /// <summary>Хост: отправляет клиенту полные воксельные данные чанка,
    /// сдвинув координаты на персональный offset получателя. Инициатива
    /// всегда у сервера — клиент ничего не запрашивает.</summary>
    public void SendChunkData(int playerId, Vector3Int serverCoord, uint[] voxelData)
    {
        if (!_isHost || LocalPlayerId < 0) return;
        foreach (var kv in _peerIds)
        {
            if (kv.Value != playerId) continue;
			Vector3 offset = GetCoordOffset(playerId);
			int ox = (int)MathF.Round(offset.X / Chunk.Size);
			int oy = (int)MathF.Round(offset.Y / Chunk.Size);
			int oz = (int)MathF.Round(offset.Z / Chunk.Size);
			// Храним версию ротации offset'а рядом с чанком: клиент, увидев
			// несовпадение с прошлым значением, бросает старое пространство до
			// того, как успеет отрендерить кусок «чужого» мира поверх своего.
			var packet = new ChunkDataPacket(serverCoord.X + ox, serverCoord.Y + oy, serverCoord.Z + oz, voxelData, _coordOffsetVersion);
			var writer = new NetDataWriter();
            writer.Put((byte)PacketType.ChunkData);
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            packet.Serialize(bw);
            writer.Put(ms.ToArray());
            kv.Key.Send(writer, DeliveryMethod.ReliableOrdered);
            return;
        }
    }

    public bool TryDequeueServerConfig(out ServerConfigPacket config) => _incomingServerConfigs.TryDequeue(out config);

    public bool TryDequeueChunkData(out ChunkDataPacket chunk) => _incomingChunks.TryDequeue(out chunk);

    public void Dispose()
    {
        DisposeCoordRng();
        _netManager.Stop();
    }

    private bool IsPlayerDead(int playerId)
    {
        return IsPlayerDeadCallback != null && IsPlayerDeadCallback(playerId);
    }

    private enum PacketType : byte
    {
        Command = 1,
        AssignId = 2,
        PlayerLeft = 3,
        Chat = 4,
        BlockChange = 5,
        JumpEvent = 6,
        Damage = 8,
        Shot = 9,
        Death = 10,
        Respawn = 11,
        ServerState = 12,
        ItemDrop = 13,
        Action = 14,
        SpawnRequest = 15,
        ServerConfig = 16,
        // 17 — раньше был ChunkRequest, больше не используется: сервер сам шлёт чанки.
        ChunkData = 18,
        GameModeRequest = 19,
        GameModeSet = 20,
        InventorySnapshot = 21,
        InventoryAction = 22,
        ItemPickup = 23,
        ItemRemove = 24
    }

    public void OnPeerConnected(NetPeer peer)
    {
        if (_isHost)
        {
            int assignedId = _nextId++;
            _peerIds[peer] = assignedId;
            GetCoordOffset(assignedId); // сразу выдаём персональный сдвиг
            SendIdAssignment(peer, assignedId);
            OnPlayerJoinedCallback?.Invoke(assignedId);
            Status = "Player " + assignedId + " connected";
        }
        else
        {
            Connected = true;
            Status = "Connected";
        }
    }

    public void OnPeerDisconnected(NetPeer peer, DisconnectInfo disconnectInfo)
    {
        if (_isHost)
        {
            if (_peerIds.TryGetValue(peer, out int leftId))
            {
                _peerIds.Remove(peer);
                _playerRtt.Remove(leftId);
                RemoveCoordOffset(leftId);
                _blockChangeBudget.Remove(leftId);
                _itemDropBudget.Remove(leftId);
                _spawnRequestBudget.Remove(leftId);
                _itemPickupBudget.Remove(leftId);
                _disconnectedPlayers.Enqueue(leftId);
                BroadcastPlayerLeft(leftId);
                Status = "Player " + leftId + " disconnected";
            }
        }
        else
        {
            Connected = false;
            HostLost = true;
            Status = "Disconnected: " + disconnectInfo.Reason;
        }
    }

    public void OnNetworkError(IPEndPoint endPoint, SocketError socketError)
    {
        Status = "Network error: " + socketError;
    }

    public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channelNumber, DeliveryMethod deliveryMethod)
    {
        try
        {
            var type = (PacketType)reader.GetByte();
            if (type == PacketType.AssignId)
            {
                int id = reader.GetInt();
                if (!_isHost)
                {
                    LocalPlayerId = id;
                    Status = "Assigned id " + id;
                }
                return;
            }
            if (type == PacketType.PlayerLeft)
            {
                int leftId = reader.GetInt();
                if (!_isHost)
                {
                    _disconnectedPlayers.Enqueue(leftId);
                }
                return;
            }
            if (type == PacketType.Chat)
            {
                int senderId = reader.GetInt();
                string text = reader.GetString();
                if (_isHost)
                {
                    if (!_peerIds.TryGetValue(peer, out int assignedId))
                    {
                        return;
                    }
                    // Rewrite sender to prevent impersonation.
                    senderId = assignedId;
                    // Cap chat length to prevent abuse.
                    if (text.Length > 500)
                        text = text.Substring(0, 500);
                    var packet = new ChatPacket(senderId, text);
                    _netManager.SendToAll(EncodeChat(packet), DeliveryMethod.ReliableOrdered, peer);
                    _incomingChat.Enqueue(packet);
                }
                else
                {
                    _incomingChat.Enqueue(new ChatPacket(senderId, text));
                }
                return;
            }
            if (type == PacketType.BlockChange)
            {
                int playerId = reader.GetInt();
                int x = reader.GetInt();
                int y = reader.GetInt();
                int z = reader.GetInt();
                var blockId = (BlockId)reader.GetInt();
                ushort variant = reader.GetUShort();
                bool isMaterial = reader.GetBool();
                sbyte consumeSlot = reader.GetSByte();
                if (_isHost)
                {
                    // Server-authoritative: клиент присылает ПРЕДЛОЖЕНИЕ об
                    // изменении блока. Берём его id из peer'а (не позволяем
                    // подделать чужой) и кладём в очередь. Обработку и
                    // ретрансляцию делает Game.ApplyClientBlockChange.
                    if (!_peerIds.TryGetValue(peer, out int assignedId))
                    {
                        return;
                    }
                    // Антифлуд: лимит изменений блоков на игрока в секунду.
                    if (!TryConsumeBudget(_blockChangeBudget, assignedId, MaxBlockChangesPerSecond))
                    {
                        return;
                    }
                    _incomingBlocks.Enqueue(new BlockChangePacket(assignedId, x, y, z, blockId, variant, isMaterial, consumeSlot));
                    return;
                }
                // Клиент: применить авторитетное изменение от хоста.
                _incomingBlocks.Enqueue(new BlockChangePacket(playerId, x, y, z, blockId, variant, isMaterial, consumeSlot));
                return;
            }
            if (type == PacketType.JumpEvent)
            {
                int jumpId = reader.GetInt();
                if (_isHost)
                {
                    if (!_peerIds.TryGetValue(peer, out int assignedId))
                    {
                        return;
                    }
                    if (IsPlayerDead(assignedId))
                    {
                        return;
                    }
                    jumpId = assignedId;
                    var writer = new NetDataWriter();
                    writer.Put((byte)PacketType.JumpEvent);
                    writer.Put(jumpId);
                    _netManager.SendToAll(writer, DeliveryMethod.ReliableUnordered, peer);
                }
                _incomingJumps.Enqueue(jumpId);
                return;
            }
            if (type == PacketType.Command)
            {
                var data = reader.GetRemainingBytes();
                using var ms = new MemoryStream(data);
                using var br = new BinaryReader(ms);
                var cmd = PlayerCommand.Deserialize(br);
                if (_isHost)
                {
                    if (!_peerIds.TryGetValue(peer, out int assignedId))
                    {
                        return;
                    }
                    if (IsPlayerDead(assignedId))
                    {
                        return;
                    }
                    var rewritten = new PlayerCommand(assignedId, cmd.Input);
                    BroadcastToClients(rewritten, peer);
                    _incomingCommands.Enqueue(rewritten);
                }
                else
                {
                    _incomingCommands.Enqueue(cmd);
                }
                return;
            }
            if (type == PacketType.Shot)
            {
                var data = reader.GetRemainingBytes();
                using var ms = new MemoryStream(data);
                using var br = new BinaryReader(ms);
                var shot = ShotPacket.Deserialize(br);
                if (_isHost)
                {
                    if (!_peerIds.TryGetValue(peer, out int assignedId) || assignedId != shot.ShooterId)
                    {
                        return;
                    }
                    if (IsPlayerDead(assignedId))
                    {
                        return;
                    }
                    // Capture the shooter's RTT so the host can rewind victim
                    // positions to match what the shooter saw (lag compensation).
                    if (_playerRtt.TryGetValue(assignedId, out int rtt))
                        shot = new ShotPacket(shot.ShooterId, shot.Origin, shot.Direction, shot.WeaponId, rtt);
                    // Клиент присылает origin в своём обфусцированном пространстве —
                    // снимаем его персональный сдвиг, чтобы попасть в реальные координаты.
                    shot = new ShotPacket(shot.ShooterId, shot.Origin - GetCoordOffset(assignedId), shot.Direction, shot.WeaponId, shot.Rtt);
                    // Server resolves the hit authoritatively and rebroadcasts
                    // the resulting damage to every client (including the shooter).
                    _incomingShots.Enqueue(shot);
                    // Трейсер для остальных клиентов — с их персональными сдвигами.
                    BroadcastShot(shot, excludeId: assignedId);
                }
                else
                {
                    _incomingShots.Enqueue(shot);
                }
                return;
            }
            if (type == PacketType.Damage)
            {
                int targetId = reader.GetInt();
                float amount = reader.GetFloat();
                int attackerId = reader.GetInt();
                if (_isHost)
                {
                    // Server-authoritative: damage is ONLY applied via
                    // ResolveShots (server raycast). Ignore all client-sent
                    // damage packets.
                    return;
                }
                _incomingDamage.Enqueue(new DamagePacket(targetId, amount, attackerId));
                return;
            }
            if (type == PacketType.Death)
            {
                int deadId = reader.GetInt();
                int killerId = reader.GetInt();
                if (_isHost)
                {
                    // Server-authoritative: death is only determined by
                    // ResolveShots when health drops to 0.
                    return;
                }
                _incomingDeaths.Enqueue(new DeathPacket(deadId, killerId));
                return;
            }
			if (type == PacketType.Respawn)
			{
				if (_isHost)
				{
					// Server-authoritative: respawns are only triggered by
					// TickRespawn on the host.
					return;
				}
				var data = reader.GetRemainingBytes();
				using var ms = new MemoryStream(data);
				using var br = new BinaryReader(ms);
				var respawn = RespawnPacket.Deserialize(br);
				JoinWorldReady = true;
				_incomingRespawns.Enqueue(respawn);
				return;
			}
			if (type == PacketType.ServerState)
			{
				var data = reader.GetRemainingBytes();
				using var ms = new MemoryStream(data);
				using var br = new BinaryReader(ms);
				var state = ServerStatePacket.Deserialize(br);
				if (_isHost)
				{
					// Host does not receive its own server state; ignore.
					return;
				}
			if (state.CoordOffsetVersion > _remoteCoordOffsetVersion)
				_remoteCoordOffsetVersion = state.CoordOffsetVersion;
			JoinWorldReady = true;
			_incomingServerStates.Enqueue(state);
			return;
		}
            if (type == PacketType.ItemDrop)
            {
                var data = reader.GetRemainingBytes();
                using var ms = new MemoryStream(data);
                using var br = new BinaryReader(ms);
                var drop = ItemDropPacket.Deserialize(br);
                if (_isHost)
                {
                    // Клиентская ЗАЯВКА на дроп: сервер проверит по
                    // авторитетному инвентарю отправителя, спишет предметы и
                    // сам разошлёт спавн с выданным id.
                    if (!_peerIds.TryGetValue(peer, out int dropperId))
                    {
                        return;
                    }
                    if (!TryConsumeBudget(_itemDropBudget, dropperId, MaxItemDropsPerSecond))
                    {
                        return;
                    }
                    _incomingItemDropRequests.Enqueue((dropperId, drop));
                    return;
                }
                // Клиент: авторитетный спавн от хоста (с сетевым id).
                _incomingItemDrops.Enqueue(drop);
                return;
            }
            if (type == PacketType.Action)
            {
                int actionPlayerId = reader.GetInt();
                var actionType = (PlayerActionType)reader.GetByte();
                int selectedSlot = reader.GetInt();
                if (_isHost)
                {
                    if (!_peerIds.TryGetValue(peer, out int assignedId))
                    {
                        return;
                    }
                    if (IsPlayerDead(assignedId))
                    {
                        return;
                    }
                    // Антифлуд: ломание — тяжёлая операция на сервере
                    // (raycast + падение дерева + дропы).
                    if (!TryConsumeBudget(_blockChangeBudget, assignedId, MaxBlockChangesPerSecond))
                    {
                        return;
                    }
                    _incomingActions.Enqueue(new PlayerActionPacket(assignedId, actionType, selectedSlot));
                }
                return;
            }
            if (type == PacketType.SpawnRequest)
            {
                int requestId = reader.GetInt();
                if (_isHost)
                {
                    if (!_peerIds.TryGetValue(peer, out int assignedId))
                    {
                        return;
                    }
                    // Спам спавн-запросами заставляет сервер ресетить поток
                    // чанков и рассылку состояния — лимитируем.
                    if (!TryConsumeBudget(_spawnRequestBudget, assignedId, MaxSpawnRequestsPerSecond))
                    {
                        return;
                    }
                    _incomingSpawnRequests.Enqueue(new SpawnRequestPacket(assignedId));
                }
                return;
            }
            if (type == PacketType.ServerConfig)
            {
                if (_isHost) return; // конфиг отправляет только хост, самому он не нужен
                var cfgData = reader.GetRemainingBytes();
                using var cfgMs = new MemoryStream(cfgData);
                using var cfgBr = new BinaryReader(cfgMs);
                _incomingServerConfigs.Enqueue(ServerConfigPacket.Deserialize(cfgBr));
                return;
            }
            if (type == PacketType.GameModeRequest)
            {
                // Клиент → хост. Id берём из peer'а: клиент не может попросить
                // смену режима для кого-то другого.
                reader.GetInt();
                var requestedMode = (GameMode)reader.GetByte();
                if (requestedMode is not (GameMode.Survival or GameMode.Creative or GameMode.Spectator))
                    return;
                if (!_isHost) return;
                if (!_peerIds.TryGetValue(peer, out int requesterId))
                    return;
                _incomingGameModeRequests.Enqueue(new GameModeRequestPacket(requesterId, requestedMode));
                return;
            }
            if (type == PacketType.GameModeSet)
            {
                // Хост → клиент. Хост сам знает свои режимы — игнорируем.
                if (_isHost) return;
                int modePlayerId = reader.GetInt();
                var setMode = (GameMode)reader.GetByte();
                if (setMode is not (GameMode.Survival or GameMode.Creative or GameMode.Spectator))
                    return;
                _incomingGameModeSets.Enqueue(new GameModeSetPacket(modePlayerId, setMode));
                return;
            }
            if (type == PacketType.InventoryAction)
            {
                // Клиент → хост: операция над инвентарём. Id берём из peer'а:
                // клиент не может менять чужой инвентарь.
                if (!_isHost) return;
                if (!_peerIds.TryGetValue(peer, out int actorId)) return;
                if (IsPlayerDead(actorId)) return;
                var data = reader.GetRemainingBytes();
                using var iaMs = new MemoryStream(data);
                using var iaBr = new BinaryReader(iaMs);
                _incomingInventoryActions.Enqueue((actorId, InventoryActionPacket.Deserialize(iaBr)));
                return;
            }
            if (type == PacketType.InventorySnapshot)
            {
                if (_isHost) return; // снапшоты пишет только хост
                int snapPlayerId = reader.GetInt();
                var data = reader.GetRemainingBytes();
                using var snMs = new MemoryStream(data);
                using var snBr = new BinaryReader(snMs);
                try
                {
                    var snapshot = InventorySnapshotPacket.Deserialize(snBr);
                    _incomingInventorySnapshots.Enqueue((snapPlayerId, snapshot));
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("[Multiplayer] Bad inventory snapshot: " + ex.Message);
                }
                return;
            }
            if (type == PacketType.ItemPickup)
            {
                if (!_isHost) return;
                if (!_peerIds.TryGetValue(peer, out int claimerId)) return;
                int netId = reader.GetInt();
                if (netId <= 0) return;
                if (!TryConsumeBudget(_itemPickupBudget, claimerId, MaxItemPickupsPerSecond)) return;
                _incomingItemPickups.Enqueue((claimerId, netId));
                return;
            }
            if (type == PacketType.ItemRemove)
            {
                if (_isHost) return;
                _incomingItemRemoves.Enqueue(reader.GetInt());
                return;
            }
			if (type == PacketType.ChunkData)
			{
				if (_isHost) return; // хост сам гоняет мир, по сети чанки не получает
				var data = reader.GetRemainingBytes();
				using var ms = new MemoryStream(data);
				using var br = new BinaryReader(ms);
				var chunk = ChunkDataPacket.Deserialize(br);
			// Версия offset'а жёстко из пакета: даже если до этого не пришёл
			// ни один ServerState, первый же чанк сообщит о ротации.
			if (chunk.CoordOffsetVersion > _remoteCoordOffsetVersion)
				_remoteCoordOffsetVersion = chunk.CoordOffsetVersion;
			JoinWorldReady = true;
			_incomingChunks.Enqueue(chunk);
			return;
		}
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[Multiplayer] Receive error: " + ex.Message);
        }
    }

    public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType)
    {
    }

    public void OnNetworkLatencyUpdate(NetPeer peer, int latency)
    {
        if (_peerIds.TryGetValue(peer, out int id))
            _playerRtt[id] = latency;
    }

    public void OnConnectionRequest(ConnectionRequest request)
    {
        request.AcceptIfKey("factoryzation");
    }
}