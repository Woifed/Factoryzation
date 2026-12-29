using System;
using System.Numerics;

namespace Factoryzation.Client.Models;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

internal static class BbMathHelper
{
    public static float DegreesToRadians(float degrees) => degrees * MathF.PI / 180f;

    public static Matrix4x4 CreateFromEulerDegrees(Vector3 euler)
    {
        float rx = DegreesToRadians(euler.X);
        float ry = DegreesToRadians(euler.Y);
        float rz = DegreesToRadians(euler.Z);
        return Matrix4x4.CreateRotationX(rx) * Matrix4x4.CreateRotationY(ry) * Matrix4x4.CreateRotationZ(rz);
    }
}
