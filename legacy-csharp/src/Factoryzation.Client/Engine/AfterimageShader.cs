using Silk.NET.OpenGL;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public class AfterimageShader : ShaderProgram
{
    private readonly int _intensityLoc;
    private readonly int _aspectLoc;

    public AfterimageShader(GL gl) : base(gl, "Shaders/afterimage.vert", "Shaders/afterimage.frag")
    {
        _intensityLoc = GetLocation("uIntensity");
        _aspectLoc = GetLocation("uAspect");
    }

    public void SetIntensity(float intensity) => Gl.Uniform1(_intensityLoc, intensity);
    public void SetAspect(float aspect) => Gl.Uniform1(_aspectLoc, aspect);
}
