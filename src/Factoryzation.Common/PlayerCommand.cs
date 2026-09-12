using System;
using System.Numerics;
using System.IO;
using Factoryzation.Common;
using Factoryzation.Common.Ecs;
using Factoryzation.Common.Items;
using Factoryzation.Common.Math;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
namespace Factoryzation.Common.Networking;

public readonly struct ChatPacket
{
    public readonly int PlayerId;
    public readonly string Text;

    public ChatPacket(int playerId, string text)
    {
        PlayerId = playerId;
        Text = text;
    }
}

public readonly struct ShotPacket
{
    public readonly int ShooterId;
    public readonly Vector3 Origin;
    public readonly Vector3 Direction;
    public readonly ItemId WeaponId;
    public readonly int Rtt;

    public ShotPacket(int shooterId, Vector3 origin, Vector3 direction, ItemId weaponId, int rtt = 0)
    {
        ShooterId = shooterId;
        Origin = origin;
        Direction = direction;
        WeaponId = weaponId;
        Rtt = rtt;
    }

    public void Serialize(BinaryWriter writer)
    {
        writer.Write(ShooterId);
        writer.Write(Origin.X);
        writer.Write(Origin.Y);
        writer.Write(Origin.Z);
        writer.Write(Direction.X);
        writer.Write(Direction.Y);
        writer.Write(Direction.Z);
        writer.Write((ushort)WeaponId);
        writer.Write(Rtt);
    }

    public static ShotPacket Deserialize(BinaryReader reader)
    {
        int id = reader.ReadInt32();
        var origin = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var dir = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var weapon = (ItemId)reader.ReadUInt16();
        int rtt = reader.ReadInt32();
        return new ShotPacket(id, origin, dir, weapon, rtt);
    }
}

public readonly struct DamagePacket
{
    public readonly int TargetId;
    public readonly float Amount;
    public readonly int AttackerId;

    public DamagePacket(int targetId, float amount, int attackerId)
    {
        TargetId = targetId;
        Amount = amount;
        AttackerId = attackerId;
    }
}

public readonly struct DeathPacket
{
    public readonly int PlayerId;
    public readonly int AttackerId;

    public DeathPacket(int playerId, int attackerId)
    {
        PlayerId = playerId;
        AttackerId = attackerId;
    }
}

public readonly struct RespawnPacket
{
    public readonly int PlayerId;
    public readonly Vector3 Spawn;

    public RespawnPacket(int playerId, Vector3 spawn)
    {
        PlayerId = playerId;
        Spawn = spawn;
    }

    public void Serialize(BinaryWriter writer)
    {
        writer.Write(PlayerId);
        writer.Write(Spawn.X);
        writer.Write(Spawn.Y);
        writer.Write(Spawn.Z);
    }

    public static RespawnPacket Deserialize(BinaryReader reader)
    {
        int id = reader.ReadInt32();
        var spawn = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        return new RespawnPacket(id, spawn);
    }
}

public readonly struct ServerPlayerState
{
    public readonly int PlayerId;
    public readonly Vector3 Position;
    public readonly Vector3 Velocity;
    public readonly bool IsGrounded;
    public readonly bool IsDead;

    public ServerPlayerState(int playerId, Vector3 position, Vector3 velocity, bool isGrounded, bool isDead)
    {
        PlayerId = playerId;
        Position = position;
        Velocity = velocity;
        IsGrounded = isGrounded;
        IsDead = isDead;
    }
}

