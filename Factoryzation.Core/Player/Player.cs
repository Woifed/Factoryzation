using System;
using System.Numerics;
using Factoryzation.Core.Math;
using Factoryzation.Core.World;

namespace Factoryzation.Core.Player;

public enum ArmorType : byte
{
    None = 0,
    Parkour = 1,
    Combat = 2,
    Mining = 3
}

public class Player
{
    public const float DefaultHeight = 1.8f;
    public const float DefaultWidth = 0.6f;
    public const float CrouchHeight = 1.2f;
    public const float EyeHeight = 1.62f;

    public const float WalkSpeed = 4.317f;
    public const float SprintSpeed = 5.612f;
    public const float CrouchSpeed = 1.3f;
    public const float FlySpeed = 12f;

    public const float JumpForce = 8.5f;
    public const float Gravity = -25f;
    public const float TerminalVelocity = -50f;

    public const float DashSpeed = 20f;
    public const float DashDuration = 0.2f;
    public const float DashCooldown = 1.0f;
    public const float WallRunDuration = 1.5f;
    public const float WallRunSpeed = 6f;

    public Vector3 Position;
    public Vector3 Velocity;

    public Camera Camera;

    public bool IsGrounded;
    public bool IsSprinting;
    public bool IsCrouching;
    public bool IsFlying;

    public ArmorType EquippedArmor = ArmorType.None;

    private int _jumpCount;
    private const int MaxJumpsNormal = 1;
    private const int MaxJumpsParkour = 2;

    private float _dashTimer;
    private float _dashCooldownTimer;
    private Vector3 _dashDirection;

    private float _wallRunTimer;
    private bool _isWallRunning;
    private Vector3 _wallNormal;
    private int _wallRunSide;

    private Vector3 _lastGroundPosition;
    private float _timeSinceGrounded;

    public Player(Vector3 spawnPosition)
    {
        Position = spawnPosition;
        Camera = new Camera(spawnPosition + Vector3.UnitY * EyeHeight);
        _lastGroundPosition = spawnPosition;
    }

    public float Height => IsCrouching ? CrouchHeight : DefaultHeight;
    public float Width => DefaultWidth;
    public Vector3 EyePosition => Position + Vector3.UnitY * (IsCrouching ? EyeHeight - 0.4f : EyeHeight);

    public AABB BoundingBox => new(
        Position - new Vector3(Width * 0.5f, 0, Width * 0.5f),
        Position + new Vector3(Width * 0.5f, Height, Width * 0.5f));

    public bool HasParkourArmor => EquippedArmor == ArmorType.Parkour;
    public bool HasMiningArmor => EquippedArmor == ArmorType.Mining;
    public float ToolSpeedMultiplier => HasMiningArmor ? 2.0f : 1.0f;

    public int MaxJumps => HasParkourArmor ? MaxJumpsParkour : MaxJumpsNormal;
    public bool CanWallRun => HasParkourArmor;
    public bool CanDash => HasParkourArmor;

    public void Update(float dt, VoxelWorld world, bool jump, bool sprint, bool crouch, bool fly, bool dash, Vector3 moveInput, float yaw, float pitch)
    {
        _dashCooldownTimer = MathF.Max(0, _dashCooldownTimer - dt);
        _timeSinceGrounded += dt;

        if (IsGrounded)
        {
            _jumpCount = 0;
            _lastGroundPosition = Position;
            _timeSinceGrounded = 0;
        }

        HandleDash(dt, moveInput, yaw, dash);
        HandleWallRun(dt, world);

        Vector3 horizontalVelocity = CalculateMovement(dt, moveInput, yaw, sprint, crouch, fly);
        ApplyGravity(dt, fly);
        HandleJump(jump, fly);

        Velocity.X = horizontalVelocity.X;
        Velocity.Z = horizontalVelocity.Z;

        ResolveCollisions(world, dt);

        Camera.Position = EyePosition;
        Camera.Yaw = yaw;
        Camera.Pitch = pitch;
    }

