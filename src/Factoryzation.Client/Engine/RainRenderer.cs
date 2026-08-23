using System;
using System.Numerics;
using System.Security.Cryptography;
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

public sealed class RainRenderer : IDisposable
{
    private GL _gl = null!;
    private uint _program;
    private uint _vao;
    private uint _vbo;
    private int _vertexCount;

    // Heightmap-based rain collision. For every (x,z) column of the rain box we
    // store the world Y of the topmost solid block (terrain + tree canopy) in a
    // 2D texture. A rain fragment is discarded when it drops below that surface,
    // so rain lands on top of the terrain, is clipped under canopies/roofs, and
    // never shows underground. This is mathematically equivalent to the previous
    // 3D occlusion volume (a voxel is blocked iff a solid sits above it, i.e. its
    // Y is below the column's highest solid block) but uses a cheap 2D lookup.
    private uint _heightTex;
    private float[] _columnTop = null!; // world Y of topmost solid, Sentinel if none
    private Vector3 _boxMin;
    private int _anchorX;
    private int _anchorY;
    private int _anchorZ;
    private bool _volumeInit;

    private int _viewLoc;
    private int _projLoc;
    private int _camCenterLoc;
    private int _boxSizeLoc;
    private int _boxMinLoc;
    private int _fallLoc;
    private int _streakLoc;
    private int _speedLoc;
    private int _windLoc;
    private int _windOffsetLoc;
    private int _densityLoc;
    private int _colorLoc;
    private int _alphaLoc;
    private int _atmosphereDistLoc;
    private int _heightTexLoc;

    private const int ParticleCount = 20000;
    private const float BoxSize = 90f;
    private const float Streak = 0.9f;
    private const int VoxelRes = 90; // 1 column per world block (BoxSize units)
    private const float Sentinel = -1e9f; // column with no solid in the box

    private float _fall;        // accumulated vertical fall distance
    private Vector2 _windOffset; // accumulated horizontal wind drift

    public void Initialize(GL gl)
    {
        _gl = gl;

        _program = ShaderHelper.CompileProgram(_gl, "Shaders/rain.vert", "Shaders/rain.frag");

        _viewLoc = _gl.GetUniformLocation(_program, "uView");
        _projLoc = _gl.GetUniformLocation(_program, "uProjection");
        _camCenterLoc = _gl.GetUniformLocation(_program, "uCamCenter");
        _boxSizeLoc = _gl.GetUniformLocation(_program, "uBoxSize");
        _boxMinLoc = _gl.GetUniformLocation(_program, "uBoxMin");
        _fallLoc = _gl.GetUniformLocation(_program, "uFall");
        _streakLoc = _gl.GetUniformLocation(_program, "uStreak");
        _speedLoc = _gl.GetUniformLocation(_program, "uSpeed");
        _windLoc = _gl.GetUniformLocation(_program, "uWind");
        _windOffsetLoc = _gl.GetUniformLocation(_program, "uWindOffset");
        _densityLoc = _gl.GetUniformLocation(_program, "uDensity");
        _colorLoc = _gl.GetUniformLocation(_program, "uColor");
        _alphaLoc = _gl.GetUniformLocation(_program, "uAlpha");
        _atmosphereDistLoc = _gl.GetUniformLocation(_program, "uAtmosphereDistance");
        _heightTexLoc = _gl.GetUniformLocation(_program, "uHeightTex");

        _columnTop = new float[VoxelRes * VoxelRes];
        _heightTex = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, _heightTex);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        unsafe
        {
            fixed (float* ptr = _columnTop)
            {
                _gl.TexImage2D(TextureTarget.Texture2D, 0, (int)InternalFormat.R32f,
                    (uint)VoxelRes, (uint)VoxelRes, 0,
                    PixelFormat.Red, PixelType.Float, ptr);
            }
        }
        _gl.BindTexture(TextureTarget.Texture2D, 0);

        float[] data = new float[ParticleCount * 2 * 4];
        var rng = new Random(1337);
        for (int i = 0; i < ParticleCount; i++)
        {
            float sx = (float)rng.NextDouble();
            float sy = (float)rng.NextDouble();
            float sz = (float)rng.NextDouble();

            data[(i * 2 + 0) * 4 + 0] = sx;
            data[(i * 2 + 0) * 4 + 1] = sy;
            data[(i * 2 + 0) * 4 + 2] = sz;
            data[(i * 2 + 0) * 4 + 3] = 0f;

            data[(i * 2 + 1) * 4 + 0] = sx;
            data[(i * 2 + 1) * 4 + 1] = sy;
            data[(i * 2 + 1) * 4 + 2] = sz;
            data[(i * 2 + 1) * 4 + 3] = 1f;
        }

