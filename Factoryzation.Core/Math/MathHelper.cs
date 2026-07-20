using System;
using System.Numerics;

namespace Factoryzation.Core.Math;

public static class MathHelper
{
    public const float Deg2Rad = MathF.PI / 180f;
    public const float Rad2Deg = 180f / MathF.PI;
    public const float Epsilon = 1e-6f;

    public static float Clamp(float value, float min, float max)
        => MathF.Max(min, MathF.Min(max, value));

    public static float Lerp(float a, float b, float t)
        => a + (b - a) * Clamp(t, 0f, 1f);

    public static Vector3 Lerp(Vector3 a, Vector3 b, float t)
        => Vector3.Lerp(a, b, Clamp(t, 0f, 1f));

    public static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public static float DistanceXZ(Vector3 a, Vector3 b)
    {
        float dx = a.X - b.X;
        float dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    public static Vector3 Floor(Vector3 v)
        => new(MathF.Floor(v.X), MathF.Floor(v.Y), MathF.Floor(v.Z));

    public static Vector3 Ceil(Vector3 v)
        => new(MathF.Ceiling(v.X), MathF.Ceiling(v.Y), MathF.Ceiling(v.Z));

    public static Vector3Int ToChunkCoords(this Vector3 worldPos, int chunkSize)
        => new(
            (int)MathF.Floor(worldPos.X / chunkSize),
            (int)MathF.Floor(worldPos.Y / chunkSize),
            (int)MathF.Floor(worldPos.Z / chunkSize));

    public static Vector3 ToWorldCoords(this Vector3Int chunkCoord, int chunkSize)
        => new(chunkCoord.X * chunkSize, chunkCoord.Y * chunkSize, chunkCoord.Z * chunkSize);

    public static float GetAxis(this Vector3 v, int axis)
        => axis == 0 ? v.X : (axis == 1 ? v.Y : v.Z);

    public static Vector3 WithAxis(this Vector3 v, int axis, float value)
    {
        if (axis == 0) return new Vector3(value, v.Y, v.Z);
        if (axis == 1) return new Vector3(v.X, value, v.Z);
        return new Vector3(v.X, v.Y, value);
    }
}

public struct Vector3Int : IEquatable<Vector3Int>
{
    public int X;
    public int Y;
    public int Z;

    public Vector3Int(int x, int y, int z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static Vector3Int Zero => new(0, 0, 0);
    public static Vector3Int One => new(1, 1, 1);
    public static Vector3Int UnitX => new(1, 0, 0);
    public static Vector3Int UnitY => new(0, 1, 0);
    public static Vector3Int UnitZ => new(0, 0, 1);

    public static Vector3Int operator +(Vector3Int a, Vector3Int b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vector3Int operator -(Vector3Int a, Vector3Int b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vector3Int operator *(Vector3Int a, int s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vector3 operator +(Vector3Int a, Vector3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static bool operator ==(Vector3Int a, Vector3Int b) => a.Equals(b);
    public static bool operator !=(Vector3Int a, Vector3Int b) => !a.Equals(b);

    public bool Equals(Vector3Int other) => X == other.X && Y == other.Y && Z == other.Z;
    public override bool Equals(object? obj) => obj is Vector3Int v && Equals(v);
    public override int GetHashCode() => HashCode.Combine(X, Y, Z);
    public override string ToString() => $"({X}, {Y}, {Z})";
}
