using System;
using Silk.NET.OpenGL;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

internal sealed class AfterimageRenderer : IDisposable
{
    private readonly GL _gl;
    private AfterimageShader? _shader;
    private uint _vao;
    private uint _vbo;

    public AfterimageRenderer(GL gl)
    {
        _gl = gl;
    }

    public void Initialize()
    {
        _shader = new AfterimageShader(_gl);
        SetupVAO();
    }

    private unsafe void SetupVAO()
    {
        _vao = _gl.GenVertexArray();
        _gl.BindVertexArray(_vao);

        _vbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);

        float[] quad = [-1f, -1f, 1f, -1f, 1f, 1f, -1f, 1f];
        fixed (float* p = quad)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (uint)(quad.Length * sizeof(float)), p, BufferUsageARB.StaticDraw);
        }

        _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 8, (void*)0);
        _gl.EnableVertexAttribArray(0);

        _gl.BindVertexArray(0);
    }

    public unsafe void Render(float intensity, float aspectRatio)
    {
        if (intensity <= 0.001f) return;

        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);

        _shader!.Use();
        _shader.SetIntensity(intensity);
        _shader.SetAspect(aspectRatio);

        _gl.BindVertexArray(_vao);
        _gl.DrawArrays(PrimitiveType.TriangleFan, 0, 4);
        _gl.BindVertexArray(0);

        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    public void Dispose()
    {
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_vbo);
        _shader?.Dispose();
    }
}
