using System;
using System.Numerics;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using LiteNetLib.Utils;
using Factoryzation.Core.World;

namespace Factoryzation.Core.Networking;

public sealed class MultiplayerPeer : IDisposable, INetEventListener
{
    private readonly NetManager _netManager;
    private readonly bool _isHost;
    private NetPeer? _hostPeer;
    private readonly Dictionary<NetPeer, int> _peerIds = new();
    private readonly Dictionary<int, int> _playerRtt = new();
    private int _nextId = 1;

    public int LocalPlayerId { get; private set; }
    public bool Connected { get; private set; }
    public bool HostLost { get; private set; }
    public string Status { get; private set; } = "Idle";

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
    private readonly ConcurrentQueue<PlayerStatePacket> _incomingStates = new();
    private readonly ConcurrentQueue<DamagePacket> _incomingDamage = new();
    private readonly ConcurrentQueue<DeathPacket> _incomingDeaths = new();
    private readonly ConcurrentQueue<RespawnPacket> _incomingRespawns = new();
    private readonly ConcurrentQueue<ShotPacket> _incomingShots = new();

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

    public void PollEvents()
    {
        _netManager.PollEvents();
        _netManager.NatPunchEnabled = false;
    }

    public void Update()
    {
        _netManager.PollEvents();
    }

