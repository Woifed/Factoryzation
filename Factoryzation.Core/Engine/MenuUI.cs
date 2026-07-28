using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;
using Silk.NET.Input;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.Engine;

public sealed class MenuUI : IDisposable
{
    private readonly GL _gl;
    private readonly uint _hudProgram;
    private readonly uint _hudVao;
    private readonly uint _hudVbo;
    private readonly TextRenderer _text;

    private readonly uint _previewProgram;
    private readonly uint _previewVao;
    private readonly uint _previewVbo;
    private int _previewTextureLoc;

    private uint _previewTexture;
    private bool _previewTextureDirty = true;

    private readonly WorldPreview _preview = new();

    public GameState State { get; set; } = GameState.MainMenu;
    public int SelectedWorldIndex { get; set; } = -1;

    public string WorldName { get; set; } = "New World";
    public int WorldSeed { get; set; } = 42;

	public bool StartGameRequested { get; set; }
	public int? StartGameSeed { get; set; }
	public GameMode SelectedGameMode { get; set; } = GameMode.Survival;
	public bool LoadSaveRequested { get; set; }
	public string? LoadSaveName { get; set; }
	public bool QuitRequested { get; set; }

    public bool MultiplayerRequested { get; set; }
    public bool HostGameRequested { get; set; }
    public string ConnectIp { get; set; } = "127.0.0.1";
    public string ConnectPort { get; set; } = "7777";
    public bool ConnectIpFocused { get; set; }
    public bool ConnectPortFocused { get; set; }
    public string MultiplayerStatus { get; set; } = "";

	public bool ResumeRequested { get; set; }
	public bool ReturnToMainMenuRequested { get; set; }
	public bool SettingsRequested { get; set; }
    public bool SettingsBackRequested { get; set; }
    public bool SettingsChanged { get; set; }
    public bool ResetDefaultsRequested { get; set; }

    public GameSettings Settings { get; set; } = new GameSettings();

    private float _scrollOffset;

    private bool _draggingSlider;
    private int _draggingSliderIndex = -1;
    private bool _draggingSettingsSlider;
    private int _draggingSettingsSliderIndex = -1;

    private readonly List<string> _worldNames = new();

    private const float SliderMinFreq = 0.001f;
    private const float SliderMaxFreq = 0.02f;
    private const float SliderMinHeight = 16f;
    private const float SliderMaxHeight = 128f;
    private const float SliderMinCave = 0.3f;
    private const float SliderMaxCave = 1.0f;
    private const float SliderMinPersistence = 0.1f;
    private const float SliderMaxPersistence = 0.9f;
    private const float SliderMinLacunarity = 1.0f;
    private const float SliderMaxLacunarity = 4.0f;
    private const int SliderMinOctaves = 1;
    private const int SliderMaxOctaves = 10;
    private const int SliderMinSeaLevel = 8;
    private const int SliderMaxSeaLevel = 64;

    public WorldPreview Preview => _preview;

    public MenuUI(GL gl)
    {
        _gl = gl;
        _hudProgram = ShaderHelper.CompileProgram(_gl, "Shaders/hud.vert", "Shaders/hud.frag");
        _hudVao = _gl.GenVertexArray();
        _hudVbo = _gl.GenBuffer();

        _previewProgram = ShaderHelper.CompileProgram(_gl, "Shaders/menu_preview.vert", "Shaders/menu_preview.frag");
        _previewVao = _gl.GenVertexArray();
        _previewVbo = _gl.GenBuffer();
        _previewTextureLoc = _gl.GetUniformLocation(_previewProgram, "uTexture");

        _previewTexture = _gl.GenTexture();

		_text = new TextRenderer(_gl, _hudProgram, _hudVao, _hudVbo);

		_worldNames.Clear();
		string[] savedNames = WorldSaveManager.GetSaveNames();
		if (savedNames.Length > 0)
		{
			for (int i = 0; i < savedNames.Length; i++)
				_worldNames.Add(savedNames[i]);
		}
		else
		{
			_worldNames.Add("Survival World");
			_worldNames.Add("Creative World");
		}
	}

