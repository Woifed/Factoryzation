using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

internal sealed partial class HudRenderer : IDisposable
{
    private readonly GL _gl;
    private uint _hudProgram;
    private uint _hudVao;
    private uint _hudVbo;
    private uint _blockProgram;
    private int _blockAlphaLoc;
    private uint _blockVao;
    private uint _blockVbo;
    private TextRenderer? _text;
    private TextureAtlas? _atlas;

    /// <summary>Автономная GL-текстура кристалла (не тайл атласа).</summary>
    private uint _crystalTexture;

    private float[] _boxVertsBuffer = new float[18 * 5];

    private const int HotbarSize = 9;
    private const float OpenStorageTopY = 0.6f;

    public HudRenderer(GL gl)
    {
        _gl = gl;
    }

    public void Initialize(TextureAtlas? atlas, uint crystalTexture = 0)
    {
        _atlas = atlas;
        _crystalTexture = crystalTexture;
        SetupHUD();
        SetupIsometricBlock();
        _text = new TextRenderer(_gl, _hudProgram, _hudVao, _hudVbo);
    }

    private void SetupHUD()
    {
        _hudProgram = ShaderHelper.CompileProgram(_gl, "Shaders/hud.vert", "Shaders/hud.frag");
        _hudVao = _gl.GenVertexArray();
        _hudVbo = _gl.GenBuffer();
    }

    private unsafe void SetupIsometricBlock()
    {
        _blockProgram = ShaderHelper.CompileProgram(_gl, "Shaders/block.vert", "Shaders/block.frag");

        _blockAlphaLoc = _gl.GetUniformLocation(_blockProgram, "uAlpha");
        _gl.UseProgram(_blockProgram);
        _gl.Uniform1(_blockAlphaLoc, 1f);

        _blockVao = _gl.GenVertexArray();
        _gl.BindVertexArray(_blockVao);

        _blockVbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _blockVbo);

        uint stride = (2 + 2 + 1) * 4;
        _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, stride, (void*)8);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(2, 1, VertexAttribPointerType.Float, false, stride, (void*)16);
        _gl.EnableVertexAttribArray(2);

        _gl.BindVertexArray(0);
    }

    private static (float x, float y) IsoProject(float x, float y, float z)
    {
        return ((x - z) * 0.866f, y - (x + z) * 0.5f);
    }
    public void Dispose()
    {
        _gl.DeleteVertexArray(_hudVao);
        _gl.DeleteBuffer(_hudVbo);
        _gl.DeleteProgram(_hudProgram);

        _gl.DeleteVertexArray(_blockVao);
        _gl.DeleteBuffer(_blockVbo);
        _gl.DeleteProgram(_blockProgram);
    }
}
