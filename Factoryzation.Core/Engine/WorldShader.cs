using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Silk.NET.OpenGL;

namespace Factoryzation.Core.Engine;

public class WorldShader : ShaderProgram
{
    private readonly int _modelLoc;
    private readonly int _viewLoc;
    private readonly int _projLoc;
    private readonly int _lightDirLoc;
    private readonly int _atmosphereColorLoc;
    private readonly int _atmosphereDistLoc;
    private readonly int _cameraPosLoc;
    private readonly int _atlasLoc;
    private readonly int _isOpaqueLoc;
    private readonly int _timeLoc;
    private readonly int _ambientLoc;
    private readonly int _diffuseLoc;
    private readonly int _rainBlurLoc;
    private readonly int _holePosLoc;
    private readonly int _holeNormalLoc;
    private readonly int _holeAgeLoc;
    private readonly int _holeCountLoc;
    private readonly int _saturationLoc;

    public WorldShader(GL gl) : base(gl, "Shaders/shader.vert", "Shaders/shader.frag")
    {
        _modelLoc = GetLocation("uModel");
        _viewLoc = GetLocation("uView");
        _projLoc = GetLocation("uProjection");
        _lightDirLoc = GetLocation("uLightDir");
        _atmosphereColorLoc = GetLocation("uAtmosphereColor");
        _atmosphereDistLoc = GetLocation("uAtmosphereDistance");
        _cameraPosLoc = GetLocation("uCameraPos");
        _atlasLoc = GetLocation("uAtlas");
        _isOpaqueLoc = GetLocation("uIsOpaque");
        _timeLoc = GetLocation("uTime");
        _ambientLoc = GetLocation("uAmbient");
        _diffuseLoc = GetLocation("uDiffuse");
        _rainBlurLoc = GetLocation("uRainBlur");
        _holePosLoc = GetLocationSafe("uHolePos[0]");
        if (_holePosLoc < 0) _holePosLoc = GetLocationSafe("uHolePos");
        _holeNormalLoc = GetLocationSafe("uHoleNormal[0]");
        if (_holeNormalLoc < 0) _holeNormalLoc = GetLocationSafe("uHoleNormal");
        _holeAgeLoc = GetLocationSafe("uHoleAge[0]");
        if (_holeAgeLoc < 0) _holeAgeLoc = GetLocationSafe("uHoleAge");
        _holeCountLoc = GetLocation("uHoleCount");
        _saturationLoc = GetLocationSafe("uSaturation");
    }

    public unsafe void SetModel(Matrix4x4 model)
    {
        float* ptr = (float*)Unsafe.AsPointer(ref Unsafe.AsRef(in model.M11));
        Gl.UniformMatrix4(_modelLoc, 1, false, ptr);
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

    public void SetLightDir(Vector3 dir) => Gl.Uniform3(_lightDirLoc, dir);
    public void SetAtmosphereColor(Vector3 color) => Gl.Uniform3(_atmosphereColorLoc, color);
    public void SetAtmosphereDistance(float dist) => Gl.Uniform1(_atmosphereDistLoc, dist);
    public void SetCameraPos(Vector3 pos) => Gl.Uniform3(_cameraPosLoc, pos);
    public void SetAtlas(int unit) => Gl.Uniform1(_atlasLoc, unit);
    public void SetIsOpaque(bool opaque) => Gl.Uniform1(_isOpaqueLoc, opaque ? 1 : 0);
    public void SetTime(float time) => Gl.Uniform1(_timeLoc, time);
    public void SetAmbient(float ambient) => Gl.Uniform1(_ambientLoc, ambient);
    public void SetDiffuse(float diffuse) => Gl.Uniform1(_diffuseLoc, diffuse);
    public void SetRainBlur(float blur) => Gl.Uniform1(_rainBlurLoc, blur);

    public unsafe void SetHoleData(float[] positions, float[] normals, float[] ages, int count)
    {
        fixed (float* pPos = positions, pNorm = normals, pAge = ages)
        {
            Gl.Uniform3(_holePosLoc, (uint)count, pPos);
            Gl.Uniform3(_holeNormalLoc, (uint)count, pNorm);
            Gl.Uniform1(_holeAgeLoc, (uint)count, pAge);
        }
        Gl.Uniform1(_holeCountLoc, count);
    }

    public void SetHoleCount(int count) => Gl.Uniform1(_holeCountLoc, count);

    public void SetSaturation(float v)
    {
        if (_saturationLoc >= 0) Gl.Uniform1(_saturationLoc, v);
    }
}
