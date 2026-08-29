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


    private unsafe void RenderCreateWorld(float time)
    {
        string header = "CREATE WORLD";
        float headerScale = 0.022f;
        _text.DrawText(header, -TextHelper.MeasureWidth(header, headerScale) / 2f,
            CreateWorldLayout.PanelTop - 0.02f, headerScale, 0.9f, 0.9f, 0.9f);

        // Общая панель
        _text.DrawQuad(CreateWorldLayout.PanelLeft - 0.02f, CreateWorldLayout.PanelBottom - 0.02f,
            (CreateWorldLayout.PanelRight - CreateWorldLayout.PanelLeft) + 0.04f,
            (CreateWorldLayout.PanelTop - CreateWorldLayout.PanelBottom) + 0.04f,
            0.15f, 0.15f, 0.2f, 0.8f);

        // --- Превью (автоматически обновляется при изменении параметров) ---
        UpdatePreviewTexture();

        float px = CreateWorldLayout.PreviewX;
        float pTop = CreateWorldLayout.PreviewTop;
        float pSize = CreateWorldLayout.PreviewSize;

        string previewLabel = "PREVIEW";
        float plScale = 0.008f;
        _text.DrawText(previewLabel,
            px + (pSize - TextHelper.MeasureWidth(previewLabel, plScale)) / 2f,
            CreateWorldLayout.PreviewLabelY, plScale, 0.5f, 0.5f, 0.6f);

        _text.DrawQuad(px - 0.005f, pTop - pSize - 0.005f, pSize + 0.01f, pSize + 0.01f, 0.1f, 0.1f, 0.1f, 1f);
        _gl.BindTexture(TextureTarget.Texture2D, _previewTexture);
        DrawTexturedQuad(px, pTop - pSize, pSize, pSize);
        _gl.BindTexture(TextureTarget.Texture2D, 0);

        // --- Игровой режим ---
        string modeLabel = "GAME MODE";
        float modeLabelScale = 0.008f;
        _text.DrawText(modeLabel, CreateWorldLayout.SliderPanelX,
            CreateWorldLayout.ModeButtons[0].Y + CreateWorldLayout.ModeBtnH + 0.03f,
            modeLabelScale, 0.6f, 0.6f, 0.7f);

        DrawModeButton("SURVIVAL",
            CreateWorldLayout.ModeButtons[0].X, CreateWorldLayout.ModeButtons[0].Y,
            CreateWorldLayout.ModeBtnW, CreateWorldLayout.ModeBtnH,
            SelectedGameMode == GameMode.Survival, time);
        DrawModeButton("CREATIVE",
            CreateWorldLayout.ModeButtons[1].X, CreateWorldLayout.ModeButtons[1].Y,
            CreateWorldLayout.ModeBtnW, CreateWorldLayout.ModeBtnH,
            SelectedGameMode == GameMode.Creative, time);

        // --- Имя мира ---
        string nameLabel = "WORLD NAME";
        float nameLabelScale = 0.008f;
        _text.DrawText(nameLabel, CreateWorldLayout.NameField.X,
            CreateWorldLayout.NameField.Y + CreateWorldLayout.FieldH + 0.03f,
            nameLabelScale, 0.6f, 0.6f, 0.7f);
        DrawInputField(NameInput,
            CreateWorldLayout.NameField.X, CreateWorldLayout.NameField.Y,
            CreateWorldLayout.NameFieldW, CreateWorldLayout.FieldH, NameFocused);

        // --- Seed (поле + кнопка RND) ---
        string seedLabel = "SEED";
        float seedLabelScale = 0.008f;
        _text.DrawText(seedLabel, CreateWorldLayout.SeedField.X,
            CreateWorldLayout.SeedField.Y + CreateWorldLayout.FieldH + 0.03f,
            seedLabelScale, 0.6f, 0.6f, 0.7f);
        DrawInputField(SeedInput,
            CreateWorldLayout.SeedField.X, CreateWorldLayout.SeedField.Y,
            CreateWorldLayout.SeedFieldW, CreateWorldLayout.FieldH, SeedFocused);
        DrawButton("RND",
            CreateWorldLayout.RndButton.X, CreateWorldLayout.RndButton.Y,
            CreateWorldLayout.RndBtnW, CreateWorldLayout.FieldH,
            0.45f, 0.45f, 0.6f, time);

        // --- Слайдеры генерации ---
        string[] sliderLabels = ["FREQUENCY", "HEIGHT", "CAVES", "PERSISTENCE", "LACUNARITY", "SEA LEVEL", "OCTAVES"];
        float[] sliderVals = [_preview.Frequency, _preview.Height, GenCaveScale, _preview.Persistence, _preview.Lacunarity, (float)_preview.SeaLevel, (float)_preview.Octaves];
        float[] sliderMins = [SliderMinFreq, SliderMinHeight, SliderMinCave, SliderMinPersistence, SliderMinLacunarity, SliderMinSeaLevel, SliderMinOctaves];
        float[] sliderMaxs = [SliderMaxFreq, SliderMaxHeight, SliderMaxCave, SliderMaxPersistence, SliderMaxLacunarity, SliderMaxSeaLevel, SliderMaxOctaves];

        for (int i = 0; i < sliderLabels.Length; i++)
        {
            float sliderY = CreateWorldLayout.SliderTop - i * CreateWorldLayout.SliderStep;

            float labelScale = 0.008f;
            _text.DrawText(sliderLabels[i], CreateWorldLayout.SliderPanelX, sliderY + 0.035f,
                labelScale, 0.6f, 0.6f, 0.7f);

            // Трек
            _text.DrawQuad(CreateWorldLayout.SliderTrackX, sliderY - CreateWorldLayout.SliderBarH / 2f,
                CreateWorldLayout.SliderTrackW, CreateWorldLayout.SliderBarH,
                0.18f, 0.18f, 0.22f, 1f);

            float t = (sliderVals[i] - sliderMins[i]) / (sliderMaxs[i] - sliderMins[i]);
            t = MathHelper.Clamp(t, 0f, 1f);

            // Заполненная часть
            _text.DrawQuad(CreateWorldLayout.SliderTrackX, sliderY - CreateWorldLayout.SliderBarH / 2f,
                CreateWorldLayout.SliderTrackW * t, CreateWorldLayout.SliderBarH,
                0.3f, 0.5f, 0.8f, 1f);

            // Ручка
            _text.DrawQuad(CreateWorldLayout.SliderTrackX + CreateWorldLayout.SliderTrackW * t - 0.008f,
                sliderY - CreateWorldLayout.SliderBarH / 2f - 0.009f,
                0.016f, CreateWorldLayout.SliderBarH + 0.018f,
                0.9f, 0.9f, 0.9f, 1f);

            // Значение
            string valText = FormatSliderValue(i, sliderVals[i]);
            _text.DrawText(valText, CreateWorldLayout.SliderValueX, sliderY + 0.01f,
                0.009f, 0.8f, 0.8f, 0.8f);
        }

        // Разделитель между левой колонкой и превью
        _text.DrawQuad(0.08f, CreateWorldLayout.PanelBottom + 0.14f, 0.002f,
            (CreateWorldLayout.PanelTop - CreateWorldLayout.PanelBottom) - 0.14f,
            0.35f, 0.35f, 0.45f, 0.6f);

        DrawButton("BACK",
            CreateWorldLayout.BackBtn.X, CreateWorldLayout.BackBtn.Y,
            CreateWorldLayout.BigBtnW, CreateWorldLayout.BigBtnH,
            0.4f, 0.4f, 0.5f, time);
        DrawButton("CREATE WORLD",
            CreateWorldLayout.CreateBtn.X, CreateWorldLayout.CreateBtn.Y,
            CreateWorldLayout.CreateBtnW, CreateWorldLayout.BigBtnH,
            0.2f, 0.6f, 0.3f, time);
    }
}
