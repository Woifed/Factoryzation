using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;
using Silk.NET.Input;
using Factoryzation.Common.Math;
namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public sealed partial class MenuUI : IDisposable
{


    private void ApplySliderValue(int index, float value)
    {
        switch (index)
        {
            case 0: _preview.Frequency = value; break;
            case 1: _preview.Height = value; break;
            case 2: GenCaveScale = value; _preview.CavesEnabled = value > 0f; break;
            case 3: _preview.Persistence = value; break;
            case 4: _preview.Lacunarity = value; break;
            case 5: _preview.SeaLevel = (int)value; break;
            case 6: _preview.Octaves = (int)value; break;
        }
    }

    private unsafe void DrawModeButton(string text, float x, float y, float w, float h, bool selected, float time)
    {
        float r = selected ? 0.3f : 0.18f;
        float g = selected ? 0.5f : 0.18f;
        float b = selected ? 0.8f : 0.22f;
        float pulse = selected ? MathF.Sin(time * 3f) * 0.02f : 0f;

        _text.DrawQuad(x, y, w, h, r * 0.7f, g * 0.7f, b * 0.7f, 0.9f);
        _text.DrawQuad(x + 0.003f, y + 0.003f, w - 0.006f, h - 0.006f, r + pulse, g + pulse, b + pulse, 0.95f);

        float textScale = 0.010f;
        float textWidth = TextHelper.MeasureWidth(text, textScale);
        float textX = x + (w - textWidth) / 2f;
        float textY = y + h / 2f + _text.LineHeight(textScale) / 2f;
        _text.DrawText(text, textX, textY, textScale, 1f, 1f, 1f);
    }

    private unsafe void DrawToggle(float x, float y, float w, float h, bool value, float time)
    {
        float bgR = value ? 0.25f : 0.18f;
        float bgG = value ? 0.55f : 0.18f;
        float bgB = value ? 0.35f : 0.22f;
        _text.DrawQuad(x, y, w, h, bgR * 0.7f, bgG * 0.7f, bgB * 0.7f, 0.9f);
        _text.DrawQuad(x + 0.003f, y + 0.003f, w - 0.006f, h - 0.006f, bgR, bgG, bgB, 0.95f);

        string label = value ? "ON" : "OFF";
        float labelScale = 0.01f;
        float textWidth = TextHelper.MeasureWidth(label, labelScale);
        _text.DrawText(label, x + (w - textWidth) / 2f, y + h / 2f + _text.LineHeight(labelScale) / 2f, labelScale, 1f, 1f, 1f);
    }

    private unsafe void DrawSlider(float x, float y, float w, float h, float t)
    {
        t = MathHelper.Clamp(t, 0f, 1f);
        _text.DrawQuad(x, y, w, h, 0.18f, 0.18f, 0.22f, 1f);
        _text.DrawQuad(x, y, w * t, h, 0.3f, 0.5f, 0.8f, 1f);
        _text.DrawQuad(x + w * t - 0.008f, y - 0.01f, 0.016f, h + 0.02f, 0.9f, 0.9f, 0.9f, 1f);
    }

    private unsafe void DrawInputField(string text, float x, float y, float w, float h, bool focused)
    {
        float r = focused ? 0.3f : 0.2f;
        float g = focused ? 0.35f : 0.2f;
        float b = focused ? 0.45f : 0.25f;
        _text.DrawQuad(x, y, w, h, r, g, b, 0.95f);
        string caret = (focused && (int)(DateTime.Now.Ticks / 30000000) % 2 == 0) ? "_" : "";
        string display = text + caret;
        float textScale = 0.012f;
        float textY = y + h / 2f + _text.LineHeight(textScale) / 2f;
        _text.DrawText(display, x + 0.01f, textY, textScale, 0.95f, 0.95f, 0.95f);
    }

    private string FormatSliderValue(int index, float value)
    {
        return index switch
        {
            0 => $"{value:F3}",
            1 => $"{value:F0}",
            2 => value <= 0f ? "OFF" : $"{value:F1}",
            3 => $"{value:F2}",
            4 => $"{value:F2}",
            5 => $"{value:F0}",
            6 => $"{value:F0}",
            _ => $"{value:F2}"
        };
    }

    private unsafe void DrawTexturedQuad(float x, float y, float w, float h)
    {
        _gl.UseProgram(_previewProgram);
        _gl.BindVertexArray(_previewVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _previewVbo);

        _gl.Uniform1(_previewTextureLoc, 0);

        float[] v = [
            x, y, 0f, 0f,
            x + w, y, 1f, 0f,
            x + w, y + h, 1f, 1f,
            x, y, 0f, 0f,
            x + w, y + h, 1f, 1f,
            x, y + h, 0f, 1f,
        ];
        fixed (float* p = v)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(v.Length * sizeof(float)), p, BufferUsageARB.StreamDraw);
        _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 16, (void*)0);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, 16, (void*)8);
        _gl.EnableVertexAttribArray(1);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);
        _gl.UseProgram(_hudProgram);
    }

    private unsafe void DrawButton(string text, float x, float y, float w, float h, float r, float g, float b, float time)
    {
        float pulse = MathF.Sin(time * 3f) * 0.02f;
        _text.DrawQuad(x, y, w, h, r * 0.7f, g * 0.7f, b * 0.7f, 0.9f);
        _text.DrawQuad(x + 0.005f, y + 0.005f, w - 0.01f, h - 0.01f, r + pulse, g + pulse, b + pulse, 0.95f);

        float textScale = 0.012f;
        float textWidth = TextHelper.MeasureWidth(text, textScale);
        float textX = x + (w - textWidth) / 2f;
        float textY = y + h / 2f + _text.LineHeight(textScale) / 2f;
        _text.DrawText(text, textX, textY, textScale, 1f, 1f, 1f);
    }
}