public readonly struct ServerStatePacket
{
    public readonly ServerPlayerState[] Players;
    // Счётчик ротаций обфусцированного offset'а на момент отправки. Клиент
    // использует его, чтобы узнать о смене пространства (см. Game: при
    // изменении версии мир целиком сбрасывается).
    public readonly int CoordOffsetVersion;

    public ServerStatePacket(ServerPlayerState[] players, int coordOffsetVersion = 0)
    {
        Players = players;
        CoordOffsetVersion = coordOffsetVersion;
    }

    public void Serialize(BinaryWriter writer)
    {
        writer.Write(CoordOffsetVersion);
        writer.Write(Players.Length);
        foreach (var p in Players)
        {
            writer.Write(p.PlayerId);
            writer.Write(p.Position.X);
            writer.Write(p.Position.Y);
            writer.Write(p.Position.Z);
            writer.Write(p.Velocity.X);
            writer.Write(p.Velocity.Y);
            writer.Write(p.Velocity.Z);
            writer.Write(p.IsGrounded);
            writer.Write(p.IsDead);
        }
    }

    public static ServerStatePacket Deserialize(BinaryReader reader)
    {
        int coordOffsetVersion = reader.ReadInt32();
        int count = reader.ReadInt32();
        var players = new ServerPlayerState[count];
        for (int i = 0; i < count; i++)
        {
            int id = reader.ReadInt32();
            var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var vel = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            bool grounded = reader.ReadBoolean();
            bool dead = reader.ReadBoolean();
            players[i] = new ServerPlayerState(id, pos, vel, grounded, dead);
        }
        return new ServerStatePacket(players, coordOffsetVersion);
    }
}

public readonly struct BlockChangePacket
{
    public readonly int PlayerId;
    public readonly int X;
    public readonly int Y;
    public readonly int Z;
    public readonly BlockId Block;
    public readonly ushort Variant;
    public readonly bool IsMaterial;
    // Слот инвентаря актёра, который сервер должен списать при ПРИНЯТИИ
    // установки блока (-1 = ничего не списывать: двери-переключатели,
    // ломание). Списание выполняет СЕРВЕР по своей авторитетной копии
    // инвентаря — клиентское потребление является лишь предсказанием.
    public readonly sbyte ConsumeSlot;

    public BlockChangePacket(int playerId, int x, int y, int z, BlockId block, ushort variant, bool isMaterial, sbyte consumeSlot = -1)
    {
        PlayerId = playerId;
        X = x;
        Y = y;
        Z = z;
        Block = block;
        Variant = variant;
        IsMaterial = isMaterial;
        ConsumeSlot = consumeSlot;
    }
}

public enum PlayerActionType : byte
{
    Break = 0,
    Use = 1,
}

public readonly struct PlayerActionPacket
{
    public readonly int PlayerId;
    public readonly PlayerActionType Action;
    public readonly int SelectedSlot;

    public PlayerActionPacket(int playerId, PlayerActionType action, int selectedSlot)
    {
        PlayerId = playerId;
        Action = action;
        SelectedSlot = selectedSlot;
    }
}

public readonly struct ItemDropPacket
{
    public readonly Vector3 Position;
    public readonly BlockId Block;
    public readonly ItemId Item;
    public readonly int Count;
    public readonly Vector3 Velocity;
    // Сетевой id предмета. 0 = просьба (клиент → хост, хост выдаст id),
    // >0 = авторитетный спавн с уже выданным id.
    public readonly int NetId;

    public ItemDropPacket(Vector3 position, BlockId block, ItemId item, int count, Vector3 velocity, int netId = 0)
    {
        Position = position;
        Block = block;
        Item = item;
        Count = count;
        Velocity = velocity;
        NetId = netId;
    }

    public void Serialize(BinaryWriter writer)
    {
        writer.Write(Position.X);
        writer.Write(Position.Y);
        writer.Write(Position.Z);
        writer.Write((ushort)Block);
        writer.Write((ushort)Item);
        writer.Write(Count);
        writer.Write(Velocity.X);
        writer.Write(Velocity.Y);
        writer.Write(Velocity.Z);
        writer.Write(NetId);
    }

    public static ItemDropPacket Deserialize(BinaryReader reader)
    {
        var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var block = (BlockId)reader.ReadUInt16();
        var item = (ItemId)reader.ReadUInt16();
        int count = reader.ReadInt32();
        var vel = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        int netId = reader.ReadInt32();
        return new ItemDropPacket(pos, block, item, count, vel, netId);
    }
}

/// <summary>
/// Клиент → хост: операция над СВОИМ инвентарём. Клиент не имеет права
/// менять предметы напрямую — он предсказывает результат у себя и шлёт
/// операцию; сервер применяет её к авторитетной копии и отвечает
/// InventorySnapshotPacket (он же откатывает неверные предсказания).
/// </summary>
public enum InventoryOpType : byte
{
    /// <summary>Клик по слоту своей сетки: взять в руку / положить / обменять.</summary>
    ClickSlot = 0,
    /// <summary>Взять стек из каталога креатива (Slot — индекс записи каталога).</summary>
    TakeCreative = 1,
    /// <summary>Разложить из руки по слоту при драге (Count — сколько).</summary>
    DragPlace = 2,
    /// <summary>Двойной клик: собрать все такие же предметы в руку.</summary>
    Gather = 3,
    /// <summary>Креатив: клик с предметом в руке по каталогу — выбросить в никуда.</summary>
    ClearHeld = 4,
}

