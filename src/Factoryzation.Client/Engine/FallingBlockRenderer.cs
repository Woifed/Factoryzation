using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.OpenGL;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

internal sealed class FallingBlockRenderer : IDisposable
{
    private readonly GL _gl;
    private uint _vao;
    private uint _vbo;
    private readonly List<float> _verts = new(1024);

    public FallingBlockRenderer(GL gl)
    {
        _gl = gl;
    }

    public void Initialize()
    {
        _vao = _gl.GenVertexArray();
        _vbo = _gl.GenBuffer();
    }

    public unsafe void Render(WorldShader shader, TextureAtlas? atlas, Matrix4x4 view, Matrix4x4 projection, Vector3 lightDir, Vector3 atmosphereColor, float atmosphereDistance, float time, IReadOnlyList<FallingBlock> blocks, float ambient, float diffuse, float rainBlur, int pointLightCount = 0, float[]? pointLightPos = null, float[]? pointLightRadius = null, float[]? pointLightColor = null)
    {
        if (blocks.Count == 0) return;

        shader.Use();
        shader.SetView(view);
        shader.SetProjection(projection);
        shader.SetLightDir(lightDir);
        shader.SetAtmosphereColor(atmosphereColor);
        shader.SetAtmosphereDistance(atmosphereDistance);
        Matrix4x4.Invert(view, out var invView);
        shader.SetCameraPos(invView.Translation);
        shader.SetAtlas(0);
        shader.SetTime(time);
        shader.SetIsOpaque(true);
        shader.SetAmbient(ambient);
        shader.SetDiffuse(diffuse);
        shader.SetRainBlur(rainBlur);
        shader.SetModel(Matrix4x4.Identity);
        if (pointLightCount > 0 && pointLightPos != null && pointLightRadius != null && pointLightColor != null)
            shader.SetPointLights(pointLightPos, pointLightRadius, pointLightColor, pointLightCount);
        else
            shader.SetPointLights(pointLightPos ?? Array.Empty<float>(), pointLightRadius ?? Array.Empty<float>(), pointLightColor ?? Array.Empty<float>(), 0);

        _gl.Disable(EnableCap.Blend);
        _gl.Disable(EnableCap.CullFace);
        _gl.DepthMask(true);
        _gl.DepthFunc(DepthFunction.Lequal);

        atlas?.Bind(TextureUnit.Texture0);

        int atlasCols = atlas!.Columns;
        int atlasRows = atlas!.Rows;

        uint stride = 48;
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)12);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, stride, (void*)24);
        _gl.EnableVertexAttribArray(2);
        _gl.VertexAttribPointer(3, 1, VertexAttribPointerType.Float, false, stride, (void*)36);
        _gl.EnableVertexAttribArray(3);
        _gl.VertexAttribPointer(4, 2, VertexAttribPointerType.Float, false, stride, (void*)40);
        _gl.EnableVertexAttribArray(4);

        _verts.Clear();

        for (int i = 0; i < blocks.Count; i++)
        {
            var fb = blocks[i];

            var data = BlockRegistry.Get(fb.Block);

            int topTex = data.TopTex;
            int sideTex = data.SideTex;
            int bottomTex = data.BottomTex;

            float topUMin = (float)(topTex % atlasCols) / atlasCols;
            float topUMax = (float)(topTex % atlasCols + 1) / atlasCols;
            float topVMin = (float)(topTex / atlasCols) / atlasRows;
            float topVMax = (float)(topTex / atlasCols + 1) / atlasRows;

            float sideUMin = (float)(sideTex % atlasCols) / atlasCols;
            float sideUMax = (float)(sideTex % atlasCols + 1) / atlasCols;
            float sideVMin = (float)(sideTex / atlasCols) / atlasRows;
            float sideVMax = (float)(sideTex / atlasCols + 1) / atlasRows;

            float bottomUMin = (float)(bottomTex % atlasCols) / atlasCols;
            float bottomUMax = (float)(bottomTex % atlasCols + 1) / atlasCols;
            float bottomVMin = (float)(bottomTex / atlasCols) / atlasRows;
            float bottomVMax = (float)(bottomTex / atlasCols + 1) / atlasRows;

            Matrix4x4 rot = Matrix4x4.CreateFromQuaternion(fb.Rotation);
            Matrix4x4 translation = Matrix4x4.CreateTranslation(fb.Position - new Vector3(0.5f, 0.5f, 0.5f));
            Matrix4x4 model = rot * translation;

            float sz = data.Size;
            float o = (1.0f - sz) / 2.0f;
            bool isTrunk = BlockClassifier.IsTrunk(fb.Block);
            float yBot = isTrunk ? 0.0f : o;
            float yTop = isTrunk ? 1.0f : o + sz;

            int startCount = _verts.Count;

            if (isTrunk && fb.Connections != null)
            {
                float hw = sz * 0.5f;
                float cx = 0.5f - hw;
                float cz = 0.5f - hw;

                MeshBuilder.AppendBoxVertsTiled(_verts, cx, 0, cz, sz, 1.0f, sz,
                    sideUMin, sideVMin, sideUMax, sideVMax);

                if (fb.Connections[0])
                    MeshBuilder.AppendBoxVertsTiled(_verts, cx + sz, 0, cz, 1.0f - cx - sz, sz, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[1])
                    MeshBuilder.AppendBoxVertsTiled(_verts, 0, 0, cz, cx, sz, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[2])
                    MeshBuilder.AppendBoxVertsTiled(_verts, cx, 0.5f + hw, cz, sz, 0.5f - hw, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[3])
                    MeshBuilder.AppendBoxVertsTiled(_verts, cx, 0, cz, sz, 0.5f - hw, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[4])
                    MeshBuilder.AppendBoxVertsTiled(_verts, cx, 0, cz + sz, sz, sz, 1.0f - cz - sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[5])
                    MeshBuilder.AppendBoxVertsTiled(_verts, cx, 0, 0, sz, sz, cz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
            }
            else if (BlockClassifier.IsBranch(fb.Block) && fb.Connections != null)
            {
                float hw = sz * 0.5f;
                float cx = 0.5f - hw;
                float cz = 0.5f - hw;

                MeshBuilder.AppendBoxVertsTiled(_verts, cx, 0, cz, sz, sz, sz,
                    sideUMin, sideVMin, sideUMax, sideVMax);

                if (fb.Connections[0])
                    MeshBuilder.AppendBoxVertsTiled(_verts, cx + sz, 0, cz, 1.0f - cx - sz, sz, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[1])
                    MeshBuilder.AppendBoxVertsTiled(_verts, 0, 0, cz, cx, sz, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[2])
                    MeshBuilder.AppendBoxVertsTiled(_verts, cx, sz, cz, sz, 1.0f - sz, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[3])
                    MeshBuilder.AppendBoxVertsTiled(_verts, cx, 0, cz, sz, 0.5f - hw, sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[4])
                    MeshBuilder.AppendBoxVertsTiled(_verts, cx, 0, cz + sz, sz, sz, 1.0f - cz - sz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
                if (fb.Connections[5])
                    MeshBuilder.AppendBoxVertsTiled(_verts, cx, 0, 0, sz, sz, cz,
                        sideUMin, sideVMin, sideUMax, sideVMax);
            }
            else
            {
                MeshBuilder.AppendBoxVerts(_verts, o, yBot, o, sz, yTop - yBot, sz,
                    topUMin, topVMin, topUMax, topVMax,
                    sideUMin, sideVMin, sideUMax, sideVMax,
                    bottomUMin, bottomVMin, bottomUMax, bottomVMax);
            }

            MeshBuilder.BakeModelMatrix(_verts, startCount, model);
        }

        if (_verts.Count > 0)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(_verts.Count * sizeof(float)), CollectionsMarshal.AsSpan(_verts).ToArray(), BufferUsageARB.StreamDraw);
            _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)(_verts.Count / 12));
        }

        _gl.Enable(EnableCap.CullFace);
        _gl.DepthFunc(DepthFunction.Less);
        _gl.BindVertexArray(0);
    }

    public void Dispose()
    {
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_vbo);
    }
}
