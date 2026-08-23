using System.Numerics;
using Arch.Core;
using ArchWorld = Arch.Core.World;
using Factoryzation.Common.Math;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
using VoxelWorld = Factoryzation.Game.World.VoxelWorld;
using BlockRegistry = Factoryzation.Common.World.BlockRegistry;

namespace Factoryzation.Game.Ecs;

using Factoryzation.Common.Ecs;

public static class CollisionSystem
{
    public const float DefaultHeight = 1.8f;
    public const float DefaultWidth = 0.6f;
    public const float CrouchHeight = 1.2f;
    public const float StepHeight = 0.6f;
    private const float CrouchEdgeCheckDepth = 0.7f;

    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CPosition, CVelocity, CPhysics, CMoveInput, CParkour, CPlayerScale, CGravity>()
        .WithNone<CRemotePlayer>();

    public static void Update(ArchWorld world, float dt, VoxelWorld voxelWorld)
    {
        world.Query(in PlayerQuery, (ref CPosition pos, ref CVelocity vel, ref CPhysics phys, ref CMoveInput input, ref CParkour parkour, ref CPlayerScale scale, ref CGravity gravity) =>
        {
            // Per-entity noclip (наблюдатель): просто интегрируем позицию,
            // игнорируя воксельную коллизию — как раньше делал UpdateNoClip,
            // но только для конкретного игрока, а не всей симуляции.
            if (phys.NoClip)
            {
                pos.Value += vel.Value * dt;
                phys.IsGrounded = false;
                phys.WasCrouchHeld = input.CrouchHeld;
                return;
            }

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

            ResolveLocal(ref localCPos, ref localCVel, ref phys, ref input, voxelWorld, width, stepHeight, dt, s, h0, up, h1);

            // Transform back to world space.
            pos.Value = h0 * localCPos.Value.X + up * localCPos.Value.Y + h1 * localCPos.Value.Z;
            vel.Value = h0 * localCVel.Value.X + up * localCVel.Value.Y + h1 * localCVel.Value.Z;

            phys.WasCrouchHeld = input.CrouchHeld;
        });
    }

