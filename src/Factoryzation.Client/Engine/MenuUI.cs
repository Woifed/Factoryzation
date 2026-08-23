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

    public string WorldName { get; set; } = "New World";
    public int WorldSeed { get; set; } = 42;
    public string SeedInput { get; set; } = "42";
    public bool SeedFocused { get; set; }
    public string NameInput { get; set; } = "New World";
    public bool NameFocused { get; set; }

    /// <summary>Имена сохранённых миров для экрана выбора (обновляется при входе на экран).</summary>
    public string[] SavedWorldNames { get; private set; } = Array.Empty<string>();
    private int _worldListScroll;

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

    // Настройки генерации мира (синхронизированы с превью)
    public float GenFrequency => _preview.Frequency;
    public float GenHeight => _preview.Height;
    public float GenCaveScale { get; set; } = 1.0f;
    public float GenPersistence => _preview.Persistence;
    public float GenLacunarity => _preview.Lacunarity;
    public int GenOctaves => _preview.Octaves;
    public int GenSeaLevel => _preview.SeaLevel;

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

    public GameSettings Settings { get; set; } = new GameSettings();

    private bool _draggingSettingsSlider;
    private int _draggingSettingsSliderIndex = -1;

    private const float SliderMinFreq = 0.001f;
    private const float SliderMaxFreq = 0.02f;
    private const float SliderMinHeight = 16f;
    private const float SliderMaxHeight = 128f;
    private const float SliderMinCave = 0.0f;
    private const float SliderMaxCave = 3.0f;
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
                RefreshSavedWorlds();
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
                // Всегда предлагаем свежее уникальное имя для нового мира
                WorldName = GenerateUniqueWorldName("New World");
                NameInput = WorldName;
                NameFocused = false;
                SeedFocused = false;
                _preview.Seed = WorldSeed;
                _preview.Regenerate();
                _previewTextureDirty = true;
                return true;
            }

            // Клик по миру в списке — загрузить его
            float listX = -0.35f, listY = -0.45f, listW = 0.70f, rowH = 0.075f;
            int visible = GetWorldListVisibleCount();
            for (int i = 0; i < visible; i++)
            {
                int idx = _worldListScroll + i;
                if (idx >= SavedWorldNames.Length) break;
                float rowY = 0.45f - rowH * (i + 1);
                if (HitTest(nx, ny, listX, rowY, listW, rowH - 0.008f))
                {
                    LoadSaveName = SavedWorldNames[idx];
                    LoadSaveRequested = true;
                    return true;
                }
            }
        }
        else if (State == GameState.CreateWorld)
        {
            // Кнопки режима игры
            if (HitTest(nx, ny, CreateWorldLayout.ModeButtons[0].X, CreateWorldLayout.ModeButtons[0].Y,
                        CreateWorldLayout.ModeBtnW, CreateWorldLayout.ModeBtnH))
            {
                SelectedGameMode = GameMode.Survival;
                return true;
            }
            if (HitTest(nx, ny, CreateWorldLayout.ModeButtons[1].X, CreateWorldLayout.ModeButtons[1].Y,
                        CreateWorldLayout.ModeBtnW, CreateWorldLayout.ModeBtnH))
            {
                SelectedGameMode = GameMode.Creative;
                return true;
            }

            // Поле NAME
            if (HitTest(nx, ny, CreateWorldLayout.NameField.X, CreateWorldLayout.NameField.Y,
                        CreateWorldLayout.NameFieldW, CreateWorldLayout.FieldH))
            {
                NameFocused = true;
                SeedFocused = false;
                return true;
            }
            // Поле SEED
            if (HitTest(nx, ny, CreateWorldLayout.SeedField.X, CreateWorldLayout.SeedField.Y,
                        CreateWorldLayout.SeedFieldW, CreateWorldLayout.FieldH))
            {
                SeedFocused = true;
                NameFocused = false;
                return true;
            }
            // Кнопка RND
            if (HitTest(nx, ny, CreateWorldLayout.RndButton.X, CreateWorldLayout.RndButton.Y,
                        CreateWorldLayout.RndBtnW, CreateWorldLayout.FieldH))
            {
                SeedFocused = true;
                NameFocused = false;
                RandomizeSeed();
                return true;
            }
            SeedFocused = false;
            NameFocused = false;

            // BACK
            if (HitTest(nx, ny, CreateWorldLayout.BackBtn.X, CreateWorldLayout.BackBtn.Y,
                        CreateWorldLayout.BigBtnW, CreateWorldLayout.BigBtnH))
            {
                State = GameState.WorldSelect;
                return true;
            }

            // CREATE WORLD
            if (HitTest(nx, ny, CreateWorldLayout.CreateBtn.X, CreateWorldLayout.CreateBtn.Y,
                        CreateWorldLayout.CreateBtnW, CreateWorldLayout.BigBtnH))
            {
                ApplyNameInput();
                // Гарантируем, что CREATE всегда создаёт НОВЫЙ мир (не перезаписывает и не загружает существующий)
                WorldName = GenerateUniqueWorldName(string.IsNullOrWhiteSpace(WorldName) ? "New World" : WorldName);
                NameInput = WorldName;
                StartGameRequested = true;
                StartGameSeed = WorldSeed;
                return true;
            }

            // Слайдеры (совпадают с RenderCreateWorld)
            float sliderPad = 0.03f;
            float[] sliderMins = [SliderMinFreq, SliderMinHeight, SliderMinCave, SliderMinPersistence, SliderMinLacunarity, SliderMinSeaLevel, SliderMinOctaves];
            float[] sliderMaxs = [SliderMaxFreq, SliderMaxHeight, SliderMaxCave, SliderMaxPersistence, SliderMaxLacunarity, SliderMaxSeaLevel, SliderMaxOctaves];

            for (int i = 0; i < 7; i++)
            {
                float sliderY = CreateWorldLayout.SliderTop - i * CreateWorldLayout.SliderStep;
                if (HitTest(nx, ny,
                            CreateWorldLayout.SliderTrackX - sliderPad,
                            sliderY - CreateWorldLayout.SliderBarH / 2f - 0.025f,
                            CreateWorldLayout.SliderTrackW + sliderPad * 2,
                            CreateWorldLayout.SliderBarH + 0.09f))
                {
                    float t = (nx - CreateWorldLayout.SliderTrackX) / CreateWorldLayout.SliderTrackW;
                    t = MathHelper.Clamp(t, 0f, 1f);
                    float val = sliderMins[i] + t * (sliderMaxs[i] - sliderMins[i]);
                    ApplySliderValue(i, val);
                    _previewTextureDirty = true;
                    return true;
                }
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
                    Settings.LodDistance = (int)(2 + t * 126);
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
        _draggingSettingsSlider = false;
        _draggingSettingsSliderIndex = -1;
    }

    public void HandleScroll(float delta)
    {
        if (State == GameState.WorldSelect && SavedWorldNames.Length > WorldListMaxVisible)
        {
            _worldListScroll -= (int)MathF.Sign(delta);
            _worldListScroll = System.Math.Clamp(_worldListScroll, 0, SavedWorldNames.Length - WorldListMaxVisible);
        }
    }

    public void RandomizeSeed()
    {
        int seed = Random.Shared.Next();
        SeedInput = seed.ToString();
        ApplySeedInput();
    }

    public bool ApplySeedInput()
    {
        if (int.TryParse(SeedInput, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int seed))
        {
            WorldSeed = seed;
            _preview.Seed = seed;
            _previewTextureDirty = true;
            return true;
        }
        return false;
    }

    /// <summary>Применить введённое имя мира из текстового поля.</summary>
    public void ApplyNameInput()
    {
        string trimmed = (NameInput ?? "").Trim();
        WorldName = trimmed.Length > 0 ? trimmed : "New World";
    }

    /// <summary>Если имя уже занято — добавить суффикс " (2)", " (3)" и т.д.</summary>
    public static string GenerateUniqueWorldName(string baseName)
    {
        baseName = (baseName ?? "").Trim();
        if (baseName.Length == 0) baseName = "New World";
        try
        {
            if (!WorldSaveManager.SaveExists(baseName))
                return baseName;
            for (int i = 2; i < 1000; i++)
            {
                string candidate = $"{baseName} ({i})";
                if (!WorldSaveManager.SaveExists(candidate))
                    return candidate;
            }
        }
        catch { }
        // fallback — добавить случайный суффикс
        return $"{baseName} {Random.Shared.Next(1000, 9999)}";
    }

    private const int WorldListMaxVisible = 12;
    private int GetWorldListVisibleCount()
        => System.Math.Min(WorldListMaxVisible, SavedWorldNames.Length - _worldListScroll);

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

    // ==================================================================
    //  Раскладка экрана создания мира (единый источник для рендера и хит-тестов)
    // ==================================================================
    private static class CreateWorldLayout
    {
        public const float PanelLeft = -0.92f;
        public const float PanelRight = 0.92f;
        public const float PanelTop = 0.92f;
        public const float PanelBottom = -0.92f;

        public static readonly Vector2[] ModeButtons =
        {
            new(-0.90f, 0.62f), // SURVIVAL
            new(-0.46f, 0.62f), // CREATIVE
        };
        public const float ModeBtnW = 0.42f;
        public const float ModeBtnH = 0.10f;

        public static readonly Vector2 NameField = new(-0.90f, 0.28f);
        public const float NameFieldW = 0.40f;
        public const float FieldH = 0.09f;

        public static readonly Vector2 SeedField = new(-0.46f, 0.28f);
        public const float SeedFieldW = 0.26f;
        public static readonly Vector2 RndButton = new(-0.17f, 0.28f);
        public const float RndBtnW = 0.10f;

        public const float SliderPanelX = -0.90f;
        public const float SliderPanelW = 0.90f;
        public const float SliderTrackX = -0.76f;
        public const float SliderTrackW = 0.56f;
        public const float SliderValueX = -0.17f;
        public const float SliderStep = 0.115f;
        public const float SliderTop = 0.14f;
        public const float SliderBarH = 0.024f;

        public const float PreviewX = 0.12f;
        public const float PreviewTop = 0.80f;
        public const float PreviewSize = 0.46f;
        public const float PreviewLabelY = 0.84f;

        public static readonly Vector2 BackBtn = new(-0.90f, -0.86f);
        public static readonly Vector2 CreateBtn = new(0.30f, -0.86f);
        public const float BigBtnW = 0.26f;
        public const float CreateBtnW = 0.60f;
        public const float BigBtnH = 0.09f;
    }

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
