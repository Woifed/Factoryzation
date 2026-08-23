using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Silk.NET.OpenGL;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public class SunShader : ShaderProgram
{
    private readonly int _viewLoc;
    private readonly int _projLoc;
    private readonly int _dirLoc;
    private readonly int _skyColorLoc;
    private readonly int _sunsetColorLoc;
    private readonly int _zenithColorLoc;
    private readonly int _dayFactorLoc;

    public SunShader(GL gl) : base(gl, "Shaders/sun.vert", "Shaders/sun.frag")
    {
        _viewLoc = GetLocation("uView");
        _projLoc = GetLocation("uProjection");
        _dirLoc = GetLocation("uSunDir");
        _skyColorLoc = GetLocation("uSkyColor");
        _sunsetColorLoc = GetLocation("uSunsetColor");
        _zenithColorLoc = GetLocation("uZenithColor");
        _dayFactorLoc = GetLocationSafe("uDayFactor");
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

    public void SetSunDir(Vector3 dir) => Gl.Uniform3(_dirLoc, dir);
    public void SetSkyColor(Vector3 color) => Gl.Uniform3(_skyColorLoc, color);
    public void SetSunsetColor(Vector3 color) => Gl.Uniform3(_sunsetColorLoc, color);
    public void SetZenithColor(Vector3 color) => Gl.Uniform3(_zenithColorLoc, color);
    public void SetDayFactor(float factor) { if (_dayFactorLoc >= 0) Gl.Uniform1(_dayFactorLoc, factor); }
}
