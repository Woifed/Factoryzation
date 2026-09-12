using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;
using Factoryzation.Engine;

namespace Factoryzation.Client.Models;

public sealed class PortalRenderer : IDisposable
{
    private GL _gl = null!;
    private uint _shaderProgram;
    private int _viewLoc;
    private int _projLoc;
    private int _colorLoc;
    private int _timeLoc;

    private uint _vao;
    private uint _vbo;

    private readonly List<PortalQuad> _portals = new();

    private sealed class PortalQuad
    {
        public Vector3[] Vertices = new Vector3[6];
        public Vector4 Color;
        public float Age;
    }

    public unsafe void Initialize(GL gl)
    {
        _gl = gl;
        _shaderProgram = ShaderHelper.CompileProgram(_gl, "Shaders/tracer.vert", "Shaders/tracer.frag");
        _viewLoc = _gl.GetUniformLocation(_shaderProgram, "uView");
        _projLoc = _gl.GetUniformLocation(_shaderProgram, "uProjection");
        _colorLoc = _gl.GetUniformLocation(_shaderProgram, "uColor");
        _timeLoc = _gl.GetUniformLocation(_shaderProgram, "uAlpha");

        _vao = _gl.GenVertexArray();
        _vbo = _gl.GenBuffer();
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 12, (void*)0);
        _gl.EnableVertexAttribArray(0);
        _gl.BindVertexArray(0);
    }

    public void SetPortal(int index, Vector3 center, Vector3 normal, Vector4 color)
    {
        Vector3[] verts = GenerateQuadVertices(center, normal);
        if (index < _portals.Count)
        {
            _portals[index].Vertices = verts;
            _portals[index].Color = color;
            _portals[index].Age = 0f;
        }
        else
        {
            _portals.Add(new PortalQuad { Vertices = verts, Color = color, Age = 0f });
        }
    }

    public void ClearPortal(int index)
    {
        if (index >= 0 && index < _portals.Count)
            _portals.RemoveAt(index);
    }

    public void ClearAll()
    {
        _portals.Clear();
    }

    public void Update(float deltaTime)
    {
        for (int i = 0; i < _portals.Count; i++)
            _portals[i].Age += deltaTime;
    }

    public unsafe void Render(Matrix4x4 view, Matrix4x4 projection)
    {
        if (_portals.Count == 0) return;

        int totalVerts = _portals.Count * 6;
        float[] vertices = new float[totalVerts * 3];
        int v = 0;
        for (int i = 0; i < _portals.Count; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                vertices[v++] = _portals[i].Vertices[j].X;
                vertices[v++] = _portals[i].Vertices[j].Y;
                vertices[v++] = _portals[i].Vertices[j].Z;
            }
        }

        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);
        _gl.Enable(EnableCap.DepthTest);
        _gl.DepthMask(false);
        _gl.Disable(EnableCap.CullFace);

        _gl.UseProgram(_shaderProgram);
        _gl.UniformMatrix4(_viewLoc, 1, false, (float*)&view);
        _gl.UniformMatrix4(_projLoc, 1, false, (float*)&projection);

        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* ptr = vertices)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
        }

        for (int i = 0; i < _portals.Count; i++)
        {
            var portal = _portals[i];
            float pulse = 0.6f + 0.4f * MathF.Sin(portal.Age * 3f);
            float alpha = portal.Color.W * pulse;
            _gl.Uniform4(_colorLoc, portal.Color.X, portal.Color.Y, portal.Color.Z, alpha);
            _gl.Uniform1(_timeLoc, alpha);
            _gl.DrawArrays(PrimitiveType.Triangles, i * 6, 6);
        }

        _gl.BindVertexArray(0);
        _gl.DepthMask(true);
        _gl.Enable(EnableCap.CullFace);
        _gl.Disable(EnableCap.Blend);
    }

    private static Vector3[] GenerateQuadVertices(Vector3 center, Vector3 normal)
    {
        float pw = 0.5f;
        float ph = 1.0f;
        Vector3 up, right;
        float absY = MathF.Abs(normal.Y);
        float absX = MathF.Abs(normal.X);
        if (absY > 0.5f)
        {
            right = Vector3.UnitX;
            up = Vector3.UnitZ;
        }
        else if (absX > 0.5f)
        {
            right = Vector3.UnitZ;
            up = Vector3.UnitY;
        }
        else
        {
            right = Vector3.UnitX;
            up = Vector3.UnitY;
        }
        Vector3 v0 = center - right * pw - up * ph;
        Vector3 v1 = center + right * pw - up * ph;
        Vector3 v2 = center + right * pw + up * ph;
        Vector3 v3 = center - right * pw + up * ph;
        return new Vector3[]
        {
            v0, v1, v2,
            v0, v2, v3
        };
    }

    public void Dispose()
    {
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_vbo);
        _gl.DeleteProgram(_shaderProgram);
        _portals.Clear();
    }
}
