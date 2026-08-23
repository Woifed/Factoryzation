using System.Numerics;

namespace Factoryzation.Common.Math;

public enum ArmorType : byte
{
    None = 0,
    Parkour = 1,
    Combat = 2,
    Mining = 3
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

    public bool Raycast(Vector3 origin, Vector3 direction, float maxDistance,
        out float hitDistance, out Vector3 hitNormal)
    {
        hitDistance = 0;
        hitNormal = Vector3.Zero;

        float invDirX = direction.X != 0 ? 1f / direction.X : float.PositiveInfinity;
        float invDirY = direction.Y != 0 ? 1f / direction.Y : float.PositiveInfinity;
        float invDirZ = direction.Z != 0 ? 1f / direction.Z : float.PositiveInfinity;

        float tNearX = (Min.X - origin.X) * invDirX;
        float tFarX = (Max.X - origin.X) * invDirX;
        if (tNearX > tFarX) (tNearX, tFarX) = (tFarX, tNearX);

        float tNearY = (Min.Y - origin.Y) * invDirY;
        float tFarY = (Max.Y - origin.Y) * invDirY;
        if (tNearY > tFarY) (tNearY, tFarY) = (tFarY, tNearY);

        float tNearZ = (Min.Z - origin.Z) * invDirZ;
        float tFarZ = (Max.Z - origin.Z) * invDirZ;
        if (tNearZ > tFarZ) (tFarZ, tNearZ) = (tNearZ, tFarZ);

        float tEntry = MathF.Max(tNearX, MathF.Max(tNearY, tNearZ));
        float tExit = MathF.Min(tFarX, MathF.Min(tFarY, tFarZ));

        if (tEntry > tExit || tExit < 0)
            return false;

        float t = tEntry >= 0 ? tEntry : tExit;
        if (t > maxDistance)
            return false;

        hitDistance = t;

        float nx = 0, ny = 0, nz = 0;
        const float eps = 0.0001f;
        if (MathF.Abs(t - tNearX) < eps) nx = direction.X > 0 ? -1 : 1;
        else if (MathF.Abs(t - tNearY) < eps) ny = direction.Y > 0 ? -1 : 1;
        else nz = direction.Z > 0 ? -1 : 1;
        hitNormal = new Vector3(nx, ny, nz);

        return true;
    }
}

public struct Ray
{
    public Vector3 Origin;
    public Vector3 Direction;
    public float MaxDistance;

    public Ray(Vector3 origin, Vector3 direction, float maxDistance)
    {
        Origin = origin;
        Direction = Vector3.Normalize(direction);
        MaxDistance = maxDistance;
    }
}
