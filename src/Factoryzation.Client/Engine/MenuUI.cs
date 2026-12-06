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
            // Модальное окно подтверждения удаления перехватывает все клики
            if (_confirmDeleteWorld != null)
            {
                if (HitTest(nx, ny, ConfirmDelBtnX, ConfirmBtnY, ConfirmBtnW, ConfirmBtnH))
                {
                    ConfirmDeleteWorld();
                    return true;
                }
                if (HitTest(nx, ny, ConfirmCancelBtnX, ConfirmBtnY, ConfirmBtnW, ConfirmBtnH))
                {
                    _confirmDeleteWorld = null;
                    return true;
                }
                return true;
            }

            if (HitTest(nx, ny, -0.35f, -0.7f, 0.25f, 0.07f))
            {
                _worldListStatus = null;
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

            // Клик по строке: кнопка DEL — подтверждение удаления, иначе — загрузка мира
            int visible = GetWorldListVisibleCount();
            for (int i = 0; i < visible; i++)
            {
                int idx = _worldListScroll + i;
                if (idx >= SavedWorldNames.Length) break;
                string name = SavedWorldNames[idx];
                float rowY = 0.45f - WorldListRowH * (i + 1);
                if (HitTest(nx, ny, WorldListDelBtnX, rowY + WorldListDelBtnYOff, WorldListDelBtnW, WorldListDelBtnH))
                {
                    _confirmDeleteWorld = name;
                    _worldListStatus = null;
                    return true;
                }
                if (HitTest(nx, ny, WorldListX, rowY, WorldListW, WorldListRowH - 0.008f))
                {
                    LoadSaveName = name;
                    LoadSaveRequested = true;
                    return true;
                }
            }
            // Клик по пустому месту списка — убрать статусное сообщение
            _worldListStatus = null;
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
    }

    public void HandleScroll(float delta)
    {
        if (State == GameState.WorldSelect && _confirmDeleteWorld == null && SavedWorldNames.Length > WorldListMaxVisible)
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
