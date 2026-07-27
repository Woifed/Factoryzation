using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;
using Factoryzation.Core.Math;
using Factoryzation.Core.World;

namespace Factoryzation.Core.Engine;

internal sealed class ChunkRenderer : IDisposable
{
    private readonly GL _gl;
    private uint _vao;

    private readonly Dictionary<Vector3Int, (uint Vao, uint Vbo, uint Ibo, int VertexCapacity, int IndexCapacity, int IndexCount, int LodLevel)> _chunkBuffers = new();
    private int _totalIndexCount;

    public int TotalIndexCount => _totalIndexCount;

    private const int ChunkSize = 32;

    public ChunkRenderer(GL gl)
    {
        _gl = gl;
    }

    public void Initialize()
    {
        _vao = _gl.GenVertexArray();
        _gl.BindVertexArray(_vao);
        _gl.BindVertexArray(0);
    }

    private unsafe void ConfigureChunkAttribs(uint vao, uint vbo, uint ibo)
    {
        _gl.BindVertexArray(vao);

        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
        _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, ibo);

        uint stride = Vertex.Stride;
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)12);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, stride, (void*)24);
        _gl.EnableVertexAttribArray(2);
        _gl.VertexAttribPointer(3, 1, VertexAttribPointerType.Float, false, stride, (void*)36);
        _gl.EnableVertexAttribArray(3);
        _gl.VertexAttribPointer(4, 2, VertexAttribPointerType.Float, false, stride, (void*)40);
        _gl.EnableVertexAttribArray(4);
        _gl.VertexAttribPointer(5, 2, VertexAttribPointerType.Float, false, stride, (void*)48);
        _gl.EnableVertexAttribArray(5);

        _gl.BindVertexArray(0);
    }

    public unsafe void UploadChunkMesh(Vector3Int coord, ChunkMeshData mesh)
    {
        if (!mesh.IsValid)
        {
            DestroyChunkBuffer(coord);
            return;
        }

        if (_chunkBuffers.TryGetValue(coord, out var existing))
        {
            _totalIndexCount -= existing.IndexCount;

            bool vboFit = mesh.VertexCount <= existing.VertexCapacity;
            bool iboFit = mesh.IndexCount <= existing.IndexCapacity;

            _gl.BindBuffer(BufferTargetARB.ArrayBuffer, existing.Vbo);
            fixed (Vertex* ptr = mesh.Vertices)
            {
                if (vboFit)
                    _gl.BufferSubData(BufferTargetARB.ArrayBuffer, 0, (nuint)(mesh.VertexCount * Vertex.Stride), ptr);
                else
                    _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(mesh.VertexCount * Vertex.Stride), ptr, BufferUsageARB.DynamicDraw);
            }

            _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, existing.Ibo);
            fixed (uint* ptr = mesh.Indices)
            {
                if (iboFit)
                    _gl.BufferSubData(BufferTargetARB.ElementArrayBuffer, 0, (nuint)(mesh.IndexCount * sizeof(uint)), ptr);
                else
                    _gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(mesh.IndexCount * sizeof(uint)), ptr, BufferUsageARB.DynamicDraw);
            }

            int newVCap = vboFit ? existing.VertexCapacity : mesh.VertexCount;
            int newICap = iboFit ? existing.IndexCapacity : mesh.IndexCount;
            _chunkBuffers[coord] = (existing.Vao, existing.Vbo, existing.Ibo, newVCap, newICap, mesh.IndexCount, mesh.LodLevel);
            _totalIndexCount += mesh.IndexCount;
        }
        else
        {
            uint vao = _gl.GenVertexArray();

            uint vbo = _gl.GenBuffer();
            _gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
            fixed (Vertex* ptr = mesh.Vertices)
            {
                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(mesh.VertexCount * Vertex.Stride), ptr, BufferUsageARB.DynamicDraw);
            }

            uint ibo = _gl.GenBuffer();
            _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, ibo);
            fixed (uint* ptr = mesh.Indices)
            {
                _gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(mesh.IndexCount * sizeof(uint)), ptr, BufferUsageARB.DynamicDraw);
            }

            ConfigureChunkAttribs(vao, vbo, ibo);

            _chunkBuffers[coord] = (vao, vbo, ibo, mesh.VertexCount, mesh.IndexCount, mesh.IndexCount, mesh.LodLevel);
            _totalIndexCount += mesh.IndexCount;
        }
    }

    public void DestroyChunkBuffer(Vector3Int coord)
    {
        if (_chunkBuffers.TryGetValue(coord, out var buf))
        {
            _gl.DeleteVertexArray(buf.Vao);
            _gl.DeleteBuffer(buf.Vbo);
            _gl.DeleteBuffer(buf.Ibo);
            _totalIndexCount -= buf.IndexCount;
            _chunkBuffers.Remove(coord);
        }
    }

    public unsafe void DrawAllChunks(Frustum frustum, Vector3 playerPos)
    {
        int playerChunkX = (int)MathF.Floor(playerPos.X / ChunkSize);
        int playerChunkZ = (int)MathF.Floor(playerPos.Z / ChunkSize);

        foreach (var (coord, buf) in _chunkBuffers)
        {
            if (buf.IndexCount == 0) continue;

            if (buf.LodLevel > 0 && coord.X == playerChunkX && coord.Z == playerChunkZ && coord.Y * ChunkSize < playerPos.Y)
                continue;

            Vector3 min = new Vector3(coord.X * ChunkSize, coord.Y * ChunkSize, coord.Z * ChunkSize);
            Vector3 max = min + new Vector3(ChunkSize, ChunkSize, ChunkSize);
            if (!frustum.IntersectsAABB(min, max)) continue;

            _gl.BindVertexArray(buf.Vao);
            _gl.DrawElements(PrimitiveType.Triangles, (uint)buf.IndexCount, DrawElementsType.UnsignedInt, (void*)0);
        }
    }

    public void Dispose()
    {
        foreach (var buf in _chunkBuffers.Values)
        {
            _gl.DeleteVertexArray(buf.Vao);
            _gl.DeleteBuffer(buf.Vbo);
            _gl.DeleteBuffer(buf.Ibo);
        }
        _chunkBuffers.Clear();
        _gl.DeleteVertexArray(_vao);
    }
}
