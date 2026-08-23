using Silk.NET.OpenGL;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public class CrosshairShader : ShaderProgram
{
    public CrosshairShader(GL gl) : base(gl, "Shaders/crosshair.vert", "Shaders/crosshair.frag") { }
}
