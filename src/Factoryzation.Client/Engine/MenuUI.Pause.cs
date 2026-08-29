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


	private unsafe void RenderPauseMenu(float time)
	{
		_text.DrawQuad(-1f, -1f, 2f, 2f, 0f, 0f, 0f, 0.5f);

		string title = "PAUSED";
		float titleScale = 0.024f;
		float titleWidth = TextHelper.MeasureWidth(title, titleScale);
		_text.DrawText(title, -titleWidth / 2f, 0.35f + _text.LineHeight(titleScale) / 2f, titleScale, 0.9f, 0.9f, 0.9f);

		DrawButton("RESUME", -0.18f, 0.06f, 0.36f, 0.09f, 0.2f, 0.6f, 0.3f, time);
		DrawButton("SETTINGS", -0.18f, -0.06f, 0.36f, 0.09f, 0.4f, 0.4f, 0.8f, time);
		DrawButton("EXIT", -0.18f, -0.18f, 0.36f, 0.09f, 0.6f, 0.2f, 0.2f, time);
	}

    private unsafe void RenderSettings(float time)
    {
        string header = "GRAPHICS SETTINGS";
        float headerScale = 0.022f;
        _text.DrawText(header, -TextHelper.MeasureWidth(header, headerScale) / 2f, 0.75f + _text.LineHeight(headerScale) / 2f, headerScale, 0.9f, 0.9f, 0.9f);

        float panelX = -0.4f;
        float rowStartY = 0.55f;
        float rowGap = 0.11f;
        float rowH = 0.09f;
        float sliderX = 0.12f;
        float sliderW = 0.45f;
        float labelScale = 0.01f;
        float valScale = 0.009f;

        // Row 0: VSync
        {
            float ry = rowStartY;
            _text.DrawText("VSYNC", panelX + 0.04f, ry + rowH / 2f + _text.LineHeight(labelScale) / 2f, labelScale, 0.8f, 0.8f, 0.9f);
            DrawToggle(sliderX, ry, 0.14f, rowH, Settings.VSync, time);
        }
        // Row 1: FOV
        {
            float ry = rowStartY - rowGap;
            _text.DrawText("FOV", panelX + 0.04f, ry + rowH / 2f + _text.LineHeight(labelScale) / 2f, labelScale, 0.8f, 0.8f, 0.9f);
            DrawSlider(sliderX, ry, sliderW, rowH, (Settings.Fov - 60f) / 60f);
            string valText = $"{Settings.Fov:F0}";
            _text.DrawText(valText, sliderX + sliderW + 0.02f, ry + rowH / 2f + _text.LineHeight(valScale) / 2f, valScale, 0.9f, 0.9f, 0.9f);
        }
        // Row 2: Render Distance
        {
            float ry = rowStartY - 2 * rowGap;
            _text.DrawText("SIM DIST.", panelX + 0.04f, ry + rowH / 2f + _text.LineHeight(labelScale) / 2f, labelScale, 0.8f, 0.8f, 0.9f);
            DrawSlider(sliderX, ry, sliderW, rowH, (Settings.SimulationDistance - 2f) / 30f);
            string valText = $"{Settings.SimulationDistance} chunks";
            _text.DrawText(valText, sliderX + sliderW + 0.02f, ry + rowH / 2f + _text.LineHeight(valScale) / 2f, valScale, 0.9f, 0.9f, 0.9f);
        }
        // Row 3: Mouse Sensitivity
        {
            float ry = rowStartY - 3 * rowGap;
            _text.DrawText("MOUSE SENS.", panelX + 0.04f, ry + rowH / 2f + _text.LineHeight(labelScale) / 2f, labelScale, 0.8f, 0.8f, 0.9f);
            DrawSlider(sliderX, ry, sliderW, rowH, (Settings.MouseSensitivity - 0.05f) / 0.95f);
            string valText = $"{Settings.MouseSensitivity:F2}";
            _text.DrawText(valText, sliderX + sliderW + 0.02f, ry + rowH / 2f + _text.LineHeight(valScale) / 2f, valScale, 0.9f, 0.9f, 0.9f);
        }
        // Row 4: Master Volume
        {
            float ry = rowStartY - 4 * rowGap;
            _text.DrawText("MASTER VOLUME", panelX + 0.04f, ry + rowH / 2f + _text.LineHeight(labelScale) / 2f, labelScale, 0.8f, 0.8f, 0.9f);
            DrawSlider(sliderX, ry, sliderW, rowH, Settings.MasterVolume);
            string valText = $"{(int)(Settings.MasterVolume * 100)}%";
            _text.DrawText(valText, sliderX + sliderW + 0.02f, ry + rowH / 2f + _text.LineHeight(valScale) / 2f, valScale, 0.9f, 0.9f, 0.9f);
        }
        // Row 5: Grass Distance
        {
            float ry = rowStartY - 5 * rowGap;
            _text.DrawText("GRASS DIST.", panelX + 0.04f, ry + rowH / 2f + _text.LineHeight(labelScale) / 2f, labelScale, 0.8f, 0.8f, 0.9f);
            float maxDist = System.Math.Max(1, Settings.SimulationDistance);
            DrawSlider(sliderX, ry, sliderW, rowH, (float)Settings.GrassDistance / maxDist);
            string valText = Settings.GrassDistance == 0 ? "OFF" : $"{Settings.GrassDistance} chunks";
            _text.DrawText(valText, sliderX + sliderW + 0.02f, ry + rowH / 2f + _text.LineHeight(valScale) / 2f, valScale, 0.9f, 0.9f, 0.9f);
        }
        // Row 6: LOD Distance
        {
            float ry = rowStartY - 6 * rowGap;
            _text.DrawText("LOD DIST.", panelX + 0.04f, ry + rowH / 2f + _text.LineHeight(labelScale) / 2f, labelScale, 0.8f, 0.8f, 0.9f);
            DrawSlider(sliderX, ry, sliderW, rowH, (Settings.LodDistance - 2f) / 126f);
            string valText = $"{Settings.LodDistance} chunks";
            _text.DrawText(valText, sliderX + sliderW + 0.02f, ry + rowH / 2f + _text.LineHeight(valScale) / 2f, valScale, 0.9f, 0.9f, 0.9f);
        }
        // Row 7: World Saturation
        {
            float ry = rowStartY - 7 * rowGap;
            _text.DrawText("SATURATION", panelX + 0.04f, ry + rowH / 2f + _text.LineHeight(labelScale) / 2f, labelScale, 0.8f, 0.8f, 0.9f);
            DrawSlider(sliderX, ry, sliderW, rowH, Settings.WorldSaturation / 2f);
            string valText = $"{Settings.WorldSaturation:F1}";
            _text.DrawText(valText, sliderX + sliderW + 0.02f, ry + rowH / 2f + _text.LineHeight(valScale) / 2f, valScale, 0.9f, 0.9f, 0.9f);
        }

        DrawButton("BACK", panelX + 0.02f, -0.72f, 0.2f, 0.07f, 0.4f, 0.4f, 0.5f, time);
        DrawButton("DEFAULTS", panelX + 0.26f, -0.72f, 0.2f, 0.07f, 0.6f, 0.4f, 0.2f, time);
    }
}
