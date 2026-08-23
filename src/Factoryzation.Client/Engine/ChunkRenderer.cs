using System;
using System.Collections.Generic;
using System.Numerics;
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

internal sealed class ChunkRenderer : IDisposable
{
    private readonly GL _gl;
    private uint _vao;

    private readonly Dictionary<Vector3Int, (uint Vao, uint Vbo, uint Ibo, int VertexCapacity, int IndexCapacity, int IndexCount, int LodLevel)> _chunkBuffers = new();
    private int _totalIndexCount;

    public int TotalIndexCount => _totalIndexCount;

    private const int ChunkSize = 32;

    // Кэш видимых чанков: пересчитывается только при изменении камеры
    // (позиция/направление/FOV) или при загрузке/выгрузке мешей.
    // Без него DrawAllChunks делал два полных прохода по словарю из
    // ~4000 записей каждый кадр (opaque + transparent), что и давало
    // львиную долю Render.World (~1.2-1.7 мс CPU).
    private readonly List<(uint Vao, int IndexCount)> _visibleChunks = new(4096);
    private readonly List<(uint Vao, int IndexCount)> _visibleChunksTransparent = new(512);
    private bool _visibleDirty = true;
    private Frustum _cachedFrustum;
    private int _cachedPlayerChunkX = int.MinValue;
    private int _cachedPlayerChunkZ = int.MinValue;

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
            _visibleDirty = true;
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
            _visibleDirty = true;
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
            _visibleDirty = true;
        }
    }

    // Раздельные проходы opaque/transparent с кэшем видимых чанков.
    // Пересчёт происходит только при смене фрустума камеры, переходе игрока
    // в другой чанк или любом изменении мешей (upload/destroy). В state кадры
    // отрисовка мира сводится к перебору короткого списка VAO.
    public unsafe void DrawOpaque(Frustum frustum, Vector3 playerPos)
    {
        EnsureVisibleSet(frustum, playerPos);
        var list = _visibleChunks;
        for (int i = 0; i < list.Count; i++)
        {
            _gl.BindVertexArray(list[i].Vao);
            _gl.DrawElements(PrimitiveType.Triangles, (uint)list[i].IndexCount, DrawElementsType.UnsignedInt, (void*)0);
        }
    }

    public unsafe void DrawTransparent(Frustum frustum, Vector3 playerPos)
    {
        EnsureVisibleSet(frustum, playerPos);
        var list = _visibleChunksTransparent;
        for (int i = 0; i < list.Count; i++)
        {
            _gl.BindVertexArray(list[i].Vao);
            _gl.DrawElements(PrimitiveType.Triangles, (uint)list[i].IndexCount, DrawElementsType.UnsignedInt, (void*)0);
        }
    }

    // Старый совместимый вызов: рисует всё одним проходом (используется, если
    // где-то остался легаси-вызывающий код).
    public unsafe void DrawAllChunks(Frustum frustum, Vector3 playerPos)
    {
        DrawOpaque(frustum, playerPos);
        DrawTransparent(frustum, playerPos);
    }

    private void EnsureVisibleSet(Frustum frustum, Vector3 playerPos)
    {
        int playerChunkX = (int)MathF.Floor(playerPos.X / ChunkSize);
        int playerChunkZ = (int)MathF.Floor(playerPos.Z / ChunkSize);

        if (!_visibleDirty
            && FrustumEquals(_cachedFrustum, frustum)
            && _cachedPlayerChunkX == playerChunkX
            && _cachedPlayerChunkZ == playerChunkZ)
        {
            return;
        }

        _cachedFrustum = frustum;
        _cachedPlayerChunkX = playerChunkX;
        _cachedPlayerChunkZ = playerChunkZ;
        _visibleDirty = false;

        _visibleChunks.Clear();
        _visibleChunksTransparent.Clear();

        float playerY = playerPos.Y;
        foreach (var (coord, buf) in _chunkBuffers)
        {
            if (buf.IndexCount == 0) continue;

            if (buf.LodLevel > 0 && coord.X == playerChunkX && coord.Z == playerChunkZ && coord.Y * ChunkSize < playerY)
                continue;

            Vector3 min = new Vector3(coord.X * ChunkSize, coord.Y * ChunkSize, coord.Z * ChunkSize);
            Vector3 max = min + new Vector3(ChunkSize, ChunkSize, ChunkSize);
            if (!frustum.IntersectsAABB(min, max)) continue;

            var entry = (buf.Vao, buf.IndexCount);
            _visibleChunks.Add(entry);
            // Вода/лава/стекло существуют в тех же меш-буферах, что и opaque
            // (шейдер выбирает через uIsOpaque). Поэтому transparent-проход
            // должен рисовать ТОТ ЖЕ список — иначе вода пропадает после кэша.
            _visibleChunksTransparent.Add(entry);
        }
    }

    private static bool FrustumEquals(Frustum a, Frustum b) => a.Equals(b);

    // Снимок всех чанковых координат — для безопасного массового удаления при
    // смене клиентского пространства (мультиплеер, ротация обфусцированного
    // offset'а). Итерация по live-словарю при удалении небезопасна.
    public List<Vector3Int> GetAllCoords() => new List<Vector3Int>(_chunkBuffers.Keys);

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
