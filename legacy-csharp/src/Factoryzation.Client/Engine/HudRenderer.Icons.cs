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


    private unsafe void DrawBoxFaces(
        float centerX, float centerY, float s,
        float ox, float oy, float oz, float sx, float sy, float sz,
        float topUMin, float topUMax, float topVMin, float topVMax,
        float sideUMin, float sideUMax, float sideVMin, float sideVMax)
    {
        var (tx0, ty0) = IsoProject(ox, oy + sy, oz);
        var (tx1, ty1) = IsoProject(ox + sx, oy + sy, oz);
        var (tx2, ty2) = IsoProject(ox + sx, oy + sy, oz + sz);
        var (tx3, ty3) = IsoProject(ox, oy + sy, oz + sz);

        var (rx0, ry0) = IsoProject(ox + sx, oy, oz);
        var (rx1, ry1) = IsoProject(ox + sx, oy + sy, oz);
        var (rx2, ry2) = IsoProject(ox + sx, oy + sy, oz + sz);
        var (rx3, ry3) = IsoProject(ox + sx, oy, oz + sz);

        var (lx0, ly0) = IsoProject(ox, oy, oz + sz);
        var (lx1, ly1) = IsoProject(ox, oy + sy, oz + sz);
        var (lx2, ly2) = IsoProject(ox + sx, oy + sy, oz + sz);
        var (lx3, ly3) = IsoProject(ox + sx, oy, oz + sz);

        float[] v = _boxVertsBuffer;
        int o = 0;
        v[o++] = tx0 * s + centerX; v[o++] = ty0 * s + centerY; v[o++] = topUMin; v[o++] = topVMin; v[o++] = 2f;
        v[o++] = tx1 * s + centerX; v[o++] = ty1 * s + centerY; v[o++] = topUMax; v[o++] = topVMin; v[o++] = 2f;
        v[o++] = tx2 * s + centerX; v[o++] = ty2 * s + centerY; v[o++] = topUMax; v[o++] = topVMax; v[o++] = 2f;
        v[o++] = tx0 * s + centerX; v[o++] = ty0 * s + centerY; v[o++] = topUMin; v[o++] = topVMin; v[o++] = 2f;
        v[o++] = tx2 * s + centerX; v[o++] = ty2 * s + centerY; v[o++] = topUMax; v[o++] = topVMax; v[o++] = 2f;
        v[o++] = tx3 * s + centerX; v[o++] = ty3 * s + centerY; v[o++] = topUMin; v[o++] = topVMax; v[o++] = 2f;

        v[o++] = rx0 * s + centerX; v[o++] = ry0 * s + centerY; v[o++] = sideUMin; v[o++] = sideVMax; v[o++] = 1f;
        v[o++] = rx1 * s + centerX; v[o++] = ry1 * s + centerY; v[o++] = sideUMin; v[o++] = sideVMin; v[o++] = 1f;
        v[o++] = rx2 * s + centerX; v[o++] = ry2 * s + centerY; v[o++] = sideUMax; v[o++] = sideVMin; v[o++] = 1f;
        v[o++] = rx0 * s + centerX; v[o++] = ry0 * s + centerY; v[o++] = sideUMin; v[o++] = sideVMax; v[o++] = 1f;
        v[o++] = rx2 * s + centerX; v[o++] = ry2 * s + centerY; v[o++] = sideUMax; v[o++] = sideVMin; v[o++] = 1f;
        v[o++] = rx3 * s + centerX; v[o++] = ry3 * s + centerY; v[o++] = sideUMax; v[o++] = sideVMax; v[o++] = 1f;

        v[o++] = lx0 * s + centerX; v[o++] = ly0 * s + centerY; v[o++] = sideUMin; v[o++] = sideVMax; v[o++] = 0f;
        v[o++] = lx1 * s + centerX; v[o++] = ly1 * s + centerY; v[o++] = sideUMin; v[o++] = sideVMin; v[o++] = 0f;
        v[o++] = lx2 * s + centerX; v[o++] = ly2 * s + centerY; v[o++] = sideUMax; v[o++] = sideVMin; v[o++] = 0f;
        v[o++] = lx0 * s + centerX; v[o++] = ly0 * s + centerY; v[o++] = sideUMin; v[o++] = sideVMax; v[o++] = 0f;
        v[o++] = lx2 * s + centerX; v[o++] = ly2 * s + centerY; v[o++] = sideUMax; v[o++] = sideVMin; v[o++] = 0f;
        v[o++] = lx3 * s + centerX; v[o++] = ly3 * s + centerY; v[o++] = sideUMax; v[o++] = sideVMax; v[o++] = 0f;

        fixed (float* ptr = v)
        {
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(o * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
        }

        _gl.DrawArrays(PrimitiveType.Triangles, 0, 18);
    }

    private unsafe void RenderIsometricBlock(float centerX, float centerY, float slotSize, BlockId blockId)
    {
        var data = BlockRegistry.Get(blockId);

        _gl.Disable(EnableCap.CullFace);

        _gl.UseProgram(_blockProgram);
        _gl.BindVertexArray(_blockVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _blockVbo);

        // Кристалл текстурируется автономной текстурой (не тайлом атласа):
        // полный UV-прямоугольник 0..1 поверх её биндинга на unit 0.
        bool modelTex = blockId == BlockId.Crystal && _crystalTexture != 0;
        if (modelTex)
        {
            _gl.ActiveTexture(TextureUnit.Texture0);
            _gl.BindTexture(TextureTarget.Texture2D, _crystalTexture);
        }
        else
        {
            _atlas?.Bind(TextureUnit.Texture0);
        }

        int atlasCols = _atlas!.Columns;
        int atlasRows = _atlas!.Rows;

        int topTex = data.TopTex;
        int sideTex = data.SideTex;

        float topUMin = 0f, topUMax = 1f, topVMin = 0f, topVMax = 1f;
        float sideUMin = 0f, sideUMax = 1f, sideVMin = 0f, sideVMax = 1f;
        if (!modelTex)
        {
            topUMin = (float)(topTex % atlasCols) / atlasCols;
            topUMax = (float)(topTex % atlasCols + 1) / atlasCols;
            topVMin = (float)(topTex / atlasCols) / atlasRows;
            topVMax = (float)(topTex / atlasCols + 1) / atlasRows;

            sideUMin = (float)(sideTex % atlasCols) / atlasCols;
            sideUMax = (float)(sideTex % atlasCols + 1) / atlasCols;
            sideVMin = (float)(sideTex / atlasCols) / atlasRows;
            sideVMax = (float)(sideTex / atlasCols + 1) / atlasRows;
        }

        float s = slotSize * 0.45f;

        switch (blockId)
        {
            case BlockId.Stair:
                DrawBoxFaces(centerX, centerY, s,
                    0, 0, 0, 1, 0.5f, 1,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                DrawBoxFaces(centerX, centerY, s,
                    0, 0.5f, 0.5f, 1, 0.5f, 0.5f,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.HorizontalPlate:
                DrawBoxFaces(centerX, centerY, s,
                    0, 0, 0, 1, 0.5f, 1,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.VerticalPlate:
                DrawBoxFaces(centerX, centerY, s,
                    0, 0, 0, 0.5f, 1, 1,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.Wire:
                DrawBoxFaces(centerX, centerY, s,
                    0.375f, 0, 0.375f, 0.25f, 0.125f, 0.25f,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.Sapling:
                DrawBoxFaces(centerX, centerY, s,
                    0.4f, 0, 0.4f, 0.2f, 0.6f, 0.2f,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            default:
                if (data.ScaleWidthOnly && data.Size < 1.0f)
                {
                    float halfW = data.Size * 0.5f;
                    float ox = 0.5f - halfW;
                    float oz = 0.5f - halfW;
                    float height = BlockClassifier.IsTrunk(blockId) ? 1f : data.Size;
                    DrawBoxFaces(centerX, centerY, s,
                        ox, 0, oz, data.Size, height, data.Size,
                        topUMin, topUMax, topVMin, topVMax,
                        sideUMin, sideUMax, sideVMin, sideVMax);
                }
                else if (data.Size < 1.0f)
                {
                    DrawBoxFaces(centerX, centerY, s,
                        0, 0, 0, data.Size, data.Size, data.Size,
                        topUMin, topUMax, topVMin, topVMax,
                        sideUMin, sideUMax, sideVMin, sideVMax);
                }
                else
                {
                    DrawBoxFaces(centerX, centerY, s,
                        0, 0, 0, 1, 1, 1,
                        topUMin, topUMax, topVMin, topVMax,
                        sideUMin, sideUMax, sideVMin, sideVMax);
                }
                break;
        }

        _gl.BindVertexArray(0);
        _gl.Enable(EnableCap.CullFace);

        if (modelTex)
        {
            // Возвращаем атлас на unit 0 для последующей HUD-отрисовки.
            _atlas?.Bind(TextureUnit.Texture0);
        }
    }

    private unsafe void RenderInventoryBlock(float centerX, float centerY, float slotSize, BlockId blockId, float alpha = 1f)
    {
        var data = BlockRegistry.Get(blockId);

        _gl.Disable(EnableCap.CullFace);

        _gl.UseProgram(_blockProgram);
        _gl.BindVertexArray(_blockVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _blockVbo);

        _gl.Uniform1(_blockAlphaLoc, alpha);

        // Кристалл текстурируется автономной текстурой (не тайлом атласа).
        bool modelTex = blockId == BlockId.Crystal && _crystalTexture != 0;
        if (modelTex)
        {
            _gl.ActiveTexture(TextureUnit.Texture0);
            _gl.BindTexture(TextureTarget.Texture2D, _crystalTexture);
        }
        else
        {
            _atlas?.Bind(TextureUnit.Texture0);
        }

        int atlasCols = _atlas!.Columns;
        int atlasRows = _atlas!.Rows;

        int topTex = data.TopTex;
        int sideTex = data.SideTex;

        float topUMin = 0f, topUMax = 1f, topVMin = 0f, topVMax = 1f;
        float sideUMin = 0f, sideUMax = 1f, sideVMin = 0f, sideVMax = 1f;
        if (!modelTex)
        {
            topUMin = (float)(topTex % atlasCols) / atlasCols;
            topUMax = (float)(topTex % atlasCols + 1) / atlasCols;
            topVMin = (float)(topTex / atlasCols) / atlasRows;
            topVMax = (float)(topTex / atlasCols + 1) / atlasRows;

            sideUMin = (float)(sideTex % atlasCols) / atlasCols;
            sideUMax = (float)(sideTex % atlasCols + 1) / atlasCols;
            sideVMin = (float)(sideTex / atlasCols) / atlasRows;
            sideVMax = (float)(sideTex / atlasCols + 1) / atlasRows;
        }

        float s = slotSize * 0.45f;

        switch (blockId)
        {
            case BlockId.Stair:
                DrawBoxFaces(centerX, centerY, s,
                    0, 0, 0, 1, 0.5f, 1,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                DrawBoxFaces(centerX, centerY, s,
                    0, 0.5f, 0.5f, 1, 0.5f, 0.5f,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.HorizontalPlate:
                DrawBoxFaces(centerX, centerY, s,
                    0, 0, 0, 1, 0.5f, 1,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.VerticalPlate:
                DrawBoxFaces(centerX, centerY, s,
                    0, 0, 0, 0.5f, 1, 1,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.Wire:
                DrawBoxFaces(centerX, centerY, s,
                    0.375f, 0, 0.375f, 0.25f, 0.125f, 0.25f,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            case BlockId.Sapling:
                DrawBoxFaces(centerX, centerY, s,
                    0.4f, 0, 0.4f, 0.2f, 0.6f, 0.2f,
                    topUMin, topUMax, topVMin, topVMax,
                    sideUMin, sideUMax, sideVMin, sideVMax);
                break;

            default:
                if (data.ScaleWidthOnly && data.Size < 1.0f)
                {
                    float halfW = data.Size * 0.5f;
                    float ox = 0.5f - halfW;
                    float oz = 0.5f - halfW;
                    float height = BlockClassifier.IsTrunk(blockId) ? 1f : data.Size;
                    DrawBoxFaces(centerX, centerY, s,
                        ox, 0, oz, data.Size, height, data.Size,
                        topUMin, topUMax, topVMin, topVMax,
                        sideUMin, sideUMax, sideVMin, sideVMax);
                }
                else if (data.Size < 1.0f)
                {
                    DrawBoxFaces(centerX, centerY, s,
                        0, 0, 0, data.Size, data.Size, data.Size,
                        topUMin, topUMax, topVMin, topVMax,
                        sideUMin, sideUMax, sideVMin, sideVMax);
                }
                else
                {
                    DrawBoxFaces(centerX, centerY, s,
                        0, 0, 0, 1, 1, 1,
                        topUMin, topUMax, topVMin, topVMax,
                        sideUMin, sideUMax, sideVMin, sideVMax);
                }
                break;
        }

        _gl.BindVertexArray(0);
        _gl.Enable(EnableCap.CullFace);

        if (modelTex)
        {
            _atlas?.Bind(TextureUnit.Texture0);
        }

        _gl.Uniform1(_blockAlphaLoc, 1f);
        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);
    }
}
