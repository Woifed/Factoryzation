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


    public unsafe void RenderChat(IReadOnlyList<ChatMessage> messages, bool open, string input, float currentTime, int cursorPos, string[] suggestions = null, int selectedIndex = 0)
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
            string before = input.Substring(0, cursorPos);
            string after = cursorPos < input.Length ? input.Substring(cursorPos) : "";
            string prefix = "> " + before;
            float prefixW = TextHelper.MeasureWidth(prefix, px);
            if (blink)
            {
                _text.DrawText(prefix + "_", x, baseY, px, 1f, 1f, 1f);
                if (after.Length > 0)
                    _text.DrawText(after, x + prefixW + TextHelper.MeasureWidth("_", px), baseY, px, 1f, 1f, 1f);
            }
            else
            {
                _text.DrawText(prefix, x, baseY, px, 1f, 1f, 1f);
                if (after.Length > 0)
                    _text.DrawText(" " + after, x + prefixW, baseY, px, 1f, 1f, 1f);
            }
        }

        if (sugCount > 0)
        {
            float rowH = lineH + lineGap;
            float caretX = x + TextHelper.MeasureWidth("> " + input.Substring(0, cursorPos), px);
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
}
