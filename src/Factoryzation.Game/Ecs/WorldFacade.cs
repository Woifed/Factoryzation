using System.Numerics;
using Arch.Core;
using Arch.Core.Extensions;
using ArchWorld = Arch.Core.World;
using Factoryzation.Common.Math;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
using Factoryzation.Engine;
using Factoryzation.Game.Content;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
namespace Factoryzation.Game.Ecs;

using Factoryzation.Common.Ecs;

public sealed class WorldFacade : IDisposable
{
    public ArchWorld ArchWorld { get; }
    private int _localPlayerId = 0;
    private readonly Dictionary<int, Entity> _players = new();
    // Deterministic, insertion-ordered player id list so simulation always
    // iterates entities in the same order on every machine.
    private readonly List<int> _orderedPlayerIds = new();
    // Jump events buffered per simulation tick. Key = tick index, value = set
    // of player ids that requested a jump on that exact tick. This decouples
    // network/input timing from the fixed-step loop so every peer resolves the
    // jump on the same tick.
    private readonly Dictionary<long, HashSet<int>> _jumpBuffer = new();
    private long _currentTick;

    public WorldFacade()
    {
        ArchWorld = ArchWorld.Create();
    }

    public long CurrentTick => _currentTick;

    public void SetCurrentTick(long tick) => _currentTick = tick;

    public void SetLocalPlayer(int playerId) => _localPlayerId = playerId;

    private Entity _playerEntity
    {
        get => _players.TryGetValue(_localPlayerId, out var e) ? e : default;
    }

    public Entity CreatePlayer(Vector3 spawnPosition, int playerId = 0, GameMode mode = GameMode.Survival)
    {
        var inventory = new Inventory(mode);
        var entity = ArchWorld.Create(
            new CPlayerTag(),
            new CCamera(),
            new CPosition(spawnPosition),
            new CVelocity(Vector3.Zero),
            new CCameraMatrices { CurrentFov = CameraSyncSystem.BaseFov },
            new CEyePosition { Value = spawnPosition + Vector3.UnitY * CameraSyncSystem.EyeHeight },
            CPhysics.Default,
            new CMoveInput(),
            CParkour.Default,
            CArmor.Default,
            CPlayerScale.Default,
            CGravity.Default,
            CHealth.Default,
            new CInventory { Value = inventory }
        );
        _players[playerId] = entity;
        if (!_orderedPlayerIds.Contains(playerId))
            _orderedPlayerIds.Add(playerId);
        return entity;
    }

    public void BufferJump(int playerId, long tick = -1)
    {
        long t = tick < 0 ? _currentTick : tick;
        if (!_jumpBuffer.TryGetValue(t, out var set))
        {
            set = new HashSet<int>();
            _jumpBuffer[t] = set;
        }
        set.Add(playerId);
    }

    private void ApplyBufferedJumpsForCurrentTick()
    {
        if (!_jumpBuffer.TryGetValue(_currentTick, out var set))
            return;
        foreach (int id in set)
        {
            if (!_players.TryGetValue(id, out var e) || !e.IsAlive()) continue;
            var input = e.Get<CMoveInput>();
            input.JumpPressed = true;
            e.Set(input);
        }
        _jumpBuffer.Remove(_currentTick);
    }

    public Entity GetPlayerEntity() => _playerEntity;

    public Inventory? GetPlayerInventory()
    {
        if (!_playerEntity.IsAlive()) return null;
        return _playerEntity.Get<CInventory>().Value;
    }