    private static void ResolveLocal(ref CPosition pos, ref CVelocity vel, ref CPhysics phys, ref CMoveInput input, VoxelWorld voxelWorld, float width, float stepHeight, float dt, float s, Vector3 h0, Vector3 up, Vector3 h1)
    {
        float height = (input.CrouchHeld ? CrouchHeight : DefaultHeight) * s;

        if (!input.CrouchHeld && phys.WasCrouchHeld)
        {
            float standHeight = DefaultHeight * s;
            AABB standBox = GetBoundingBox(pos.Value, width, standHeight);
            if (HasWorldCollision(standBox, voxelWorld, h0, up, h1))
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

        // While crouching on the ground, prevent the player from walking off
        // a block edge (Minecraft-like "sneak on edge" behaviour).
        bool blockFalling = input.CrouchHeld && wasGrounded && vel.Value.Y <= 0f;

        for (int i = 0; i < steps; i++)
        {
            if (blockFalling)
            {
                float stepX = ClampMoveToSolidGround(0, pos.Value.X + stepDisp.X, pos.Value, voxelWorld, width, h0, up, h1);
                pos.Value = new Vector3(stepX, pos.Value.Y, pos.Value.Z);
            }
            else
            {
                pos.Value = new Vector3(pos.Value.X + stepDisp.X, pos.Value.Y, pos.Value.Z);
            }
            if (!TryStepUp(ref pos, voxelWorld, height, width, stepHeight, wasGrounded, h0, up, h1))
                ResolveAxisCollision(ref pos, ref vel, ref phys, voxelWorld, 0, height, width, h0, up, h1);

            pos.Value = new Vector3(pos.Value.X, pos.Value.Y + stepDisp.Y, pos.Value.Z);
            phys.IsGrounded = false;
            ResolveAxisCollision(ref pos, ref vel, ref phys, voxelWorld, 1, height, width, h0, up, h1);
            wasGrounded = phys.IsGrounded;

            if (blockFalling)
            {
                float stepZ = ClampMoveToSolidGround(2, pos.Value.Z + stepDisp.Z, pos.Value, voxelWorld, width, h0, up, h1);
                pos.Value = new Vector3(pos.Value.X, pos.Value.Y, stepZ);
            }
            else
            {
                pos.Value = new Vector3(pos.Value.X, pos.Value.Y, pos.Value.Z + stepDisp.Z);
            }
            if (!TryStepUp(ref pos, voxelWorld, height, width, stepHeight, wasGrounded, h0, up, h1))
                ResolveAxisCollision(ref pos, ref vel, ref phys, voxelWorld, 2, height, width, h0, up, h1);
            wasGrounded = phys.IsGrounded;
        }
    }

    private static bool TryStepUp(ref CPosition pos, VoxelWorld world, float height, float width, float stepHeight, bool wasGrounded, Vector3 h0, Vector3 up, Vector3 h1)
    {
        if (!wasGrounded)
            return false;

        float feetY = pos.Value.Y;

        float stepMax = feetY + stepHeight;

        AABB playerBox = GetBoundingBox(pos.Value, width, height);

        ComputeWorldBounds(playerBox, h0, up, h1,
            out int wMinX, out int wMinY, out int wMinZ,
            out int wMaxX, out int wMaxY, out int wMaxZ);

        float bestStepUp = feetY;

        for (int wx = wMinX; wx <= wMaxX; wx++)
        for (int wy = wMinY; wy <= wMaxY; wy++)
        for (int wz = wMinZ; wz <= wMaxZ; wz++)
        {
            BlockId blockId = world.GetBlock(wx, wy, wz);
            if (!BlockRegistry.HasCollision(blockId)) continue;

            var hitbox = BlockRegistry.GetHitbox(blockId);
            ushort variant = world.GetVariant(wx, wy, wz);
            var aabbs = hitbox.GetLocalAABBs(world.GetBlock, wx, wy, wz, variant);

            foreach (var localAABB in aabbs)
            {
                AABB blockBox = WorldBlockToLocal(wx, wy, wz, localAABB, h0, up, h1);

                if (!playerBox.Intersects(blockBox)) continue;

                float blockTop = blockBox.Max.Y;

                if (blockTop <= feetY || blockTop > stepMax)
                    continue;

                Vector3 liftedPos = new Vector3(pos.Value.X, blockTop + 0.001f, pos.Value.Z);
                AABB liftedBox = GetBoundingBox(liftedPos, width, height);

                if (HasWorldCollision(liftedBox, world, h0, up, h1))
                    continue;

                ComputeWorldBounds(liftedBox, h0, up, h1,
                    out int cMinX, out int cMinY, out int cMinZ,
                    out int cMaxX, out int cMaxY, out int cMaxZ);

                bool hasCeiling = false;
                for (int cx = cMinX; cx <= cMaxX && !hasCeiling; cx++)
                for (int cy = cMinY; cy <= cMaxY && !hasCeiling; cy++)
                for (int cz = cMinZ; cz <= cMaxZ && !hasCeiling; cz++)
                {
                    BlockId ceilBlock = world.GetBlock(cx, cy, cz);
                    if (BlockRegistry.HasCollision(ceilBlock))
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

    private static bool HasWorldCollision(AABB localBox, VoxelWorld world, Vector3 h0, Vector3 up, Vector3 h1)
    {
        ComputeWorldBounds(localBox, h0, up, h1,
            out int wMinX, out int wMinY, out int wMinZ,
            out int wMaxX, out int wMaxY, out int wMaxZ);

        for (int wx = wMinX; wx <= wMaxX; wx++)
        for (int wy = wMinY; wy <= wMaxY; wy++)
        for (int wz = wMinZ; wz <= wMaxZ; wz++)
        {
            BlockId blockId = world.GetBlock(wx, wy, wz);
            if (!BlockRegistry.HasCollision(blockId)) continue;

            var hitbox = BlockRegistry.GetHitbox(blockId);
            ushort variant = world.GetVariant(wx, wy, wz);
            var aabbs = hitbox.GetLocalAABBs(world.GetBlock, wx, wy, wz, variant);

            foreach (var localAABB in aabbs)
            {
                AABB blockBox = WorldBlockToLocal(wx, wy, wz, localAABB, h0, up, h1);

                if (localBox.Intersects(blockBox))
                    return true;
            }
        }

        return false;
    }

    private static void ResolveAxisCollision(ref CPosition pos, ref CVelocity vel, ref CPhysics phys, VoxelWorld world, int axis, float height, float width, Vector3 h0, Vector3 up, Vector3 h1)
    {
        AABB playerBox = GetBoundingBox(pos.Value, width, height);

        ComputeWorldBounds(playerBox, h0, up, h1,
            out int wMinX, out int wMinY, out int wMinZ,
            out int wMaxX, out int wMaxY, out int wMaxZ);

        for (int wx = wMinX; wx <= wMaxX; wx++)
        for (int wy = wMinY; wy <= wMaxY; wy++)
        for (int wz = wMinZ; wz <= wMaxZ; wz++)
        {
            BlockId blockId = world.GetBlock(wx, wy, wz);
            if (!BlockRegistry.HasCollision(blockId)) continue;

            var hitbox = BlockRegistry.GetHitbox(blockId);
            ushort variant = world.GetVariant(wx, wy, wz);
            var aabbs = hitbox.GetLocalAABBs(world.GetBlock, wx, wy, wz, variant);

            foreach (var localAABB in aabbs)
            {
                AABB blockBox = WorldBlockToLocal(wx, wy, wz, localAABB, h0, up, h1);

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

    /// <summary>
    ///     Бинарный поиск по одной локальной горизонтальной оси (0 = X, 2 = Z):
    ///     находит максимально далёкую от <paramref name="oldPos"/> координату
    ///     <paramref name="end"/>, где под хитбоксом игрока всё ещё есть хотя бы
    ///     один блок с коллизией (локальное пространство).
    /// </summary>
    private static float ClampMoveToSolidGround(int axis, float end, Vector3 oldPos, VoxelWorld world, float width, Vector3 h0, Vector3 up, Vector3 h1)
    {
        float start = axis == 0 ? oldPos.X : oldPos.Z;
        if (MathF.Abs(end - start) < 1e-6f)
            return start;

        // Быстрый выход: если целевая позиция над блоком — можно двигаться.
        Vector3 targetPos = axis == 0
            ? new Vector3(end, oldPos.Y, oldPos.Z)
            : new Vector3(oldPos.X, oldPos.Y, end);
        if (HasSolidGround(targetPos, world, width, h0, up, h1))
            return end;

        // Движение назад к центру (в сторону old) всегда разрешено.
        if (HasSolidGround(oldPos, world, width, h0, up, h1))
        {
            float low = start, high = end; // low — гарантированно над блоком, high — нет
            for (int i = 0; i < 8; i++)
            {
                float mid = (low + high) * 0.5f;
                Vector3 probe = axis == 0
                    ? new Vector3(mid, oldPos.Y, oldPos.Z)
                    : new Vector3(oldPos.X, oldPos.Y, mid);
                if (HasSolidGround(probe, world, width, h0, up, h1))
                    low = mid;
                else
                    high = mid;
            }
            return low;
        }

        // Игрок уже не над блоком (крайний случай) — не двигаем.
        return start;
    }

    /// <summary>
    ///     Проверяет, есть ли хотя бы один блок с коллизией под хитбоксом игрока
    ///     (в пределах <see cref="CrouchEdgeCheckDepth"/> блоков ниже ног).
    /// </summary>
    private static bool HasSolidGround(Vector3 localPos, VoxelWorld world, float width, Vector3 h0, Vector3 up, Vector3 h1)
    {
        float halfWidth = width * 0.5f - 0.001f;
        float feetY = localPos.Y;

        // Четыре угла хитбокса на уровне ног.
        ReadOnlySpan<Vector2> corners = stackalloc Vector2[]
        {
            new Vector2(-halfWidth, -halfWidth),
            new Vector2( halfWidth, -halfWidth),
            new Vector2(-halfWidth,  halfWidth),
            new Vector2( halfWidth,  halfWidth),
        };

        foreach (Vector2 corner in corners)
        {
            Vector3 localCorner = new Vector3(localPos.X + corner.X, feetY, localPos.Z + corner.Y);

            // Проверяем несколько слоёв вниз от ног.
            for (float yOff = 0.05f; yOff <= CrouchEdgeCheckDepth; yOff += 0.3f)
            {
                Vector3 probeLocal = localCorner - new Vector3(0, yOff, 0);
                Vector3 probeWorld = h0 * probeLocal.X + up * probeLocal.Y + h1 * probeLocal.Z;

                int wx = (int)MathF.Floor(probeWorld.X);
                int wy = (int)MathF.Floor(probeWorld.Y);
                int wz = (int)MathF.Floor(probeWorld.Z);

                BlockId block = world.GetBlock(wx, wy, wz);
                if (BlockRegistry.HasCollision(block))
                    return true;
            }
        }

        return false;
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
        Vector3 h0, h1;
        if (MathF.Abs(up.X) > 0.5f) { h0 = Vector3.UnitY; h1 = Vector3.UnitZ; }
        else if (MathF.Abs(up.Y) > 0.5f) { h0 = Vector3.UnitX; h1 = Vector3.UnitZ; }
        else { h0 = Vector3.UnitX; h1 = Vector3.UnitY; }
        float hw = width * 0.5f;
        Vector3 a = position - h0 * hw - h1 * hw;
        Vector3 b = position + h0 * hw + h1 * hw + up * height;
        return new AABB(Vector3.Min(a, b), Vector3.Max(a, b));
    }

    private static void ComputeWorldBounds(AABB localBox, Vector3 h0, Vector3 up, Vector3 h1,
        out int wMinX, out int wMinY, out int wMinZ,
        out int wMaxX, out int wMaxY, out int wMaxZ)
    {
        Vector3 worldMin = new Vector3(float.MaxValue);
        Vector3 worldMax = new Vector3(float.MinValue);

        for (int cx = 0; cx < 2; cx++)
        for (int cy = 0; cy < 2; cy++)
        for (int cz = 0; cz < 2; cz++)
        {
            Vector3 localCorner = new Vector3(
                cx == 0 ? localBox.Min.X : localBox.Max.X,
                cy == 0 ? localBox.Min.Y : localBox.Max.Y,
                cz == 0 ? localBox.Min.Z : localBox.Max.Z);
            Vector3 worldCorner = h0 * localCorner.X + up * localCorner.Y + h1 * localCorner.Z;
            worldMin = Vector3.Min(worldMin, worldCorner);
            worldMax = Vector3.Max(worldMax, worldCorner);
        }

        wMinX = (int)MathF.Floor(worldMin.X);
        wMinY = (int)MathF.Floor(worldMin.Y);
        wMinZ = (int)MathF.Floor(worldMin.Z);
        wMaxX = (int)MathF.Floor(worldMax.X);
        wMaxY = (int)MathF.Floor(worldMax.Y);
        wMaxZ = (int)MathF.Floor(worldMax.Z);
    }

    private static AABB WorldBlockToLocal(int wx, int wy, int wz, AABB blockLocalAABB, Vector3 h0, Vector3 up, Vector3 h1)
    {
        Vector3 wMin = new Vector3(wx, wy, wz) + blockLocalAABB.Min;
        Vector3 wMax = new Vector3(wx, wy, wz) + blockLocalAABB.Max;

        Vector3 localMin = new Vector3(float.MaxValue);
        Vector3 localMax = new Vector3(float.MinValue);

        for (int cx = 0; cx < 2; cx++)
        for (int cy = 0; cy < 2; cy++)
        for (int cz = 0; cz < 2; cz++)
        {
            Vector3 worldCorner = new Vector3(
                cx == 0 ? wMin.X : wMax.X,
                cy == 0 ? wMin.Y : wMax.Y,
                cz == 0 ? wMin.Z : wMax.Z);
            Vector3 localCorner = new Vector3(
                Vector3.Dot(worldCorner, h0),
                Vector3.Dot(worldCorner, up),
                Vector3.Dot(worldCorner, h1));
            localMin = Vector3.Min(localMin, localCorner);
            localMax = Vector3.Max(localMax, localCorner);
        }

        return new AABB(localMin, localMax);
    }
}
