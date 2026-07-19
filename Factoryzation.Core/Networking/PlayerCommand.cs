using System.Numerics;
using System.IO;
using Factoryzation.Core.Ecs;
using Factoryzation.Core.World;
using Factoryzation.Core.Items;

namespace Factoryzation.Core.Networking;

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

public readonly struct PlayerStatePacket
{
    public readonly int PlayerId;
    public readonly Vector3 Position;
    public readonly Vector3 Velocity;

    public PlayerStatePacket(int playerId, Vector3 position, Vector3 velocity)
    {
        PlayerId = playerId;
        Position = position;
        Velocity = velocity;
    }

    public void Serialize(BinaryWriter writer)
    {
        writer.Write(PlayerId);
        writer.Write(Position.X);
        writer.Write(Position.Y);
        writer.Write(Position.Z);
        writer.Write(Velocity.X);
        writer.Write(Velocity.Y);
        writer.Write(Velocity.Z);
    }

    public static PlayerStatePacket Deserialize(BinaryReader reader)
    {
        int id = reader.ReadInt32();
        var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var vel = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        return new PlayerStatePacket(id, pos, vel);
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

public readonly struct BlockChangePacket
{
    public readonly int X;
    public readonly int Y;
    public readonly int Z;
    public readonly BlockId Block;
    public readonly ushort Variant;
    public readonly bool IsMaterial;

    public BlockChangePacket(int x, int y, int z, BlockId block, ushort variant, bool isMaterial)
    {
        X = x;
        Y = y;
        Z = z;
        Block = block;
        Variant = variant;
        IsMaterial = isMaterial;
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
