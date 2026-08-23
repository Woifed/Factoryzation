using System.Numerics;
using Factoryzation.Common.Math;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Common.Items;
using Factoryzation.Common;
namespace Factoryzation.Common.Ecs;

public record struct CPosition(Vector3 Value);
public record struct CVelocity(Vector3 Value);
public record struct CPlayerTag;
public record struct CRemotePlayer;
public record struct CCamera;

public enum PlayerMovementState
{
    Normal,
    Flying,
    WallRunning
}

public static class MovementState
{
    public static bool TryEnter(ref CParkour parkour, PlayerMovementState next)
    {
        if (next == PlayerMovementState.Normal) return false;
        if (parkour.State != PlayerMovementState.Normal) return false;
        parkour.State = next;
        return true;
    }

    public static void Exit(ref CParkour parkour)
    {
        parkour.State = PlayerMovementState.Normal;
    }
}

public record struct CPhysics
{
    public bool IsGrounded;
    public bool WasCrouchHeld;
    public bool IsForceCrouching;
    // Per-entity noclip (spectator). Раньше noclip был глобальным флагом
    // машины-хоста и распространялся на ВСЕХ игроков на сервере.
    public bool NoClip;
    public float Gravity;
    public float TerminalVelocity;

    public static CPhysics Default => new()
    {
        IsGrounded = false,
        WasCrouchHeld = false,
        IsForceCrouching = false,
        NoClip = false,
        Gravity = -30f,
        TerminalVelocity = -50f
    };
}

public record struct CMoveInput
{
    public Vector3 MoveDirection;
    public bool JumpPressed;
    public bool SprintHeld;
    public bool CrouchHeld;
    public bool FlyHeld;
    public bool FlyUpHeld;
    public bool FlyDownHeld;
    public float Yaw;
    public float Pitch;
}

public record struct CParkour
{
    public int JumpCount;
    public int MaxJumps;
    public float WallRunTimer;
    public PlayerMovementState State;
    public Vector3 WallNormal;
    public Vector3 LastWallNormal;
    public float TimeSinceGrounded;
    public bool WallSprintActive;
    public bool IsSprinting;
    public float WallRunTilt;
    public Vector3 WallJumpKickVelocity;
    public float WallJumpBoostTimer;
    public float WallRunFovBufferTimer;

    public static CParkour Default => new()
    {
        JumpCount = 0,
        MaxJumps = 1,
        WallRunTimer = 0,
        State = PlayerMovementState.Normal,
        WallNormal = Vector3.Zero,
        LastWallNormal = Vector3.Zero,
        TimeSinceGrounded = 0,
        WallSprintActive = false,
        IsSprinting = false,
        WallRunTilt = 0,
        WallJumpKickVelocity = Vector3.Zero,
        WallJumpBoostTimer = 0,
        WallRunFovBufferTimer = 0
    };
}

public record struct CArmor
{
    public ArmorType Type;
    public float ToolSpeedMultiplier;

    public static CArmor Default => new()
    {
        Type = ArmorType.None,
        ToolSpeedMultiplier = 1.0f
    };
}

public record struct CEyePosition
{
    public Vector3 Value;
}

public record struct CCameraMatrices
{
    public Matrix4x4 View;
    public Matrix4x4 Projection;
    public float CurrentFov;
}

public record struct CPlayerScale
{
    public float Value;
    public static CPlayerScale Default => new() { Value = 1.0f };
}

public enum GravityDirection
{
    Down,
    Up,
    North,
    South,
    East,
    West
}

public record struct CGravity
{
    public Vector3 Dir;
    public GravityDirection Current;

    public static CGravity Default => new()
    {
        Dir = new Vector3(0f, -1f, 0f),
        Current = GravityDirection.Down
    };
}

public record struct CHealth
{
    public float Current;
    public float Max;
    public bool Dead;
    public float RespawnTimer;

    public static CHealth Default => new() { Current = 100f, Max = 100f, Dead = false, RespawnTimer = 0f };
}

public record struct CItemTag;

public record struct CItem
{
    public BlockId Block;
    public ItemId Item;
    public int Count;
    public float Age;
}

public struct CDroppedItemRender
{
    public BlockId Block;
    public ItemId Item;
    public Vector3 Position;
    public float Age;
    public int Count;
    public bool Visible;
}

public record struct CInventory
{
    public Inventory Value;
}

/// <summary>Сетевой id заспавненного предмета (выдаёт хост). -1 = ещё не
/// выдан (клиентский предсказанный дроп в ожидании эха). По этому id сервер
/// подтверждает подбор и рассылает удаление предмета всем клиентам.</summary>
public record struct CNetItemId
{
    public int Value;
}