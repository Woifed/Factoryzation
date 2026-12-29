using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;
using Factoryzation.Client;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
using Factoryzation.Engine;
using Factoryzation.Game.Content;
namespace Factoryzation.Client.Models;

public sealed class TracerRenderer : IDisposable
{
    private GL _gl = null!;
    private uint _shaderProgram;
    private int _viewLoc;
    private int _projLoc;
    private int _colorLoc;
    private int _alphaLoc;

    private uint _vao;
    private uint _vbo;

    private readonly List<Tracer> _tracers = new();

    private sealed class Tracer
    {
        public Vector3 Start;
        public Vector3 End;
        public float Life;
        public float MaxLife;
        public Vector4 Color;
    }

    private const float DefaultLife = 0.08f;

    public unsafe void Initialize(GL gl)
    {
        _gl = gl;
        _shaderProgram = ShaderHelper.CompileProgram(_gl, "Shaders/tracer.vert", "Shaders/tracer.frag");
        _viewLoc = _gl.GetUniformLocation(_shaderProgram, "uView");
        _projLoc = _gl.GetUniformLocation(_shaderProgram, "uProjection");
        _colorLoc = _gl.GetUniformLocation(_shaderProgram, "uColor");
        _alphaLoc = _gl.GetUniformLocation(_shaderProgram, "uAlpha");

        _vao = _gl.GenVertexArray();
        _vbo = _gl.GenBuffer();
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 12, (void*)0);
        _gl.EnableVertexAttribArray(0);
        _gl.BindVertexArray(0);
    }

    public void Spawn(Vector3 start, Vector3 end, Vector4 color, float life = DefaultLife)
    {
        _tracers.Add(new Tracer
        {
            Start = start,
            End = end,
            Life = life,
            MaxLife = life,
            Color = color
        });
    }

    public void Update(float deltaTime)
    {
        for (int i = _tracers.Count - 1; i >= 0; i--)
        {
            _tracers[i].Life -= deltaTime;
            if (_tracers[i].Life <= 0f)
                _tracers.RemoveAt(i);
        }
    }

    public unsafe void Render(Matrix4x4 view, Matrix4x4 projection)
    {
        if (_tracers.Count == 0) return;

        float[] vertices = new float[_tracers.Count * 6];
        int v = 0;
        for (int i = 0; i < _tracers.Count; i++)
        {
            vertices[v++] = _tracers[i].Start.X;
            vertices[v++] = _tracers[i].Start.Y;
            vertices[v++] = _tracers[i].Start.Z;
            vertices[v++] = _tracers[i].End.X;
            vertices[v++] = _tracers[i].End.Y;
            vertices[v++] = _tracers[i].End.Z;
        }

        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);
        _gl.Enable(EnableCap.DepthTest);
        _gl.DepthMask(false);

        _gl.UseProgram(_shaderProgram);
        _gl.UniformMatrix4(_viewLoc, 1, false, (float*)&view);
        _gl.UniformMatrix4(_projLoc, 1, false, (float*)&projection);

        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* ptr = vertices)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
        }

        for (int i = 0; i < _tracers.Count; i++)
        {
            float a = System.Math.Clamp(_tracers[i].Life / _tracers[i].MaxLife, 0f, 1f);
            _gl.Uniform4(_colorLoc, _tracers[i].Color.X, _tracers[i].Color.Y, _tracers[i].Color.Z, _tracers[i].Color.W);
            _gl.Uniform1(_alphaLoc, a);
            _gl.DrawArrays(PrimitiveType.Lines, i * 2, 2);
        }

        _gl.BindVertexArray(0);

        _gl.DepthMask(true);
        _gl.Disable(EnableCap.Blend);
    }

    public void Dispose()
    {
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_vbo);
        _gl.DeleteProgram(_shaderProgram);
        _tracers.Clear();
    }
}