    public void SendCommand(PlayerCommand command)
    {
        if (LocalPlayerId < 0) return; // not yet assigned
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.Command);
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        command.Serialize(bw);
        writer.Put(ms.ToArray());
        if (_isHost)
        {
            _netManager.SendToAll(writer, DeliveryMethod.Unreliable);
        }
        else if (_hostPeer != null)
        {
            _hostPeer.Send(writer, DeliveryMethod.Unreliable);
        }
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
        if (LocalPlayerId < 0) return;
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.BlockChange);
        writer.Put(block.X);
        writer.Put(block.Y);
        writer.Put(block.Z);
        writer.Put((int)block.Block);
        writer.Put(block.Variant);
        writer.Put(block.IsMaterial);
        if (_isHost)
            _netManager.SendToAll(writer, DeliveryMethod.ReliableOrdered);
        else if (_hostPeer != null)
            _hostPeer.Send(writer, DeliveryMethod.ReliableOrdered);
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
        writer.Put(block.X);
        writer.Put(block.Y);
        writer.Put(block.Z);
        writer.Put((int)block.Block);
        writer.Put(block.Variant);
        writer.Put(block.IsMaterial);
        return writer;
    }

    public bool TryDequeueCommand(out PlayerCommand command) => _incomingCommands.TryDequeue(out command);

    public bool TryDequeueDisconnectedPlayer(out int playerId) => _disconnectedPlayers.TryDequeue(out playerId);

    public bool TryDequeueChat(out ChatPacket chat) => _incomingChat.TryDequeue(out chat);

    public bool TryDequeueBlockChange(out BlockChangePacket block) => _incomingBlocks.TryDequeue(out block);

    public bool TryDequeueJump(out int playerId) => _incomingJumps.TryDequeue(out playerId);

    public bool TryDequeuePlayerState(out PlayerStatePacket state) => _incomingStates.TryDequeue(out state);

    public bool TryDequeueDamage(out DamagePacket damage) => _incomingDamage.TryDequeue(out damage);

    public bool TryDequeueDeath(out DeathPacket death) => _incomingDeaths.TryDequeue(out death);

    public bool TryDequeueRespawn(out RespawnPacket respawn) => _incomingRespawns.TryDequeue(out respawn);

    public bool TryDequeueShot(out ShotPacket shot) => _incomingShots.TryDequeue(out shot);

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
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.Shot);
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        shot.Serialize(bw);
        writer.Put(ms.ToArray());
        if (_isHost)
        {
            // Host resolves its own shot locally so hit detection stays server-authoritative.
            _incomingShots.Enqueue(shot);
            _netManager.SendToAll(writer, DeliveryMethod.ReliableUnordered);
        }
        else if (_hostPeer != null)
        {
            _hostPeer.Send(writer, DeliveryMethod.ReliableUnordered);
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
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.Respawn);
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        new RespawnPacket(playerId, spawn).Serialize(bw);
        writer.Put(ms.ToArray());
        if (_isHost)
            _netManager.SendToAll(writer, DeliveryMethod.ReliableOrdered);
        else if (_hostPeer != null)
            _hostPeer.Send(writer, DeliveryMethod.ReliableOrdered);
    }

    public void SendPlayerState(int playerId, Vector3 position, Vector3 velocity, bool reliable = true)
    {
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.PlayerState);
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        new PlayerStatePacket(playerId, position, velocity).Serialize(bw);
        writer.Put(ms.ToArray());
        var method = reliable ? DeliveryMethod.ReliableUnordered : DeliveryMethod.Unreliable;
        if (_isHost)
            _netManager.SendToAll(writer, method);
        else if (_hostPeer != null)
            _hostPeer.Send(writer, method);
    }

    private NetDataWriter EncodePlayerState(PlayerStatePacket state)
    {
        var writer = new NetDataWriter();
        writer.Put((byte)PacketType.PlayerState);
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        state.Serialize(bw);
        writer.Put(ms.ToArray());
        return writer;
    }

    public void Dispose()
    {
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
        PlayerState = 7,
        Damage = 8,
        Shot = 9,
        Death = 10,
        Respawn = 11
    }

    public void OnPeerConnected(NetPeer peer)
    {
        if (_isHost)
        {
            int assignedId = _nextId++;
            _peerIds[peer] = assignedId;
            SendIdAssignment(peer, assignedId);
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
                var packet = new ChatPacket(senderId, text);
                if (_isHost)
                {
                    _netManager.SendToAll(EncodeChat(packet), DeliveryMethod.ReliableOrdered, peer);
                }
                _incomingChat.Enqueue(packet);
                return;
            }
            if (type == PacketType.BlockChange)
            {
                var block = new BlockChangePacket(
                    reader.GetInt(), reader.GetInt(), reader.GetInt(),
                    (BlockId)reader.GetInt(), reader.GetUShort(), reader.GetBool());
                if (_isHost)
                {
                    _netManager.SendToAll(EncodeBlock(block), DeliveryMethod.ReliableOrdered, peer);
                }
                _incomingBlocks.Enqueue(block);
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
            }
            if (type == PacketType.PlayerState)
            {
                var data = reader.GetRemainingBytes();
                using var ms = new MemoryStream(data);
                using var br = new BinaryReader(ms);
                var state = PlayerStatePacket.Deserialize(br);
                if (_isHost)
                {
                    if (!_peerIds.TryGetValue(peer, out int assignedId) || assignedId != state.PlayerId)
                    {
                        return;
                    }
                    if (IsPlayerDead(assignedId))
                    {
                        return;
                    }
                    _netManager.SendToAll(EncodePlayerState(state), DeliveryMethod.ReliableUnordered, peer);
                }
                _incomingStates.Enqueue(state);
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
                    // Server resolves the hit authoritatively and rebroadcasts
                    // the resulting damage to every client (including the shooter).
                    _incomingShots.Enqueue(shot);
                }
                else
                {
                    _incomingShots.Enqueue(shot);
                }
            }
            if (type == PacketType.Damage)
            {
                int targetId = reader.GetInt();
                float amount = reader.GetFloat();
                int attackerId = reader.GetInt();
                var damage = new DamagePacket(targetId, amount, attackerId);
                if (_isHost)
                {
                    if (!_peerIds.TryGetValue(peer, out int assignedId) || assignedId != attackerId)
                    {
                        return;
                    }
                    var broadcast = new NetDataWriter();
                    broadcast.Put((byte)PacketType.Damage);
                    broadcast.Put(targetId);
                    broadcast.Put(amount);
                    broadcast.Put(attackerId);
                    _netManager.SendToAll(broadcast, DeliveryMethod.ReliableUnordered, peer);
                }
                _incomingDamage.Enqueue(damage);
                return;
            }
            if (type == PacketType.Death)
            {
                int deadId = reader.GetInt();
                int killerId = reader.GetInt();
                var death = new DeathPacket(deadId, killerId);
                if (_isHost)
                {
                    if (!_peerIds.TryGetValue(peer, out int assignedId) || assignedId != killerId)
                    {
                        return;
                    }
                    var broadcast = new NetDataWriter();
                    broadcast.Put((byte)PacketType.Death);
                    broadcast.Put(deadId);
                    broadcast.Put(killerId);
                    _netManager.SendToAll(broadcast, DeliveryMethod.ReliableOrdered, peer);
                }
                _incomingDeaths.Enqueue(death);
                return;
            }
            if (type == PacketType.Respawn)
            {
                var data = reader.GetRemainingBytes();
                using var ms = new MemoryStream(data);
                using var br = new BinaryReader(ms);
                var respawn = RespawnPacket.Deserialize(br);
                if (_isHost)
                {
                    var broadcast = new NetDataWriter();
                    broadcast.Put((byte)PacketType.Respawn);
                    using var rms = new MemoryStream();
                    using var rbw = new BinaryWriter(rms);
                    respawn.Serialize(rbw);
                    broadcast.Put(rms.ToArray());
                    _netManager.SendToAll(broadcast, DeliveryMethod.ReliableOrdered, peer);
                }
                _incomingRespawns.Enqueue(respawn);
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
