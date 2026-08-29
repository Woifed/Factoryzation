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
}
