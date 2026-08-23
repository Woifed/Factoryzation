using System.Numerics;
using System.Runtime.CompilerServices;
using Silk.NET.OpenGL;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public class PlayerShader : ShaderProgram
{
    private readonly int _viewLoc;
    private readonly int _projLoc;
    private readonly int _offsetLoc;
    private readonly int _scaleLoc;
    private readonly int _colorLoc;

    public PlayerShader(GL gl) : base(gl, "Shaders/player.vert", "Shaders/player.frag")
    {
        _viewLoc = GetLocation("uView");
        _projLoc = GetLocation("uProjection");
        _offsetLoc = GetLocation("uOffset");
        _scaleLoc = GetLocation("uScale");
        _colorLoc = GetLocation("uColor");
    }

    public unsafe void SetView(Matrix4x4 view)
    {
        float* ptr = (float*)Unsafe.AsPointer(ref Unsafe.AsRef(in view.M11));
        Gl.UniformMatrix4(_viewLoc, 1, false, ptr);
    }

    public unsafe void SetProjection(Matrix4x4 projection)
    {
        float* ptr = (float*)Unsafe.AsPointer(ref Unsafe.AsRef(in projection.M11));
        Gl.UniformMatrix4(_projLoc, 1, false, ptr);
    }

    public void SetOffset(float x, float y, float z) => Gl.Uniform3(_offsetLoc, x, y, z);
    public void SetScale(float x, float y, float z) => Gl.Uniform3(_scaleLoc, x, y, z);
    public void SetColor(Vector3 color) => Gl.Uniform3(_colorLoc, color);
}
