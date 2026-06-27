using System;
using System.IO;
using Silk.NET.OpenGL;

namespace Factoryzation.Core.Engine;

public static class ShaderHelper
{
    public static string LoadSource(string path)
    {
        string fullPath = Path.Combine(AppContext.BaseDirectory, path);
        if (!File.Exists(fullPath))
        {
            string projectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
            fullPath = Path.Combine(projectDir, path);
        }

        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"Shader not found: {path}");

        return File.ReadAllText(fullPath);
    }

    public static uint CompileProgram(GL gl, string vertPath, string fragPath)
    {
        string vertSource = LoadSource(vertPath);
        string fragSource = LoadSource(fragPath);

        uint vert = gl.CreateShader(ShaderType.VertexShader);
        gl.ShaderSource(vert, vertSource);
        gl.CompileShader(vert);
        gl.GetShader(vert, ShaderParameterName.CompileStatus, out int status);
        if (status == 0) throw new Exception($"Vertex shader error ({vertPath}): {gl.GetShaderInfoLog(vert)}");

        uint frag = gl.CreateShader(ShaderType.FragmentShader);
        gl.ShaderSource(frag, fragSource);
        gl.CompileShader(frag);
        gl.GetShader(frag, ShaderParameterName.CompileStatus, out status);
        if (status == 0) throw new Exception($"Fragment shader error ({fragPath}): {gl.GetShaderInfoLog(frag)}");

        uint program = gl.CreateProgram();
        gl.AttachShader(program, vert);
        gl.AttachShader(program, frag);
        gl.LinkProgram(program);
        gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out status);
        if (status == 0) throw new Exception($"Link error ({vertPath}): {gl.GetProgramInfoLog(program)}");

        gl.DeleteShader(vert);
        gl.DeleteShader(frag);

        return program;
    }
}
