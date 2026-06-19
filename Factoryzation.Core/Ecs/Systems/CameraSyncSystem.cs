using System.Numerics;
using Arch.Core;
using ArchWorld = Arch.Core.World;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.Ecs;

public static class CameraSyncSystem
{
    public const float EyeHeight = 1.62f;
    public const float CrouchEyeOffset = 0.4f;
    public const float FOV = 70f;
    public const float NearPlane = 0.1f;
    public const float FarPlane = 500f;
    public static float AspectRatio = 16f / 9f;
    public const float Sensitivity = 0.2f;

    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CPosition, CCamera, CMoveInput, CEyePosition, CCameraMatrices>();

    public static void Update(ArchWorld world, float dt)
    {
        world.Query(in PlayerQuery, (ref CPosition pos, ref CCamera cam, ref CMoveInput input, ref CEyePosition eye, ref CCameraMatrices matrices) =>
        {
            float eyeOffset = input.CrouchHeld ? EyeHeight - CrouchEyeOffset : EyeHeight;
            eye.Value = pos.Value + Vector3.UnitY * eyeOffset;

            float yawRad = input.Yaw * MathHelper.Deg2Rad;
            float pitchRad = input.Pitch * MathHelper.Deg2Rad;

            Vector3 forward = new(
                MathF.Cos(pitchRad) * MathF.Cos(yawRad),
                MathF.Sin(pitchRad),
                MathF.Cos(pitchRad) * MathF.Sin(yawRad));

            matrices.View = Matrix4x4.CreateLookAt(eye.Value, eye.Value + forward, Vector3.UnitY);
            matrices.Projection = Matrix4x4.CreatePerspectiveFieldOfView(
                FOV * MathHelper.Deg2Rad, AspectRatio, NearPlane, FarPlane);
        });
    }

    public static Vector3 GetForward(CMoveInput input)
    {
        float yawRad = input.Yaw * MathHelper.Deg2Rad;
        float pitchRad = input.Pitch * MathHelper.Deg2Rad;
        return Vector3.Normalize(new Vector3(
            MathF.Cos(pitchRad) * MathF.Cos(yawRad),
            MathF.Sin(pitchRad),
            MathF.Cos(pitchRad) * MathF.Sin(yawRad)));
    }

    public static (Vector3 Forward, Vector3 Right, Vector3 Up) GetOrientation(CMoveInput input)
    {
        Vector3 forward = GetForward(input);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        Vector3 up = Vector3.Normalize(Vector3.Cross(right, forward));
        return (forward, right, up);
    }
}
