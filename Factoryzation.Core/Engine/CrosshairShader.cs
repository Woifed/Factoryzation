using Silk.NET.OpenGL;

namespace Factoryzation.Core.Engine;

public class CrosshairShader : ShaderProgram
{
    public CrosshairShader(GL gl) : base(gl, "Shaders/crosshair.vert", "Shaders/crosshair.frag") { }
}
