using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.OpenGL;
using Factoryzation.Common.Math;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public sealed class GrassRenderer : IDisposable
{
    private readonly GL _gl;
    private GrassShader? _shader;
    private uint _bladeVao;
    private uint _bladeVbo;
    private uint _instanceVbo;
    private uint _windNoiseTex;
    private EntityTrailField? _trailField;

    private readonly List<float> _instanceData = new(8192);

    private const int BladesPerBlockNear = 12;
    private const int BladesPerBlockMid = 8;
    private const int BladesPerBlockFar = 4;
    private const float LodNearDist = 256f;
    private const float LodMidDist = 576f;
    private const float BladeHeight = 0.4f;

    private const int ClumpsPerCell = 4;
    private const float ClumpCellSize = 4.0f;

    private const int NoiseSize = 128;
    private const float NoiseScale = 0.08f;

    private const int InstanceStride = 32;

    public GrassRenderer(GL gl)
    {
        _gl = gl;
        _shader = new GrassShader(gl);
        SetupBladeMesh();
        SetupInstanceBuffer();
        CreateWindNoiseTexture();
        _trailField = new EntityTrailField(gl);
    }

    private unsafe void SetupBladeMesh()
    {
        _bladeVao = _gl.GenVertexArray();
        _bladeVbo = _gl.GenBuffer();

        _gl.BindVertexArray(_bladeVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _bladeVbo);

        float[] bladeVertices =
        [
            0, 0, 0,  -1, 0,
            0, 0, 0,   1, 0,
            0, 0, 0,  -1, 1,
            0, 0, 0,   1, 0,
            0, 0, 0,   1, 1,
            0, 0, 0,  -1, 1,
        ];

        fixed (float* ptr = bladeVertices)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer,
                (nuint)(bladeVertices.Length * sizeof(float)),
                ptr, BufferUsageARB.StaticDraw);
        }

        uint bladeStride = 20;

        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, bladeStride, (void*)0);
        _gl.EnableVertexAttribArray(0);

        _gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, bladeStride, (void*)12);
        _gl.EnableVertexAttribArray(1);

        _gl.BindVertexArray(0);
    }

    private unsafe void SetupInstanceBuffer()
    {
        _instanceVbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _instanceVbo);
        _gl.BufferData(BufferTargetARB.ArrayBuffer, 0, null, BufferUsageARB.StreamDraw);

        _gl.BindVertexArray(_bladeVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _instanceVbo);

        uint stride = (uint)InstanceStride;

        _gl.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.EnableVertexAttribArray(2);
        _gl.VertexAttribDivisor(2, 1);

        _gl.VertexAttribPointer(3, 1, VertexAttribPointerType.Float, false, stride, (void*)12);
        _gl.EnableVertexAttribArray(3);
        _gl.VertexAttribDivisor(3, 1);

        _gl.VertexAttribPointer(4, 4, VertexAttribPointerType.Float, false, stride, (void*)16);
        _gl.EnableVertexAttribArray(4);
        _gl.VertexAttribDivisor(4, 1);

        _gl.BindVertexArray(0);
    }

    private static float Hash21(float x, float z)
    {
        float n = MathF.Sin(x * 127.1f + z * 311.7f) * 43758.5453f;
        return n - MathF.Floor(n);
    }

    private static float Hash21Vec2(Vector2 p)
    {
        float n = MathF.Sin(p.X * 127.1f + p.Y * 311.7f) * 43758.5453f;
        return n - MathF.Floor(n);
    }

    private static float NoiseFast(Vector2 p)
    {
        Vector2 i = new(MathF.Floor(p.X), MathF.Floor(p.Y));
        Vector2 f = p - i;
        f = f * f * (new Vector2(3.0f) - f * 2.0f);
        float a = Hash21Vec2(i);
        float b = Hash21Vec2(i + Vector2.UnitX);
        float c = Hash21Vec2(i + Vector2.UnitY);
        float d = Hash21Vec2(i + Vector2.One);
        return MathHelper.Lerp(MathHelper.Lerp(a, b, f.X), MathHelper.Lerp(c, d, f.X), f.Y);
    }

    private static float VoronoiNoise(Vector2 p)
    {
        Vector2 i = new(MathF.Floor(p.X), MathF.Floor(p.Y));
        Vector2 f = p - i;

        float minDist = 1.0f;
        for (int x = -1; x <= 1; x++)
        for (int y = -1; y <= 1; y++)
        {
            Vector2 neighbor = new(x, y);
            Vector2 cell = i + neighbor;
            Vector2 point = new(
                Hash21Vec2(cell) * 0.5f + 0.25f + MathF.Sin(Hash21Vec2(cell + new Vector2(31.7f, 17.3f)) * 6.2831f) * 0.25f,
                Hash21Vec2(cell + new Vector2(91.1f, 63.7f)) * 0.5f + 0.25f + MathF.Cos(Hash21Vec2(cell + new Vector2(47.3f, 83.9f)) * 6.2831f) * 0.25f
            );
            Vector2 diff = neighbor + point - f;
            float dist = diff.LengthSquared();
            minDist = MathF.Min(minDist, dist);
        }
        return minDist;
    }

    private unsafe void CreateWindNoiseTexture()
    {
        byte[] data = new byte[NoiseSize * NoiseSize * 4];

        for (int y = 0; y < NoiseSize; y++)
        for (int x = 0; x < NoiseSize; x++)
        {
            float fx = x * NoiseScale;
            float fy = y * NoiseScale;

            float voronoi = VoronoiNoise(new Vector2(fx, fy));
            float perlin = NoiseFast(new Vector2(fx * 0.5f, fy * 0.5f));
            float combined = MathHelper.Clamp(voronoi * 0.6f + perlin * 0.4f, 0.0f, 1.0f);

            byte val = (byte)(combined * 255);
            int idx = (y * NoiseSize + x) * 4;
            data[idx + 0] = val;
            data[idx + 1] = val;
            data[idx + 2] = val;
            data[idx + 3] = 255;
        }

        _windNoiseTex = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, _windNoiseTex);

        int wrapRepeat = (int)TextureWrapMode.Repeat;
        int filterLinear = (int)TextureMinFilter.Linear;
        int filterLinearMag = (int)TextureMagFilter.Linear;
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, ref wrapRepeat);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, ref wrapRepeat);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, ref filterLinear);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, ref filterLinearMag);

        fixed (byte* ptr = data)
        {
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba,
                NoiseSize, NoiseSize, 0, PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        }

        _gl.BindTexture(TextureTarget.Texture2D, 0);
    }

    public void UpdateTrail(ReadOnlySpan<EntityTrailEntry> entities, Vector3 playerPos, float dt)
    {
        _trailField?.Update(entities, playerPos, dt);
    }

    private void EmitInstance(float px, float py, float pz, float seed,
        float clumpOffX, float clumpOffZ, float clumpCoherence, float clumpRestCurve)
    {
        _instanceData.Add(px);
        _instanceData.Add(py);
        _instanceData.Add(pz);
        _instanceData.Add(seed);
        _instanceData.Add(clumpOffX);
        _instanceData.Add(clumpOffZ);
        _instanceData.Add(clumpCoherence);
        _instanceData.Add(clumpRestCurve);
    }

    private void FindNearestClump(float bx, float bz,
        out float offX, out float offZ, out float coherence, out float restCurve)
    {
        float cellX = MathF.Floor(bx / ClumpCellSize) * ClumpCellSize;
        float cellZ = MathF.Floor(bz / ClumpCellSize) * ClumpCellSize;

        float bestDist = float.MaxValue;
        offX = 0; offZ = 0; coherence = 0.5f; restCurve = 0;

        for (int i = 0; i < ClumpsPerCell; i++)
        {
            float cx = cellX + Hash21(cellX + i * 7.31f, cellZ + i * 13.17f) * ClumpCellSize;
            float cz = cellZ + Hash21(cellZ + i * 11.23f, cellX + i * 5.71f) * ClumpCellSize;

            float dx = bx - cx;
            float dz = bz - cz;
            float dist = dx * dx + dz * dz;

            if (dist < bestDist)
            {
                bestDist = dist;
                offX = dx;
                offZ = dz;
                coherence = 0.5f + Hash21(cx + i * 3.17f, cz + i * 7.91f) * 0.5f;
                restCurve = (Hash21(cx + i * 19.31f, cz + i * 23.77f) - 0.5f) * 0.9f;
            }
        }
    }

    public void Rebuild(Func<int, int, int, BlockId> getWorldBlock, int centerX, int centerZ, int range, Frustum frustum, Vector3 cameraPos)
    {
        _instanceData.Clear();

        int minX = centerX - range;
        int minZ = centerZ - range;
        int maxX = centerX + range;
        int maxZ = centerZ + range;
        float camX = cameraPos.X;
        float camZ = cameraPos.Z;

        for (int wx = minX; wx < maxX; wx++)
        for (int wz = minZ; wz < maxZ; wz++)
        {
            float blockCenterX = wx + 0.5f;
            float blockCenterZ = wz + 0.5f;
            float dx = blockCenterX - camX;
            float dz = blockCenterZ - camZ;
            float distSq = dx * dx + dz * dz;

            if (!frustum.IntersectsAABB(new Vector3(wx, 0, wz), new Vector3(wx + 1, 65, wz + 1)))
                continue;

            int bladesCount;
            if (distSq < LodNearDist)
                bladesCount = BladesPerBlockNear;
            else if (distSq < LodMidDist)
                bladesCount = BladesPerBlockMid;
            else
                bladesCount = BladesPerBlockFar;

            float clumpOffX = 0, clumpOffZ = 0, clumpCoherence = 0.5f, clumpRestCurve = 0;
            bool clumpCached = false;

            for (int wy = 63; wy >= 0; wy--)
            {
                BlockId block = getWorldBlock(wx, wy, wz);
                if (block == BlockId.Air) continue;

                if (block != BlockId.Grass) break;

                BlockId above = getWorldBlock(wx, wy + 1, wz);
                if (above != BlockId.Air) break;

                if (!clumpCached)
                {
                    FindNearestClump(blockCenterX, blockCenterZ, out clumpOffX, out clumpOffZ, out clumpCoherence, out clumpRestCurve);
                    clumpCached = true;
                }

                for (int b = 0; b < bladesCount; b++)
                {
                    float seed = Hash21(wx * 7 + wz * 13 + b * 37, wy * 11 + b * 59);
                    float seed2 = Hash21(wx * 19 + wz * 7 + b * 41, wy * 3 + b * 67);

                    float fx = Hash21(wx + b * 0.1f, wz + b * 0.3f);
                    float fz = Hash21(wz + b * 0.2f, wx + b * 0.7f);

                    float px = wx + 0.10f + fx * 0.80f;
                    float pz = wz + 0.10f + fz * 0.80f;
                    float py = wy + 1.0f;

                    EmitInstance(px, py, pz, seed, clumpOffX, clumpOffZ, clumpCoherence, clumpRestCurve);
                }

                break;
            }
        }
    }

    public void Render(Matrix4x4 view, Matrix4x4 projection, Vector3 lightDir, float time, Vector3 windDir, Vector3 playerPos, float saturation = 1.0f, float ambient = 1.0f, float diffuse = 0.55f, float grassBrightness = 1.0f, float fogDensity = 0f, Vector3 fogColor = default, float fogStart = 0f, int pointLightCount = 0, float[]? pointLightPos = null, float[]? pointLightRadius = null, float[]? pointLightColor = null)
    {
        if (_instanceData.Count == 0) return;

        _shader!.Use();
        _shader.SetView(view);
        _shader.SetProjection(projection);
        _shader.SetLightDir(lightDir);
        _shader.SetTime(time);
        _shader.SetWindDir(windDir);
        _shader.SetGrassBrightness(grassBrightness);
        _shader.SetAmbient(ambient);
        _shader.SetDiffuse(diffuse);
        _shader.SetSaturation(saturation);
        _shader.SetFogDensity(fogDensity);
        _shader.SetFogColor(fogColor);
        _shader.SetFogStart(fogStart);
        _shader.SetCameraPos(playerPos);
        if (pointLightCount > 0 && pointLightPos != null && pointLightRadius != null && pointLightColor != null)
            _shader.SetPointLights(pointLightPos, pointLightRadius, pointLightColor, pointLightCount);
        else
            _shader.SetPointLights(Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(), 0);
        _shader.SetBladeGradientBottom(0.85f);
        _shader.SetBladeGradientTop(1.15f);
        _shader.SetBladeGradientCurve(1.4f);
        _shader.SetStyleVanilla(0.0f);
        _shader.SetBladeVisualHeight(BladeHeight);
        _shader.SetBladeWidth(1.0f);

        Vector2 windDir2D = new(windDir.X, windDir.Z);
        if (windDir2D.LengthSquared() > 0.001f)
            windDir2D = Vector2.Normalize(windDir2D);
        else
            windDir2D = Vector2.UnitX;

        _shader.SetNoiseScrollOffset(new Vector2(time * 0.03f, time * 0.02f));
        _shader.SetWindStrength(windDir.Length());
        _shader.SetWindDirection(windDir2D);
        _shader.SetPlantBobPhase(time * 1.1f);

        if (_trailField != null)
        {
            _shader.SetTrailParams(_trailField.GetTrailParams(playerPos));
            _shader.SetTrailNoiseOrigin(_trailField.GetTrailNoiseOrigin(playerPos));
            _trailField.Bind(TextureUnit.Texture4);
            _shader.SetSampler4(4);
        }
        else
        {
            _shader.SetTrailParams(new Vector4(0, 0, 0.020833334f, 0));
            _shader.SetTrailNoiseOrigin(Vector2.Zero);
        }

        _gl.ActiveTexture(TextureUnit.Texture3);
        _gl.BindTexture(TextureTarget.Texture2D, _windNoiseTex);
        _shader.SetSampler3(3);

        _gl.ActiveTexture(TextureUnit.Texture0);

        _gl.BindVertexArray(_bladeVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _instanceVbo);

        int count = _instanceData.Count;
        Span<float> span = CollectionsMarshal.AsSpan(_instanceData);

        unsafe
        {
            fixed (float* ptr = span)
            {
                _gl.BufferData(BufferTargetARB.ArrayBuffer,
                    (nuint)(count * sizeof(float)),
                    ptr,
                    BufferUsageARB.StreamDraw);
            }
        }

        int instanceCount = count / 8;

        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        _gl.Disable(EnableCap.CullFace);
        _gl.DepthMask(true);
        _gl.DepthFunc(DepthFunction.Lequal);

        _gl.DrawArraysInstanced(PrimitiveType.Triangles, 0, 6, (uint)instanceCount);

        _gl.Enable(EnableCap.CullFace);
        _gl.DepthFunc(DepthFunction.Less);
        _gl.Disable(EnableCap.Blend);
        _gl.BindVertexArray(0);
    }

    public void Dispose()
    {
        _shader?.Dispose();
        if (_bladeVao != 0) { _gl.DeleteVertexArray(_bladeVao); _bladeVao = 0; }
        if (_bladeVbo != 0) { _gl.DeleteBuffer(_bladeVbo); _bladeVbo = 0; }
        if (_instanceVbo != 0) { _gl.DeleteBuffer(_instanceVbo); _instanceVbo = 0; }
        if (_windNoiseTex != 0) { _gl.DeleteTexture(_windNoiseTex); _windNoiseTex = 0; }
        _trailField?.Dispose();
    }
}
