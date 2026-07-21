using System;
using Silk.NET.OpenGL;

namespace Factoryzation.Core.Engine;

public class ShaderProgram : IDisposable
{
    public uint Handle { get; private set; }
    protected GL Gl { get; }

    protected ShaderProgram(GL gl, string vertPath, string fragPath)
    {
        Gl = gl;
        Handle = ShaderHelper.CompileProgram(gl, vertPath, fragPath);
    }

    protected int GetLocation(string name)
    {
        int loc = Gl.GetUniformLocation(Handle, name);
        if (loc < 0)
            throw new Exception($"Uniform '{name}' not found in shader program {Handle}");
        return loc;
    }

    protected int GetLocationSafe(string name)
    {
        return Gl.GetUniformLocation(Handle, name);
    }

    public void Use() => Gl.UseProgram(Handle);

    public void Dispose()
    {
        if (Handle != 0)
        {
            Gl.DeleteProgram(Handle);
            Handle = 0;
        }
        GC.SuppressFinalize(this);
    }
}
