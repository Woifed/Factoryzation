using System.Numerics;
using Arch.Core;
using Arch.Core.Extensions;
using ArchWorld = Arch.Core.World;
using Factoryzation.Core.Math;
using Factoryzation.Core.Engine;
using Factoryzation.Core.World;
using Factoryzation.Core.Items;

namespace Factoryzation.Core.Ecs;

public sealed class WorldFacade : IDisposable
{
    public ArchWorld ArchWorld { get; }
    private Entity _playerEntity;

    public WorldFacade()
    {
        ArchWorld = ArchWorld.Create();
    }

    public Entity CreatePlayer(Vector3 spawnPosition)
    {
        _playerEntity = ArchWorld.Create(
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
            CPlayerScale.Default
        );
        return _playerEntity;
    }

    public Entity GetPlayerEntity() => _playerEntity;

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

    public void UpdateItems(float dt, World.VoxelWorld voxelWorld, Vector3 playerPos, Inventory inventory)
    {
        ItemSystem.Update(ArchWorld, dt, voxelWorld, playerPos, inventory);
    }

    public List<CDroppedItemRender> GetDroppedItems(float time)
    {
        var list = new List<CDroppedItemRender>();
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
            list.Add(new CDroppedItemRender { Block = item.Block, Item = item.Item, Position = pos.Value, Age = item.Age, Count = item.Count, Visible = visible });
        });
        return list;
    }

    public Vector3 GetPlayerPosition()
    {
        if (!_playerEntity.IsAlive()) return Vector3.Zero;
        return _playerEntity.Get<CPosition>().Value;
    }

    public void SetPlayerInput(CMoveInput input)
    {
        if (!_playerEntity.IsAlive()) return;
        _playerEntity.Set<CMoveInput>(input);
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

    public CMoveInput GetPlayerInput()
    {
        if (!_playerEntity.IsAlive()) return new CMoveInput();
        return _playerEntity.Get<CMoveInput>();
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
        return CollisionSystem.GetBoundingBox(pos.Value, width, height);
    }

    public void UpdateSystems(float dt, World.VoxelWorld voxelWorld, float aspectRatio, Vector2 wind, float moveSpeedScale)
    {
        PlayerInputSystem.Update(ArchWorld, dt);
        JumpSystem.Update(ArchWorld, dt);
        GravitySystem.Update(ArchWorld, dt);
        MovementSystem.Update(ArchWorld, dt, voxelWorld, wind, moveSpeedScale);
        CollisionSystem.Update(ArchWorld, dt, voxelWorld);
        CameraSyncSystem.Update(ArchWorld, dt, aspectRatio);
    }

    public void Dispose()
    {
        ArchWorld.Dispose();
    }
}
