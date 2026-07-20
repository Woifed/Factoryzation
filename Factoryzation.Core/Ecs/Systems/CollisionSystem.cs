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
        .WithAll<CPlayerTag, CPosition, CVelocity, CPhysics, CMoveInput, CParkour, CPlayerScale, CGravity>();

    public static void Update(ArchWorld world, float dt, VoxelWorld voxelWorld)
    {
        world.Query(in PlayerQuery, (ref CPosition pos, ref CVelocity vel, ref CPhysics phys, ref CMoveInput input, ref CParkour parkour, ref CPlayerScale scale, ref CGravity gravity) =>
        {
            float s = scale.Value;
            float width = DefaultWidth * s;
            float stepHeight = StepHeight * s;

            // Build a gravity-local frame: local Y == up (-gravityDir).
            Vector3 up = Vector3.Normalize(-gravity.Dir);
            Vector3 h0, h1;
            if (MathF.Abs(up.X) > 0.5f) { h0 = Vector3.UnitY; h1 = Vector3.UnitZ; }
            else if (MathF.Abs(up.Y) > 0.5f) { h0 = Vector3.UnitX; h1 = Vector3.UnitZ; }
            else { h0 = Vector3.UnitX; h1 = Vector3.UnitY; }

            // Transform position/velocity into local space (local Y is up).
            Vector3 localPos = new Vector3(
                Vector3.Dot(pos.Value, h0),
                Vector3.Dot(pos.Value, up),
                Vector3.Dot(pos.Value, h1));
            Vector3 localVel = new Vector3(
                Vector3.Dot(vel.Value, h0),
                Vector3.Dot(vel.Value, up),
                Vector3.Dot(vel.Value, h1));

            CPosition localCPos = new CPosition(localPos);
            CVelocity localCVel = new CVelocity(localVel);

            ResolveLocal(ref localCPos, ref localCVel, ref phys, ref input, voxelWorld, width, stepHeight, dt, s);

            // Transform back to world space.
            pos.Value = h0 * localCPos.Value.X + up * localCPos.Value.Y + h1 * localCPos.Value.Z;
            vel.Value = h0 * localCVel.Value.X + up * localCVel.Value.Y + h1 * localCVel.Value.Z;

            phys.WasCrouchHeld = input.CrouchHeld;
        });
    }

    private static void ResolveLocal(ref CPosition pos, ref CVelocity vel, ref CPhysics phys, ref CMoveInput input, VoxelWorld voxelWorld, float width, float stepHeight, float dt, float s)
    {
        float height = (input.CrouchHeld ? CrouchHeight : DefaultHeight) * s;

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
        var noClipQuery = new QueryDescription().WithAll<CPlayerTag, CPosition, CVelocity>();
        world.Query(in noClipQuery, (ref CPosition pos, ref CVelocity vel) =>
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

    public static AABB GetBoundingBox(Vector3 position, float width, float height, Vector3 gravityDir)
    {
        Vector3 up = Vector3.Normalize(-gravityDir);
        Vector3 half = new Vector3(width * 0.5f, width * 0.5f, width * 0.5f);
        Vector3 a = position - half;
        Vector3 b = position - half + up * height;
        return new AABB(Vector3.Min(a, b), Vector3.Max(a, b));
    }
}
