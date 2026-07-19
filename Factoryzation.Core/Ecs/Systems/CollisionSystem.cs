using System.Numerics;
using Arch.Core;
using ArchWorld = Arch.Core.World;
using Factoryzation.Core.Math;
using Factoryzation.Core.World;
using VoxelWorld = Factoryzation.Core.World.VoxelWorld;
using BlockRegistry = Factoryzation.Core.World.BlockRegistry;

namespace Factoryzation.Core.Ecs;

public static class CollisionSystem
{
    public const float DefaultHeight = 1.8f;
    public const float DefaultWidth = 0.6f;
    public const float CrouchHeight = 1.2f;
    public const float EyeHeight = 1.62f;
    public const float StepHeight = 0.6f;

    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CPosition, CVelocity, CPhysics, CMoveInput, CParkour, CPlayerScale>();

    public static void Update(ArchWorld world, float dt, VoxelWorld voxelWorld)
    {
        world.Query(in PlayerQuery, (ref CPosition pos, ref CVelocity vel, ref CPhysics phys, ref CMoveInput input, ref CParkour parkour, ref CPlayerScale scale) =>
        {
            float s = scale.Value;
            float width = DefaultWidth * s;
            float stepHeight = StepHeight * s;

            if (!input.CrouchHeld && phys.WasCrouchHeld)
            {
                float standHeight = DefaultHeight * s;
                AABB standBox = GetBoundingBox(pos.Value, width, standHeight);
                if (HasWorldCollision(standBox, voxelWorld))
                {
                    input.CrouchHeld = true;
                    phys.IsForceCrouching = true;
                }
                else
                {
                    phys.IsForceCrouching = false;
                }
            }
            else if (!phys.WasCrouchHeld)
            {
                phys.IsForceCrouching = false;
            }

            float height = (input.CrouchHeld ? CrouchHeight : DefaultHeight) * s;

            Vector3 displacement = vel.Value * dt;

            float maxStep = width * 0.9f;
            float maxDisp = MathF.Max(MathF.Abs(displacement.X), MathF.Max(MathF.Abs(displacement.Y), MathF.Abs(displacement.Z)));
            int steps = (int)MathF.Ceiling(maxDisp / maxStep);
            if (steps < 1) steps = 1;

            Vector3 stepDisp = displacement / steps;

            bool wasGrounded = phys.IsGrounded;

            for (int i = 0; i < steps; i++)
            {
                pos.Value = new Vector3(pos.Value.X + stepDisp.X, pos.Value.Y, pos.Value.Z);
                if (!TryStepUp(ref pos, voxelWorld, height, width, stepHeight, wasGrounded))
                    ResolveAxisCollision(ref pos, ref vel, ref phys, voxelWorld, 0, height, width);

                pos.Value = new Vector3(pos.Value.X, pos.Value.Y + stepDisp.Y, pos.Value.Z);
                phys.IsGrounded = false;
                ResolveAxisCollision(ref pos, ref vel, ref phys, voxelWorld, 1, height, width);
                wasGrounded = phys.IsGrounded;

                pos.Value = new Vector3(pos.Value.X, pos.Value.Y, pos.Value.Z + stepDisp.Z);
                if (!TryStepUp(ref pos, voxelWorld, height, width, stepHeight, wasGrounded))
                    ResolveAxisCollision(ref pos, ref vel, ref phys, voxelWorld, 2, height, width);
                wasGrounded = phys.IsGrounded;
            }

            phys.WasCrouchHeld = input.CrouchHeld;
        });
    }

    private static bool TryStepUp(ref CPosition pos, VoxelWorld world, float height, float width, float stepHeight, bool wasGrounded)
    {
        if (!wasGrounded)
            return false;

        float feetY = pos.Value.Y;

        float stepMax = feetY + stepHeight;

        AABB playerBox = GetBoundingBox(pos.Value, width, height);

        int minX = (int)MathF.Floor(playerBox.Min.X);
        int minY = (int)MathF.Floor(playerBox.Min.Y);
        int minZ = (int)MathF.Floor(playerBox.Min.Z);
        int maxX = (int)MathF.Floor(playerBox.Max.X);
        int maxY = (int)MathF.Floor(playerBox.Max.Y);
        int maxZ = (int)MathF.Floor(playerBox.Max.Z);

        float bestStepUp = feetY;

        for (int x = minX; x <= maxX; x++)
        for (int y = minY; y <= maxY; y++)
        for (int z = minZ; z <= maxZ; z++)
        {
            BlockId blockId = world.GetBlock(x, y, z);
            if (!BlockRegistry.IsSolid(blockId)) continue;

            var hitbox = BlockRegistry.GetHitbox(blockId);
            ushort variant = world.GetVariant(x, y, z);
            var aabbs = hitbox.GetLocalAABBs(world.GetBlock, x, y, z, variant);

            foreach (var localAABB in aabbs)
            {
                AABB blockBox = new(
                    new Vector3(x, y, z) + localAABB.Min,
                    new Vector3(x, y, z) + localAABB.Max);

                if (!playerBox.Intersects(blockBox)) continue;

                float blockTop = blockBox.Max.Y;

                if (blockTop <= feetY || blockTop > stepMax)
                    continue;

                Vector3 liftedPos = new Vector3(pos.Value.X, blockTop + 0.001f, pos.Value.Z);
                AABB liftedBox = GetBoundingBox(liftedPos, width, height);

                if (HasWorldCollision(liftedBox, world))
                    continue;

                int ceilMinX = (int)MathF.Floor(liftedBox.Min.X);
                int ceilMaxX = (int)MathF.Floor(liftedBox.Max.X);
                int ceilMinZ = (int)MathF.Floor(liftedBox.Min.Z);
                int ceilMaxZ = (int)MathF.Floor(liftedBox.Max.Z);
                int ceilStartY = (int)MathF.Ceiling(blockTop);

                bool hasCeiling = false;
                for (int cx = ceilMinX; cx <= ceilMaxX && !hasCeiling; cx++)
                for (int cy = ceilStartY; cy <= (int)MathF.Floor(liftedBox.Max.Y) && !hasCeiling; cy++)
                for (int cz = ceilMinZ; cz <= ceilMaxZ && !hasCeiling; cz++)
                {
                    BlockId ceilBlock = world.GetBlock(cx, cy, cz);
                    if (BlockRegistry.IsSolid(ceilBlock))
                        hasCeiling = true;
                }

                if (hasCeiling)
                    continue;

                if (blockTop > bestStepUp)
                    bestStepUp = blockTop;
            }
        }

        if (bestStepUp > feetY)
        {
            pos.Value = new Vector3(pos.Value.X, bestStepUp + 0.001f, pos.Value.Z);
            return true;
        }

        return false;
    }

