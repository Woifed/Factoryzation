using System.Numerics;

namespace Factoryzation.Core.Engine;

public struct Frustum
{
    private Vector4 _left, _right, _bottom, _top, _near, _far;

    public void Update(Matrix4x4 viewProj)
    {
        _left.X = viewProj.M14 + viewProj.M11;
        _left.Y = viewProj.M24 + viewProj.M21;
        _left.Z = viewProj.M34 + viewProj.M31;
        _left.W = viewProj.M44 + viewProj.M41;

        _right.X = viewProj.M14 - viewProj.M11;
        _right.Y = viewProj.M24 - viewProj.M21;
        _right.Z = viewProj.M34 - viewProj.M31;
        _right.W = viewProj.M44 - viewProj.M41;

        _bottom.X = viewProj.M14 + viewProj.M12;
        _bottom.Y = viewProj.M24 + viewProj.M22;
        _bottom.Z = viewProj.M34 + viewProj.M32;
        _bottom.W = viewProj.M44 + viewProj.M42;

        _top.X = viewProj.M14 - viewProj.M12;
        _top.Y = viewProj.M24 - viewProj.M22;
        _top.Z = viewProj.M34 - viewProj.M32;
        _top.W = viewProj.M44 - viewProj.M42;

        _near.X = viewProj.M14 + viewProj.M13;
        _near.Y = viewProj.M24 + viewProj.M23;
        _near.Z = viewProj.M34 + viewProj.M33;
        _near.W = viewProj.M44 + viewProj.M43;

        _far.X = viewProj.M14 - viewProj.M13;
        _far.Y = viewProj.M24 - viewProj.M23;
        _far.Z = viewProj.M34 - viewProj.M33;
        _far.W = viewProj.M44 - viewProj.M43;

        NormalizePlane(ref _left);
        NormalizePlane(ref _right);
        NormalizePlane(ref _bottom);
        NormalizePlane(ref _top);
        NormalizePlane(ref _near);
        NormalizePlane(ref _far);
    }

    public bool IntersectsAABB(Vector3 min, Vector3 max)
    {
        if (!IsOnPositiveSide(_left, min, max)) return false;
        if (!IsOnPositiveSide(_right, min, max)) return false;
        if (!IsOnPositiveSide(_bottom, min, max)) return false;
        if (!IsOnPositiveSide(_top, min, max)) return false;
        if (!IsOnPositiveSide(_near, min, max)) return false;
        if (!IsOnPositiveSide(_far, min, max)) return false;
        return true;
    }

    private static bool IsOnPositiveSide(Vector4 plane, Vector3 aabbMin, Vector3 aabbMax)
    {
        float px = plane.X > 0 ? aabbMax.X : aabbMin.X;
        float py = plane.Y > 0 ? aabbMax.Y : aabbMin.Y;
        float pz = plane.Z > 0 ? aabbMax.Z : aabbMin.Z;
        return plane.X * px + plane.Y * py + plane.Z * pz + plane.W >= 0;
    }

    private static void NormalizePlane(ref Vector4 plane)
    {
        float len = MathF.Sqrt(plane.X * plane.X + plane.Y * plane.Y + plane.Z * plane.Z);
        if (len > 0)
        {
            float inv = 1f / len;
            plane.X *= inv;
            plane.Y *= inv;
            plane.Z *= inv;
            plane.W *= inv;
        }
    }

    // Точечное сравнение всех плоскостей для кэширования фрустума в рендерере
    // (камера неподвижна -> не пересчитывать видимый набор чанков).
    public bool Equals(Frustum other)
        => _left == other._left && _right == other._right
        && _bottom == other._bottom && _top == other._top
        && _near == other._near && _far == other._far;

    public static bool operator ==(Frustum left, Frustum right) => left.Equals(right);
    public static bool operator !=(Frustum left, Frustum right) => !left.Equals(right);

    public override bool Equals(object? obj) => obj is Frustum f && Equals(f);
    public override int GetHashCode() => _left.GetHashCode() ^ _far.GetHashCode();
}
