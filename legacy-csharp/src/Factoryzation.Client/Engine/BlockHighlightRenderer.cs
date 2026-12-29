using System;
using System.Numerics;
using Silk.NET.OpenGL;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

internal sealed class BlockHighlightRenderer : IDisposable
{
    private readonly GL _gl;
    private HighlightShader? _shader;
    private uint _vao;
    private uint _vbo;
    private float[] _buffer = new float[64 * 3];
    private int _bufferSize;

    public BlockHighlightRenderer(GL gl)
    {
        _gl = gl;
    }

    public void Initialize()
    {
        _shader = new HighlightShader(_gl);
        SetupVAO();
    }

    private unsafe void SetupVAO()
    {
        float e = -0.02f;
        float[] vertices = [
            e, e, e,       1-e, e, e,
            1-e, e, e,     1-e, 1-e, e,
            1-e, 1-e, e,   e, 1-e, e,
            e, 1-e, e,     e, e, e,

            e, e, 1-e,     1-e, e, 1-e,
            1-e, e, 1-e,   1-e, 1-e, 1-e,
            1-e, 1-e, 1-e, e, 1-e, 1-e,
            e, 1-e, 1-e,   e, e, 1-e,

            e, e, e,       e, e, 1-e,
            1-e, e, e,     1-e, e, 1-e,
            1-e, 1-e, e,   1-e, 1-e, 1-e,
            e, 1-e, e,     e, 1-e, 1-e,
        ];

        _vao = _gl.GenVertexArray();
        _gl.BindVertexArray(_vao);

        _vbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);

        fixed (float* ptr = vertices)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Length * sizeof(float)), ptr, BufferUsageARB.StaticDraw);
        }

        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 12, (void*)0);
        _gl.EnableVertexAttribArray(0);

        _gl.BindVertexArray(0);
    }

    public unsafe void Render(Matrix4x4 view, Matrix4x4 projection, Vector3 blockPos, ReadOnlySpan<Vector3> wireframe)
    {
        if (wireframe.IsEmpty) return;

        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        _gl.LineWidth(3.0f);

        _shader!.Use();
        _shader.SetView(view);
        _shader.SetProjection(projection);
        _shader.SetBlockPos(blockPos);

        float e = -0.02f;
        int vertexCount = wireframe.Length;
        int needed = vertexCount * 3;
        if (needed > _buffer.Length)
            _buffer = new float[needed];
        _bufferSize = needed;

        for (int i = 0; i < vertexCount; i++)
        {
            _buffer[i * 3 + 0] = wireframe[i].X + (wireframe[i].X < 0.5f ? e : -e);
            _buffer[i * 3 + 1] = wireframe[i].Y + (wireframe[i].Y < 0.5f ? e : -e);
            _buffer[i * 3 + 2] = wireframe[i].Z + (wireframe[i].Z < 0.5f ? e : -e);
        }

        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);

        fixed (float* ptr = _buffer)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(_bufferSize * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
        }

        _gl.DrawArrays(PrimitiveType.Lines, 0, (uint)vertexCount);

        _gl.BindVertexArray(0);

        _gl.Disable(EnableCap.Blend);
    }

    public void Dispose()
    {
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_vbo);
        _shader?.Dispose();
    }
}
