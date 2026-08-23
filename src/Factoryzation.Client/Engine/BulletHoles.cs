using System.Collections.Generic;
using System.Numerics;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

/// <summary>
/// Tracks recent bullet impact points so the world shader can draw them as
/// small dark indentations without spawning any real geometry.
/// </summary>
public static class BulletHoles
{
    public const int Max = 64;

    private static readonly List<Vector3> _positions = new(Max);
    private static readonly List<Vector3> _normals = new(Max);
    private static readonly List<float> _ages = new(Max);

    public static int Count => _positions.Count;

    public static void Clear()
    {
        _positions.Clear();
        _normals.Clear();
        _ages.Clear();
    }

    public static void Add(Vector3 position, Vector3 normal)
    {
        _positions.Add(position);
        _normals.Add(normal);
        _ages.Add(0f);
        if (_positions.Count > Max)
        {
            _positions.RemoveAt(0);
            _normals.RemoveAt(0);
            _ages.RemoveAt(0);
        }
    }

    public static void Update(float deltaTime)
    {
        for (int i = 0; i < _ages.Count; i++)
            _ages[i] += deltaTime;
    }

    public static void CopyTo(float[] posArray, float[] normArray, float[] ageArray)
    {
        int n = _positions.Count;
        for (int i = 0; i < n; i++)
        {
            var pos = _positions[i];
            posArray[i * 3 + 0] = pos.X;
            posArray[i * 3 + 1] = pos.Y;
            posArray[i * 3 + 2] = pos.Z;

            var normal = _normals[i];
            normArray[i * 3 + 0] = normal.X;
            normArray[i * 3 + 1] = normal.Y;
            normArray[i * 3 + 2] = normal.Z;

            ageArray[i] = _ages[i];
        }
    }
}
