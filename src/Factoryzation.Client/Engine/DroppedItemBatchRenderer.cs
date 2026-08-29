using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.OpenGL;
using Factoryzation.Common.Ecs;
using Factoryzation.Game.Ecs;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

internal sealed class DroppedItemBatchRenderer : IDisposable
{
    private readonly GL _gl;
    private uint _vao;
    private uint _vbo;
    private readonly List<float> _verts = new(256);

    /// <summary>Автономная GL-текстура кристалла (не тайл атласа).</summary>
    public uint CrystalTexture { get; set; }

    public DroppedItemBatchRenderer(GL gl)
    {
        _gl = gl;
    }

    public void Initialize()
    {
        _vao = _gl.GenVertexArray();
        _vbo = _gl.GenBuffer();
    }

    public unsafe void Render(WorldShader shader, TextureAtlas? atlas, Matrix4x4 view, Matrix4x4 projection, Vector3 lightDir, Vector3 atmosphereColor, float atmosphereDistance, float time, IReadOnlyList<CDroppedItemRender> items, float ambient, float diffuse, float rainBlur, int pointLightCount = 0, float[]? pointLightPos = null, float[]? pointLightRadius = null, float[]? pointLightColor = null)
    {
        if (items.Count == 0) return;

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

        float h = 0.125f;

        // Дроп кристалла текстурируется автономной GL-текстурой (не тайлом
        // атласа), поэтому рисуется отдельным проходом с полным UV-прямоугольником.
        for (int pass = 0; pass < 2; pass++)
        {
            bool crystalPass = pass == 1;
            if (crystalPass)
            {
                if (CrystalTexture == 0) break;
                _gl.ActiveTexture(TextureUnit.Texture0);
                _gl.BindTexture(TextureTarget.Texture2D, CrystalTexture);
            }

            _verts.Clear();

            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (!it.Visible) continue;
                if ((it.Block == BlockId.Crystal) != crystalPass) continue;

                var data = BlockRegistry.Get(it.Block);

                int topTex = data.TopTex;
                int sideTex = data.SideTex;
                int bottomTex = data.BottomTex;

                float topUMin = 0f, topUMax = 1f, topVMin = 0f, topVMax = 1f;
                float sideUMin = 0f, sideUMax = 1f, sideVMin = 0f, sideVMax = 1f;
                float bottomUMin = 0f, bottomUMax = 1f, bottomVMin = 0f, bottomVMax = 1f;
                if (!crystalPass)
                {
                    topUMin = (float)(topTex % atlasCols) / atlasCols;
                    topUMax = (float)(topTex % atlasCols + 1) / atlasCols;
                    topVMin = (float)(topTex / atlasCols) / atlasRows;
                    topVMax = (float)(topTex / atlasCols + 1) / atlasRows;

                    sideUMin = (float)(sideTex % atlasCols) / atlasCols;
                    sideUMax = (float)(sideTex % atlasCols + 1) / atlasCols;
                    sideVMin = (float)(sideTex / atlasCols) / atlasRows;
                    sideVMax = (float)(sideTex / atlasCols + 1) / atlasRows;

                    bottomUMin = (float)(bottomTex % atlasCols) / atlasCols;
                    bottomUMax = (float)(bottomTex % atlasCols + 1) / atlasCols;
                    bottomVMin = (float)(bottomTex / atlasCols) / atlasRows;
                    bottomVMax = (float)(bottomTex / atlasCols + 1) / atlasRows;
                }

                float bob = MathF.Sin(it.Age * 3f) * 0.06f;
                Matrix4x4 rot = Matrix4x4.CreateRotationY(it.Age * 2f);
                Matrix4x4 translation = Matrix4x4.CreateTranslation(it.Position + new Vector3(0, bob, 0));
                Matrix4x4 baseModel = rot * translation;

                int c = it.Count < 1 ? 1 : (it.Count > 64 ? 64 : it.Count);
                int renderCount = 1 + (c - 1) / 10;

                for (int s = 0; s < renderCount; s++)
                {
                    Matrix4x4 model = baseModel;
                    if (s > 0)
                    {
                        float a = s * 2.39996323f;
                        float r = 0.05f * MathF.Sqrt(s);
                        Vector3 offset = new Vector3(MathF.Cos(a) * r, s * 0.02f, MathF.Sin(a) * r);
                        model = Matrix4x4.CreateTranslation(offset) * baseModel;
                    }

                    int startCount = _verts.Count;
                    MeshBuilder.AppendBoxVerts(_verts, -h, -h, -h, h * 2, h * 2, h * 2,
                        topUMin, topVMin, topUMax, topVMax,
                        sideUMin, sideVMin, sideUMax, sideVMax,
                        bottomUMin, bottomVMin, bottomUMax, bottomVMax);
                    MeshBuilder.BakeModelMatrix(_verts, startCount, model);
                }
            }

            if (_verts.Count > 0)
            {
                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(_verts.Count * sizeof(float)), CollectionsMarshal.AsSpan(_verts).ToArray(), BufferUsageARB.StreamDraw);
                _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)(_verts.Count / 12));
            }
        }

        // Возвращаем атлас на unit 0 для последующей отрисовки.
        atlas?.Bind(TextureUnit.Texture0);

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
