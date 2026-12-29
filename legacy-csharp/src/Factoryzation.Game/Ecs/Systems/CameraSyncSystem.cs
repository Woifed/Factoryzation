using System.Numerics;
using Arch.Core;
using ArchWorld = Arch.Core.World;
using Factoryzation.Common.Math;
namespace Factoryzation.Game.Ecs;

using Factoryzation.Common.Ecs;

public static class CameraSyncSystem
{
    public const float EyeHeight = 1.62f;
    public const float CrouchEyeOffset = 0.4f;
    public static float BaseFov = 70f;
    public static bool AimActive;
    public const float NearPlane = 0.1f;
    public const float FarPlane = 2000f;
    private const float SprintFovBoost = 10f;
    private const float WallRunFovBoost = 20f;
    private const float FovLerpSpeed = 14f;
    private const float WallRunFovBufferDuration = 1f;
    private const float WallRunTiltDegrees = 12f;
    private const float TiltSmoothIn = 8f;
    private const float TiltSmoothOut = 5f;

    private static readonly QueryDescription PlayerQuery = new QueryDescription()
        .WithAll<CPlayerTag, CPosition, CCamera, CMoveInput, CEyePosition, CCameraMatrices, CParkour, CPlayerScale, CGravity>()
        .WithNone<CRemotePlayer>();

    public static void Update(ArchWorld world, float dt, float aspectRatio)
    {
        world.Query(in PlayerQuery, (ref CPosition pos, ref CCamera cam, ref CMoveInput input, ref CEyePosition eye, ref CCameraMatrices matrices, ref CParkour parkour, ref CPlayerScale scale, ref CGravity gravity) =>
        {
            float s = scale.Value;
            Vector3 up = Vector3.Normalize(-gravity.Dir);

            float eyeOffset = (input.CrouchHeld ? EyeHeight - CrouchEyeOffset : EyeHeight) * s;
            eye.Value = pos.Value + up * eyeOffset;

            float yawRad = input.Yaw * MathHelper.Deg2Rad;
            float pitchRad = input.Pitch * MathHelper.Deg2Rad;

            Vector3 forward = OrientationForwardFromYawPitch(yawRad, pitchRad, up);

            bool shouldTilt = parkour.State == PlayerMovementState.WallRunning;
            float targetTilt = 0f;
            if (shouldTilt && parkour.WallNormal.LengthSquared() > 0.001f)
            {
                Vector3 hForward = OrientationForwardFromYawPitch(yawRad, 0, up);
                Vector3 hRight = Vector3.Normalize(Vector3.Cross(hForward, up));
                float dot = Vector3.Dot(hRight, parkour.WallNormal);
                targetTilt = -dot * WallRunTiltDegrees;
            }

            float smoothSpeed = targetTilt > MathF.Abs(parkour.WallRunTilt) ? TiltSmoothIn : TiltSmoothOut;
            parkour.WallRunTilt = MathHelper.Lerp(parkour.WallRunTilt, targetTilt, smoothSpeed * dt);

            if (MathF.Abs(parkour.WallRunTilt) > 0.01f)
            {
                float tiltRad = parkour.WallRunTilt * MathHelper.Deg2Rad;
                up = Vector3.Transform(up, Matrix4x4.CreateFromAxisAngle(forward, tiltRad));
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

    public static Vector3 GetForward(CMoveInput input, Vector3 up)
    {
        float yawRad = input.Yaw * MathHelper.Deg2Rad;
        float pitchRad = input.Pitch * MathHelper.Deg2Rad;
        return OrientationForwardFromYawPitch(yawRad, pitchRad, up);
    }

    public static (Vector3 Forward, Vector3 Right, Vector3 Up) GetOrientation(CMoveInput input)
    {
        return GetOrientation(input, Vector3.UnitY);
    }

    public static (Vector3 Forward, Vector3 Right, Vector3 Up) GetOrientation(CMoveInput input, Vector3 up)
    {
        up = Vector3.Normalize(up);
        Vector3 forward = GetForward(input, up);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, up));
        up = Vector3.Normalize(Vector3.Cross(right, forward));
        return (forward, right, up);
    }

    public static Vector3 GetNorth(Vector3 up)
    {
        if (MathF.Abs(up.Y) < 0.99f)
            return Vector3.Normalize(Vector3.UnitY - up * Vector3.Dot(Vector3.UnitY, up));
        return Vector3.Normalize(Vector3.UnitZ - up * Vector3.Dot(Vector3.UnitZ, up));
    }

    public static Vector3 OrientationForwardFromYawPitch(float yawRad, float pitchRad, Vector3 up)
    {
        Vector3 north = GetNorth(up);
        Vector3 east = Vector3.Normalize(Vector3.Cross(north, up));
        Vector3 horizontal = north * MathF.Cos(yawRad) + east * MathF.Sin(yawRad);
        Vector3 forward = horizontal * MathF.Cos(pitchRad) + up * MathF.Sin(pitchRad);
        if (forward.LengthSquared() < 0.001f)
            forward = horizontal;
        return Vector3.Normalize(forward);
    }

    public static (float Yaw, float Pitch) YawPitchFromDirection(Vector3 direction, Vector3 up)
    {
        up = Vector3.Normalize(up);
        float pitchRad = MathF.Asin(Math.Clamp(Vector3.Dot(direction, up), -1f, 1f));
        Vector3 horizontal = direction - up * Vector3.Dot(direction, up);
        float hLen = horizontal.Length();
        if (hLen < 0.001f)
            return (0f, pitchRad * MathHelper.Rad2Deg);
        Vector3 north = GetNorth(up);
        Vector3 east = Vector3.Normalize(Vector3.Cross(north, up));
        float cosYaw = Vector3.Dot(horizontal / hLen, north);
        float sinYaw = Vector3.Dot(horizontal / hLen, east);
        float yawRad = MathF.Atan2(sinYaw, cosYaw);
        return (yawRad * MathHelper.Rad2Deg, pitchRad * MathHelper.Rad2Deg);
    }
}