    public void HandleMouseMove(float x, float y, int screenWidth, int screenHeight)
    {
    }

    public bool HandleMouseDown(float x, float y, int screenWidth, int screenHeight)
    {
        float nx = (x / screenWidth) * 2f - 1f;
        float ny = 1f - (y / screenHeight) * 2f;

        if (State == GameState.MainMenu)
        {
            if (HitTest(nx, ny, -0.18f, 0.12f, 0.36f, 0.09f))
            {
                State = GameState.WorldSelect;
                return true;
            }
            if (HitTest(nx, ny, -0.18f, 0.0f, 0.36f, 0.09f))
            {
                State = GameState.MultiplayerConnect;
                MultiplayerStatus = "";
                return true;
            }
            if (HitTest(nx, ny, -0.18f, -0.12f, 0.36f, 0.09f))
            {
                QuitRequested = true;
                return true;
            }
        }
        else if (State == GameState.WorldSelect)
        {
            if (HitTest(nx, ny, -0.35f, -0.7f, 0.25f, 0.07f))
            {
                State = GameState.MainMenu;
                return true;
            }
            if (HitTest(nx, ny, 0.1f, -0.7f, 0.25f, 0.07f))
            {
                State = GameState.CreateWorld;
                _preview.Seed = WorldSeed;
                _preview.Regenerate();
                _previewTextureDirty = true;
                return true;
            }

            for (int i = 0; i < _worldNames.Count; i++)
            {
                float itemY = 0.45f - i * 0.12f;
                if (HitTest(nx, ny, -0.35f, itemY - 0.04f, 0.7f, 0.09f))
                {
                    SelectedWorldIndex = i;
                    return true;
                }
            }

		if (SelectedWorldIndex >= 0)
		{
			if (HitTest(nx, ny, 0.1f, -0.55f, 0.25f, 0.07f))
			{
				string selectedName = _worldNames[SelectedWorldIndex];
				if (WorldSaveManager.SaveExists(selectedName))
				{
					LoadSaveRequested = true;
					LoadSaveName = selectedName;
				}
				else
				{
					SelectedGameMode = SelectedWorldIndex == 0 ? GameMode.Survival : GameMode.Creative;
					StartGameRequested = true;
					StartGameSeed = WorldSeed;
				}
				return true;
			}
		}
        }
        else if (State == GameState.CreateWorld)
        {
            if (HitTest(nx, ny, -0.35f, 0.58f, 0.32f, 0.06f))
            {
                SelectedGameMode = GameMode.Survival;
                return true;
            }
            if (HitTest(nx, ny, 0.01f, 0.58f, 0.32f, 0.06f))
            {
                SelectedGameMode = GameMode.Creative;
                return true;
            }
            if (HitTest(nx, ny, 0.37f, 0.58f, 0.32f, 0.06f))
            {
                SelectedGameMode = GameMode.Spectator;
                return true;
            }

            if (HitTest(nx, ny, -0.35f, -0.7f, 0.25f, 0.07f))
            {
                State = GameState.WorldSelect;
                return true;
            }

            if (HitTest(nx, ny, 0.1f, -0.7f, 0.25f, 0.07f))
            {
                StartGameRequested = true;
                StartGameSeed = WorldSeed;
                return true;
            }

            float sliderBaseX = -0.35f;
            float sliderWidth = 0.55f;
            float[] sliderValues = GetSliderValues();
            float[] sliderMins = [SliderMinFreq, SliderMinHeight, SliderMinCave, SliderMinPersistence, SliderMinLacunarity, SliderMinSeaLevel];
            float[] sliderMaxs = [SliderMaxFreq, SliderMaxHeight, SliderMaxCave, SliderMaxPersistence, SliderMaxLacunarity, SliderMaxSeaLevel];

            float sliderPad = 0.015f;
            for (int i = 0; i < sliderValues.Length; i++)
            {
                float sliderY = 0.35f - i * 0.1f;
                if (HitTest(nx, ny, sliderBaseX - sliderPad, sliderY - 0.02f, sliderWidth + sliderPad * 2, 0.04f))
                {
                    float t = (nx - sliderBaseX) / sliderWidth;
                    t = MathHelper.Clamp(t, 0f, 1f);
                    float val = sliderMins[i] + t * (sliderMaxs[i] - sliderMins[i]);
                    ApplySliderValue(i, val);
                    _draggingSlider = true;
                    _draggingSliderIndex = i;
                    _preview.Seed = WorldSeed;
                    _preview.Regenerate();
                    _previewTextureDirty = true;
                    return true;
                }
            }

            float octSliderX = -0.35f;
            float octSliderY = 0.35f - 5 * 0.1f;
            if (HitTest(nx, ny, octSliderX - sliderPad, octSliderY - 0.02f, sliderWidth + sliderPad * 2, 0.04f))
            {
                float t = (nx - octSliderX) / sliderWidth;
                t = MathHelper.Clamp(t, 0f, 1f);
                int val = (int)(SliderMinOctaves + t * (SliderMaxOctaves - SliderMinOctaves));
                _preview.Octaves = val;
                _preview.Seed = WorldSeed;
                _preview.Regenerate();
                _previewTextureDirty = true;
                _draggingSlider = true;
                _draggingSliderIndex = 5;
                return true;
            }
        }
        else if (State == GameState.MultiplayerConnect)
        {
            if (HitTest(nx, ny, -0.35f, -0.7f, 0.25f, 0.07f))
            {
                State = GameState.MainMenu;
                return true;
            }
            if (HitTest(nx, ny, -0.35f, 0.02f, 0.7f, 0.09f))
            {
                ConnectIpFocused = true;
                ConnectPortFocused = false;
                return true;
            }
            if (HitTest(nx, ny, -0.35f, -0.09f, 0.7f, 0.09f))
            {
                ConnectPortFocused = true;
                ConnectIpFocused = false;
                return true;
            }
            if (HitTest(nx, ny, -0.2f, -0.3f, 0.4f, 0.09f))
            {
                MultiplayerRequested = true;
                return true;
            }
            if (HitTest(nx, ny, -0.2f, -0.42f, 0.4f, 0.09f))
            {
                HostGameRequested = true;
                return true;
            }
        }
        else if (State == GameState.Paused)
        {
		if (HitTest(nx, ny, -0.18f, 0.06f, 0.36f, 0.09f))
		{
			ResumeRequested = true;
			return true;
		}
		if (HitTest(nx, ny, -0.18f, -0.06f, 0.36f, 0.09f))
		{
			SettingsRequested = true;
			return true;
		}
		if (HitTest(nx, ny, -0.18f, -0.18f, 0.36f, 0.09f))
		{
			ReturnToMainMenuRequested = true;
			return true;
		}
        }
        else if (State == GameState.Settings)
        {
            float panelX = -0.4f;
            float rowH = 0.09f;
            float rowStartY = 0.55f;
            float rowGap = 0.11f;
            float sliderX = 0.12f;
            float sliderW = 0.45f;
            float settingsSliderPad = 0.015f;

            // VSync toggle (row 0)
            if (HitTest(nx, ny, panelX, rowStartY - 0.02f, 0.72f, rowH))
            {
                Settings.VSync = !Settings.VSync;
                SettingsChanged = true;
                return true;
            }
            // FOV slider (row 1)
            {
                float sy = rowStartY - rowGap;
                if (HitTest(nx, ny, sliderX - settingsSliderPad, sy - 0.03f, sliderW + settingsSliderPad * 2, 0.15f))
                {
                    float t = (nx - sliderX) / sliderW;
                    t = MathHelper.Clamp(t, 0f, 1f);
                    Settings.Fov = 60f + t * 60f;
                    SettingsChanged = true;
                    _draggingSettingsSlider = true;
                    _draggingSettingsSliderIndex = 0;
                    return true;
                }
            }
            // Render Distance slider (row 2)
            {
                float sy = rowStartY - 2 * rowGap;
                if (HitTest(nx, ny, sliderX - settingsSliderPad, sy - 0.03f, sliderW + settingsSliderPad * 2, 0.15f))
                {
                    float t = (nx - sliderX) / sliderW;
                    t = MathHelper.Clamp(t, 0f, 1f);
                    Settings.SimulationDistance = (int)(2 + t * 30);
                    Settings.GrassDistance = System.Math.Min(Settings.GrassDistance, Settings.SimulationDistance);
                    SettingsChanged = true;
                    _draggingSettingsSlider = true;
                    _draggingSettingsSliderIndex = 1;
                    return true;
                }
            }
            // Mouse Sensitivity slider (row 3)
            {
                float sy = rowStartY - 3 * rowGap;
                if (HitTest(nx, ny, sliderX - settingsSliderPad, sy - 0.03f, sliderW + settingsSliderPad * 2, 0.15f))
                {
                    float t = (nx - sliderX) / sliderW;
                    t = MathHelper.Clamp(t, 0f, 1f);
                    Settings.MouseSensitivity = 0.05f + t * 0.95f;
                    SettingsChanged = true;
                    _draggingSettingsSlider = true;
                    _draggingSettingsSliderIndex = 2;
                    return true;
                }
            }
            // Master Volume slider (row 4)
            {
                float sy = rowStartY - 4 * rowGap;
                if (HitTest(nx, ny, sliderX - settingsSliderPad, sy - 0.03f, sliderW + settingsSliderPad * 2, 0.15f))
                {
                    float t = (nx - sliderX) / sliderW;
                    t = MathHelper.Clamp(t, 0f, 1f);
                    Settings.MasterVolume = t;
                    SettingsChanged = true;
                    _draggingSettingsSlider = true;
                    _draggingSettingsSliderIndex = 3;
                    return true;
                }
            }
            // Grass Distance slider (row 5)
            {
                float sy = rowStartY - 5 * rowGap;
                if (HitTest(nx, ny, sliderX - settingsSliderPad, sy - 0.03f, sliderW + settingsSliderPad * 2, 0.15f))
                {
                    float t = (nx - sliderX) / sliderW;
                    t = MathHelper.Clamp(t, 0f, 1f);
                    Settings.GrassDistance = (int)(t * Settings.SimulationDistance);
                    SettingsChanged = true;
                    _draggingSettingsSlider = true;
                    _draggingSettingsSliderIndex = 5;
                    return true;
                }
            }
            // LOD Distance slider (row 6)
            {
                float sy = rowStartY - 6 * rowGap;
                if (HitTest(nx, ny, sliderX - settingsSliderPad, sy - 0.03f, sliderW + settingsSliderPad * 2, 0.15f))
                {
                    float t = (nx - sliderX) / sliderW;
                    t = MathHelper.Clamp(t, 0f, 1f);
                    Settings.LodDistance = (int)(2 + t * 14);
                    SettingsChanged = true;
                    _draggingSettingsSlider = true;
                    _draggingSettingsSliderIndex = 4;
                    return true;
                }
            }
            // World Saturation slider (row 7)
            {
                float sy = rowStartY - 7 * rowGap;
                if (HitTest(nx, ny, sliderX - settingsSliderPad, sy - 0.03f, sliderW + settingsSliderPad * 2, 0.15f))
                {
                    float t = (nx - sliderX) / sliderW;
                    t = MathHelper.Clamp(t, 0f, 1f);
                    Settings.WorldSaturation = t * 2f;
                    SettingsChanged = true;
                    _draggingSettingsSlider = true;
                    _draggingSettingsSliderIndex = 6;
                    return true;
                }
            }
            // BACK button
            if (HitTest(nx, ny, panelX + 0.02f, -0.72f, 0.2f, 0.07f))
            {
                SettingsBackRequested = true;
                return true;
            }
            // DEFAULTS button
            if (HitTest(nx, ny, panelX + 0.26f, -0.72f, 0.2f, 0.07f))
            {
                Settings.ResetToDefaults();
                SettingsChanged = true;
                return true;
            }
        }

        return false;
    }

