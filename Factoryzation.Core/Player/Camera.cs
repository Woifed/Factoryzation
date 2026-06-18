using System;
using System.Numerics;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.Player;

public class Camera
{
    public Vector3 Position;
    public float Yaw;
    public float Pitch;

    public float FieldOfView = 70f;
    public float NearPlane = 0.1f;
    public float FarPlane = 500f;
    public float AspectRatio = 16f / 9f;

    public float Sensitivity = 0.2f;

    public Camera(Vector3 position)
    {
        Position = position;
        Yaw = -90f;
        Pitch = 0f;
    }

    public Vector3 Forward
    {
        get
        {
            float yawRad = Yaw * MathHelper.Deg2Rad;
            float pitchRad = Pitch * MathHelper.Deg2Rad;
            return new Vector3(
                MathF.Cos(pitchRad) * MathF.Cos(yawRad),
                MathF.Sin(pitchRad),
                MathF.Cos(pitchRad) * MathF.Sin(yawRad));
        }
    }

    public Vector3 Right => Vector3.Normalize(Vector3.Cross(Forward, Vector3.UnitY));
    public Vector3 Up => Vector3.Normalize(Vector3.Cross(Right, Forward));

    public Vector3 FlatForward
    {
        get
        {
            var fwd = Forward;
            fwd.Y = 0;
            return Vector3.Normalize(fwd);
        }
    }

    public Matrix4x4 ViewMatrix
        => Matrix4x4.CreateLookAt(Position, Position + Forward, Vector3.UnitY);

    public Matrix4x4 ProjectionMatrix
        => Matrix4x4.CreatePerspectiveFieldOfView(
            FieldOfView * MathHelper.Deg2Rad,
            AspectRatio,
            NearPlane,
            FarPlane);

    public Matrix4x4 ViewProjectionMatrix => ViewMatrix * ProjectionMatrix;

    public void Rotate(float deltaYaw, float deltaPitch)
    {
        Yaw += deltaYaw * Sensitivity;
        Pitch += deltaPitch * Sensitivity;
        Pitch = MathHelper.Clamp(Pitch, -89f, 89f);
    }

    public Ray GetForwardRay(float distance = 5f)
        => new(Position, Forward, distance);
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
