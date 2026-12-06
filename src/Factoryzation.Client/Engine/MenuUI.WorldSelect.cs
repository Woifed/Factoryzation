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


    // Раскладка списка миров (единый источник для рендера и хит-тестов)
    private const float WorldListX = -0.35f;
    private const float WorldListW = 0.70f;
    private const float WorldListRowH = 0.075f;
    private const float WorldListDelBtnW = 0.10f;
    private const float WorldListDelBtnH = 0.055f;
    private const float WorldListDelBtnYOff = 0.005f;
    private static float WorldListDelBtnX => WorldListX + WorldListW - WorldListDelBtnW - 0.006f;

    // Раскладка модального окна подтверждения удаления
    private const float ConfirmPanelX = -0.32f;
    private const float ConfirmPanelY = -0.20f;
    private const float ConfirmPanelW = 0.64f;
    private const float ConfirmPanelH = 0.44f;
    private const float ConfirmBtnY = -0.12f;
    private const float ConfirmBtnW = 0.26f;
    private const float ConfirmBtnH = 0.08f;
    private const float ConfirmDelBtnX = -0.30f;
    private const float ConfirmCancelBtnX = 0.04f;

    /// <summary>Мир, ожидающий подтверждения удаления (открыто модальное окно).</summary>
    private string? _confirmDeleteWorld;
    /// <summary>Статусное сообщение на экране выбора мира (ошибка/результат удаления).</summary>
    private string? _worldListStatus;

    /// <summary>Обновить список сохранённых миров с диска.</summary>
    public void RefreshSavedWorlds()
    {
        _confirmDeleteWorld = null;
        _worldListStatus = null;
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

    /// <summary>Закрыть окно подтверждения удаления. Возвращает true, если оно было открыто.</summary>
    public bool CancelPendingDelete()
    {
        if (_confirmDeleteWorld == null) return false;
        _confirmDeleteWorld = null;
        return true;
    }

    private void ConfirmDeleteWorld()
    {
        string? name = _confirmDeleteWorld;
        _confirmDeleteWorld = null;
        if (string.IsNullOrEmpty(name)) return;

        int prevScroll = _worldListScroll;
        string? error = null;
        try
        {
            WorldSaveManager.DeleteWorld(name);
        }
        catch (Exception ex)
        {
            error = $"DELETE FAILED: {ex.Message}";
        }
        RefreshSavedWorlds();
        _worldListStatus = error ?? $"DELETED: {name}";
        _worldListScroll = System.Math.Clamp(prevScroll, 0,
            System.Math.Max(0, SavedWorldNames.Length - WorldListMaxVisible));
    }

    private static string TruncateForWidth(string text, float scale, float maxWidth)
    {
        string display = text;
        while (display.Length > 1 && TextHelper.MeasureWidth(display, scale) > maxWidth)
            display = display.Substring(0, display.Length - 1);
        if (display.Length < text.Length && display.Length > 2)
            display = display.Substring(0, display.Length - 2) + "..";
        return display;
    }

    private const int WorldListMaxVisible = 12;
    private int GetWorldListVisibleCount()
        => System.Math.Min(WorldListMaxVisible, SavedWorldNames.Length - _worldListScroll);

    private unsafe void RenderWorldSelect(float time)
    {
        string header = "SELECT WORLD";
        float headerScale = 0.022f;
        _text.DrawText(header, -TextHelper.MeasureWidth(header, headerScale) / 2f, 0.65f + _text.LineHeight(headerScale) / 2f, headerScale, 0.9f, 0.9f, 0.9f);

        if (!string.IsNullOrEmpty(_worldListStatus))
        {
            float ss = 0.009f;
            _text.DrawText(_worldListStatus, -TextHelper.MeasureWidth(_worldListStatus, ss) / 2f,
                0.545f + _text.LineHeight(ss) / 2f, ss, 1f, 0.7f, 0.3f);
        }

        // Панель списка
        float listX = WorldListX, listW = WorldListW, rowH = WorldListRowH;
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
                // Обрезаем слишком длинные имена, оставляя место под кнопку DEL
                float maxW = listW - 0.03f - WorldListDelBtnW - 0.012f;
                _text.DrawText(TruncateForWidth(name, nameScale, maxW), listX + 0.015f, textY, nameScale, 0.95f, 0.95f, 0.95f);

                // Кнопка удаления мира в конце строки
                DrawButton("DEL", WorldListDelBtnX, rowY + WorldListDelBtnYOff,
                    WorldListDelBtnW, WorldListDelBtnH, 0.55f, 0.15f, 0.15f, time, 0.008f);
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

        if (_confirmDeleteWorld != null)
            RenderDeleteConfirm(time);
    }

    private unsafe void RenderDeleteConfirm(float time)
    {
        _text.DrawQuad(-1f, -1f, 2f, 2f, 0f, 0f, 0f, 0.65f);
        _text.DrawQuad(ConfirmPanelX, ConfirmPanelY, ConfirmPanelW, ConfirmPanelH, 0.15f, 0.15f, 0.2f, 0.97f);

        string title = "DELETE WORLD?";
        float titleScale = 0.016f;
        _text.DrawText(title,
            ConfirmPanelX + (ConfirmPanelW - TextHelper.MeasureWidth(title, titleScale)) / 2f,
            0.10f + _text.LineHeight(titleScale) / 2f, titleScale, 0.95f, 0.95f, 0.95f);

        float nameScale = 0.012f;
        string name = TruncateForWidth(_confirmDeleteWorld ?? "", nameScale, ConfirmPanelW - 0.06f);
        _text.DrawText(name,
            ConfirmPanelX + (ConfirmPanelW - TextHelper.MeasureWidth(name, nameScale)) / 2f,
            -0.01f + _text.LineHeight(nameScale) / 2f, nameScale, 1f, 0.7f, 0.3f);

        string hint = "THIS CANNOT BE UNDONE";
        float hintScale = 0.008f;
        _text.DrawText(hint,
            ConfirmPanelX + (ConfirmPanelW - TextHelper.MeasureWidth(hint, hintScale)) / 2f,
            -0.055f + _text.LineHeight(hintScale) / 2f, hintScale, 0.5f, 0.5f, 0.6f);

        DrawButton("DELETE", ConfirmDelBtnX, ConfirmBtnY, ConfirmBtnW, ConfirmBtnH, 0.7f, 0.15f, 0.15f, time);
        DrawButton("CANCEL", ConfirmCancelBtnX, ConfirmBtnY, ConfirmBtnW, ConfirmBtnH, 0.4f, 0.4f, 0.5f, time);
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