    /// <summary>Авторитетная копия инвентаря игрока (на хосте — истина).</summary>
    public Inventory? GetPlayerInventory(int playerId)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return null;
        return e.Get<CInventory>().Value;
    }

    public bool RemovePlayer(int playerId)
    {
        if (!_players.TryGetValue(playerId, out var e)) return false;
        if (e.IsAlive()) ArchWorld.Destroy(e);
        _players.Remove(playerId);
        _orderedPlayerIds.Remove(playerId);
        foreach (var set in _jumpBuffer.Values)
            set.Remove(playerId);
        return true;
    }

    public Entity? GetPlayerEntity(int playerId) =>
        _players.TryGetValue(playerId, out var e) ? e : null;

    public IEnumerable<KeyValuePair<int, Entity>> Players => _players;

    public Entity CreateItem(Vector3 position, BlockId block, int count, Vector3 initialVelocity = default)
        => CreateItem(position, block, ItemId.None, count, initialVelocity);

    public Entity CreateItem(Vector3 position, ItemId item, int count, Vector3 initialVelocity = default)
        => CreateItem(position, BlockId.Air, item, count, initialVelocity);

    private Entity CreateItem(Vector3 position, BlockId block, ItemId item, int count, Vector3 initialVelocity)
    {
        return ArchWorld.Create(
            new CItemTag(),
            new CItem { Block = block, Item = item, Count = count, Age = 0f },
            new CPosition(position),
            new CVelocity(initialVelocity),
            CPhysics.Default
        );
    }

    public void UpdateItems(float dt, World.VoxelWorld voxelWorld, Vector3 playerPos, Inventory inventory,
        System.Collections.Generic.ICollection<int>? pickedNetIds = null, bool requireNetId = false)
    {
        ItemSystem.Update(ArchWorld, dt, voxelWorld, playerPos, inventory, pickedNetIds, requireNetId);
    }

    public List<CDroppedItemRender> GetDroppedItems(float time)
    {
        var droppedItemRenders = new List<CDroppedItemRender>();
        var query = new QueryDescription().WithAll<CItemTag, CItem, CPosition>();
        ArchWorld.Query(in query, (ref CItem item, ref CPosition pos) =>
        {
            bool visible = true;
            if (item.Age >= ItemSystem.BlinkStart)
            {
                float local = item.Age - ItemSystem.BlinkStart;
                float range = ItemSystem.ItemLifetime - ItemSystem.BlinkStart;
                float accel = 3f;
                float phase = local + (accel / (2f * range)) * local * local;
                visible = (phase % 1f) < 0.5f;
            }
            droppedItemRenders.Add(new CDroppedItemRender { Block = item.Block, Item = item.Item, Position = pos.Value, Age = item.Age, Count = item.Count, Visible = visible });
        });
        return droppedItemRenders;
    }

    public Vector3 GetPlayerPosition()
    {
        if (!_playerEntity.IsAlive()) return Vector3.Zero;
        return _playerEntity.Get<CPosition>().Value;
    }

    public Vector3 GetPlayerPosition(int playerId)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return Vector3.Zero;
        return e.Get<CPosition>().Value;
    }

    public Vector3 GetPlayerVelocity(int playerId)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return Vector3.Zero;
        return e.Get<CVelocity>().Value;
    }

    public void SetPlayerInput(CMoveInput input)
    {
        if (!_playerEntity.IsAlive()) return;
        _playerEntity.Set<CMoveInput>(input);
    }

    public void SetPlayerInput(int playerId, CMoveInput input)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return;
        e.Set<CMoveInput>(input);
    }

    public void TagRemotePlayer(int playerId)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return;
        e.Add<CRemotePlayer>();
    }

    public void SetPlayerPosition(int playerId, Vector3 position)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return;
        e.Set<CPosition>(new CPosition(position));
    }

    public void SetPlayerVelocity(int playerId, Vector3 velocity)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return;
        e.Set<CVelocity>(new CVelocity(velocity));
    }

    public CCameraMatrices GetPlayerMatrices()
    {
        if (!_playerEntity.IsAlive()) return new CCameraMatrices();
        return _playerEntity.Get<CCameraMatrices>();
    }

    public CEyePosition GetPlayerEyePosition()
    {
        if (!_playerEntity.IsAlive()) return new CEyePosition();
        return _playerEntity.Get<CEyePosition>();
    }

    public CEyePosition GetPlayerEyePosition(int playerId)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return new CEyePosition();
        return e.Get<CEyePosition>();
    }

	public CMoveInput GetPlayerInput()
	{
		if (!_playerEntity.IsAlive()) return new CMoveInput();
		return _playerEntity.Get<CMoveInput>();
	}

	public CMoveInput GetPlayerInput(int playerId)
	{
		if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return new CMoveInput();
		return e.Get<CMoveInput>();
	}

	public CGravity GetPlayerGravity()
	{
		if (!_playerEntity.IsAlive()) return CGravity.Default;
		return _playerEntity.Get<CGravity>();
	}

	public CGravity GetPlayerGravity(int playerId)
	{
		if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return CGravity.Default;
		return e.Get<CGravity>();
	}

    public bool IsPlayerFlying()
    {
        if (!_playerEntity.IsAlive()) return false;
        return _playerEntity.Get<CParkour>().State == PlayerMovementState.Flying;
    }

    public void SetPlayerFlying(bool flying)
    {
        if (!_playerEntity.IsAlive()) return;
        var parkour = _playerEntity.Get<CParkour>();
        if (flying)
            MovementState.TryEnter(ref parkour, PlayerMovementState.Flying);
        else
            MovementState.Exit(ref parkour);
        _playerEntity.Set(parkour);
    }

    /// <summary>
    /// Сетевая (идемпотентная) синхронизация полёта по id. Вызывается сервером
    /// на каждый Command игрока: вход в Flying только из Normal, выход —
    /// только из Flying, чтобы не ломать WallRunning и не дёргать состояние.
    /// </summary>
    public void SetPlayerFlying(int playerId, bool flying)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return;
        var parkour = e.Get<CParkour>();
        if (flying)
        {
            if (parkour.State != PlayerMovementState.Normal) return;
            MovementState.TryEnter(ref parkour, PlayerMovementState.Flying);
        }
        else
        {
            if (parkour.State != PlayerMovementState.Flying) return;
            MovementState.Exit(ref parkour);
        }
        e.Set(parkour);
    }

    public bool IsPlayerFlying(int playerId)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return false;
        return e.Get<CParkour>().State == PlayerMovementState.Flying;
    }

    /// <summary>Per-entity noclip (наблюдатель): коллизии отключаются только
    /// для указанного игрока, остальные симулируются нормально.</summary>
    public void SetPlayerNoClip(int playerId, bool noClip)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return;
        var phys = e.Get<CPhysics>();
        if (phys.NoClip == noClip) return;
        phys.NoClip = noClip;
        e.Set(phys);
    }

    public float GetPlayerHealth() => _playerEntity.IsAlive() ? _playerEntity.Get<CHealth>().Current : 0f;

    public bool IsPlayerDead() => _playerEntity.IsAlive() && _playerEntity.Get<CHealth>().Dead;

    public void SetPlayerHealth(float health)
    {
        if (!_playerEntity.IsAlive()) return;
        var h = _playerEntity.Get<CHealth>();
        h.Current = MathHelper.Clamp(health, 0f, h.Max);
        h.Dead = h.Current <= 0f;
        _playerEntity.Set(h);
    }

    public void ApplyPlayerDamage(float amount)
    {
        if (!_playerEntity.IsAlive()) return;
        var h = _playerEntity.Get<CHealth>();
        if (h.Dead) return;
        h.Current = MathHelper.Clamp(h.Current - amount, 0f, h.Max);
        if (h.Current <= 0f)
        {
            h.Dead = true;
            h.RespawnTimer = 3f;
        }
        _playerEntity.Set(h);
    }

    public void ApplyPlayerDamage(int playerId, float amount)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return;
        var h = e.Get<CHealth>();
        if (h.Dead) return;
        h.Current = MathHelper.Clamp(h.Current - amount, 0f, h.Max);
        if (h.Current <= 0f)
        {
            h.Dead = true;
            h.RespawnTimer = 3f;
        }
        e.Set(h);
    }

    public void RespawnPlayer(int playerId, Vector3 spawn)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return;
        e.Set(new CPosition(spawn));
        e.Set(new CVelocity(Vector3.Zero));
        e.Set(new CEyePosition { Value = spawn + Vector3.UnitY * CameraSyncSystem.EyeHeight });
        e.Set(CPhysics.Default);
        e.Set(new CMoveInput());
        e.Set(CParkour.Default);
        e.Set(CPlayerScale.Default);
        e.Set(new CCameraMatrices { CurrentFov = CameraSyncSystem.BaseFov });
        var h = e.Get<CHealth>();
        h.Current = h.Max;
        h.Dead = false;
        h.RespawnTimer = 0f;
        e.Set(h);
    }

    public float GetPlayerHealth(int playerId)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return 0f;
        return e.Get<CHealth>().Current;
    }

    public bool IsPlayerDead(int playerId)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return true;
        return e.Get<CHealth>().Dead;
    }

    public bool PlayerExists(int playerId)
    {
        return _players.TryGetValue(playerId, out var e) && e.IsAlive();
    }

    public void SetPlayerHealth(int playerId, float health)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return;
        var h = e.Get<CHealth>();
        h.Current = MathHelper.Clamp(health, 0f, h.Max);
        h.Dead = h.Current <= 0f;
        e.Set(h);
    }

    public float GetPlayerToolSpeedMultiplier()
    {
        if (!_playerEntity.IsAlive()) return 1.0f;
        return _playerEntity.Get<CArmor>().ToolSpeedMultiplier;
    }

    public AABB GetPlayerBoundingBox()
    {
        if (!_playerEntity.IsAlive()) return new AABB(Vector3.Zero, Vector3.Zero);
        var pos = _playerEntity.Get<CPosition>();
        var moveInput = _playerEntity.Get<CMoveInput>();
        var scale = _playerEntity.Get<CPlayerScale>();
        float s = scale.Value;
        float height = (moveInput.CrouchHeld ? CollisionSystem.CrouchHeight : CollisionSystem.DefaultHeight) * s;
        float width = CollisionSystem.DefaultWidth * s;
        var gravity = _playerEntity.Get<CGravity>();
        return CollisionSystem.GetBoundingBox(pos.Value, width, height, gravity.Dir);
    }

    public static Vector3 GetAimDirection(float yaw, float pitch)
    {
        return GetAimDirection(yaw, pitch, Vector3.UnitY);
    }

    public static Vector3 GetAimDirection(float yaw, float pitch, Vector3 up)
    {
        float yawRad = yaw * MathHelper.Deg2Rad;
        float pitchRad = pitch * MathHelper.Deg2Rad;
        return CameraSyncSystem.OrientationForwardFromYawPitch(yawRad, pitchRad, Vector3.Normalize(up));
    }

    public AABB GetPlayerHitbox(int playerId)
    {
        if (!_players.TryGetValue(playerId, out var e) || !e.IsAlive()) return new AABB(Vector3.Zero, Vector3.Zero);
        var pos = e.Get<CPosition>();
        var input = e.Get<CMoveInput>();
        var scale = e.Get<CPlayerScale>();
        float s = scale.Value;
        float height = (input.CrouchHeld ? CollisionSystem.CrouchHeight : CollisionSystem.DefaultHeight) * s;
        float width = CollisionSystem.DefaultWidth * s;
        var gravity = e.Get<CGravity>();
        return CollisionSystem.GetBoundingBox(pos.Value, width, height, gravity.Dir);
    }

    public void UpdateSystems(float dt, World.VoxelWorld voxelWorld, float aspectRatio, Vector2 wind, float moveSpeedScale, float speedScale = 1f)
    {
        // Apply jump events that were buffered for THIS exact simulation tick,
        // then run the deterministic system pipeline, and finally clear the
        // one-shot JumpPressed flag so it can never leak into a later tick.
        ApplyBufferedJumpsForCurrentTick();

        PlayerInputSystem.Update(ArchWorld, dt);
        JumpSystem.Update(ArchWorld, dt);
        GravitySystem.Update(ArchWorld, dt, speedScale);
        MovementSystem.Update(ArchWorld, dt, voxelWorld, wind, moveSpeedScale, speedScale);
        // Noclip теперь per-entity (CPhysics.NoClip): CollisionSystem сам
        // пропускает коллизии для игроков-наблюдателей.
        CollisionSystem.Update(ArchWorld, dt, voxelWorld);
        CameraSyncSystem.Update(ArchWorld, dt, aspectRatio);

        ClearAllJumpPressed();
        _currentTick++;
    }

    private void ClearAllJumpPressed()
    {
        foreach (int id in _orderedPlayerIds)
        {
            if (!_players.TryGetValue(id, out var e) || !e.IsAlive()) continue;
            var input = e.Get<CMoveInput>();
            if (!input.JumpPressed) continue;
            input.JumpPressed = false;
            e.Set(input);
        }
    }

    public void Dispose()
    {
        ArchWorld.Dispose();
    }
}