    public void HandleMouseUp()
    {
        _draggingSlider = false;
        _draggingSliderIndex = -1;
        _draggingSettingsSlider = false;
        _draggingSettingsSliderIndex = -1;
    }

    public void HandleMouseDrag(float x, float y, int screenWidth, int screenHeight)
    {
        float nx = (x / screenWidth) * 2f - 1f;
        float sliderBaseX = -0.35f;
        float sliderWidth = 0.55f;

        if (_draggingSettingsSlider)
        {
            float settingsSliderX = 0.12f;
            float settingsSliderW = 0.45f;
            float t = (nx - settingsSliderX) / settingsSliderW;
            t = MathHelper.Clamp(t, 0f, 1f);
            switch (_draggingSettingsSliderIndex)
            {
                case 0: Settings.Fov = 60f + t * 60f; break;
                case 1: Settings.SimulationDistance = (int)(2 + t * 30); Settings.GrassDistance = System.Math.Min(Settings.GrassDistance, Settings.SimulationDistance); break;
                case 2: Settings.MouseSensitivity = 0.05f + t * 0.95f; break;
                case 3: Settings.MasterVolume = t; break;
                case 4: Settings.LodDistance = (int)(2 + t * 14); break;
                case 5: Settings.GrassDistance = (int)(t * Settings.SimulationDistance); break;
                case 6: Settings.WorldSaturation = t * 2f; break;
            }
            SettingsChanged = true;
            return;
        }

        if (!_draggingSlider) return;

        float t2 = (nx - sliderBaseX) / sliderWidth;
        t2 = MathHelper.Clamp(t2, 0f, 1f);

        if (_draggingSliderIndex < 5)
        {
            float[] sliderMins = [SliderMinFreq, SliderMinHeight, SliderMinCave, SliderMinPersistence, SliderMinLacunarity];
            float[] sliderMaxs = [SliderMaxFreq, SliderMaxHeight, SliderMaxCave, SliderMaxPersistence, SliderMaxLacunarity];
            float val = sliderMins[_draggingSliderIndex] + t2 * (sliderMaxs[_draggingSliderIndex] - sliderMins[_draggingSliderIndex]);
            ApplySliderValue(_draggingSliderIndex, val);
        }
        else if (_draggingSliderIndex == 5)
        {
            int val = (int)(SliderMinOctaves + t2 * (SliderMaxOctaves - SliderMinOctaves));
            _preview.Octaves = val;
        }

        _preview.Seed = WorldSeed;
        _preview.Regenerate();
        _previewTextureDirty = true;
    }