public readonly struct InventoryActionPacket
{
    public readonly InventoryOpType Op;
    public readonly byte Slot;
    public readonly bool Right;
    public readonly short Count;

    public InventoryActionPacket(InventoryOpType op, byte slot = 0, bool right = false, short count = 0)
    {
        Op = op;
        Slot = slot;
        Right = right;
        Count = count;
    }

    public void Serialize(BinaryWriter writer)
    {
        writer.Write((byte)Op);
        writer.Write(Slot);
        writer.Write(Right);
        writer.Write(Count);
    }

    public static InventoryActionPacket Deserialize(BinaryReader reader)
    {
        var op = (InventoryOpType)reader.ReadByte();
        byte slot = reader.ReadByte();
        bool right = reader.ReadBoolean();
        short count = reader.ReadInt16();
        return new InventoryActionPacket(op, slot, right, count);
    }
}

/// <summary>
/// Хост → клиент: АВТОРИТЕТНОЕ содержимое инвентаря игрока (сетка + рука).
/// Единственный источник истины; перезаписывает локальное представление,
/// откатывая неверные предсказания.
/// </summary>
public readonly struct InventorySnapshotPacket
{
    public readonly BlockId[] Blocks;
    public readonly ItemId[] Items;
    public readonly int[] Counts;
    public readonly BlockId HeldBlock;
    public readonly ItemId HeldItem;
    public readonly int HeldCount;

    public InventorySnapshotPacket(BlockId[] blocks, ItemId[] items, int[] counts, BlockId heldBlock, ItemId heldItem, int heldCount)
    {
        Blocks = blocks;
        Items = items;
        Counts = counts;
        HeldBlock = heldBlock;
        HeldItem = heldItem;
        HeldCount = heldCount;
    }

    public void Serialize(BinaryWriter writer)
    {
        writer.Write(Blocks.Length);
        for (int i = 0; i < Blocks.Length; i++)
        {
            writer.Write((ushort)Blocks[i]);
            writer.Write((ushort)Items[i]);
            writer.Write(Counts[i]);
        }
        writer.Write((ushort)HeldBlock);
        writer.Write((ushort)HeldItem);
        writer.Write(HeldCount);
    }

    public static InventorySnapshotPacket Deserialize(BinaryReader reader)
    {
        int n = reader.ReadInt32();
        if (n < 1 || n > 256)
            throw new InvalidDataException("InventorySnapshot: invalid size " + n);
        var blocks = new BlockId[n];
        var items = new ItemId[n];
        var counts = new int[n];
        for (int i = 0; i < n; i++)
        {
            blocks[i] = (BlockId)reader.ReadUInt16();
            items[i] = (ItemId)reader.ReadUInt16();
            int c = reader.ReadInt32();
            counts[i] = System.Math.Clamp(c, 0, 9999);
        }
        var hb = (BlockId)reader.ReadUInt16();
        var hi = (ItemId)reader.ReadUInt16();
        int hc = System.Math.Clamp(reader.ReadInt32(), 0, 9999);
        return new InventorySnapshotPacket(blocks, items, counts, hb, hi, hc);
    }
}

/// <summary>Клиент → хост: «я подобрал предмет с таким netId». Сервер
/// проверяет, что предмет ещё лежит и игрок рядом, начисляет его
/// авторитетно и рассылает ItemRemovePacket всем.</summary>
public readonly struct ItemPickupPacket
{
    public readonly int NetId;

    public ItemPickupPacket(int netId) => NetId = netId;

    public void Serialize(BinaryWriter writer) => writer.Write(NetId);

    public static ItemPickupPacket Deserialize(BinaryReader reader) => new ItemPickupPacket(reader.ReadInt32());
}

