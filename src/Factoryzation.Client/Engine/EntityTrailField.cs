using System;
using System.Numerics;
using Silk.NET.OpenGL;
using Factoryzation.Common.Math;
namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

/// <summary>
/// CPU-side trail field that records entity hitbox movement into a texture.
/// The grass shader samples this to bend blades away from entities.
///
/// Texture layout (RGBA):
///   R,G = entity movement direction (encoded 0..1, decoded *2-1 in shader)
///   B   = interaction strength (0 = none, 1 = strong)
///   A   = entity foot Y position (encoded 0..255)
///
/// TrailParams.xy = world-space origin of the field
/// TrailParams.z  = inverse world-size (UV = worldPos * z)
/// TrailParams.w  = overall strength (0 = disabled)
/// </summary>
public sealed class EntityTrailField : IDisposable
{
    private readonly GL _gl;
    private uint _texture;

    private readonly byte[] _cpuBuffer;
    private const int TexSize = 64;
    private const float WorldSize = 32f;
    private const float InverseWorldSize = 1f / WorldSize;

    private const float DecayPerSecond = 0.215f;
    private const float EntityStrength = 200f;
    private const float TrailHitboxScale = 0.55f;

    public EntityTrailField(GL gl)
    {
        _gl = gl;
        _cpuBuffer = new byte[TexSize * TexSize * 4];
        CreateTexture();
    }

    private unsafe void CreateTexture()
    {
        _texture = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, _texture);

        int wrapClamp = (int)TextureWrapMode.ClampToEdge;
        int filterLinear = (int)TextureMinFilter.Linear;
        int filterLinearMag = (int)TextureMagFilter.Linear;
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, ref wrapClamp);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, ref wrapClamp);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, ref filterLinear);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, ref filterLinearMag);

        fixed (byte* ptr = _cpuBuffer)
        {
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba,
                TexSize, TexSize, 0, PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        }

        _gl.BindTexture(TextureTarget.Texture2D, 0);
    }

    /// <summary>
    /// Call each frame before rendering. Fades existing trail, then writes new entity data.
    /// </summary>
    /// <param name="entities">Array of (position, velocity, hitboxWidth, hitboxHeight)</param>
    /// <param name="playerPos">World-space position of the local player (trail field center)</param>
    /// <param name="dt">Frame delta time</param>
    public unsafe void Update(ReadOnlySpan<EntityTrailEntry> entities, Vector3 playerPos, float dt)
    {
        float originX = playerPos.X - WorldSize * 0.5f;
        float originZ = playerPos.Z - WorldSize * 0.5f;

        float decayFactor = MathF.Pow(DecayPerSecond, dt);

        for (int i = 0; i < _cpuBuffer.Length; i += 4)
        {
            _cpuBuffer[i + 0] = (byte)(_cpuBuffer[i + 0] * decayFactor);
            _cpuBuffer[i + 1] = (byte)(_cpuBuffer[i + 1] * decayFactor);
            _cpuBuffer[i + 2] = (byte)(_cpuBuffer[i + 2] * decayFactor);
        }

        foreach (ref readonly var entry in entities)
        {
            if (!entry.IsGrounded) continue;

            float speed = entry.Velocity.Length();

            float trailHalfW = entry.HitboxWidth * 0.5f * TrailHitboxScale;

            float minX = entry.Position.X - trailHalfW;
            float maxX = entry.Position.X + trailHalfW;
            float minZ = entry.Position.Z - trailHalfW;
            float maxZ = entry.Position.Z + trailHalfW;

            int texMinX = System.Math.Max(0, (int)((minX - originX) * InverseWorldSize * TexSize));
            int texMaxX = System.Math.Min(TexSize - 1, (int)((maxX - originX) * InverseWorldSize * TexSize));
            int texMinZ = System.Math.Max(0, (int)((minZ - originZ) * InverseWorldSize * TexSize));
            int texMaxZ = System.Math.Min(TexSize - 1, (int)((maxZ - originZ) * InverseWorldSize * TexSize));

            byte encY = (byte)System.Math.Clamp((int)entry.Position.Y, 0, 255);

            for (int tz = texMinZ; tz <= texMaxZ; tz++)
            {
                for (int tx = texMinX; tx <= texMaxX; tx++)
                {
                    int idx = (tz * TexSize + tx) * 4;

                    if (speed >= 0.05f)
                    {
                        Vector2 dir = new(entry.Velocity.X, entry.Velocity.Z);
                        if (dir.LengthSquared() > 0.001f)
                            dir = Vector2.Normalize(dir);
                        else
                            continue;

                        byte encDirX = (byte)((dir.X * 0.5f + 0.5f) * 255);
                        byte encDirY = (byte)((dir.Y * 0.5f + 0.5f) * 255);
                        float normalizedSpeed = MathF.Min(speed / 8f, 1f);
                        byte strength = (byte)(MathF.Min(normalizedSpeed * EntityStrength, 255f));

                        if (strength >= _cpuBuffer[idx + 2])
                        {
                            _cpuBuffer[idx + 0] = encDirX;
                            _cpuBuffer[idx + 1] = encDirY;
                            _cpuBuffer[idx + 3] = encY;
                        }
                        _cpuBuffer[idx + 2] = System.Math.Max(_cpuBuffer[idx + 2], strength);
                    }
                    else
                    {
                        _cpuBuffer[idx + 2] = System.Math.Max(_cpuBuffer[idx + 2], (byte)255);
                    }
                }
            }
        }

        _gl.BindTexture(TextureTarget.Texture2D, _texture);
        fixed (byte* ptr = _cpuBuffer)
        {
            _gl.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0,
                TexSize, TexSize, PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        }
        _gl.BindTexture(TextureTarget.Texture2D, 0);
    }

    public void Bind(TextureUnit unit)
    {
        _gl.ActiveTexture(unit);
        _gl.BindTexture(TextureTarget.Texture2D, _texture);
    }

    public Vector4 GetTrailParams(Vector3 playerPos)
    {
        float originX = playerPos.X - WorldSize * 0.5f;
        float originZ = playerPos.Z - WorldSize * 0.5f;
        return new Vector4(originX, originZ, InverseWorldSize, 1f);
    }

    public Vector2 GetTrailNoiseOrigin(Vector3 playerPos)
    {
        return new Vector2(playerPos.X, playerPos.Z);
    }

    public void Dispose()
    {
        if (_texture != 0)
        {
            _gl.DeleteTexture(_texture);
            _texture = 0;
        }
    }
}

public readonly struct EntityTrailEntry
{
    public readonly Vector3 Position;
    public readonly Vector3 Velocity;
    public readonly float HitboxWidth;
    public readonly float HitboxHeight;
    public readonly bool IsGrounded;

    public EntityTrailEntry(Vector3 position, Vector3 velocity, float hitboxWidth, float hitboxHeight, bool isGrounded)
    {
        Position = position;
        Velocity = velocity;
        HitboxWidth = hitboxWidth;
        HitboxHeight = hitboxHeight;
        IsGrounded = isGrounded;
    }
}