    public void HandleScroll(float delta)
    {
        _scrollOffset += delta * 0.05f;
        _scrollOffset = MathHelper.Clamp(_scrollOffset, -2f, 2f);
    }

    private float[] GetSliderValues()
    {
        return [_preview.Frequency, _preview.Height, _preview.CaveThreshold, _preview.Persistence, _preview.Lacunarity, (float)_preview.SeaLevel];
    }

    private void ApplySliderValue(int index, float value)
    {
        switch (index)
        {
            case 0: _preview.Frequency = value; break;
            case 1: _preview.Height = value; break;
            case 2: _preview.CaveThreshold = value; break;
            case 3: _preview.Persistence = value; break;
            case 4: _preview.Lacunarity = value; break;
            case 5: _preview.SeaLevel = (int)value; break;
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

    private static bool HitTest(float nx, float ny, float x, float y, float w, float h)
    {
        return nx >= x && nx <= x + w && ny >= y && ny <= y + h;
    }

    public unsafe void Render(float time)
    {
        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _gl.UseProgram(_hudProgram);
        _gl.BindVertexArray(_hudVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _hudVbo);

        if (State != GameState.Paused && State != GameState.Settings)
        {
            _text.DrawQuad(-1f, -1f, 2f, 2f, 0.12f, 0.12f, 0.18f, 1f);
        }

        switch (State)
        {
            case GameState.MainMenu:
                RenderMainMenu(time);
                break;
            case GameState.WorldSelect:
                RenderWorldSelect(time);
                break;
            case GameState.CreateWorld:
                RenderCreateWorld(time);
                break;
            case GameState.MultiplayerConnect:
                RenderMultiplayerConnect(time);
                break;
            case GameState.Paused:
                RenderPauseMenu(time);
                break;
            case GameState.Settings:
                RenderSettings(time);
                break;
        }

        _gl.BindVertexArray(0);
        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    private unsafe void RenderMainMenu(float time)
    {
        float titleY = 0.75f;
        float pulse = MathF.Sin(time * 2f) * 0.03f;
        string title = "FACTORYZATION";
        float titleScale = 0.028f;
        _text.DrawText(title, -TextHelper.MeasureWidth(title, titleScale) / 2f, titleY + pulse, titleScale, 0.9f, 0.8f, 0.3f);
        string version = "v0.1";
        float versionScale = 0.012f;
        _text.DrawText(version, -0.95f, -0.92f, versionScale, 0.5f, 0.5f, 0.5f);

        DrawButton("PLAY", -0.18f, 0.12f, 0.36f, 0.09f, 0.2f, 0.6f, 0.3f, time);
        DrawButton("MULTIPLAYER", -0.18f, 0.0f, 0.36f, 0.09f, 0.4f, 0.4f, 0.8f, time);
        DrawButton("QUIT", -0.18f, -0.12f, 0.36f, 0.09f, 0.6f, 0.2f, 0.2f, time);

        string help1 = "WASD - MOVE   SPACE - JUMP   LMB - MINE   RMB - PLACE";
        float helpScale = 0.009f;
        _text.DrawText(help1, -TextHelper.MeasureWidth(help1, helpScale) / 2f, -0.35f, helpScale, 0.4f, 0.4f, 0.5f);
        string help2 = "F1 - MOUSE   F3 - FPS   F11 - FULLSCREEN";
        _text.DrawText(help2, -TextHelper.MeasureWidth(help2, helpScale) / 2f, -0.42f, helpScale, 0.4f, 0.4f, 0.5f);
    }

    private unsafe void RenderWorldSelect(float time)
    {
        string header = "SELECT WORLD";
        float headerScale = 0.022f;
        _text.DrawText(header, -TextHelper.MeasureWidth(header, headerScale) / 2f, 0.65f + _text.LineHeight(headerScale) / 2f, headerScale, 0.9f, 0.9f, 0.9f);

        _text.DrawQuad(-0.38f, -0.5f, 0.76f, 1.1f, 0.15f, 0.15f, 0.2f, 0.8f);

        float listY = 0.45f;
        for (int i = 0; i < _worldNames.Count; i++)
        {
            float itemY = listY - i * 0.12f;
            float bgR = 0.22f, bgG = 0.22f, bgB = 0.28f;
            if (i == SelectedWorldIndex)
            {
                bgR = 0.3f; bgG = 0.35f; bgB = 0.5f;
            }
            _text.DrawQuad(-0.35f, itemY - 0.04f, 0.7f, 0.09f, bgR, bgG, bgB, 0.9f);
            float nameScale = 0.014f;
            float nameY = itemY - 0.04f + 0.045f + _text.LineHeight(nameScale) / 2f;
            _text.DrawText(_worldNames[i], -0.35f + (0.7f - TextHelper.MeasureWidth(_worldNames[i], nameScale)) / 2f, nameY, nameScale, 0.9f, 0.9f, 0.9f);
        }

        if (_worldNames.Count == 0)
        {
            string noWorlds = "NO WORLDS FOUND";
            float nwScale = 0.014f;
            _text.DrawText(noWorlds, -TextHelper.MeasureWidth(noWorlds, nwScale) / 2f, 0.2f, nwScale, 0.5f, 0.5f, 0.5f);
            string createHint = "Create a new world to start playing";
            float chScale = 0.01f;
            _text.DrawText(createHint, -TextHelper.MeasureWidth(createHint, chScale) / 2f, 0.1f, chScale, 0.4f, 0.4f, 0.4f);
        }

        DrawButton("BACK", -0.35f, -0.7f, 0.25f, 0.07f, 0.4f, 0.4f, 0.5f, time);
        DrawButton("CREATE", 0.1f, -0.7f, 0.25f, 0.07f, 0.3f, 0.6f, 0.3f, time);

        if (SelectedWorldIndex >= 0)
        {
            DrawButton("PLAY", 0.1f, -0.55f, 0.25f, 0.07f, 0.2f, 0.6f, 0.3f, time);
        }
    }

    private unsafe void RenderCreateWorld(float time)
    {
        string header = "CREATE WORLD";
        float headerScale = 0.022f;
        _text.DrawText(header, -TextHelper.MeasureWidth(header, headerScale) / 2f, 0.75f + _text.LineHeight(headerScale) / 2f, headerScale, 0.9f, 0.9f, 0.9f);

        _text.DrawQuad(-0.38f, -0.75f, 0.76f, 1.35f, 0.15f, 0.15f, 0.2f, 0.8f);

        string modeLabel = "GAME MODE";
        float modeLabelScale = 0.008f;
        _text.DrawText(modeLabel, -0.35f, 0.66f, modeLabelScale, 0.6f, 0.6f, 0.7f);

        DrawModeButton("SURVIVAL", -0.35f, 0.58f, 0.32f, 0.06f,
            SelectedGameMode == GameMode.Survival, time);
        DrawModeButton("CREATIVE", 0.01f, 0.58f, 0.32f, 0.06f,
            SelectedGameMode == GameMode.Creative, time);
        DrawModeButton("SPECTATE", 0.37f, 0.58f, 0.32f, 0.06f,
            SelectedGameMode == GameMode.Spectator, time);

        string seedText = "SEED: " + WorldSeed;
        float seedScale = 0.012f;
        _text.DrawText(seedText, -TextHelper.MeasureWidth(seedText, seedScale) / 2f, 0.52f, seedScale, 0.7f, 0.7f, 0.8f);

        string[] sliderLabels = ["FREQUENCY", "HEIGHT", "CAVES", "PERSISTENCE", "LACUNARITY", "SEA LEVEL", "OCTAVES"];
        float[] sliderValues = GetSliderValues();
        sliderValues = [.. sliderValues, (float)_preview.Octaves];
        float[] sliderMins = [SliderMinFreq, SliderMinHeight, SliderMinCave, SliderMinPersistence, SliderMinLacunarity, SliderMinSeaLevel, SliderMinOctaves];
        float[] sliderMaxs = [SliderMaxFreq, SliderMaxHeight, SliderMaxCave, SliderMaxPersistence, SliderMaxLacunarity, SliderMaxSeaLevel, SliderMaxOctaves];

        float sliderBaseX = -0.35f;
        float sliderWidth = 0.55f;

        for (int i = 0; i < sliderLabels.Length; i++)
        {
            float sliderY = 0.35f - i * 0.1f;

            float labelScale = 0.008f;
            _text.DrawText(sliderLabels[i], sliderBaseX + (sliderWidth - TextHelper.MeasureWidth(sliderLabels[i], labelScale)) / 2f, sliderY + 0.055f, labelScale, 0.6f, 0.6f, 0.7f);

            _text.DrawQuad(sliderBaseX, sliderY - 0.015f, sliderWidth, 0.03f, 0.18f, 0.18f, 0.22f, 1f);

            float t = (sliderValues[i] - sliderMins[i]) / (sliderMaxs[i] - sliderMins[i]);
            t = MathHelper.Clamp(t, 0f, 1f);
            _text.DrawQuad(sliderBaseX, sliderY - 0.015f, sliderWidth * t, 0.03f, 0.3f, 0.5f, 0.8f, 1f);

            _text.DrawQuad(sliderBaseX + sliderWidth * t - 0.008f, sliderY - 0.025f, 0.016f, 0.05f, 0.9f, 0.9f, 0.9f, 1f);

            string valText = FormatSliderValue(i, sliderValues[i]);
            _text.DrawText(valText, sliderBaseX + sliderWidth + 0.02f, sliderY, 0.008f, 0.8f, 0.8f, 0.8f);
        }

        UpdatePreviewTexture();

        float previewX = 0.28f;
        float previewY = 0.55f;
        float previewSize = 0.38f;

        _text.DrawQuad(previewX - 0.005f, previewY - previewSize - 0.005f, previewSize + 0.01f, previewSize + 0.01f, 0.1f, 0.1f, 0.1f, 1f);

        _gl.BindTexture(TextureTarget.Texture2D, _previewTexture);
        DrawTexturedQuad(previewX, previewY - previewSize, previewSize, previewSize);
        _gl.BindTexture(TextureTarget.Texture2D, 0);

        string previewLabel = "PREVIEW";
        float plScale = 0.008f;
        _text.DrawText(previewLabel, previewX + (previewSize - TextHelper.MeasureWidth(previewLabel, plScale)) / 2f, previewY + 0.01f, plScale, 0.5f, 0.5f, 0.6f);

        DrawButton("BACK", -0.35f, -0.7f, 0.25f, 0.07f, 0.4f, 0.4f, 0.5f, time);
        DrawButton("CREATE", 0.1f, -0.7f, 0.25f, 0.07f, 0.2f, 0.6f, 0.3f, time);
    }

    private unsafe void RenderMultiplayerConnect(float time)
    {
        string header = "MULTIPLAYER";
        float headerScale = 0.022f;
        _text.DrawText(header, -TextHelper.MeasureWidth(header, headerScale) / 2f, 0.65f + _text.LineHeight(headerScale) / 2f, headerScale, 0.9f, 0.9f, 0.9f);

        _text.DrawQuad(-0.38f, -0.5f, 0.76f, 1.0f, 0.15f, 0.15f, 0.2f, 0.8f);

        float labelScale = 0.009f;
        _text.DrawText("IP ADDRESS", -0.35f, 0.16f, labelScale, 0.6f, 0.6f, 0.7f);

        DrawInputField(ConnectIp, -0.35f, 0.02f, 0.7f, 0.09f, ConnectIpFocused);

        _text.DrawText("PORT", -0.35f, 0.05f, labelScale, 0.6f, 0.6f, 0.7f);

        DrawInputField(ConnectPort, -0.35f, -0.09f, 0.7f, 0.09f, ConnectPortFocused);

        DrawButton("CONNECT", -0.2f, -0.3f, 0.4f, 0.09f, 0.3f, 0.6f, 0.3f, time);
        DrawButton("HOST GAME", -0.2f, -0.42f, 0.4f, 0.09f, 0.4f, 0.4f, 0.7f, time);

        if (!string.IsNullOrEmpty(MultiplayerStatus))
        {
            float statusScale = 0.009f;
            _text.DrawText(MultiplayerStatus, -TextHelper.MeasureWidth(MultiplayerStatus, statusScale) / 2f, -0.55f, statusScale, 0.9f, 0.7f, 0.4f);
        }

        DrawButton("BACK", -0.35f, -0.7f, 0.25f, 0.07f, 0.4f, 0.4f, 0.5f, time);
    }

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
            DrawSlider(sliderX, ry, sliderW, rowH, (Settings.LodDistance - 2f) / 14f);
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
            2 => $"{value:F2}",
            3 => $"{value:F2}",
            4 => $"{value:F2}",
            5 => $"{value:F0}",
            6 => $"{value:F0}",
            _ => $"{value:F2}"
        };
    }

    private unsafe void UpdatePreviewTexture()
    {
        if (!_previewTextureDirty && _preview.Pixels != null) return;

        if (_preview.Pixels == null || _preview.IsDirty)
            _preview.Regenerate();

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

    public void Dispose()
    {
        _gl.DeleteVertexArray(_hudVao);
        _gl.DeleteBuffer(_hudVbo);
        _gl.DeleteProgram(_hudProgram);

        _gl.DeleteVertexArray(_previewVao);
        _gl.DeleteBuffer(_previewVbo);
        _gl.DeleteProgram(_previewProgram);

        _gl.DeleteTexture(_previewTexture);
    }
}
