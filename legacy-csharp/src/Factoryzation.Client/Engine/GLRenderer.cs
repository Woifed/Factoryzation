using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using Silk.NET.Input;
using StbImageSharp;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
using Factoryzation.Common.Items;
using Factoryzation.Common.Math;
using Factoryzation.Common.Ecs;
using Factoryzation.Game.Ecs;
using Factoryzation.Engine.Rendering;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public sealed class GLRenderer : IDisposable
{
    private GL _gl = null!;
    private WorldShader? _worldShader;

    private ChunkRenderer? _chunkRenderer;
    private FallingBlockRenderer? _fallingBlockRenderer;
    private DroppedItemBatchRenderer? _droppedItemRenderer;
    private CrosshairRenderer? _crosshairRenderer;
    private BlockHighlightRenderer? _blockHighlightRenderer;
    private PlayerWireframeRenderer? _playerRenderer;
    private SunRenderer? _sunRenderer;
    private AfterimageRenderer? _afterimageRenderer;
    private BlurRenderer? _blurRenderer;
    private HudRenderer? _hudRenderer;
    private GrassRenderer? _grassRenderer;

    private SceneFbo? _sceneFbo;
    private TextureAtlas? _atlas;
    private Frustum _frustum;
    private ModelTextureRegistry? _textureRegistry;

    // Отдельная GL-текстура кристалла (Textures/crystal.png, 32×32). Не лежит
    // в атласе: TextureAtlas берёт tileSize = max по всем текстурам, и файл
    // 32×32 раздувал бы тайлы всех блоков 16×16 до 32×32 («дыра» в текстурах).
    // Создаётся через ModelTextureRegistry.
    private uint _crystalTexture;
    public uint CrystalTexture => _crystalTexture;

    private bool _wireframeMode;
    private double _lastGrassRebuildTime;
    private const double GrassRebuildCooldown = 0.5;
    public int GrassDistance { get; set; }
    // Пропускаем rebuild травы, если камера не сдвинулась на блок и кадровый
    // cooldown не истёк. Полный Rebuild сканирует до (GrassDistance*64)^2 блоков
    // — это даёт заметный спайк кадра, даже если ничего не изменилось.
    private int _lastGrassBlockX = int.MinValue;
    private int _lastGrassBlockZ = int.MinValue;
    private Frustum _grassFrustum;
    public float WorldSaturation { get; set; } = 1.4f;
    private Vector3 _cameraPos;

    internal const int MaxPointLights = 16;
    private readonly float[] _pointLightPosData = new float[MaxPointLights * 3];
    private readonly float[] _pointLightColorData = new float[MaxPointLights * 3];
    private readonly float[] _pointLightRadiusData = new float[MaxPointLights];
    private int _pointLightCount;

    public void SetPointLights(ReadOnlySpan<Vector3> positions, ReadOnlySpan<float> radii, ReadOnlySpan<Vector3> colors)
    {
        int count = System.Math.Min(System.Math.Min(positions.Length, colors.Length), MaxPointLights);
        for (int i = 0; i < count; i++)
        {
            _pointLightPosData[i * 3] = positions[i].X;
            _pointLightPosData[i * 3 + 1] = positions[i].Y;
            _pointLightPosData[i * 3 + 2] = positions[i].Z;
            _pointLightColorData[i * 3] = colors[i].X;
            _pointLightColorData[i * 3 + 1] = colors[i].Y;
            _pointLightColorData[i * 3 + 2] = colors[i].Z;
            _pointLightRadiusData[i] = radii[i];
        }
        _pointLightCount = count;
    }

    private void ApplyPointLights(WorldShader shader)
    {
        shader.SetPointLights(_pointLightPosData, _pointLightRadiusData, _pointLightColorData, _pointLightCount);
    }

    public TextureAtlas? Atlas => _atlas;
    public ModelTextureRegistry? TextureRegistry => _textureRegistry;

    private float[] _holePosData = new float[BulletHoles.Max * 3];
    private float[] _holeNormalData = new float[BulletHoles.Max * 3];
    private float[] _holeAgeData = new float[BulletHoles.Max];

    public void Initialize(GL gl)
    {
        _gl = gl;

        _gl.Enable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.CullFace);
        _gl.CullFace(TriangleFace.Back);
        _gl.FrontFace(FrontFaceDirection.Ccw);
        _gl.ClearColor(0.74f, 0.86f, 0.96f, 1.0f);

        _worldShader = new WorldShader(_gl);

        _chunkRenderer = new ChunkRenderer(_gl);
        _chunkRenderer.Initialize();

        _fallingBlockRenderer = new FallingBlockRenderer(_gl);
        _fallingBlockRenderer.Initialize();

        _textureRegistry = new ModelTextureRegistry();
        _textureRegistry.Initialize(_gl);

        _droppedItemRenderer = new DroppedItemBatchRenderer(_gl);
        _droppedItemRenderer.Initialize();

        _crosshairRenderer = new CrosshairRenderer(_gl);
        _crosshairRenderer.Initialize();

        _blockHighlightRenderer = new BlockHighlightRenderer(_gl);
        _blockHighlightRenderer.Initialize();

        _playerRenderer = new PlayerWireframeRenderer(_gl);
        _playerRenderer.Initialize();

        _sunRenderer = new SunRenderer(_gl);
        _sunRenderer.Initialize();

        _afterimageRenderer = new AfterimageRenderer(_gl);
        _afterimageRenderer.Initialize();

        _blurRenderer = new BlurRenderer(_gl);
        _blurRenderer.Initialize();

        _sceneFbo = new SceneFbo(_gl);

        _grassRenderer = new GrassRenderer(_gl);

        _atlas = new TextureAtlas();

        byte[] waterData = WaterTexture.Generate(16);
        byte[] lavaData = LavaTexture.Generate(16);

        // Геометрия кристалла (bbmodel → чанковый меш). Текстура модели —
        // регистрируется через ModelTextureRegistry.
        CrystalBlockBaker.BakeGeometry(_textureRegistry);

        _atlas.Load(_gl, AtlasConfig.TexturePaths, 3, [
            (waterData, 16),
            (lavaData, 16)
        ]);
        AtlasConfig.Configure(_atlas!.Columns, _atlas.Rows);

        // Register crystal texture via registry (will be loaded from file if external, or from embedded data)
        _crystalTexture = _textureRegistry.GetOrLoadTexture("crystal");
        _droppedItemRenderer!.CrystalTexture = _crystalTexture;

        _hudRenderer = new HudRenderer(_gl);
        _hudRenderer.Initialize(_atlas, _crystalTexture);
    }

    public void SetClearColor(float r, float g, float b)
    {
        _gl.ClearColor(r, g, b, 1.0f);
    }

    public void SetWireframeMode(bool enabled)
    {
        _wireframeMode = enabled;
    }

    public unsafe void UploadChunkMesh(Vector3Int coord, ChunkMeshData mesh)
    {
        _chunkRenderer!.UploadChunkMesh(coord, mesh);
    }

    public void DestroyChunkBuffer(Vector3Int coord)
    {
        _chunkRenderer!.DestroyChunkBuffer(coord);
    }

    /// <summary>Полный сброс всех GPU-мешей (например, после смены клиентского
    /// пространства обфускации). И LOD-0, и LOD>0 буферы — все они висят в
    /// старых координатах.</summary>
    public void DestroyAllChunkBuffers()
    {
        if (_chunkRenderer == null) return;
        foreach (var coord in _chunkRenderer.GetAllCoords())
        {
            _chunkRenderer.DestroyChunkBuffer(coord);
        }
    }

    public void UpdateGrassTrail(ReadOnlySpan<EntityTrailEntry> entities, Vector3 playerPos, float dt)
    {
        if (GrassDistance <= 0) return;
        _grassRenderer?.UpdateTrail(entities, playerPos, dt);
    }

    // Трава перестраивается инкрементально: только когда игрок пересёк границу
    // чанка (32 блока). Раньше rebuild запускался каждые GrassRebuildCooldown
    // секунд при ЛЮБОМ сдвиге на блок и сканировал до (GrassDistance*64)^2
    // блоков на главном потоке — это давало спайки ~80-180 мс, спрятанные внутри
    // Render.PrePass (см. профайлер: период ~5 с, средний кадр 2-4 мс).
    // Теперь триггер = смена чанка игрока, а не "любое движение", и трава
    // редко меняется чаще раза в секунду даже при беге.
    private int _lastGrassChunkX = int.MinValue;
    private int _lastGrassChunkZ = int.MinValue;

    public void RebuildGrass(Func<int, int, int, BlockId> getWorldBlock, double currentTime, int centerX, int centerZ, Vector3 cameraPos)
    {
        if (GrassDistance <= 0) return;
        if (currentTime - _lastGrassRebuildTime < GrassRebuildCooldown) return;
        int chunkX = centerX >> 5;   // 32 = chunk size
        int chunkZ = centerZ >> 5;
        if (chunkX == _lastGrassChunkX && chunkZ == _lastGrassChunkZ && _grassFrustum == _frustum) return;
        _lastGrassChunkX = chunkX;
        _lastGrassChunkZ = chunkZ;
        _lastGrassBlockX = centerX;
        _lastGrassBlockZ = centerZ;
        _grassFrustum = _frustum;
        _lastGrassRebuildTime = currentTime;
        _grassRenderer?.Rebuild(getWorldBlock, centerX, centerZ, GrassDistance * 32, _frustum, cameraPos);
    }

    public unsafe void Render(Matrix4x4 view, Matrix4x4 projection, Vector3 lightDir, Vector3 atmosphereColor, float atmosphereDistance, float time, float ambient, float diffuse, Vector3 skyColor, Vector3 sunsetColor, Vector3 zenithColor, bool renderSun = true, float rainBlur = 0f, Vector3 playerPos = default, float fogDensity = 0f, Vector3 fogColor = default, float fogStart = 0f)
    {
        _sceneFbo!.Bind();
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

        if (renderSun)
            _sunRenderer!.Render(view, projection, lightDir, skyColor, sunsetColor, zenithColor);

        _worldShader!.Use();

        var model = Matrix4x4.Identity;
        _worldShader.SetModel(model);
        _worldShader.SetView(view);
        _worldShader.SetProjection(projection);
        _worldShader.SetLightDir(lightDir);
        _worldShader.SetAtmosphereColor(atmosphereColor);
        _worldShader.SetAtmosphereDistance(atmosphereDistance);
        Matrix4x4.Invert(view, out var invViewMain);
        _cameraPos = invViewMain.Translation;
        _worldShader.SetCameraPos(_cameraPos);
        _worldShader.SetAtlas(0);
        _worldShader.SetTime(time);
        _worldShader.SetAmbient(ambient);
        _worldShader.SetDiffuse(diffuse);
        _worldShader.SetRainBlur(rainBlur);
        _worldShader.SetSaturation(WorldSaturation);
        _worldShader.SetFogDensity(fogDensity);
        _worldShader.SetFogColor(fogColor);
        _worldShader.SetFogStart(fogStart);

        int holeCount = BulletHoles.Count;
        if (holeCount > 0)
        {
            BulletHoles.CopyTo(_holePosData, _holeNormalData, _holeAgeData);
            _worldShader.SetHoleData(_holePosData, _holeNormalData, _holeAgeData, holeCount);
        }
        else
        {
            _worldShader.SetHoleCount(0);
        }

        ApplyPointLights(_worldShader);

        _atlas?.Bind(TextureUnit.Texture0);
        // Текстура кристалла на unit 1: фрагменты с маркером (-1,-1) в UV2
        // сэмплируют uModelTex вместо атласа.
        _gl.ActiveTexture(TextureUnit.Texture1);
        _gl.BindTexture(TextureTarget.Texture2D, _crystalTexture);
        _worldShader.SetModelTexture(1);

        var viewProj = view * projection;
        _frustum.Update(viewProj);

        _gl.BindVertexArray(0);

        _gl.PolygonMode(GLEnum.FrontAndBack, _wireframeMode ? GLEnum.Line : GLEnum.Fill);

        _worldShader.SetIsOpaque(true);
        _gl.Disable(EnableCap.Blend);
        _gl.DepthMask(true);
        _chunkRenderer!.DrawOpaque(_frustum, playerPos);

        _worldShader.SetIsOpaque(false);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        _gl.DepthMask(false);
        _gl.DepthFunc(DepthFunction.Lequal);
        _chunkRenderer.DrawTransparent(_frustum, playerPos);

        if (GrassDistance > 0 && _grassRenderer != null)
        {
            float grassBrightness = 1.0f - MathHelper.Clamp((ambient - 0.03f) / (0.4f - 0.03f), 0f, 1f) * 0.3f;
            _grassRenderer.Render(view, projection, lightDir, time, Vector3.UnitX, playerPos, WorldSaturation, ambient, diffuse, grassBrightness, fogDensity, fogColor, fogStart, _pointLightCount, _pointLightPosData, _pointLightRadiusData, _pointLightColorData);
        }

        _gl.PolygonMode(GLEnum.FrontAndBack, GLEnum.Fill);

        _gl.BindVertexArray(0);
        _gl.DepthMask(true);
        _gl.DepthFunc(DepthFunction.Less);
        _gl.Disable(EnableCap.Blend);

        _sceneFbo.BlitDepth();
    }

    public void RenderFallingBlocks(Matrix4x4 view, Matrix4x4 projection, Vector3 lightDir, Vector3 atmosphereColor, float atmosphereDistance, float time, IReadOnlyList<FallingBlock> blocks, float ambient, float diffuse, float rainBlur = 0f)
    {
        _fallingBlockRenderer!.Render(_worldShader!, _atlas, view, projection, lightDir, atmosphereColor, atmosphereDistance, time, blocks, ambient, diffuse, rainBlur, _pointLightCount, _pointLightPosData, _pointLightRadiusData, _pointLightColorData);
    }

    public void RenderDroppedItems(Matrix4x4 view, Matrix4x4 projection, Vector3 lightDir, Vector3 atmosphereColor, float atmosphereDistance, float time, IReadOnlyList<CDroppedItemRender> items, float ambient, float diffuse, float rainBlur = 0f)
    {
        _droppedItemRenderer!.Render(_worldShader!, _atlas, view, projection, lightDir, atmosphereColor, atmosphereDistance, time, items, ambient, diffuse, rainBlur, _pointLightCount, _pointLightPosData, _pointLightRadiusData, _pointLightColorData);
    }

    public void RenderCrosshair()
    {
        _crosshairRenderer!.Render();
    }

    public void RenderBlockHighlight(Matrix4x4 view, Matrix4x4 projection, Vector3 blockPos, ReadOnlySpan<Vector3> wireframe)
    {
        _blockHighlightRenderer!.Render(view, projection, blockPos, wireframe);
    }

    public void RenderPlayer(Matrix4x4 view, Matrix4x4 projection, Vector3 center, Vector3 size, Vector3 color)
    {
        _playerRenderer!.Render(view, projection, center, size, color);
    }

    public void RenderSun(Matrix4x4 view, Matrix4x4 projection, Vector3 sunDir, Vector3 skyColor, Vector3 sunsetColor, Vector3 zenithColor)
    {
        _sunRenderer!.Render(view, projection, sunDir, skyColor, sunsetColor, zenithColor);
    }

    public void RenderAfterimage(float intensity, float aspectRatio)
    {
        _afterimageRenderer!.Render(intensity, aspectRatio);
    }

    public void Resize(int width, int height)
    {
        _sceneFbo!.Initialize(width, height);
    }

    public void PresentBlur(float rainBlur, float near, float far, float time, float maxRadius = 14f)
    {
        _blurRenderer!.Render(_sceneFbo!, rainBlur, near, far, time, maxRadius);
    }

    public void RenderHotbar(BlockId[] hotbar, int selectedSlot, float miningProgress, float miningTime, int[]? counts = null, ItemId[]? hotbarItems = null, float mouseScreenX = -1f, float mouseScreenY = -1f, int screenW = 1, int screenH = 1)
    {
        _hudRenderer!.RenderHotbar(hotbar, selectedSlot, miningProgress, miningTime, counts, hotbarItems, mouseScreenX, mouseScreenY, screenW, screenH);
    }

    public void RenderWaterOverlay(float alpha)
    {
        _hudRenderer!.RenderWaterOverlay(alpha);
    }

    public void RenderDeathVignette(float alpha)
    {
        _hudRenderer!.RenderDeathVignette(alpha);
    }

    public void RenderInventory(Storage playerStorage, Storage? openStorage, float time, int openScrollOffset, BlockId heldBlock, ItemId heldItem, int heldCount, float mouseScreenX, float mouseScreenY, int screenW, int screenH, Storage? dragStorage = null, System.Collections.Generic.Dictionary<int, int>? dragPreview = null)
    {
        _hudRenderer!.RenderInventory(playerStorage, openStorage, time, openScrollOffset, heldBlock, heldItem, heldCount, mouseScreenX, mouseScreenY, screenW, screenH, dragStorage, dragPreview);
    }

    public void RenderChat(IReadOnlyList<ChatMessage> messages, bool open, string input, float currentTime, int cursorPos, string[] suggestions = null, int selectedIndex = 0)
    {
        _hudRenderer!.RenderChat(messages, open, input, currentTime, cursorPos, suggestions, selectedIndex);
    }

    public void RenderFps(int fps, Vector3 playerPos, int chunkCount, float dayTime, float speed)
    {
        _hudRenderer!.RenderFps(fps, playerPos, chunkCount, dayTime, speed);
    }

    /// <summary>
    /// Создаёт автономную GL-текстуру из PNG-файла — тот же рецепт, что у
    /// текстуры модели фонаря (BlockModelRenderer.LoadTextureFromData):
    /// RGBA, Repeat, Nearest + мипмапы. Используется для кристалла, чья
    /// текстура 32×32 не должна попадать в общий атлас.
    /// </summary>
    private unsafe uint CreateStandaloneTexture(string texturePath)
    {
        byte[] png = File.ReadAllBytes(ResourceLocator.Resolve(texturePath));
        var image = ImageResult.FromMemory(png, ColorComponents.RedGreenBlueAlpha);

        uint tex = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, tex);

        int wrapRepeat = (int)TextureWrapMode.Repeat;
        int filterNearest = (int)TextureMagFilter.Nearest;
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, ref wrapRepeat);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, ref wrapRepeat);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, ref filterNearest);
        _gl.TexParameterI(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, ref filterNearest);

        fixed (byte* ptr = image.Data)
        {
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba,
                (uint)image.Width, (uint)image.Height, 0,
                PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        }

        _gl.GenerateTextureMipmap(tex);
        return tex;
    }

public void Dispose()
    {
        _worldShader?.Dispose();
        _chunkRenderer?.Dispose();
        _fallingBlockRenderer?.Dispose();
        _droppedItemRenderer?.Dispose();
        _crosshairRenderer?.Dispose();
        _blockHighlightRenderer?.Dispose();
        _playerRenderer?.Dispose();
        _sunRenderer?.Dispose();
        _afterimageRenderer?.Dispose();
        _blurRenderer?.Dispose();
        _sceneFbo?.Dispose();
        _grassRenderer?.Dispose();
        _hudRenderer?.Dispose();
        _textureRegistry?.Dispose();
        _atlas?.Dispose();
    }
}
