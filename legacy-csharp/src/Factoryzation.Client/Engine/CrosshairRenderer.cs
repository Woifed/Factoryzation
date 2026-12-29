using System;
using Silk.NET.OpenGL;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

internal sealed class CrosshairRenderer : IDisposable
{
    private readonly GL _gl;
    private CrosshairShader? _shader;
    private uint _vao;
    private uint _vbo;

    public CrosshairRenderer(GL gl)
    {
        _gl = gl;
    }

    public void Initialize()
    {
        _shader = new CrosshairShader(_gl);
        SetupVAO();
    }

    private unsafe void SetupVAO()
    {
        float size = 0.02f;
        float t = 0.001f;
        float aspect = 720f / 1280f;

        float sx = size * aspect;
        float ty = t / aspect;

        float[] vertices = [
            -sx, -ty,  sx, -ty,  sx, ty,
            -sx, -ty,  sx, ty,  -sx, ty,
            -t, -size,  t, -size,  t, size,
            -t, -size,  t, size,  -t, size
        ];

        _vao = _gl.GenVertexArray();
        _gl.BindVertexArray(_vao);

        _vbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);

        fixed (float* ptr = vertices)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Length * sizeof(float)), ptr, BufferUsageARB.StaticDraw);
        }

        _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 8, (void*)0);
        _gl.EnableVertexAttribArray(0);

        _gl.BindVertexArray(0);
    }

    public unsafe void Render()
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.Disable(EnableCap.CullFace);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _shader!.Use();
        _gl.BindVertexArray(_vao);

        _gl.DrawArrays(PrimitiveType.Triangles, 0, 12);

        _gl.BindVertexArray(0);

        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.CullFace);
        _gl.Enable(EnableCap.DepthTest);
    }

    public void Dispose()
    {
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_vbo);
        _shader?.Dispose();
    }
}
