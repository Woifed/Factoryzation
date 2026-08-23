using System;
using System.Numerics;
using Silk.NET.OpenGL;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

internal sealed class PlayerWireframeRenderer : IDisposable
{
    private readonly GL _gl;
    private PlayerShader? _shader;
    private uint _vao;
    private uint _vbo;

    public PlayerWireframeRenderer(GL gl)
    {
        _gl = gl;
    }

    public void Initialize()
    {
        _shader = new PlayerShader(_gl);
        SetupVAO();
    }

    private unsafe void SetupVAO()
    {
        float[] vertices = [
            0,0,0,  1,0,0,
            1,0,0,  1,1,0,
            1,1,0,  0,1,0,
            0,1,0,  0,0,0,

            0,0,1,  1,0,1,
            1,0,1,  1,1,1,
            1,1,1,  0,1,1,
            0,1,1,  0,0,1,

            0,0,0,  0,0,1,
            1,0,0,  1,0,1,
            1,1,0,  1,1,1,
            0,1,0,  0,1,1,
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

    public unsafe void Render(Matrix4x4 view, Matrix4x4 projection, Vector3 center, Vector3 size, Vector3 color)
    {
        _gl.Enable(EnableCap.DepthTest);
        _shader!.Use();
        _shader.SetView(view);
        _shader.SetProjection(projection);
        _shader.SetOffset(center.X - size.X * 0.5f, center.Y - size.Y * 0.5f, center.Z - size.Z * 0.5f);
        _shader.SetScale(size.X, size.Y, size.Z);
        _shader.SetColor(color);

        _gl.BindVertexArray(_vao);
        _gl.DrawArrays(PrimitiveType.Lines, 0, 24);
        _gl.BindVertexArray(0);
    }

    public void Dispose()
    {
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_vbo);
        _shader?.Dispose();
    }
}
