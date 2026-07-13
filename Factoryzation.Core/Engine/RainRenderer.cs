using System;
using System.Numerics;
using System.Security.Cryptography;
using Silk.NET.OpenGL;
using Factoryzation.Core.Math;
using Factoryzation.Core.World;

namespace Factoryzation.Core.Engine;

public sealed class RainRenderer : IDisposable
{
    private GL _gl = null!;
    private uint _program;
    private uint _vao;
    private uint _vbo;
    private int _vertexCount;

    // 3D voxel volume at 1:1 world resolution (one voxel per block) covering the
    // rain box around the camera. _solid stores raw solidity (1 = solid block),
    // _voxelData stores occlusion (1 = blocked: solid OR under a roof / not open
    // to the sky). Rain fragments inside a blocked voxel are discarded, so rain
    // lands on top of blocks, is clipped at walls, and never shows underground.
    private uint _voxelTex;
    private byte[] _voxelData = null!;
    private byte[] _solid = null!;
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
    private int _fogDistLoc;
    private int _voxelTexLoc;

    private const int ParticleCount = 20000;
    private const float BoxSize = 90f;
    private const float Streak = 0.9f;
    private const int VoxelRes = 90; // 1 voxel per world block (BoxSize units)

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
        _fogDistLoc = _gl.GetUniformLocation(_program, "uFogDistance");
        _voxelTexLoc = _gl.GetUniformLocation(_program, "uVoxelTex");

