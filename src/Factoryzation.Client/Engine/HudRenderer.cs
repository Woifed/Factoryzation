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

internal sealed class HudRenderer : IDisposable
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
    private float[] _boxVertsBuffer = new float[18 * 5];

    private const int HotbarSize = 9;
    private const float OpenStorageTopY = 0.6f;

    public HudRenderer(GL gl)
    {
        _gl = gl;
    }

    public void Initialize(TextureAtlas? atlas)
    {
        _atlas = atlas;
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

        _atlas?.Bind(TextureUnit.Texture0);

        int atlasCols = _atlas!.Columns;
        int atlasRows = _atlas!.Rows;

        int topTex = data.TopTex;
        int sideTex = data.SideTex;

        float topUMin = (float)(topTex % atlasCols) / atlasCols;
        float topUMax = (float)(topTex % atlasCols + 1) / atlasCols;
        float topVMin = (float)(topTex / atlasCols) / atlasRows;
        float topVMax = (float)(topTex / atlasCols + 1) / atlasRows;

        float sideUMin = (float)(sideTex % atlasCols) / atlasCols;
        float sideUMax = (float)(sideTex % atlasCols + 1) / atlasCols;
        float sideVMin = (float)(sideTex / atlasCols) / atlasRows;
        float sideVMax = (float)(sideTex / atlasCols + 1) / atlasRows;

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
    }

    private unsafe void RenderInventoryBlock(float centerX, float centerY, float slotSize, BlockId blockId, float alpha = 1f)
    {
        var data = BlockRegistry.Get(blockId);

        _gl.Disable(EnableCap.CullFace);

        _gl.UseProgram(_blockProgram);
        _gl.BindVertexArray(_blockVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _blockVbo);

        _gl.Uniform1(_blockAlphaLoc, alpha);

        _atlas?.Bind(TextureUnit.Texture0);

        int atlasCols = _atlas!.Columns;
        int atlasRows = _atlas!.Rows;

        int topTex = data.TopTex;
        int sideTex = data.SideTex;

        float topUMin = (float)(topTex % atlasCols) / atlasCols;
        float topUMax = (float)(topTex % atlasCols + 1) / atlasCols;
        float topVMin = (float)(topTex / atlasCols) / atlasRows;
        float topVMax = (float)(topTex / atlasCols + 1) / atlasRows;

        float sideUMin = (float)(sideTex % atlasCols) / atlasCols;
        float sideUMax = (float)(sideTex % atlasCols + 1) / atlasCols;
        float sideVMin = (float)(sideTex / atlasCols) / atlasRows;
        float sideVMax = (float)(sideTex / atlasCols + 1) / atlasRows;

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

        _gl.Uniform1(_blockAlphaLoc, 1f);
        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);
    }

    public unsafe void RenderHotbar(BlockId[] hotbar, int selectedSlot, float miningProgress, float miningTime, int[]? counts = null, ItemId[]? hotbarItems = null, float mouseScreenX = -1f, float mouseScreenY = -1f, int screenW = 1, int screenH = 1)
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        float slotW = 0.08f;
        float slotH = slotW * 8f / 5f;
        float gap = 0.006f;
        float totalWidth = HotbarSize * slotW + (HotbarSize - 1) * gap;
        float startX = -totalWidth / 2f;
        float startY = -0.85f;

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        {
            const int vertsPerSlot = 6 * 6;
            float[] allBgVerts = new float[HotbarSize * vertsPerSlot];
            for (int i = 0; i < HotbarSize; i++)
            {
                float x = startX + i * (slotW + gap);
                float y = startY;

                float bgR = 0.2f, bgG = 0.2f, bgB = 0.2f, bgA = 0.7f;
                if (i == selectedSlot)
                {
                    bgR = 0.9f; bgG = 0.9f; bgB = 0.9f; bgA = 0.9f;
                }

                int o = i * vertsPerSlot;
                allBgVerts[o +  0] = x;         allBgVerts[o +  1] = y;         allBgVerts[o +  2] = bgR; allBgVerts[o +  3] = bgG; allBgVerts[o +  4] = bgB; allBgVerts[o +  5] = bgA;
                allBgVerts[o +  6] = x + slotW; allBgVerts[o +  7] = y;         allBgVerts[o +  8] = bgR; allBgVerts[o +  9] = bgG; allBgVerts[o + 10] = bgB; allBgVerts[o + 11] = bgA;
                allBgVerts[o + 12] = x + slotW; allBgVerts[o + 13] = y + slotH; allBgVerts[o + 14] = bgR; allBgVerts[o + 15] = bgG; allBgVerts[o + 16] = bgB; allBgVerts[o + 17] = bgA;
                allBgVerts[o + 18] = x;         allBgVerts[o + 19] = y;         allBgVerts[o + 20] = bgR; allBgVerts[o + 21] = bgG; allBgVerts[o + 22] = bgB; allBgVerts[o + 23] = bgA;
                allBgVerts[o + 24] = x + slotW; allBgVerts[o + 25] = y + slotH; allBgVerts[o + 26] = bgR; allBgVerts[o + 27] = bgG; allBgVerts[o + 28] = bgB; allBgVerts[o + 29] = bgA;
                allBgVerts[o + 30] = x;         allBgVerts[o + 31] = y + slotH; allBgVerts[o + 32] = bgR; allBgVerts[o + 33] = bgG; allBgVerts[o + 34] = bgB; allBgVerts[o + 35] = bgA;
            }

            fixed (float* ptr = allBgVerts)
            {
                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(allBgVerts.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
            }

            _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 24, (void*)0);
            _gl.EnableVertexAttribArray(0);
            _gl.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, 24, (void*)8);
            _gl.EnableVertexAttribArray(1);

            _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)(HotbarSize * 6));
        }

        for (int i = 0; i < HotbarSize; i++)
        {
            if (hotbar[i] != BlockId.Air)
            {
                float x = startX + i * (slotW + gap);
                float blockCenterX = x + slotW * 0.5f;
                float blockCenterY = startY + slotH * 0.5f;
                RenderIsometricBlock(blockCenterX, blockCenterY, slotW, hotbar[i]);
            }
        }

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        if (hotbarItems != null)
        {
            for (int i = 0; i < HotbarSize; i++)
            {
                if (hotbar[i] == BlockId.Air && hotbarItems[i] != ItemId.None)
                {
                    float x = startX + i * (slotW + gap);
                    var itemData = ItemRegistry.Get(hotbarItems[i]);
                    string name = itemData.Name;
                    float nameScale = 0.005f;
                    _text!.DrawText(name,
                        x + slotW * 0.5f - TextHelper.MeasureWidth(name, nameScale) / 2f,
                        startY + slotH * 0.5f - nameScale * 2f,
                        nameScale, 0.9f, 0.8f, 0.3f);
                }
            }
        }

        if (counts != null)
        {
            for (int i = 0; i < HotbarSize; i++)
            {
                bool hasBlock = hotbar[i] != BlockId.Air;
                bool hasItem = hotbarItems != null && hotbar[i] == BlockId.Air && hotbarItems[i] != ItemId.None;
                if ((hasBlock || hasItem) && counts[i] > 1)
                {
                    float x = startX + i * (slotW + gap);
                    float countScale = 0.006f;
                    string countText = counts[i].ToString();
                    float textWidth = countText.Length * countScale * 4f;
                    float textX = x + slotW - textWidth - 0.003f;
                    float textY = startY + slotH * 0.35f;
                    _text!.DrawText(countText, textX, textY, countScale, 1f, 1f, 1f);
                }
            }
        }

        if (mouseScreenX >= 0f && mouseScreenY >= 0f)
        {
            float cursorNX = (mouseScreenX / screenW) * 2f - 1f;
            float cursorNY = 1f - (mouseScreenY / screenH) * 2f;

            for (int i = 0; i < HotbarSize; i++)
            {
                float sx = startX + i * (slotW + gap);
                if (cursorNX >= sx && cursorNX <= sx + slotW && cursorNY >= startY && cursorNY <= startY + slotH)
                {
                    string? tooltipName = null;
                    if (hotbar[i] != BlockId.Air)
                        tooltipName = BlockRegistry.Get(hotbar[i]).Name;
                    else if (hotbarItems != null && hotbarItems[i] != ItemId.None)
                        tooltipName = ItemRegistry.Get(hotbarItems[i]).Name;

                    if (tooltipName != null)
                    {
                        float ttScale = 0.008f;
                        float ttW = TextHelper.MeasureWidth(tooltipName, ttScale) + 0.012f;
                        float ttH = ttScale * 2.5f;
                        float ttX = cursorNX - ttW / 2f;
                        float ttY = cursorNY + 0.025f;
                        if (ttX + ttW > 0.98f) ttX = 0.98f - ttW;
                        if (ttX < -0.98f) ttX = -0.98f;
                        _text!.DrawQuad(ttX, ttY, ttW, ttH, 0.08f, 0.08f, 0.12f, 0.92f);
                        _text.DrawText(tooltipName, ttX + 0.006f, ttY + ttScale * 0.4f, ttScale, 1f, 1f, 1f);
                    }
                    break;
                }
            }
        }

        if (miningTime > 0f && miningProgress > 0f)
        {
            float barWidth = 0.12f;
            float barHeight = 0.008f;
            float barX = -barWidth / 2f;
            float barY = startY + slotH + 0.02f;
            float fill = MathF.Min(miningProgress / miningTime, 1f);

            _gl.UseProgram(_hudProgram);
            _gl.BindVertexArray(_hudVao);
            _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

            float[] bgBar = [
                barX, barY, 0.1f, 0.1f, 0.1f, 0.8f,
                barX + barWidth, barY, 0.1f, 0.1f, 0.1f, 0.8f,
                barX + barWidth, barY + barHeight, 0.1f, 0.1f, 0.1f, 0.8f,
                barX, barY, 0.1f, 0.1f, 0.1f, 0.8f,
                barX + barWidth, barY + barHeight, 0.1f, 0.1f, 0.1f, 0.8f,
                barX, barY + barHeight, 0.1f, 0.1f, 0.1f, 0.8f
            ];

            fixed (float* ptr = bgBar)
            {
                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(bgBar.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
            }

            _gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            float[] fillBar = [
                barX, barY, 0.9f, 0.3f, 0.1f, 1f,
                barX + barWidth * fill, barY, 0.9f, 0.3f, 0.1f, 1f,
                barX + barWidth * fill, barY + barHeight, 0.9f, 0.3f, 0.1f, 1f,
                barX, barY, 0.9f, 0.3f, 0.1f, 1f,
                barX + barWidth * fill, barY + barHeight, 0.9f, 0.3f, 0.1f, 1f,
                barX, barY + barHeight, 0.9f, 0.3f, 0.1f, 1f
            ];

            fixed (float* ptr = fillBar)
            {
                _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(fillBar.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
            }

            _gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    public unsafe void RenderWaterOverlay(float alpha)
    {
        if (alpha <= 0f) return;

        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        _text!.DrawQuad(-1f, -1f, 2f, 2f, 0.15f, 0.35f, 0.60f, alpha);

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    public unsafe void RenderDeathVignette(float alpha)
    {
        if (alpha <= 0f) return;

        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        float thickness = 0.32f;
        _text!.DrawQuad(-1f, -1f, 2f, thickness, 0.45f, 0.0f, 0.0f, alpha);
        _text!.DrawQuad(-1f, 1f - thickness, 2f, thickness, 0.45f, 0.0f, 0.0f, alpha);
        _text!.DrawQuad(-1f, -1f, thickness, 2f, 0.45f, 0.0f, 0.0f, alpha);
        _text!.DrawQuad(1f - thickness, -1f, thickness, 2f, 0.45f, 0.0f, 0.0f, alpha);

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    public unsafe void RenderInventory(Storage playerStorage, Storage? openStorage, float time, int openScrollOffset, BlockId heldBlock, ItemId heldItem, int heldCount, float mouseScreenX, float mouseScreenY, int screenW, int screenH, Storage? dragStorage = null, Dictionary<int, int>? dragPreview = null)
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        _text!.DrawQuad(-1f, -1f, 2f, 2f, 0f, 0f, 0f, 0.65f);

        float slotW = 0.08f;
        float slotH = slotW * 8f / 5f;
        float gap = 0.006f;

        if (openStorage != null)
        {
            if (openStorage.Kind == StorageKind.Creative)
                RenderCreativePanel(openStorage, time, slotW, slotH, gap, openScrollOffset);
            else
                RenderStoragePanel(openStorage, slotW, slotH, gap, OpenStorageTopY, dragStorage, dragPreview, heldBlock, heldItem);
        }

        RenderPlayerPanel(playerStorage, slotW, slotH, gap, openStorage != null, dragStorage, dragPreview, heldBlock, heldItem);

        if (heldBlock != BlockId.Air || heldItem != ItemId.None)
        {
            float cursorNX = (mouseScreenX / screenW) * 2f - 1f;
            float cursorNY = 1f - (mouseScreenY / screenH) * 2f;

            if (heldItem != ItemId.None)
            {
                var itemData = ItemRegistry.Get(heldItem);
                string name = itemData.Name;
                float nameScale = 0.006f;
                _text.DrawText(name,
                    cursorNX - TextHelper.MeasureWidth(name, nameScale) / 2f,
                    cursorNY + 0.01f,
                    nameScale, 1f, 1f, 0.5f);
            }
            else if (heldBlock != BlockId.Air)
            {
                RenderInventoryBlock(cursorNX, cursorNY, 0.08f, heldBlock);
            }

            if (heldCount > 1)
            {
                string countText = heldCount.ToString();
                float countScale = 0.005f;
                float tw = countText.Length * countScale * 4f;
                _text.DrawText(countText, cursorNX + 0.02f - tw, cursorNY - 0.03f, countScale, 1f, 1f, 1f);
            }
        }

        {
            float cursorNX = (mouseScreenX / screenW) * 2f - 1f;
            float cursorNY = 1f - (mouseScreenY / screenH) * 2f;

            float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
            float gridX = -gridWidth / 2f;

            string? tooltipName = null;

            if (openStorage != null)
            {
                if (openStorage.Kind == StorageKind.Creative)
                {
                    float startY = OpenStorageTopY + openScrollOffset * (slotH + gap);
                    for (int i = 0; i < openStorage.Size; i++)
                    {
                        if (!openStorage.HasContent(i)) continue;
                        int col = i % Inventory.GridCols;
                        int row = i / Inventory.GridCols;
                        float x = gridX + col * (slotW + gap);
                        float y = startY - row * (slotH + gap);
                        if (y < -1.1f || y > 0.9f) continue;
                        if (cursorNX >= x && cursorNX <= x + slotW && cursorNY >= y && cursorNY <= y + slotH)
                        {
                            if (openStorage.IsItem(i))
                                tooltipName = ItemRegistry.Get(openStorage.GetItem(i)).Name;
                            else
                                tooltipName = BlockRegistry.Get(openStorage.GetBlock(i)).Name;
                            break;
                        }
                    }
                }
                else
                {
                    float startY = OpenStorageTopY;
                    for (int row = 0; row < openStorage.Rows; row++)
                    {
                        for (int col = 0; col < Inventory.GridCols; col++)
                        {
                            int slot = (openStorage.Rows - 1 - row) * Inventory.GridCols + col;
                            float x = gridX + col * (slotW + gap);
                            float y = startY - row * (slotH + gap);
                            if (cursorNX >= x && cursorNX <= x + slotW && cursorNY >= y && cursorNY <= y + slotH)
                            {
                                if (openStorage.HasBlock(slot))
                                    tooltipName = BlockRegistry.Get(openStorage.GetBlock(slot)).Name;
                                else if (openStorage.HasItem(slot))
                                    tooltipName = ItemRegistry.Get(openStorage.GetItem(slot)).Name;
                                break;
                            }
                        }
                        if (tooltipName != null) break;
                    }
                }
            }

            if (tooltipName == null)
            {
                float gridY = -0.448f;
                for (int row = 0; row < Inventory.GridRows; row++)
                {
                    for (int col = 0; col < Inventory.GridCols; col++)
                    {
                        int slot = (Inventory.GridRows - 1 - row) * Inventory.GridCols + col;
                        float x = gridX + col * (slotW + gap);
                        float y = gridY - row * (slotH + gap);
                        if (cursorNX >= x && cursorNX <= x + slotW && cursorNY >= y && cursorNY <= y + slotH)
                        {
                            if (playerStorage.HasBlock(slot))
                                tooltipName = BlockRegistry.Get(playerStorage.GetBlock(slot)).Name;
                            else if (playerStorage.HasItem(slot))
                                tooltipName = ItemRegistry.Get(playerStorage.GetItem(slot)).Name;
                            break;
                        }
                    }
                    if (tooltipName != null) break;
                }
            }

            if (tooltipName != null)
            {
                float ttScale = 0.008f;
                float ttW = TextHelper.MeasureWidth(tooltipName, ttScale) + 0.012f;
                float ttH = ttScale * 2.5f;
                float ttX = cursorNX - ttW / 2f;
                float ttY = cursorNY + 0.025f;
                if (ttX + ttW > 0.98f) ttX = 0.98f - ttW;
                if (ttX < -0.98f) ttX = -0.98f;
                _text!.DrawQuad(ttX, ttY, ttW, ttH, 0.08f, 0.08f, 0.12f, 0.92f);
                _text.DrawText(tooltipName, ttX + 0.006f, ttY + ttScale * 0.4f, ttScale, 1f, 1f, 1f);
            }
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    private unsafe void RenderPlayerPanel(Storage storage, float slotW, float slotH, float gap, bool drawBackground, Storage? dragStorage = null, Dictionary<int, int>? dragPreview = null, BlockId dragBlock = BlockId.Air, ItemId dragItem = ItemId.None)
    {
        float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
        float gridX = -gridWidth / 2f;
        float gridY = -0.448f;

        if (drawBackground)
        {
            float pad = 0.01f;
            float bgLeft = gridX - pad;
            float bgTop = gridY + slotH + pad;
            float bgRight = gridX + gridWidth + pad;
            float bgBottom = gridY - (Inventory.GridRows - 1) * (slotH + gap) - pad;
            _text!.DrawQuad(bgLeft, bgBottom, bgRight - bgLeft, bgTop - bgBottom,
                0.15f, 0.15f, 0.2f, 0.85f);
        }

        for (int row = 0; row < Inventory.GridRows; row++)
        {
            for (int col = 0; col < Inventory.GridCols; col++)
            {
                int slot = (Inventory.GridRows - 1 - row) * Inventory.GridCols + col;
                float x = gridX + col * (slotW + gap);
                float y = gridY - row * (slotH + gap);

                float bgR = 0.22f, bgG = 0.22f, bgB = 0.28f;
                if (slot < Inventory.HotbarSize)
                {
                    bgR = 0.18f; bgG = 0.25f; bgB = 0.35f;
                }

                _text!.DrawQuad(x, y, slotW, slotH, bgR, bgG, bgB, 0.9f);
                _text!.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f,
                    bgR + 0.06f, bgG + 0.06f, bgB + 0.06f, 0.85f);

                if (storage.HasBlock(slot))
                {
                    float blockCX = x + slotW * 0.5f;
                    float blockCY = y + slotH * 0.5f;
                    RenderInventoryBlock(blockCX, blockCY, slotW, storage.GetBlock(slot));

                    int count = storage.GetCount(slot);
                    if (count > 1)
                    {
                        string countText = count.ToString();
                        float countScale = 0.006f;
                        float tw = countText.Length * countScale * 4f;
                        _text.DrawText(countText, x + slotW - tw - 0.003f, y + slotH * 0.35f, countScale, 1f, 1f, 1f);
                    }
                }
                else if (storage.HasItem(slot))
                {
                    var itemData = ItemRegistry.Get(storage.GetItem(slot));
                    string name = itemData.Name;
                    float nameScale = 0.005f;
                    _text.DrawText(name,
                        x + slotW * 0.5f - TextHelper.MeasureWidth(name, nameScale) / 2f,
                        y + slotH * 0.5f - nameScale * 2f,
                        nameScale, 0.9f, 0.8f, 0.3f);

                    int count = storage.GetCount(slot);
                    if (count > 1)
                    {
                        string countText = count.ToString();
                        float countScale = 0.006f;
                        float tw = countText.Length * countScale * 4f;
                        _text.DrawText(countText, x + slotW - tw - 0.003f, y + slotH * 0.35f, countScale, 1f, 1f, 1f);
                    }
                }

                if (dragStorage == storage && dragPreview != null && dragPreview.TryGetValue(slot, out int ghostCount))
                {
                    RenderDragGhost(storage, slot, x, y, slotW, slotH, dragBlock, dragItem, ghostCount);
                }
            }
        }
    }

    private unsafe void RenderStoragePanel(Storage storage, float slotW, float slotH, float gap, float startY, Storage? dragStorage = null, Dictionary<int, int>? dragPreview = null, BlockId dragBlock = BlockId.Air, ItemId dragItem = ItemId.None)
    {
        float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
        float gridX = -gridWidth / 2f;

        float pad = 0.02f;
        float bgLeft = gridX - pad;
        float bgRight = gridX + gridWidth + pad;
        float bgTop = startY + slotH + pad;
        float bgBottom = startY - (storage.Rows - 1) * (slotH + gap) - pad;
        _text!.DrawQuad(bgLeft, bgBottom, bgRight - bgLeft, bgTop - bgBottom,
            0.15f, 0.15f, 0.2f, 0.85f);

        for (int row = 0; row < storage.Rows; row++)
        {
            for (int col = 0; col < Inventory.GridCols; col++)
            {
                int slot = (storage.Rows - 1 - row) * Inventory.GridCols + col;
                float x = gridX + col * (slotW + gap);
                float y = startY - row * (slotH + gap);

                float bgR = 0.22f, bgG = 0.22f, bgB = 0.28f;
                if (storage.Kind == StorageKind.Chest)
                {
                    bgR = 0.3f; bgG = 0.22f; bgB = 0.15f;
                }

                _text!.DrawQuad(x, y, slotW, slotH, bgR, bgG, bgB, 0.9f);
                _text!.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f,
                    bgR + 0.06f, bgG + 0.06f, bgB + 0.06f, 0.85f);

                if (storage.HasBlock(slot))
                {
                    float blockCX = x + slotW * 0.5f;
                    float blockCY = y + slotH * 0.5f;
                    RenderInventoryBlock(blockCX, blockCY, slotW, storage.GetBlock(slot));
                }
                else if (storage.HasItem(slot))
                {
                    var itemData = ItemRegistry.Get(storage.GetItem(slot));
                    string name = itemData.Name;
                    float nameScale = 0.005f;
                    _text.DrawText(name,
                        x + slotW * 0.5f - TextHelper.MeasureWidth(name, nameScale) / 2f,
                        y + slotH * 0.5f - nameScale * 2f,
                        nameScale, 0.9f, 0.8f, 0.3f);
                }

                int count = storage.GetCount(slot);
                if (count > 1)
                {
                    string countText = count.ToString();
                    float countScale = 0.006f;
                    float tw = countText.Length * countScale * 4f;
                    _text.DrawText(countText, x + slotW - tw - 0.003f, y + slotH * 0.35f, countScale, 1f, 1f, 1f);
                }

                if (dragStorage == storage && dragPreview != null && dragPreview.TryGetValue(slot, out int ghostCount))
                {
                    RenderDragGhost(storage, slot, x, y, slotW, slotH, dragBlock, dragItem, ghostCount);
                }
            }
        }
    }

    private unsafe void RenderCreativePanel(Storage storage, float time, float slotW, float slotH, float gap, int scrollOffset)
    {
        float gridWidth = Inventory.GridCols * slotW + (Inventory.GridCols - 1) * gap;
        float gridX = -gridWidth / 2f;
        float startY = OpenStorageTopY + scrollOffset * (slotH + gap);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        float playerGridY = -0.448f;

        float pad = 0.02f;
        float bgLeft = gridX - pad;
        float bgRight = gridX + gridWidth + pad;
        float bgTop = startY + slotH + pad;
        float bgBottom = playerGridY - (Inventory.GridRows - 1) * (slotH + gap) - pad;
        _text!.DrawQuad(bgLeft, bgBottom, bgRight - bgLeft, bgTop - bgBottom,
            0.15f, 0.15f, 0.2f, 0.85f);

        for (int i = 0; i < storage.Size; i++)
        {
            if (!storage.HasContent(i)) continue;

            int col = i % Inventory.GridCols;
            int row = i / Inventory.GridCols;

            float x = gridX + col * (slotW + gap);
            float y = startY - row * (slotH + gap);

            if (y < -1.1f || y > 0.9f) continue;

            float bgR = 0.22f, bgG = 0.22f, bgB = 0.28f;
            if (storage.IsItem(i))
            {
                bgR = 0.28f; bgG = 0.22f; bgB = 0.18f;
            }
            _text!.DrawQuad(x, y, slotW, slotH, bgR, bgG, bgB, 0.9f);
            _text!.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f,
                bgR + 0.06f, bgG + 0.06f, bgB + 0.06f, 0.85f);

            float blockCX = x + slotW * 0.5f;
            float blockCY = y + slotH * 0.5f;

            if (storage.IsItem(i))
            {
                var itemData = ItemRegistry.Get(storage.GetItem(i));
                string name = itemData.Name;
                float nameScale = 0.005f;
                _text.DrawText(name,
                    blockCX - TextHelper.MeasureWidth(name, nameScale) / 2f,
                    blockCY - nameScale * 2f,
                    nameScale, 0.9f, 0.8f, 0.3f);
            }
            else
            {
                RenderInventoryBlock(blockCX, blockCY, slotW, storage.GetBlock(i));
            }
        }
    }

    private unsafe void RenderDragGhost(Storage storage, int slot, float x, float y, float slotW, float slotH, BlockId block, ItemId item, int ghostCount)
    {
        if (ghostCount <= 0)
        {
            _text!.DrawQuad(x, y, slotW, slotH, 0.95f, 0.3f, 0.3f, 0.28f);
            return;
        }

        _text!.DrawQuad(x + 0.003f, y + 0.003f, slotW - 0.006f, slotH - 0.006f, 0.28f, 0.28f, 0.34f, 0.9f);

        _text.DrawQuad(x, y, slotW, slotH, 0.35f, 0.95f, 0.45f, 0.22f);

        float cx = x + slotW * 0.5f;
        float cy = y + slotH * 0.5f;

        if (item != ItemId.None)
        {
            var itemData = ItemRegistry.Get(item);
            string name = itemData.Name;
            float nameScale = 0.005f;
            _text.DrawText(name,
                cx - TextHelper.MeasureWidth(name, nameScale) / 2f,
                cy - nameScale * 2f,
                nameScale, 0.8f, 0.95f, 0.7f);
        }
        else
        {
            RenderInventoryBlock(cx, cy, slotW, block, 0.5f);
        }

        int existing = storage.HasContent(slot)
            && storage.GetBlock(slot) == block
            && storage.GetItem(slot) == item
            ? storage.GetCount(slot) : 0;
        int total = existing + ghostCount;

        if (total > 0)
        {
            string countText = total.ToString();
            float countScale = 0.006f;
            float tw = countText.Length * countScale * 4f;
            _text.DrawText(countText, x + slotW - tw - 0.003f, y + slotH * 0.35f, countScale, 0.5f, 1f, 0.6f);
        }
    }

    public unsafe void RenderChat(IReadOnlyList<ChatMessage> messages, bool open, string input, float currentTime, string[] suggestions = null, int selectedIndex = 0)
    {
        if (!open && (messages == null || messages.Count == 0))
            return;

        if (!open)
        {
            float last = messages[messages.Count - 1].Time;
            if (currentTime - last >= 10f)
                return;
        }

        suggestions ??= Array.Empty<string>();
        int sugCount = suggestions.Length;

        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        float px = 0.006f;
        float lineH = 6f * px;
        float lineGap = 2.5f * px;
        float x = -0.97f;
        float baseY = -0.66f;

        const int maxLines = 12;
        int count = System.Math.Min(messages.Count, maxLines);
        var visible = new List<(string Text, Vector3 Color)>();
        for (int i = messages.Count - count; i < messages.Count; i++)
            visible.Add((messages[i].Text, messages[i].Color));

        int totalLines = visible.Count + sugCount + (open ? 1 : 0);
        if (totalLines == 0)
        {
            _gl.BindVertexArray(0);
            _gl.Disable(EnableCap.Blend);
            _gl.Enable(EnableCap.DepthTest);
            return;
        }

        float panelX = -0.98f;
        float panelW = 1.62f;
        float inputGap = (lineH + lineGap);
        float panelH = totalLines * (lineH + lineGap) + 0.02f + inputGap;
        float panelBottom = baseY - lineH - 0.01f;
        _text!.DrawQuad(panelX, panelBottom, panelW, panelH, 0f, 0f, 0f, 0.5f);

        for (int k = 0; k < visible.Count; k++)
        {
            var entry = visible[visible.Count - 1 - k];
            float y = baseY + (sugCount + 1 + k) * (lineH + lineGap);
            _text.DrawText(entry.Text, x, y, px, entry.Color.X, entry.Color.Y, entry.Color.Z);
        }

        if (open)
        {
            bool blink = (int)(currentTime * 2f) % 2 == 0;
            string caret = blink ? "_" : " ";
            _text.DrawText("> " + input + caret, x, baseY, px, 1f, 1f, 1f);
        }

        if (sugCount > 0)
        {
            float rowH = lineH + lineGap;
            float caretX = x + TextHelper.MeasureWidth("> " + input, px);
            float maxLabelW = 0f;
            string[] disp = new string[sugCount];
            for (int s = 0; s < sugCount; s++)
            {
                string name = suggestions[s];
                if (name.StartsWith("/")) name = name.Substring(1);
                disp[s] = name;
                maxLabelW = System.Math.Max(maxLabelW, TextHelper.MeasureWidth(name, px));
            }
            float sugW = System.Math.Min(maxLabelW + 0.02f, 0.6f);
            float sugX = System.Math.Min(caretX, 0.64f - sugW);
            if (sugX < -0.97f) sugX = -0.97f;

            float bottomAnchor = baseY + inputGap + lineH * 0.5f;
            float[] anchorY = new float[sugCount];
            for (int s = 0; s < sugCount; s++)
                anchorY[s] = bottomAnchor + (sugCount - 1 - s) * rowH;

            float padY = 0.006f;
            float boxTop = anchorY[0] + padY;
            float boxBottom = anchorY[sugCount - 1] - lineH - padY;
            float sugH = boxTop - boxBottom;

            _text!.DrawQuad(sugX, boxBottom, sugW, sugH, 0.05f, 0.1f, 0.18f, 0.85f);
            for (int s = 0; s < sugCount; s++)
            {
                bool selected = s == selectedIndex;
                Vector3 col = selected ? new Vector3(1f, 1f, 0.6f) : new Vector3(0.7f, 0.85f, 1f);
                _text.DrawText(disp[s], sugX + 0.01f, anchorY[s], px, col.X, col.Y, col.Z);
            }
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    public unsafe void RenderFps(int fps, Vector3 playerPos, int chunkCount, float dayTime, float speed)
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        float px = 0.010f;
        float lineH = 7 * px;
        float lineGap = 3 * px;
        float padX = 4 * px;
        float padY = 1 * px;

        int hours = (int)dayTime;
        int minutes = (int)((dayTime - hours) * 60f);
        string timeText = $"TIME {hours:D2}:{minutes:D2}";
        string fpsText = $"FPS {fps}";
        string posText = $"XYZ {playerPos.X:F1}  {playerPos.Y:F1}  {playerPos.Z:F1}";
        string chunkText = $"Chunks {chunkCount}";
        string speedText = $"Speed {speed:F1}";
        string[] lines = [fpsText, posText, speedText, chunkText, timeText];

        float maxW = 0f;
        foreach (var l in lines)
        {
            float w = TextHelper.MeasureWidth(l, px);
            if (w > maxW) maxW = w;
        }

        float panelW = maxW + padX * 2;
        float panelH = lines.Length * lineH + (lines.Length - 1) * lineGap + padY * 2;
        float panelX = -1f;
        float panelY = 1f - panelH;

        _text!.DrawQuad(panelX, panelY, panelW, panelH, 0f, 0f, 0f, 0.55f);

        float textX = panelX + padX;
        float textY = panelY + panelH - padY - lineH;

        for (int line = 0; line < lines.Length; line++)
        {
            float x = textX;
            float y = textY - line * (lineH + lineGap);

            if (line == 0)
            {
                _text.DrawText("FPS", x, y, px, 0.3f, 1f, 0.3f);
                float labelW = TextHelper.MeasureWidth("FPS", px);
                _text.DrawText(fpsText.Substring(3), x + labelW, y, px, 1f, 1f, 1f);
            }
            else if (line == 4)
            {
                _text.DrawText("TIME", x, y, px, 1f, 0.9f, 0.3f);
                float labelW = TextHelper.MeasureWidth("TIME", px);
                _text.DrawText(timeText.Substring(4), x + labelW, y, px, 1f, 1f, 1f);
            }
            else if (line == 2)
            {
                _text.DrawText("Speed", x, y, px, 1f, 0.6f, 0.2f);
                float labelW = TextHelper.MeasureWidth("Speed", px);
                _text.DrawText($": {speed:F1}", x + labelW, y, px, 1f, 1f, 1f);
            }
            else
            {
                _text.DrawText(lines[line], x, y, px, 1f, 1f, 1f);
            }
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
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
