using System.Numerics;
using System.Runtime.CompilerServices;
using Silk.NET.OpenGL;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public class HighlightShader : ShaderProgram
{
    private readonly int _viewLoc;
    private readonly int _projLoc;
    private readonly int _blockPosLoc;

    public HighlightShader(GL gl) : base(gl, "Shaders/highlight.vert", "Shaders/highlight.frag")
    {
        _viewLoc = GetLocation("uView");
        _projLoc = GetLocation("uProjection");
        _blockPosLoc = GetLocation("uBlockPos");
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

    public void SetBlockPos(Vector3 pos) => Gl.Uniform3(_blockPosLoc, pos);
}
