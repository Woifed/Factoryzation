using System.Numerics;

namespace Factoryzation.Core.Math;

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