    private static bool HasWorldCollision(AABB box, VoxelWorld world)
    {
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
            BlockId blockId = world.GetBlock(x, y, z);
            if (!BlockRegistry.IsSolid(blockId)) continue;

            var hitbox = BlockRegistry.GetHitbox(blockId);
            ushort variant = world.GetVariant(x, y, z);
            var aabbs = hitbox.GetLocalAABBs(world.GetBlock, x, y, z, variant);

            foreach (var localAABB in aabbs)
            {
                AABB blockBox = new(
                    new Vector3(x, y, z) + localAABB.Min,
                    new Vector3(x, y, z) + localAABB.Max);

                if (box.Intersects(blockBox))
                    return true;
            }
        }

        return false;
    }

    private static void ResolveAxisCollision(ref CPosition pos, ref CVelocity vel, ref CPhysics phys, VoxelWorld world, int axis, float height, float width)
    {
        AABB playerBox = GetBoundingBox(pos.Value, width, height);

        int minX = (int)MathF.Floor(playerBox.Min.X);
        int minY = (int)MathF.Floor(playerBox.Min.Y);
        int minZ = (int)MathF.Floor(playerBox.Min.Z);
        int maxX = (int)MathF.Floor(playerBox.Max.X);
        int maxY = (int)MathF.Floor(playerBox.Max.Y);
        int maxZ = (int)MathF.Floor(playerBox.Max.Z);

        for (int x = minX; x <= maxX; x++)
        for (int y = minY; y <= maxY; y++)
        for (int z = minZ; z <= maxZ; z++)
        {
            BlockId blockId = world.GetBlock(x, y, z);
            if (!BlockRegistry.IsSolid(blockId)) continue;

            var hitbox = BlockRegistry.GetHitbox(blockId);
            ushort variant = world.GetVariant(x, y, z);
            var aabbs = hitbox.GetLocalAABBs(world.GetBlock, x, y, z, variant);

            foreach (var localAABB in aabbs)
            {
                AABB blockBox = new(
                    new Vector3(x, y, z) + localAABB.Min,
                    new Vector3(x, y, z) + localAABB.Max);

                playerBox = GetBoundingBox(pos.Value, width, height);
                if (!playerBox.Intersects(blockBox)) continue;

                switch (axis)
                {
                    case 0:
                    {
                        float blockCenterX = (blockBox.Min.X + blockBox.Max.X) * 0.5f;
                        if (pos.Value.X > blockCenterX)
                            pos.Value = new Vector3(blockBox.Max.X + width * 0.5f + 0.001f, pos.Value.Y, pos.Value.Z);
                        else
                            pos.Value = new Vector3(blockBox.Min.X - width * 0.5f - 0.001f, pos.Value.Y, pos.Value.Z);
                        vel.Value = new Vector3(0, vel.Value.Y, vel.Value.Z);
                        return;
                    }
                    case 1:
                        if (vel.Value.Y <= 0)
                        {
                            pos.Value = new Vector3(pos.Value.X, blockBox.Max.Y + 0.001f, pos.Value.Z);
                            phys.IsGrounded = true;
                        }
                        else
                        {
                            pos.Value = new Vector3(pos.Value.X, blockBox.Min.Y - height - 0.001f, pos.Value.Z);
                        }
                        vel.Value = new Vector3(vel.Value.X, 0, vel.Value.Z);
                        return;
                    case 2:
                    {
                        float blockCenterZ = (blockBox.Min.Z + blockBox.Max.Z) * 0.5f;
                        if (pos.Value.Z > blockCenterZ)
                            pos.Value = new Vector3(pos.Value.X, pos.Value.Y, blockBox.Max.Z + width * 0.5f + 0.001f);
                        else
                            pos.Value = new Vector3(pos.Value.X, pos.Value.Y, blockBox.Min.Z - width * 0.5f - 0.001f);
                        vel.Value = new Vector3(vel.Value.X, vel.Value.Y, 0);
                        return;
                    }
                }
            }
        }
    }

    public static void UpdateNoClip(ArchWorld world, float dt)
    {
        world.Query(in PlayerQuery, (ref CPosition pos, ref CVelocity vel) =>
        {
            pos.Value += vel.Value * dt;
        });
    }

    public static AABB GetBoundingBox(Vector3 position, float width, float height)
    {
        return new AABB(
            position - new Vector3(width * 0.5f, 0, width * 0.5f),
            position + new Vector3(width * 0.5f, height, width * 0.5f));
    }
}