    private Vector3 CalculateMovement(float dt, Vector3 moveInput, float yaw, bool sprint, bool crouch, bool fly)
    {
        IsSprinting = sprint && !crouch && moveInput.Z > 0;
        IsCrouching = crouch;

        float speed = fly ? FlySpeed : (IsSprinting ? SprintSpeed : (IsCrouching ? CrouchSpeed : WalkSpeed));

        if (_isWallRunning)
        {
            speed = WallRunSpeed;
        }

        if (_dashTimer > 0)
        {
            return _dashDirection * DashSpeed;
        }

        float yawRad = yaw * MathHelper.Deg2Rad;
        Vector3 forward = new(MathF.Cos(yawRad), 0, MathF.Sin(yawRad));
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));

        Vector3 moveDir = forward * moveInput.Z + right * moveInput.X;
        if (moveDir.LengthSquared() > 0.001f)
            moveDir = Vector3.Normalize(moveDir);

        return moveDir * speed;
    }

    private void ApplyGravity(float dt, bool fly)
    {
        if (fly)
        {
            Velocity.Y *= 0.9f;
            return;
        }

        if (_isWallRunning)
        {
            Velocity.Y = MathF.Max(Velocity.Y + Gravity * 0.3f * dt, -2f);
            return;
        }

        Velocity.Y = MathF.Max(Velocity.Y + Gravity * dt, TerminalVelocity);
    }

    private void HandleJump(bool jump, bool fly)
    {
        if (!jump) return;

        if (fly)
        {
            Velocity.Y = JumpForce;
            return;
        }

        if (_isWallRunning)
        {
            Velocity.Y = JumpForce * 0.85f;
            Velocity += _wallNormal * 8f;
            _isWallRunning = false;
            _wallRunTimer = 0;
            _jumpCount = 1;
            return;
        }

        if (_jumpCount < MaxJumps)
        {
            Velocity.Y = JumpForce;
            _jumpCount++;
        }
    }

    private void HandleDash(float dt, Vector3 moveInput, float yaw, bool dash)
    {
        if (!CanDash) return;

        _dashTimer = MathF.Max(0, _dashTimer - dt);

        if (dash && _dashCooldownTimer <= 0 && moveInput.LengthSquared() > 0.01f)
        {
            float yawRad = yaw * MathHelper.Deg2Rad;
            Vector3 forward = new(MathF.Cos(yawRad), 0, MathF.Sin(yawRad));
            Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));

            _dashDirection = Vector3.Normalize(forward * moveInput.Z + right * moveInput.X);
            _dashTimer = DashDuration;
            _dashCooldownTimer = DashCooldown;
        }
    }

    private void HandleWallRun(float dt, VoxelWorld world)
    {
        if (!CanWallRun)
        {
            _isWallRunning = false;
            return;
        }

        if (_isWallRunning)
        {
            _wallRunTimer -= dt;
            if (_wallRunTimer <= 0 || IsGrounded)
            {
                _isWallRunning = false;
                _wallRunTimer = 0;
                return;
            }

            Vector3 wallCheckPos = Position + _wallNormal * 0.3f;
            if (!IsBlockedAt(world, wallCheckPos))
            {
                _isWallRunning = false;
                _wallRunTimer = 0;
            }

            return;
        }

        if (IsGrounded || Velocity.Y > 0) return;
        if (_timeSinceGrounded < 0.15f || _timeSinceGrounded > 0.8f) return;

        Vector3[] checkDirs =
        [
            Camera.Right,
            -Camera.Right
        ];

        for (int i = 0; i < 2; i++)
        {
            Vector3 checkPos = Position + checkDirs[i] * 0.5f;
            if (IsBlockedAt(world, checkPos))
            {
                _isWallRunning = true;
                _wallNormal = -checkDirs[i];
                _wallRunTimer = WallRunDuration;
                _wallRunSide = i;
                Velocity.Y = MathF.Max(Velocity.Y, 1f);
                break;
            }
        }
    }

    private bool IsBlockedAt(VoxelWorld world, Vector3 pos)
    {
        int bx = (int)MathF.Floor(pos.X);
        int by = (int)MathF.Floor(pos.Y + Height * 0.5f);
        int bz = (int)MathF.Floor(pos.Z);

        return BlockRegistry.IsSolid(world.GetBlock(bx, by, bz));
    }

    private void ResolveCollisions(VoxelWorld world, float dt)
    {
        IsGrounded = false;

        Vector3 displacement = Velocity * dt;

        float maxStep = Width * 0.9f;
        float maxDisp = MathF.Max(MathF.Abs(displacement.X), MathF.Max(MathF.Abs(displacement.Y), MathF.Abs(displacement.Z)));
        int steps = (int)MathF.Ceiling(maxDisp / maxStep);
        if (steps < 1) steps = 1;

        Vector3 stepDisp = displacement / steps;

        for (int s = 0; s < steps; s++)
        {
            Position.X += stepDisp.X;
            ResolveAxisCollisions(world, 0);

            Position.Y += stepDisp.Y;
            ResolveAxisCollisions(world, 1);

            Position.Z += stepDisp.Z;
            ResolveAxisCollisions(world, 2);
        }
    }

    private void ResolveAxisCollisions(VoxelWorld world, int axis)
    {
        AABB box = BoundingBox;

        int minX = (int)MathF.Floor(box.Min.X);
        int minY = (int)MathF.Floor(box.Min.Y);
        int minZ = (int)MathF.Floor(box.Min.Z);
        int maxX = (int)MathF.Floor(box.Max.X);
        int maxY = (int)MathF.Floor(box.Max.Y);
        int maxZ = (int)MathF.Floor(box.Max.Z);

        for (int x = minX; x <= maxX; x++)
        for (int y = minY; y <= maxY; y++)
        for (int z = minZ; z <= maxZ; z++)
        {
            if (!BlockRegistry.IsSolid(world.GetBlock(x, y, z))) continue;

            AABB blockBox = new(new Vector3(x, y, z), new Vector3(x + 1, y + 1, z + 1));
            if (!BoundingBox.Intersects(blockBox)) continue;

            switch (axis)
            {
                case 0:
                    if (Velocity.X > 0)
                        Position.X = blockBox.Min.X - Width * 0.5f - 0.001f;
                    else
                        Position.X = blockBox.Max.X + Width * 0.5f + 0.001f;
                    Velocity.X = 0;
                    break;
                case 1:
                    if (Velocity.Y <= 0)
                    {
                        Position.Y = blockBox.Max.Y + 0.001f;
                        IsGrounded = true;
                    }
                    else
                    {
                        Position.Y = blockBox.Min.Y - Height - 0.001f;
                    }
                    Velocity.Y = 0;
                    break;
                case 2:
                    if (Velocity.Z > 0)
                        Position.Z = blockBox.Min.Z - Width * 0.5f - 0.001f;
                    else
                        Position.Z = blockBox.Max.Z + Width * 0.5f + 0.001f;
                    Velocity.Z = 0;
                    break;
            }
        }
    }
}

public struct AABB
{
    public Vector3 Min;
    public Vector3 Max;

    public AABB(Vector3 min, Vector3 max)
    {
        Min = min;
        Max = max;
    }

    public bool Intersects(AABB other)
        => Min.X < other.Max.X && Max.X > other.Min.X &&
           Min.Y < other.Max.Y && Max.Y > other.Min.Y &&
           Min.Z < other.Max.Z && Max.Z > other.Min.Z;
}