/// <summary>Хост → всем: предмет с этим netId исчез из мира (подобран).</summary>
public readonly struct ItemRemovePacket
{
    public readonly int NetId;

    public ItemRemovePacket(int netId) => NetId = netId;

    public void Serialize(BinaryWriter writer) => writer.Write(NetId);

    public static ItemRemovePacket Deserialize(BinaryReader reader) => new ItemRemovePacket(reader.ReadInt32());
}

public readonly struct SpawnRequestPacket
{
    public readonly int PlayerId;

    public SpawnRequestPacket(int playerId)
    {
        PlayerId = playerId;
    }

    public void Serialize(BinaryWriter writer)
    {
        writer.Write(PlayerId);
    }

    public static SpawnRequestPacket Deserialize(BinaryReader reader)
    {
        int id = reader.ReadInt32();
        return new SpawnRequestPacket(id);
    }
}

/// <summary>
/// Конфигурация мира, которую хост отправляет каждому клиенту при подключении.
/// Клиент НЕ создаёт свой генератор: он лишь хранит seed (для локального
/// LOD-предсказания дальних чанков) и применяет серверную дистанцию симуляции.
/// DefaultGameMode — серверное решение о стартовом режиме клиента.
/// </summary>
public readonly struct ServerConfigPacket
{
    public readonly int SimulationDistance;
    public readonly GameMode DefaultGameMode;

    public ServerConfigPacket(int simulationDistance, GameMode defaultGameMode = GameMode.Survival)
    {
        SimulationDistance = simulationDistance;
        DefaultGameMode = defaultGameMode;
    }

    public void Serialize(BinaryWriter writer)
    {
        writer.Write(SimulationDistance);
        writer.Write((byte)DefaultGameMode);
    }

    public static ServerConfigPacket Deserialize(BinaryReader reader)
    {
        int sim = reader.ReadInt32();
        byte mode = reader.ReadByte();
        return new ServerConfigPacket(sim, mode <= (byte)GameMode.Spectator ? (GameMode)mode : GameMode.Survival);
    }
}

/// <summary>
/// Полные воксельные данные одного чанка (32^3 uint), которые сервер шлёт
/// клиенту по собственной инициативе (клиент ничего не запрашивает).
/// Координаты сдвинуты на персональный offset получателя.
/// </summary>
public readonly struct ChunkDataPacket
{
    public readonly int Cx;
    public readonly int Cy;
    public readonly int Cz;
    public readonly uint[] VoxelData;
    // Версия обфусцированного offset'а на момент сериализации пакета. Если
    // у клиента она отличается от сохранённой — координаты всех будущих
    // чанков/позиций уже съехали, мир надо сбрасывать.
    public readonly int CoordOffsetVersion;

    public ChunkDataPacket(int cx, int cy, int cz, uint[] voxelData, int coordOffsetVersion = 0)
    {
        Cx = cx;
        Cy = cy;
        Cz = cz;
        VoxelData = voxelData;
        CoordOffsetVersion = coordOffsetVersion;
    }

    public Vector3Int Coord => new(Cx, Cy, Cz);

    public void Serialize(BinaryWriter writer)
    {
        writer.Write(Cx);
        writer.Write(Cy);
        writer.Write(Cz);
        writer.Write(CoordOffsetVersion);
        // RLE-пары (значение, длина): ландшафт и воздух сжимаются в сотни байт.
        int n = 0;
        int i = 0;
        while (i < VoxelData.Length)
        {
            uint v = VoxelData[i];
            int run = 1;
            while (i + run < VoxelData.Length && VoxelData[i + run] == v && run < 0xFFFF)
                run++;
            i += run;
            n++;
        }
        writer.Write(n);
        i = 0;
        while (i < VoxelData.Length)
        {
            uint v = VoxelData[i];
            int run = 1;
            while (i + run < VoxelData.Length && VoxelData[i + run] == v && run < 0xFFFF)
                run++;
            writer.Write(v);
            writer.Write((ushort)run);
            i += run;
        }
    }

    public static ChunkDataPacket Deserialize(BinaryReader reader)
    {
        int cx = reader.ReadInt32();
        int cy = reader.ReadInt32();
        int cz = reader.ReadInt32();
        int coordOffsetVersion = reader.ReadInt32();
        int runs = reader.ReadInt32();
        if (runs < 1 || runs > Chunk.Volume)
            throw new InvalidDataException("ChunkDataPacket: invalid run count " + runs);
        var data = new uint[Chunk.Volume];
        int idx = 0;
        for (int r = 0; r < runs; r++)
        {
            uint value = reader.ReadUInt32();
            int run = reader.ReadUInt16();
            if (idx + run > data.Length)
                throw new InvalidDataException("ChunkDataPacket: runs overflow chunk volume");
            Array.Fill(data, value, idx, run);
            idx += run;
        }
        if (idx != data.Length)
            throw new InvalidDataException("ChunkDataPacket: runs underflow chunk volume");
        return new ChunkDataPacket(cx, cy, cz, data, coordOffsetVersion);
    }
}

