using System.Numerics;
using Arch.Core;
using ArchWorld = Arch.Core.World;
using Factoryzation.Core.Math;
using Factoryzation.Core.World;
using VoxelWorld = Factoryzation.Core.World.VoxelWorld;
using BlockRegistry = Factoryzation.Core.World.BlockRegistry;
using BlockHitboxRegistry = Factoryzation.Core.World.BlockHitboxRegistry;

namespace Factoryzation.Core.Ecs;

public static class CollisionSystem
{
    public const float DefaultHeight = 1.8f;
    public const float DefaultWidth = 0.6f;
    public const float CrouchHeight = 1.2f;
    public const float EyeHeight = 1.62f;

    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CPosition, CVelocity, CPhysics, CMoveInput, CParkour>();

    public static void Update(ArchWorld world, float dt, VoxelWorld voxelWorld)
    {
        world.Query(in PlayerQuery, (ref CPosition pos, ref CVelocity vel, ref CPhysics phys, ref CMoveInput input, ref CParkour parkour) =>
        {
            float height = input.CrouchHeld ? CrouchHeight : DefaultHeight;

            Vector3 displacement = vel.Value * dt;

            float maxStep = DefaultWidth * 0.9f;
            float maxDisp = MathF.Max(MathF.Abs(displacement.X), MathF.Max(MathF.Abs(displacement.Y), MathF.Abs(displacement.Z)));
            int steps = (int)MathF.Ceiling(maxDisp / maxStep);
            if (steps < 1) steps = 1;

            Vector3 stepDisp = displacement / steps;

            phys.IsGrounded = false;

            for (int s = 0; s < steps; s++)
            {
                pos.Value = new Vector3(pos.Value.X + stepDisp.X, pos.Value.Y, pos.Value.Z);
                ResolveAxisCollision(ref pos, ref vel, ref phys, voxelWorld, 0, height, parkour);

                pos.Value = new Vector3(pos.Value.X, pos.Value.Y + stepDisp.Y, pos.Value.Z);
                ResolveAxisCollision(ref pos, ref vel, ref phys, voxelWorld, 1, height, parkour);

                pos.Value = new Vector3(pos.Value.X, pos.Value.Y, pos.Value.Z + stepDisp.Z);
                ResolveAxisCollision(ref pos, ref vel, ref phys, voxelWorld, 2, height, parkour);
            }
        });
    }

    private static void ResolveAxisCollision(ref CPosition pos, ref CVelocity vel, ref CPhysics phys, VoxelWorld world, int axis, float height, CParkour parkour)
    {
        AABB playerBox = GetBoundingBox(pos.Value, height);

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

            var hitbox = BlockHitboxRegistry.Get(blockId);
            ushort variant = world.GetVariant(x, y, z);
            var aabbs = hitbox.GetLocalAABBs(world.GetBlock, x, y, z, variant);

            foreach (var localAABB in aabbs)
            {
                AABB blockBox = new(
                    new Vector3(x, y, z) + localAABB.Min,
                    new Vector3(x, y, z) + localAABB.Max);

                playerBox = GetBoundingBox(pos.Value, height);
                if (!playerBox.Intersects(blockBox)) continue;

                switch (axis)
                {
                    case 0:
                        if (parkour.IsWallRunning && MathF.Abs(parkour.WallNormal.X) > 0.5f)
                        {
                            bool pushAway = (vel.Value.X <= 0 && parkour.WallNormal.X > 0) ||
                                            (vel.Value.X > 0 && parkour.WallNormal.X < 0);
                            if (pushAway) return;
                        }
                        if (vel.Value.X > 0)
                            pos.Value = new Vector3(blockBox.Min.X - DefaultWidth * 0.5f - 0.001f, pos.Value.Y, pos.Value.Z);
                        else
                            pos.Value = new Vector3(blockBox.Max.X + DefaultWidth * 0.5f + 0.001f, pos.Value.Y, pos.Value.Z);
                        vel.Value = new Vector3(0, vel.Value.Y, vel.Value.Z);
                        return;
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
                        if (parkour.IsWallRunning && MathF.Abs(parkour.WallNormal.Z) > 0.5f)
                        {
                            bool pushAway = (vel.Value.Z <= 0 && parkour.WallNormal.Z > 0) ||
                                            (vel.Value.Z > 0 && parkour.WallNormal.Z < 0);
                            if (pushAway) return;
                        }
                        if (vel.Value.Z > 0)
                            pos.Value = new Vector3(pos.Value.X, pos.Value.Y, blockBox.Min.Z - DefaultWidth * 0.5f - 0.001f);
                        else
                            pos.Value = new Vector3(pos.Value.X, pos.Value.Y, blockBox.Max.Z + DefaultWidth * 0.5f + 0.001f);
                        vel.Value = new Vector3(vel.Value.X, vel.Value.Y, 0);
                        return;
                }
            }
        }
    }

    public static AABB GetBoundingBox(Vector3 position, float height)
    {
        return new AABB(
            position - new Vector3(DefaultWidth * 0.5f, 0, DefaultWidth * 0.5f),
            position + new Vector3(DefaultWidth * 0.5f, height, DefaultWidth * 0.5f));
    }
}
