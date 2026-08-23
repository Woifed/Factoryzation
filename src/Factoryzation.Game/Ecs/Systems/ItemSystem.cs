using System.Numerics;
using Arch.Core;
using Arch.Core.Extensions;
using ArchWorld = Arch.Core.World;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
using Factoryzation.Common.Math;
using Factoryzation.Common.Items;
using BlockRegistry = Factoryzation.Common.World.BlockRegistry;
using Factoryzation.Common;
using Factoryzation.Engine;
using Factoryzation.Game.Content;
namespace Factoryzation.Game.Ecs;

using Factoryzation.Common.Ecs;

public static class ItemSystem
{
    public const float PickupRange = 1.2f;
    public const float PickupDelay = 1.5f;
    private const float ItemHalfSize = 0.125f;
    private const float Gravity = -30f;
    private const float TerminalVelocity = -50f;
    private const float GroundFriction = 8f;
    private const float StopThreshold = 0.05f;

    public const float ItemLifetime = 60f;
    public const float BlinkStart = 50f;

    private static readonly QueryDescription ItemQuery = new QueryDescription()
        .WithAll<CItemTag, CItem, CPosition, CVelocity, CPhysics>();

    /// <param name="pickedNetIds">Куда складывать сетевые id подобранных
    /// предметов. В мультиплеере подбор — это ЗАЯВКА серверу: клиент
    /// предсказывает начисление, а хост подтверждает/отклоняет её.</param>
    /// <param name="requireNetId">Клиент: предметы без сетевого id (ещё не
    /// подтверждённые сервером собственные дропы) подбирать нельзя — иначе
    /// эхо спавна «воскресит» уже поднятый предмет.</param>
    public static void Update(ArchWorld world, float dt, VoxelWorld voxelWorld, Vector3 playerPos, Inventory inventory,
        System.Collections.Generic.ICollection<int>? pickedNetIds = null, bool requireNetId = false)
    {
        var toRemove = new List<Entity>();
        float pr = PickupRange;
        float pickupCenterY = playerPos.Y + 0.9f;

        world.Query(in ItemQuery, (Entity entity, ref CItem item, ref CPosition pos, ref CVelocity vel) =>
        {
            item.Age += dt;

            if (item.Age >= ItemLifetime)
            {
                toRemove.Add(entity);
                return;
            }

            vel.Value = new Vector3(vel.Value.X, vel.Value.Y + Gravity * dt, vel.Value.Z);
            if (vel.Value.Y < TerminalVelocity)
                vel.Value = new Vector3(vel.Value.X, TerminalVelocity, vel.Value.Z);

            Vector3 displacement = vel.Value * dt;
            int steps = (int)MathF.Ceiling(displacement.Length() / (ItemHalfSize * 0.5f));
            if (steps < 1) steps = 1;
            Vector3 stepDisp = displacement / steps;

            bool grounded = false;
            for (int i = 0; i < steps; i++)
            {
                pos.Value = new Vector3(pos.Value.X + stepDisp.X, pos.Value.Y, pos.Value.Z);
                if (BoxHitsWorld(pos.Value, voxelWorld))
                {
                    pos.Value -= new Vector3(stepDisp.X, 0, 0);
                    vel.Value = new Vector3(0, vel.Value.Y, vel.Value.Z);
                }

                pos.Value = new Vector3(pos.Value.X, pos.Value.Y + stepDisp.Y, pos.Value.Z);
                if (BoxHitsWorld(pos.Value, voxelWorld))
                {
                    if (stepDisp.Y <= 0)
                    {
                        int floorY = (int)MathF.Floor(pos.Value.Y - ItemHalfSize - 1e-4f);
                        pos.Value = new Vector3(pos.Value.X, floorY + 1 + ItemHalfSize, pos.Value.Z);
                        grounded = true;
                    }
                    else
                    {
                        pos.Value = new Vector3(pos.Value.X, pos.Value.Y - stepDisp.Y, pos.Value.Z);
                    }
                    vel.Value = new Vector3(vel.Value.X, 0, vel.Value.Z);
                }

                pos.Value = new Vector3(pos.Value.X, pos.Value.Y, pos.Value.Z + stepDisp.Z);
                if (BoxHitsWorld(pos.Value, voxelWorld))
                {
                    pos.Value -= new Vector3(0, 0, stepDisp.Z);
                    vel.Value = new Vector3(vel.Value.X, vel.Value.Y, 0);
                }
            }

            if (grounded)
            {
                float factor = MathF.Exp(-GroundFriction * dt);
                float vx = vel.Value.X * factor;
                float vz = vel.Value.Z * factor;
                if (vx * vx + vz * vz < StopThreshold * StopThreshold)
                {
                    vx = 0f;
                    vz = 0f;
                }
                vel.Value = new Vector3(vx, vel.Value.Y, vz);
            }

            float dx = pos.Value.X - playerPos.X;
            float dy = pos.Value.Y - pickupCenterY;
            float dz = pos.Value.Z - playerPos.Z;
            if (!inventory.IsCreative && item.Age >= PickupDelay && dx * dx + dy * dy + dz * dz < pr * pr)
            {
                if (requireNetId)
                {
                    int netId = entity.Has<CNetItemId>() ? entity.Get<CNetItemId>().Value : -1;
                    if (netId < 0)
                        return; // ждём подтверждения спавна от сервера
                    pickedNetIds?.Add(netId);
                }
                if (item.Item != ItemId.None)
                    inventory.AddItem(item.Item, item.Count);
                else
                    inventory.AddBlock(item.Block, item.Count);
                toRemove.Add(entity);
            }
        });

        foreach (var e in toRemove)
            world.Destroy(e);
    }

    private static bool BoxHitsWorld(Vector3 p, VoxelWorld world)
    {
        int minX = (int)MathF.Floor(p.X - ItemHalfSize);
        int minY = (int)MathF.Floor(p.Y - ItemHalfSize);
        int minZ = (int)MathF.Floor(p.Z - ItemHalfSize);
        int maxX = (int)MathF.Floor(p.X + ItemHalfSize);
        int maxY = (int)MathF.Floor(p.Y + ItemHalfSize);
        int maxZ = (int)MathF.Floor(p.Z + ItemHalfSize);

        for (int x = minX; x <= maxX; x++)
        for (int y = minY; y <= maxY; y++)
        for (int z = minZ; z <= maxZ; z++)
        {
            BlockId b = world.GetBlock(x, y, z);
            if (BlockRegistry.HasCollision(b)) return true;
        }
        return false;
    }
}