        _vertexCount = ParticleCount * 2;

        _vao = _gl.GenVertexArray();
        _gl.BindVertexArray(_vao);

        _vbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        unsafe
        {
            fixed (float* ptr = data)
            {
                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(data.Length * sizeof(float)), ptr, BufferUsageARB.StaticDraw);
            }

            _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 16, (void*)0);
            _gl.EnableVertexAttribArray(0);
            _gl.VertexAttribPointer(1, 1, VertexAttribPointerType.Float, false, 16, (void*)12);
            _gl.EnableVertexAttribArray(1);
        }

        _gl.BindVertexArray(0);
    }

    // speed    - fall speed of the drops (world units / sec)
    // density  - fraction of drops drawn, 0..1
    // wind     - horizontal wind velocity (x, z) in world units / sec
    public unsafe void Render(Matrix4x4 view, Matrix4x4 projection, Vector3 camCenter, float atmosphereDistance, float dt, float speed, float density, Vector2 wind, VoxelWorld? world, float streakScale = 1f)
    {
        // Integrate motion so changes in speed/wind never cause jumps.
        _fall = (_fall + speed * dt) % BoxSize;
        _windOffset += wind * dt;
        _windOffset.X %= BoxSize;
        _windOffset.Y %= BoxSize;

        if (world != null)
            UpdateOcclusion(world, camCenter);

        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        _gl.Enable(EnableCap.DepthTest);
        _gl.DepthMask(false);
        _gl.Disable(EnableCap.CullFace);

        _gl.UseProgram(_program);
        _gl.UniformMatrix4(_viewLoc, 1, false, (float*)&view);
        _gl.UniformMatrix4(_projLoc, 1, false, (float*)&projection);
        _gl.Uniform3(_camCenterLoc, camCenter);
        _gl.Uniform1(_boxSizeLoc, BoxSize);
        _gl.Uniform3(_boxMinLoc, _boxMin);
        _gl.Uniform1(_fallLoc, _fall);
        _gl.Uniform1(_streakLoc, Streak * streakScale);
        _gl.Uniform1(_speedLoc, speed);
        _gl.Uniform2(_windLoc, wind);
        _gl.Uniform2(_windOffsetLoc, _windOffset);
        _gl.Uniform1(_densityLoc, density);
        _gl.Uniform3(_colorLoc, new Vector3(0.75f, 0.85f, 0.95f));
        _gl.Uniform1(_alphaLoc, 0.45f);
        _gl.Uniform1(_atmosphereDistLoc, atmosphereDistance);

        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, _heightTex);
        _gl.Uniform1(_heightTexLoc, 0);

        _gl.BindVertexArray(_vao);
        _gl.DrawArrays(PrimitiveType.Lines, 0, (uint)_vertexCount);
        _gl.BindVertexArray(0);

        _gl.BindTexture(TextureTarget.Texture2D, 0);
        _gl.DepthMask(true);
        _gl.Enable(EnableCap.CullFace);
        _gl.Disable(EnableCap.Blend);
    }

    // Maintains a 2D heightmap of the world around the camera. Only the (x,z)
    // footprint matters for rain collision, so the cache scrolls one column at a
    // time toward the camera on the X/Z axes: only the newly exposed slab's
    // column tops are recomputed, so cost stays low even while moving. Vertical
    // (Y) motion does not change the per-column surface height, so it only moves
    // the box anchor.
    private void UpdateOcclusion(VoxelWorld world, Vector3 camCenter)
    {
        int half = VoxelRes / 2;
        int desiredX = (int)MathF.Floor(camCenter.X) - half;
        int desiredY = (int)MathF.Floor(camCenter.Y) - half;
        int desiredZ = (int)MathF.Floor(camCenter.Z) - half;

        if (!_volumeInit)
        {
            _anchorX = desiredX;
            _anchorY = desiredY;
            _anchorZ = desiredZ;
            BuildFull(world);
            _volumeInit = true;
        }
        else
        {
            // Scroll toward the desired anchor, at most one column per axis step.
            // X/Z moves change the heightmap, Y moves only shift the box.
            int guard = 0;
            while ((_anchorX != desiredX || _anchorY != desiredY || _anchorZ != desiredZ) && guard++ < VoxelRes * 3)
            {
                int dx = desiredX - _anchorX;
                int dy = desiredY - _anchorY;
                int dz = desiredZ - _anchorZ;

                if (System.Math.Abs(dx) >= System.Math.Abs(dz) && dx != 0)
                {
                    int dir = dx > 0 ? 1 : -1;
                    _anchorX += dir;
                    ScrollX(world, dir);
                }
                else if (dz != 0)
                {
                    int dir = dz > 0 ? 1 : -1;
                    _anchorZ += dir;
                    ScrollZ(world, dir);
                }
                else if (dy != 0)
                {
                    int dir = dy > 0 ? 1 : -1;
                    _anchorY += dir;
                }
                else
                    break;
            }

            // If we could not fully catch up (large camera jump), just rebuild.
            if (_anchorX != desiredX || _anchorY != desiredY || _anchorZ != desiredZ)
            {
                _anchorX = desiredX;
                _anchorY = desiredY;
                _anchorZ = desiredZ;
                BuildFull(world);
            }
        }

        _boxMin = new Vector3(_anchorX, _anchorY, _anchorZ);

        _gl.BindTexture(TextureTarget.Texture2D, _heightTex);
        unsafe
        {
            fixed (float* ptr = _columnTop)
            {
                _gl.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0,
                    (uint)VoxelRes, (uint)VoxelRes,
                    PixelFormat.Red, PixelType.Float, ptr);
            }
        }
        _gl.BindTexture(TextureTarget.Texture2D, 0);
    }

    private static int Idx(int x, int z) => x + z * VoxelRes;

    // Highest solid block's world Y in the column (wx, wz) within the box's
    // vertical range, or Sentinel if the column is empty in the box.
    private float ColumnTop(VoxelWorld world, int wx, int wz)
    {
        for (int y = _anchorY + VoxelRes - 1; y >= _anchorY; y--)
        {
            if (BlockRegistry.HasCollision(world.GetBlock(wx, y, wz)))
                return y;
        }
        return Sentinel;
    }

    private void BuildFull(VoxelWorld world)
    {
        for (int z = 0; z < VoxelRes; z++)
        {
            int wz = _anchorZ + z;
            for (int x = 0; x < VoxelRes; x++)
            {
                int wx = _anchorX + x;
                _columnTop[Idx(x, z)] = ColumnTop(world, wx, wz);
            }
        }
    }

    // Fetches the column top for the slab newly exposed after a +1/-1 step on the
    // X axis and shifts the existing heightmap toward it.
    private void ScrollX(VoxelWorld world, int dir)
    {
        int slab = dir > 0 ? VoxelRes - 1 : 0;
        ShiftColumns(dir > 0 ? 1 : -1, 0);
        for (int z = 0; z < VoxelRes; z++)
        {
            int wz = _anchorZ + z;
            int wx = _anchorX + slab;
            _columnTop[Idx(slab, z)] = ColumnTop(world, wx, wz);
        }
    }

    private void ScrollZ(VoxelWorld world, int dir)
    {
        int slab = dir > 0 ? VoxelRes - 1 : 0;
        ShiftColumns(0, dir > 0 ? 1 : -1);
        for (int x = 0; x < VoxelRes; x++)
        {
            int wx = _anchorX + x;
            int wz = _anchorZ + slab;
            _columnTop[Idx(x, slab)] = ColumnTop(world, wx, wz);
        }
    }

    // Shifts the 2D heightmap by (dx,dz) columns. Index layout is x fastest,
    // then z, so shifting is done per-element to avoid aliasing.
    private void ShiftColumns(int dx, int dz)
    {
        if (dx > 0) for (int z = 0; z < VoxelRes; z++) for (int x = VoxelRes - 2; x >= 0; x--)
            _columnTop[Idx(x, z)] = _columnTop[Idx(x + 1, z)];
        else if (dx < 0) for (int z = 0; z < VoxelRes; z++) for (int x = 1; x < VoxelRes; x++)
            _columnTop[Idx(x, z)] = _columnTop[Idx(x - 1, z)];

        if (dz > 0) for (int x = 0; x < VoxelRes; x++) for (int z = VoxelRes - 2; z >= 0; z--)
            _columnTop[Idx(x, z)] = _columnTop[Idx(x, z + 1)];
        else if (dz < 0) for (int x = 0; x < VoxelRes; x++) for (int z = 1; z < VoxelRes; z++)
            _columnTop[Idx(x, z)] = _columnTop[Idx(x, z - 1)];
    }

    public void Dispose()
    {
        if (_gl == null) return;
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_vbo);
        _gl.DeleteProgram(_program);
        _gl.DeleteTexture(_heightTex);
    }
}
