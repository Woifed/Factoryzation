using System;
using System.Numerics;
using Factoryzation.Common.Math;
using Silk.NET.OpenGL;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

internal sealed class SunRenderer : IDisposable
{
    private readonly GL _gl;
    private SunShader? _shader;
    private uint _vao;
    private uint _vbo;

    public SunRenderer(GL gl)
    {
        _gl = gl;
    }

    public void Initialize()
    {
        _shader = new SunShader(_gl);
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

    public unsafe void Render(Matrix4x4 view, Matrix4x4 projection, Vector3 sunDir, Vector3 skyColor, Vector3 sunsetColor, Vector3 zenithColor)
    {
        _shader!.Use();
        _shader.SetView(view);
        _shader.SetProjection(projection);
        _shader.SetSunDir(sunDir);
        _shader.SetSkyColor(skyColor);
        _shader.SetSunsetColor(sunsetColor);
        _shader.SetZenithColor(zenithColor);
        _shader.SetDayFactor(MathHelper.Clamp(sunDir.Y * 2.0f + 0.5f, 0.0f, 1.0f));

        _gl.Disable(EnableCap.DepthTest);
        _gl.Disable(EnableCap.CullFace);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.BindVertexArray(_vao);
        _gl.DrawArrays(PrimitiveType.TriangleFan, 0, 4);
        _gl.BindVertexArray(0);

        _gl.Enable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.CullFace);
        _gl.Disable(EnableCap.Blend);
    }

    public void Dispose()
    {
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_vbo);
        _shader?.Dispose();
    }
}