        _voxelData = new byte[VoxelRes * VoxelRes * VoxelRes];
        _solid = new byte[VoxelRes * VoxelRes * VoxelRes];
        _voxelTex = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture3D, _voxelTex);
        _gl.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
        _gl.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        _gl.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapR, (int)TextureWrapMode.ClampToEdge);
        unsafe
        {
            fixed (byte* ptr = _voxelData)
            {
                _gl.TexImage3D(TextureTarget.Texture3D, 0, (int)InternalFormat.R8,
                    (uint)VoxelRes, (uint)VoxelRes, (uint)VoxelRes, 0,
                    PixelFormat.Red, PixelType.UnsignedByte, ptr);
            }
        }
        _gl.BindTexture(TextureTarget.Texture3D, 0);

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
    public unsafe void Render(Matrix4x4 view, Matrix4x4 projection, Vector3 camCenter, float fogDistance, float dt, float speed, float density, Vector2 wind, VoxelWorld? world, float streakScale = 1f)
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
        _gl.Uniform1(_fogDistLoc, fogDistance);

        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture3D, _voxelTex);
        _gl.Uniform1(_voxelTexLoc, 0);

        _gl.BindVertexArray(_vao);
        _gl.DrawArrays(PrimitiveType.Lines, 0, (uint)_vertexCount);
        _gl.BindVertexArray(0);

        _gl.BindTexture(TextureTarget.Texture3D, 0);
        _gl.DepthMask(true);
        _gl.Enable(EnableCap.CullFace);
        _gl.Disable(EnableCap.Blend);
    }

    // Maintains a 1:1 voxel volume of the world around the camera and an
    // occlusion pass (sky access) used to clip rain. Instead of rebuilding the
    // whole volume every frame, the cache scrolls one voxel at a time toward
    // the camera: only the newly exposed slab is fetched from the world and its
    // column occlusion recomputed, so cost stays low even while moving.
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
            // Scroll toward the desired anchor, at most one voxel per axis step.
            int guard = 0;
            while ((_anchorX != desiredX || _anchorY != desiredY || _anchorZ != desiredZ) && guard++ < VoxelRes * 3)
            {
                int dx = desiredX - _anchorX;
                int dy = desiredY - _anchorY;
                int dz = desiredZ - _anchorZ;

                if (System.Math.Abs(dx) >= System.Math.Abs(dy) && System.Math.Abs(dx) >= System.Math.Abs(dz) && dx != 0)
                {
                    int dir = dx > 0 ? 1 : -1;
                    _anchorX += dir;
                    ScrollX(world, dir);
                }
                else if (System.Math.Abs(dy) >= System.Math.Abs(dz) && dy != 0)
                {
                    int dir = dy > 0 ? 1 : -1;
                    _anchorY += dir;
                    ScrollY(world, dir);
                }
                else if (dz != 0)
                {
                    int dir = dz > 0 ? 1 : -1;
                    _anchorZ += dir;
                    ScrollZ(world, dir);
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

        _gl.BindTexture(TextureTarget.Texture3D, _voxelTex);
        unsafe
        {
            fixed (byte* ptr = _voxelData)
            {
                _gl.TexSubImage3D(TextureTarget.Texture3D, 0, 0, 0, 0,
                    (uint)VoxelRes, (uint)VoxelRes, (uint)VoxelRes,
                    PixelFormat.Red, PixelType.UnsignedByte, ptr);
            }
        }
        _gl.BindTexture(TextureTarget.Texture3D, 0);
    }

    private static int Idx(int x, int y, int z) => x + y * VoxelRes + z * VoxelRes * VoxelRes;

    private void BuildFull(VoxelWorld world)
    {
        for (int z = 0; z < VoxelRes; z++)
        {
            int wz = _anchorZ + z;
            for (int x = 0; x < VoxelRes; x++)
            {
                int wx = _anchorX + x;
                bool occluded = false;
                for (int y = VoxelRes - 1; y >= 0; y--)
                {
                    int wy = _anchorY + y;
                    bool solid = BlockRegistry.IsSolid(world.GetBlock(wx, wy, wz));
                    _solid[Idx(x, y, z)] = solid ? (byte)1 : (byte)0;
                    if (solid) occluded = true;
                    _voxelData[Idx(x, y, z)] = occluded ? (byte)255 : (byte)0;
                }
            }
        }
    }

    // Fetches solidity for the slab newly exposed after a +1/-1 step on the X
    // axis, shifts the existing data toward it, and recomputes occlusion for
    // the affected columns.
    private void ScrollX(VoxelWorld world, int dir)
    {
        int slab = dir > 0 ? VoxelRes - 1 : 0;
        ShiftData(dir > 0 ? 1 : -1, 0, 0);
        for (int z = 0; z < VoxelRes; z++)
        {
            int wz = _anchorZ + z;
            for (int y = 0; y < VoxelRes; y++)
            {
                int wy = _anchorY + y;
                int wx = _anchorX + slab;
                bool solid = BlockRegistry.IsSolid(world.GetBlock(wx, wy, wz));
                _solid[Idx(slab, y, z)] = solid ? (byte)1 : (byte)0;
            }
        }
        RecomputeColumnsX(slab);
    }

    private void ScrollY(VoxelWorld world, int dir)
    {
        int slab = dir > 0 ? VoxelRes - 1 : 0;
        ShiftData(0, dir > 0 ? 1 : -1, 0);
        for (int z = 0; z < VoxelRes; z++)
        {
            int wz = _anchorZ + z;
            for (int x = 0; x < VoxelRes; x++)
            {
                int wx = _anchorX + x;
                int wy = _anchorY + slab;
                bool solid = BlockRegistry.IsSolid(world.GetBlock(wx, wy, wz));
                _solid[Idx(x, slab, z)] = solid ? (byte)1 : (byte)0;
            }
        }
        RecomputeColumnsY(slab);
    }

    private void ScrollZ(VoxelWorld world, int dir)
    {
        int slab = dir > 0 ? VoxelRes - 1 : 0;
        ShiftData(0, 0, dir > 0 ? 1 : -1);
        for (int y = 0; y < VoxelRes; y++)
        {
            int wy = _anchorY + y;
            for (int x = 0; x < VoxelRes; x++)
            {
                int wx = _anchorX + x;
                int wz = _anchorZ + slab;
                bool solid = BlockRegistry.IsSolid(world.GetBlock(wx, wy, wz));
                _solid[Idx(x, y, slab)] = solid ? (byte)1 : (byte)0;
            }
        }
        RecomputeColumnsZ(slab);
    }

    // Shifts both arrays by (dx,dy,dz) voxels. Index layout is x fastest, then
    // y, then z, so shifting is done per-element to avoid aliasing.
    private void ShiftData(int dx, int dy, int dz)
    {
        if (dx > 0) for (int z = 0; z < VoxelRes; z++) for (int y = 0; y < VoxelRes; y++) for (int x = VoxelRes - 2; x >= 0; x--)
        {
            _solid[Idx(x, y, z)] = _solid[Idx(x + 1, y, z)];
            _voxelData[Idx(x, y, z)] = _voxelData[Idx(x + 1, y, z)];
        }
        else if (dx < 0) for (int z = 0; z < VoxelRes; z++) for (int y = 0; y < VoxelRes; y++) for (int x = 1; x < VoxelRes; x++)
        {
            _solid[Idx(x, y, z)] = _solid[Idx(x - 1, y, z)];
            _voxelData[Idx(x, y, z)] = _voxelData[Idx(x - 1, y, z)];
        }

        if (dy > 0) for (int z = 0; z < VoxelRes; z++) for (int x = 0; x < VoxelRes; x++) for (int y = VoxelRes - 2; y >= 0; y--)
        {
            _solid[Idx(x, y, z)] = _solid[Idx(x, y + 1, z)];
            _voxelData[Idx(x, y, z)] = _voxelData[Idx(x, y + 1, z)];
        }
        else if (dy < 0) for (int z = 0; z < VoxelRes; z++) for (int x = 0; x < VoxelRes; x++) for (int y = 1; y < VoxelRes; y++)
        {
            _solid[Idx(x, y, z)] = _solid[Idx(x, y - 1, z)];
            _voxelData[Idx(x, y, z)] = _voxelData[Idx(x, y - 1, z)];
        }

        if (dz > 0) for (int x = 0; x < VoxelRes; x++) for (int y = 0; y < VoxelRes; y++) for (int z = VoxelRes - 2; z >= 0; z--)
        {
            _solid[Idx(x, y, z)] = _solid[Idx(x, y, z + 1)];
            _voxelData[Idx(x, y, z)] = _voxelData[Idx(x, y, z + 1)];
        }
        else if (dz < 0) for (int x = 0; x < VoxelRes; x++) for (int y = 0; y < VoxelRes; y++) for (int z = 1; z < VoxelRes; z++)
        {
            _solid[Idx(x, y, z)] = _solid[Idx(x, y, z - 1)];
            _voxelData[Idx(x, y, z)] = _voxelData[Idx(x, y, z - 1)];
        }
    }

    private void RecomputeColumnsX(int slabX)
    {
        for (int z = 0; z < VoxelRes; z++)
        {
            bool occluded = false;
            for (int y = VoxelRes - 1; y >= 0; y--)
            {
                if (_solid[Idx(slabX, y, z)] != 0) occluded = true;
                _voxelData[Idx(slabX, y, z)] = occluded ? (byte)255 : (byte)0;
            }
        }
    }

    private void RecomputeColumnsY(int slabY)
    {
        for (int z = 0; z < VoxelRes; z++)
            for (int x = 0; x < VoxelRes; x++)
            {
                // Only voxels at or below the changed slab can change occlusion,
                // so recompute from slabY down to the bottom.
                bool occluded = false;
                for (int y = slabY; y >= 0; y--)
                {
                    if (_solid[Idx(x, y, z)] != 0) occluded = true;
                    _voxelData[Idx(x, y, z)] = occluded ? (byte)255 : (byte)0;
                }
            }
    }

    private void RecomputeColumnsZ(int slabZ)
    {
        for (int x = 0; x < VoxelRes; x++)
            for (int y = 0; y < VoxelRes; y++)
            {
                bool occluded = false;
                for (int z = VoxelRes - 1; z >= 0; z--)
                {
                    if (_solid[Idx(x, y, z)] != 0) occluded = true;
                    _voxelData[Idx(x, y, z)] = occluded ? (byte)255 : (byte)0;
                }
            }
    }

    public void Dispose()
    {
        if (_gl == null) return;
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_vbo);
        _gl.DeleteProgram(_program);
        _gl.DeleteTexture(_voxelTex);
    }
}
