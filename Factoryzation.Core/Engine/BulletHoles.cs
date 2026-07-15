using System.Collections.Generic;
using System.Numerics;

namespace Factoryzation.Core.Engine;

/// <summary>
/// Tracks recent bullet impact points so the world shader can draw them as
/// small dark indentations without spawning any real geometry.
/// </summary>
public static class BulletHoles
{
    public const int Max = 64;

    private static readonly List<Vector3> _positions = new(Max);
    private static readonly List<Vector3> _normals = new(Max);

    public static int Count => _positions.Count;

    public static void Clear()
    {
        _positions.Clear();
        _normals.Clear();
    }

    public static void Add(Vector3 position, Vector3 normal)
    {
        _positions.Add(position);
        _normals.Add(normal);
        if (_positions.Count > Max)
        {
            _positions.RemoveAt(0);
            _normals.RemoveAt(0);
        }
    }

    public static void CopyTo(float[] posArray, float[] normArray)
    {
        int n = _positions.Count;
        for (int i = 0; i < n; i++)
        {
            var p = _positions[i];
            posArray[i * 3 + 0] = p.X;
            posArray[i * 3 + 1] = p.Y;
            posArray[i * 3 + 2] = p.Z;

            var nrm = _normals[i];
            normArray[i * 3 + 0] = nrm.X;
            normArray[i * 3 + 1] = nrm.Y;
            normArray[i * 3 + 2] = nrm.Z;
        }
    }
}
