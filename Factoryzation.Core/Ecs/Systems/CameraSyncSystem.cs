using System.Numerics;
using Arch.Core;
using ArchWorld = Arch.Core.World;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.Ecs;

public static class CameraSyncSystem
{
    public const float EyeHeight = 1.62f;
    public const float CrouchEyeOffset = 0.4f;
    public const float BaseFov = 70f;
    public static bool AimActive;
    public const float NearPlane = 0.1f;
    public const float FarPlane = 2000f;
    public const float DefaultAspectRatio = 16f / 9f;
    public const float Sensitivity = 0.2f;
    private const float SprintFovBoost = 10f;
    private const float WallRunFovBoost = 20f;
    private const float AimFovReduction = 15f;
    private const float FovLerpSpeed = 14f;
    private const float WallRunFovBufferDuration = 1f;
    private const float WallRunTiltDegrees = 12f;
    private const float TiltSmoothIn = 8f;
    private const float TiltSmoothOut = 5f;

    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CPosition, CCamera, CMoveInput, CEyePosition, CCameraMatrices, CParkour, CPlayerScale>();

    public static void Update(ArchWorld world, float dt, float aspectRatio)
    {
        world.Query(in PlayerQuery, (ref CPosition pos, ref CCamera cam, ref CMoveInput input, ref CEyePosition eye, ref CCameraMatrices matrices, ref CParkour parkour, ref CPlayerScale scale) =>
        {
            float s = scale.Value;
            float eyeOffset = (input.CrouchHeld ? EyeHeight - CrouchEyeOffset : EyeHeight) * s;
            eye.Value = pos.Value + Vector3.UnitY * eyeOffset;

            float yawRad = input.Yaw * MathHelper.Deg2Rad;
            float pitchRad = input.Pitch * MathHelper.Deg2Rad;

            Vector3 forward = new(
                MathF.Cos(pitchRad) * MathF.Cos(yawRad),
                MathF.Sin(pitchRad),
                MathF.Cos(pitchRad) * MathF.Sin(yawRad));

            Vector3 up = Vector3.UnitY;

            bool shouldTilt = parkour.State == PlayerMovementState.WallRunning;
            float targetTilt = 0f;
            if (shouldTilt && parkour.WallNormal.LengthSquared() > 0.001f)
            {
                Vector3 hForward = new(MathF.Cos(yawRad), 0, MathF.Sin(yawRad));
                Vector3 hRight = Vector3.Normalize(Vector3.Cross(hForward, Vector3.UnitY));
                float dot = Vector3.Dot(hRight, parkour.WallNormal);
                targetTilt = -dot * WallRunTiltDegrees;
            }

            float smoothSpeed = targetTilt > MathF.Abs(parkour.WallRunTilt) ? TiltSmoothIn : TiltSmoothOut;
            parkour.WallRunTilt = MathHelper.Lerp(parkour.WallRunTilt, targetTilt, smoothSpeed * dt);

            if (MathF.Abs(parkour.WallRunTilt) > 0.01f)
            {
                float tiltRad = parkour.WallRunTilt * MathHelper.Deg2Rad;
                up = Vector3.Transform(Vector3.UnitY, Matrix4x4.CreateFromAxisAngle(forward, tiltRad));
            }

            if (parkour.State == PlayerMovementState.WallRunning)
                parkour.WallRunFovBufferTimer = WallRunFovBufferDuration;
            else
                parkour.WallRunFovBufferTimer = MathF.Max(parkour.WallRunFovBufferTimer - dt, 0f);

            float targetFov;
            if (parkour.WallRunFovBufferTimer > 0f)
                targetFov = BaseFov + WallRunFovBoost;
            else if (parkour.IsSprinting)
                targetFov = BaseFov + SprintFovBoost;
            else
                targetFov = BaseFov;
            matrices.CurrentFov = MathHelper.Lerp(matrices.CurrentFov, targetFov, FovLerpSpeed * dt);

            matrices.View = Matrix4x4.CreateLookAt(eye.Value, eye.Value + forward, up);
            matrices.Projection = Matrix4x4.CreatePerspectiveFieldOfView(
                matrices.CurrentFov * MathHelper.Deg2Rad, aspectRatio, NearPlane, FarPlane);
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
