using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Silk.NET.OpenGL;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public class GrassShader : ShaderProgram
{
    private readonly int _viewLoc;
    private readonly int _projLoc;
    private readonly int _lightDirLoc;
    private readonly int _timeLoc;
    private readonly int _windDirLoc;
    private readonly int _grassBrightnessLoc;
    private readonly int _bladeGradientBottomLoc;
    private readonly int _bladeGradientTopLoc;
    private readonly int _bladeGradientCurveLoc;
    private readonly int _styleVanillaLoc;

    private readonly int _noiseScrollOffsetLoc;
    private readonly int _windStrengthLoc;
    private readonly int _windDirectionLoc;
    private readonly int _plantBobPhaseLoc;
    private readonly int _trailParamsLoc;
    private readonly int _trailNoiseOriginLoc;

    private readonly int _bladeVisualHeightLoc;
    private readonly int _bladeWidthLoc;

    private readonly int _sampler3Loc;
    private readonly int _sampler4Loc;
    private readonly int _saturationLoc;
    private readonly int _ambientLoc;
    private readonly int _diffuseLoc;
    private readonly int _fogDensityLoc;
    private readonly int _fogColorLoc;
    private readonly int _fogStartLoc;
    private readonly int _cameraPosLoc;
    private readonly int _pointLightPosLoc;
    private readonly int _pointLightRadiusLoc;
    private readonly int _pointLightColorLoc;
    private readonly int _pointLightCountLoc;

    public GrassShader(GL gl) : base(gl, "Shaders/grass.vert", "Shaders/grass.frag")
    {
        _viewLoc = GetLocation("uView");
        _projLoc = GetLocation("uProjection");
        _lightDirLoc = GetLocation("uLightDir");
        _timeLoc = GetLocation("uTime");
        _windDirLoc = GetLocation("uWindDir");
        _grassBrightnessLoc = GetLocationSafe("uGrassBrightness");
        _bladeGradientBottomLoc = GetLocationSafe("uBladeGradientBottom");
        _bladeGradientTopLoc = GetLocationSafe("uBladeGradientTop");
        _bladeGradientCurveLoc = GetLocationSafe("uBladeGradientCurve");
        _styleVanillaLoc = GetLocationSafe("uStyleVanilla");

        _noiseScrollOffsetLoc = GetLocationSafe("uNoiseScrollOffset");
        _windStrengthLoc = GetLocationSafe("uWindStrength");
        _windDirectionLoc = GetLocationSafe("uWindDirection");
        _plantBobPhaseLoc = GetLocationSafe("uPlantBobPhase");
        _trailParamsLoc = GetLocationSafe("uTrailParams");
        _trailNoiseOriginLoc = GetLocationSafe("uTrailNoiseOrigin");

        _bladeVisualHeightLoc = GetLocationSafe("uBladeVisualHeight");
        _bladeWidthLoc = GetLocationSafe("uBladeWidth");

        _sampler3Loc = GetLocationSafe("Sampler3");
        _sampler4Loc = GetLocationSafe("Sampler4");
        _saturationLoc = GetLocationSafe("uSaturation");
        _ambientLoc = GetLocationSafe("uAmbient");
        _diffuseLoc = GetLocationSafe("uDiffuse");
        _fogDensityLoc = GetLocationSafe("uFogDensity");
        _fogColorLoc = GetLocationSafe("uFogColor");
        _fogStartLoc = GetLocationSafe("uFogStart");
        _cameraPosLoc = GetLocationSafe("uCameraPos");
        _pointLightPosLoc = GetLocationSafe("uPointLightPos[0]");
        _pointLightRadiusLoc = GetLocationSafe("uPointLightRadius[0]");
        _pointLightColorLoc = GetLocationSafe("uPointLightColor[0]");
        _pointLightCountLoc = GetLocationSafe("uPointLightCount");
    }

    public unsafe void SetPointLights(float[] positions, float[] radii, float[] colors, int count)
    {
        count = System.Math.Min(count, 16);
        if (_pointLightPosLoc >= 0)
        {
            fixed (float* pPos = positions, pRad = radii, pCol = colors)
            {
                Gl.Uniform3(_pointLightPosLoc, (uint)count, pPos);
                if (_pointLightRadiusLoc >= 0) Gl.Uniform1(_pointLightRadiusLoc, (uint)count, pRad);
                if (_pointLightColorLoc >= 0) Gl.Uniform3(_pointLightColorLoc, (uint)count, pCol);
            }
        }
        if (_pointLightCountLoc >= 0) Gl.Uniform1(_pointLightCountLoc, count);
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
    public void SetTime(float time) => Gl.Uniform1(_timeLoc, time);
    public void SetWindDir(Vector3 dir) => Gl.Uniform3(_windDirLoc, dir);

    public void SetGrassBrightness(float v)
    {
        if (_grassBrightnessLoc >= 0) Gl.Uniform1(_grassBrightnessLoc, v);
    }

    public void SetBladeGradientBottom(float v)
    {
        if (_bladeGradientBottomLoc >= 0) Gl.Uniform1(_bladeGradientBottomLoc, v);
    }

    public void SetBladeGradientTop(float v)
    {
        if (_bladeGradientTopLoc >= 0) Gl.Uniform1(_bladeGradientTopLoc, v);
    }

    public void SetBladeGradientCurve(float v)
    {
        if (_bladeGradientCurveLoc >= 0) Gl.Uniform1(_bladeGradientCurveLoc, v);
    }

    public void SetStyleVanilla(float v)
    {
        if (_styleVanillaLoc >= 0) Gl.Uniform1(_styleVanillaLoc, v);
    }

    public void SetNoiseScrollOffset(Vector2 v)
    {
        if (_noiseScrollOffsetLoc >= 0) Gl.Uniform2(_noiseScrollOffsetLoc, v);
    }

    public void SetWindStrength(float v)
    {
        if (_windStrengthLoc >= 0) Gl.Uniform1(_windStrengthLoc, v);
    }

    public void SetWindDirection(Vector2 v)
    {
        if (_windDirectionLoc >= 0) Gl.Uniform2(_windDirectionLoc, v);
    }

    public void SetPlantBobPhase(float v)
    {
        if (_plantBobPhaseLoc >= 0) Gl.Uniform1(_plantBobPhaseLoc, v);
    }

    public void SetTrailParams(Vector4 v)
    {
        if (_trailParamsLoc >= 0) Gl.Uniform4(_trailParamsLoc, v);
    }

    public void SetTrailNoiseOrigin(Vector2 v)
    {
        if (_trailNoiseOriginLoc >= 0) Gl.Uniform2(_trailNoiseOriginLoc, v);
    }

    public void SetSampler3(int unit)
    {
        if (_sampler3Loc >= 0) Gl.Uniform1(_sampler3Loc, unit);
    }

    public void SetSampler4(int unit)
    {
        if (_sampler4Loc >= 0) Gl.Uniform1(_sampler4Loc, unit);
    }

    public void SetBladeVisualHeight(float v)
    {
        if (_bladeVisualHeightLoc >= 0) Gl.Uniform1(_bladeVisualHeightLoc, v);
    }

    public void SetBladeWidth(float v)
    {
        if (_bladeWidthLoc >= 0) Gl.Uniform1(_bladeWidthLoc, v);
    }

    public void SetSaturation(float v)
    {
        if (_saturationLoc >= 0) Gl.Uniform1(_saturationLoc, v);
    }

    public void SetAmbient(float v)
    {
        if (_ambientLoc >= 0) Gl.Uniform1(_ambientLoc, v);
    }

    public void SetDiffuse(float v)
    {
        if (_diffuseLoc >= 0) Gl.Uniform1(_diffuseLoc, v);
    }

    public void SetFogDensity(float v)
    {
        if (_fogDensityLoc >= 0) Gl.Uniform1(_fogDensityLoc, v);
    }

    public void SetFogColor(Vector3 v)
    {
        if (_fogColorLoc >= 0) Gl.Uniform3(_fogColorLoc, v);
    }

    public void SetFogStart(float v)
    {
        if (_fogStartLoc >= 0) Gl.Uniform1(_fogStartLoc, v);
    }

    public void SetCameraPos(Vector3 v)
    {
        if (_cameraPosLoc >= 0) Gl.Uniform3(_cameraPosLoc, v);
    }
}