public readonly struct PlayerCommand
{
    public readonly int PlayerId;
    public readonly CMoveInput Input;

    public PlayerCommand(int playerId, CMoveInput input)
    {
        PlayerId = playerId;
        Input = input;
    }

    public void Serialize(System.IO.BinaryWriter writer)
    {
        writer.Write(PlayerId);
        writer.Write(Input.MoveDirection.X);
        writer.Write(Input.MoveDirection.Y);
        writer.Write(Input.MoveDirection.Z);
        writer.Write(Input.JumpPressed);
        writer.Write(Input.SprintHeld);
        writer.Write(Input.CrouchHeld);
        writer.Write(Input.FlyHeld);
        writer.Write(Input.FlyUpHeld);
        writer.Write(Input.FlyDownHeld);
        writer.Write(Input.Yaw);
        writer.Write(Input.Pitch);
    }

    public static PlayerCommand Deserialize(System.IO.BinaryReader reader)
    {
        int id = reader.ReadInt32();
        var input = new CMoveInput
        {
            MoveDirection = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            JumpPressed = reader.ReadBoolean(),
            SprintHeld = reader.ReadBoolean(),
            CrouchHeld = reader.ReadBoolean(),
            FlyHeld = reader.ReadBoolean(),
            FlyUpHeld = reader.ReadBoolean(),
            FlyDownHeld = reader.ReadBoolean(),
            Yaw = reader.ReadSingle(),
            Pitch = reader.ReadSingle()
        };
        return new PlayerCommand(id, input);
    }
}

/// <summary>
/// Клиент → хост: ПРОСЬБА сменить свой режим игры. Не команда: решение
/// принимает сервер (см. Game.SetPlayerGameMode — единственная точка,
/// где можно добавить права/политики). Хост отвечает GameModeSetPacket.
/// </summary>
public readonly struct GameModeRequestPacket
{
    public readonly int PlayerId;
    public readonly GameMode Mode;

    public GameModeRequestPacket(int playerId, GameMode mode)
    {
        PlayerId = playerId;
        Mode = mode;
    }
}

/// <summary>
/// Хост → всем: АВТОРИТЕТНЫЙ режим игрока. Рассылается после того, как
/// сервер принял (или проинициализировал) режим. Клиент обязан применять
/// СВОЙ режим только из этого пакета — локальные решения игнорируются.
/// </summary>
public readonly struct GameModeSetPacket
{
    public readonly int PlayerId;
    public readonly GameMode Mode;

    public GameModeSetPacket(int playerId, GameMode mode)
    {
        PlayerId = playerId;
        Mode = mode;
    }
}

public readonly struct PortalTeleportPacket
{
    public readonly int PlayerId;
    public readonly Vector3 Destination;
    public readonly Vector3 Velocity;

    public PortalTeleportPacket(int playerId, Vector3 destination, Vector3 velocity)
    {
        PlayerId = playerId;
        Destination = destination;
        Velocity = velocity;
    }

    public void Serialize(BinaryWriter writer)
    {
        writer.Write(PlayerId);
        writer.Write(Destination.X);
        writer.Write(Destination.Y);
        writer.Write(Destination.Z);
        writer.Write(Velocity.X);
        writer.Write(Velocity.Y);
        writer.Write(Velocity.Z);
    }

    public static PortalTeleportPacket Deserialize(BinaryReader reader)
    {
        int id = reader.ReadInt32();
        var dest = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var vel = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        return new PortalTeleportPacket(id, dest, vel);
    }
}
