using System;
using Silk.NET.OpenGL;

namespace Factoryzation.Core.Engine;

internal sealed class BlurRenderer : IDisposable
{
    private readonly GL _gl;
    private BlurShader? _shader;
    private uint _vao;

    public BlurRenderer(GL gl)
    {
        _gl = gl;
    }

    public void Initialize()
    {
        _shader = new BlurShader(_gl);
        _vao = _gl.GenVertexArray();
        _gl.BindVertexArray(_vao);
        _gl.BindVertexArray(0);
    }

    public unsafe void Render(SceneFbo sceneFbo, float rainBlur, float near, float far, float time, float maxRadius = 14f)
    {
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        _gl.Viewport(0, 0, (uint)sceneFbo.Width, (uint)sceneFbo.Height);
        _gl.PolygonMode(GLEnum.FrontAndBack, GLEnum.Fill);
        _gl.Disable(EnableCap.DepthTest);
        _gl.DepthMask(false);
        _gl.Disable(EnableCap.Blend);

        _shader!.Use();
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, sceneFbo.ColorTexture);
        _gl.ActiveTexture(TextureUnit.Texture1);
        _gl.BindTexture(TextureTarget.Texture2D, sceneFbo.DepthTexture);

        _shader.SetScene(0);
        _shader.SetDepth(1);
        _shader.SetResolution((float)sceneFbo.Width, (float)sceneFbo.Height);
        _shader.SetBlur(rainBlur);
        _shader.SetNear(near);
        _shader.SetFar(far);
        _shader.SetMaxRadius(maxRadius);
        _shader.SetTime(time);

        _gl.BindVertexArray(_vao);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        _gl.BindVertexArray(0);

        _gl.DepthMask(true);
        _gl.Enable(EnableCap.DepthTest);
    }

    public void Dispose()
    {
        _gl.DeleteVertexArray(_vao);
        _shader?.Dispose();
    }
}
