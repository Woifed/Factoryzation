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


    /// <summary>Обновить список сохранённых миров с диска.</summary>
    public void RefreshSavedWorlds()
    {
        try
        {
            SavedWorldNames = WorldSaveManager.GetSaveNames();
            Array.Sort(SavedWorldNames, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            SavedWorldNames = Array.Empty<string>();
        }
        _worldListScroll = 0;
    }

    private const int WorldListMaxVisible = 12;
    private int GetWorldListVisibleCount()
        => System.Math.Min(WorldListMaxVisible, SavedWorldNames.Length - _worldListScroll);

    private unsafe void RenderWorldSelect(float time)
    {
        string header = "SELECT WORLD";
        float headerScale = 0.022f;
        _text.DrawText(header, -TextHelper.MeasureWidth(header, headerScale) / 2f, 0.65f + _text.LineHeight(headerScale) / 2f, headerScale, 0.9f, 0.9f, 0.9f);

        // Панель списка
        float listX = -0.35f, listW = 0.70f, rowH = 0.075f;
        float panelTop = 0.52f, panelBottom = -0.52f;
        _text.DrawQuad(listX - 0.03f, panelBottom, listW + 0.06f, panelTop - panelBottom, 0.15f, 0.15f, 0.2f, 0.8f);

        int visible = GetWorldListVisibleCount();
        if (SavedWorldNames.Length == 0)
        {
            string empty = "NO SAVED WORLDS - CREATE ONE!";
            float es = 0.010f;
            _text.DrawText(empty, -TextHelper.MeasureWidth(empty, es) / 2f, 0.05f, es, 0.5f, 0.5f, 0.6f);
        }
        else
        {
            for (int i = 0; i < visible; i++)
            {
                int idx = _worldListScroll + i;
                if (idx >= SavedWorldNames.Length) break;
                string name = SavedWorldNames[idx];
                float rowY = 0.45f - rowH * (i + 1);

                // Подложка строки
                float pulse = MathF.Sin(time * 3f + i) * 0.01f;
                _text.DrawQuad(listX, rowY, listW, rowH - 0.008f, 0.20f * 0.7f, 0.35f * 0.7f, 0.55f * 0.7f, 0.9f);
                _text.DrawQuad(listX + 0.003f, rowY + 0.003f, listW - 0.006f, rowH - 0.014f, 0.20f + pulse, 0.35f + pulse, 0.55f + pulse, 0.95f);

                float nameScale = 0.011f;
                float textY = rowY + (rowH - 0.008f) / 2f + _text.LineHeight(nameScale) / 2f;
                // Обрезаем слишком длинные имена
                string display = name;
                float maxW = listW - 0.03f;
                while (display.Length > 1 && TextHelper.MeasureWidth(display, nameScale) > maxW)
                    display = display.Substring(0, display.Length - 1);
                if (display.Length < name.Length)
                    display = display.Substring(0, System.Math.Max(1, display.Length - 2)) + "..";
                _text.DrawText(display, listX + 0.015f, textY, nameScale, 0.95f, 0.95f, 0.95f);
            }

            // Индикатор скролла
            if (SavedWorldNames.Length > WorldListMaxVisible)
            {
                string scrollHint = $"{_worldListScroll + 1}-{System.Math.Min(_worldListScroll + WorldListMaxVisible, SavedWorldNames.Length)} / {SavedWorldNames.Length}";
                float shScale = 0.008f;
                _text.DrawText(scrollHint, -TextHelper.MeasureWidth(scrollHint, shScale) / 2f, -0.48f, shScale, 0.5f, 0.5f, 0.6f);
            }
        }

        DrawButton("BACK", -0.35f, -0.7f, 0.25f, 0.07f, 0.4f, 0.4f, 0.5f, time);
        DrawButton("CREATE", 0.1f, -0.7f, 0.25f, 0.07f, 0.3f, 0.6f, 0.3f, time);
    }

    private unsafe void UpdatePreviewTexture()
    {
        if (_previewTextureDirty || _preview.Pixels == null || _preview.IsDirty)
            _preview.RegenerateIfNeeded();

        _gl.BindTexture(TextureTarget.Texture2D, _previewTexture);

        int wrapRepeat = (int)TextureWrapMode.Repeat;
        int filterNearest = (int)TextureMagFilter.Nearest;
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, ref wrapRepeat);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, ref wrapRepeat);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, ref filterNearest);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, ref filterNearest);

        fixed (byte* ptr = _preview.Pixels)
        {
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba,
                (uint)WorldPreview.PreviewSize, (uint)WorldPreview.PreviewSize, 0,
                PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        }

        _gl.BindTexture(TextureTarget.Texture2D, 0);
        _previewTextureDirty = false;
    }
}
