using System.Numerics;
using System.Runtime.InteropServices;

namespace Factoryzation.Client.Models;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

[StructLayout(LayoutKind.Sequential)]
public struct ModelOffset
{
    public Vector3 Position;
    public Vector3 Rotation;
    public Vector3 Scale;

    public static readonly ModelOffset Identity = new()
    {
        Position = Vector3.Zero,
        Rotation = Vector3.Zero,
        Scale = Vector3.One
    };

    public Matrix4x4 ToMatrix()
    {
        Matrix4x4 translation = Matrix4x4.CreateTranslation(Position);
        Matrix4x4 rotationX = Matrix4x4.CreateRotationX(BbMathHelper.DegreesToRadians(Rotation.X));
        Matrix4x4 rotationY = Matrix4x4.CreateRotationY(BbMathHelper.DegreesToRadians(Rotation.Y));
        Matrix4x4 rotationZ = Matrix4x4.CreateRotationZ(BbMathHelper.DegreesToRadians(Rotation.Z));
        Matrix4x4 scale = Matrix4x4.CreateScale(Scale);

        return scale * rotationX * rotationY * rotationZ * translation;
    }

    public static ModelOffset Lerp(ModelOffset a, ModelOffset b, float t)
    {
        t = System.Math.Clamp(t, 0f, 1f);
        return new ModelOffset
        {
            Position = Vector3.Lerp(a.Position, b.Position, t),
            Rotation = Vector3.Lerp(a.Rotation, b.Rotation, t),
            Scale = Vector3.Lerp(a.Scale, b.Scale, t)
        };
    }
}
