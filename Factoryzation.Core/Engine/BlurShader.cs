using Silk.NET.OpenGL;

namespace Factoryzation.Core.Engine;

public class BlurShader : ShaderProgram
{
    private readonly int _sceneLoc;
    private readonly int _depthLoc;
    private readonly int _resLoc;
    private readonly int _blurLoc;
    private readonly int _nearLoc;
    private readonly int _farLoc;
    private readonly int _maxRadiusLoc;
    private readonly int _timeLoc;

    public BlurShader(GL gl) : base(gl, "Shaders/blur.vert", "Shaders/blur.frag")
    {
        _sceneLoc = GetLocation("uScene");
        _depthLoc = GetLocation("uDepth");
        _resLoc = GetLocation("uResolution");
        _blurLoc = GetLocation("uBlur");
        _nearLoc = GetLocation("uNear");
        _farLoc = GetLocation("uFar");
        _maxRadiusLoc = GetLocation("uMaxRadius");
        _timeLoc = GetLocation("uTime");
    }

    public void SetScene(int unit) => Gl.Uniform1(_sceneLoc, unit);
    public void SetDepth(int unit) => Gl.Uniform1(_depthLoc, unit);
    public void SetResolution(float w, float h) => Gl.Uniform2(_resLoc, w, h);
    public void SetBlur(float blur) => Gl.Uniform1(_blurLoc, blur);
    public void SetNear(float near) => Gl.Uniform1(_nearLoc, near);
    public void SetFar(float far) => Gl.Uniform1(_farLoc, far);
    public void SetMaxRadius(float radius) => Gl.Uniform1(_maxRadiusLoc, radius);
    public void SetTime(float time) => Gl.Uniform1(_timeLoc, time);
}
