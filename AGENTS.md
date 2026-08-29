# AGENTS.md - Factoryzation

## Repository Overview
C# game project (Minecraft + Factorio hybrid) built with .NET 10, Silk.NET (OpenGL + GLFW), and Arch ECS.

## Tech Stack
- **.NET 10** (`net10.0`)
- **Silk.NET 2.22.0** — OpenGL, Windowing, Input (GLFW backend)
- **Arch 2.1.0** — ECS framework
- **StbImageSharp** — texture loading

## Project Structure (многослойная архитектура)
```
Factoryzation.slnx
src/
  Factoryzation.Common/        ← ОБЩЕЕ: домен, общий для клиента и сервера
    Math/                        Fix64/FixMath/Vector3Int (фиксированная математика)
    Ecs/Components/              ECS-компоненты Arch (CPosition, CHealth, ...)
    Networking/                  PlayerCommand.cs — протокол пакетов; PendingBlockChangeTracker
    World/                       BlockId/BlockData/BlockRegistry, Chunk, hitboxes,
                                 MeshBuilder/ChunkMesher (CPU-геометрия), AtlasConfig
    World/Blocks/                определения блоков (38 шт.)
    World/Strategies/            mesh-стратегии блоков
    Items/                       ItemRegistry, Inventory, Storage
  Factoryzation.Engine/        ← ДВИЖОК: переиспользуемая GL/аудио инфраструктура (без игровой логики)
    Rendering/                   ShaderProgram, TextureAtlas, Font, Frustum, SceneFbo ...
    Audio/                       AudioManager (NAudio)
    Diagnostics/                 Profiler, GpuProfiler
  Factoryzation.Game/          ← ИГРА: симуляция и правила
    World/                       VoxelWorld, генераторы (terrain/caves/ores), TreeGrowthManager ...
    Ecs/                         WorldFacade + Systems (Movement, Collision, Gravity, CameraSync...)
    Content/                     Chat, WorldSaveManager, SprayPattern, GameSettings ...
  Factoryzation.Server/        ← СЕРВЕР: сетевой транспорт + авторитетные сервисы хоста
    Networking/MultiplayerPeer.cs  LiteNetLib peer (обе роли), координатная обфускация
    Hosting/                       ChunkBroadcastTracker, BlockBroadcastSuppressor,
                                   NewPlayerQueue, ServerStateDeltaHistory — серверная
                                   политика, готовая к headless-exe
  Factoryzation.Client/        ← КЛИЕНТ (exe): представление и ввод
    Program.cs                   entry point, native DLL resolver (glfw3.dll embedded)
    Engine/                      Game.cs (+partial-файлы), GLRenderer, HUD, MenuUI, рендереры
    Models/                      bbmodel загрузка/рендер (WeaponRenderer, TracerRenderer ...)
    Shaders/, Textures/, Models/, Fonts/, Sounds/, spray_patterns/   ← ассеты (runtime load)
```
Зависимости строго вниз: Client → {Server, Game, Engine, Common}; Server → {Game, Engine, Common}; Game → {Engine, Common}; Engine → Common. Common ни на кого не ссылается.

## Build & Publish

### Single-file exe (recommended for distribution)
```bash
dotnet publish src/Factoryzation.Client/Factoryzation.Client.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```
Output: `publish/Factoryzation.Client.exe` (~38 MB, single-file self-contained)
`Shaders/`, `Textures/`, `Models/`, `Fonts/`, `Sounds/`, `spray_patterns/` must be alongside the exe (loaded at runtime from disk).

### Framework-dependent (small exe, requires .NET 10 runtime)
```bash
dotnet publish src/Factoryzation.Client/Factoryzation.Client.csproj -c Release -o publish
```
Output: `publish/Factoryzation.Core.exe` (~160 KB) + DLLs + Shaders/ + Textures/ + Models/

### Debug build (from IDE / `dotnet run`)
```bash
dotnet run --project src/Factoryzation.Client/Factoryzation.Client.csproj
```

## Key Notes

### Native DLL Resolver (Program.cs)
GLFW (`glfw3.dll`) is embedded as a resource (`EmbeddedResource` in csproj) and extracted to `AppContext.BaseDirectory` at startup. The `DllImportResolver` and `AssemblyLoadContext.ResolvingUnmanagedDll` event are used as fallbacks to search for native libraries in:
- `AppContext.BaseDirectory`
- `runtimes/win-x64/native/`
- `%TEMP%/.net/<app>/<hash>/` (single-file extraction dirs)

### Silk.NET + Single-file
- `Silk.NET.Windowing.Glfw` package is REQUIRED in csproj — without it, `Window.Create` throws `PlatformNotSupportedException` (GlfwPlatform not applicable)
- `glfw3.dll` must be placed in the project root (`src/Factoryzation.Client/glfw3.dll`, already in `.gitignore`) and declared as `<EmbeddedResource LogicalName="Factoryzation.Client.glfw3.dll">` in csproj
- `IncludeNativeLibrariesForSelfExtract=true` is REQUIRED — without it, Silk.NET cannot find `glfw3.dll` at runtime
- At startup, `Program.cs` extracts the embedded `glfw3.dll` to `AppContext.BaseDirectory` BEFORE `Window.Create` is called
- `Shaders/`, `Textures/`, `Models/` must be on disk — they are loaded via `File.ReadAllText` / `File.ReadAllBytes`

### Resource Loading Pattern
Files are loaded from `AppContext.BaseDirectory` first, then fallback to project directory (`../../..`) for dev builds. See `ShaderHelper.LoadSource()` (Engine), `TextureAtlas.FindTexturePath()` (Engine), `ResourceLocator.Resolve()` (Engine), used by Client loaders.

"## Code Style / Enforcement
- TreatWarningsAsErrors=true для Common/Engine/Game/Server (src/Directory.Build.props). Клиент пока переопределяет alse из-за nullable-долга (~63 CS8602) — исправляются постепенно.
- Блоки регистрируются ЯВНО в Factoryzation.Common.World.AllBlocks (не рефлексией): новый блок обязан попасть в список.
- Загрузка ассетов — только через Engine.ResourceLocator.TryResolve/Resolve.
- Ввод: клиентский слой опрашивает устройства в InputSnapshot, перевод в CMoveInput — только PlayerInputSystem.ApplyLocalInput (полёт/двойной пробел живут там).
- Game/VoxelWorld/HudRenderer/MenuUI разложены на partial-файлы по ответственности (Streaming/Meshing/Generation/Blocks/Client; Icons/Hotbar/Inventory/Chat; Widgets/Pause/CreateWorld/Multiplayer/WorldSelect).
- Полный сплит MultiplayerPeer на HostPeer/ClientPeer классы отложен до появления runtime-тестов неткода: почти каждый метод ветвится по _isHost; сейчас общая координатная обфускация уже вынесена в CoordObfuscator.
- **bbmodel-блоки** (Crystal): геометрия печётся клиентом при старте (`CrystalBlockBaker` → `Common.World.BlockModelGeometry`). Текстура модели — **отдельная GL-текстура** `Textures/crystal.png`, создаваемая в `GLRenderer.CreateStandaloneTexture` по рецепту текстуры фонаря (`BlockModelRenderer.LoadTextureFromData`); в атласе её НЕТ. Причина: `TextureAtlas.Load` берёт `tileSize = max(всех размеров)` — файл 32×32 раздувает тайлы всех блоков 16×16 до 32×32 («дыра» в каждой ячейке). Механизм: вершины кристалла несут сырые UV модели + маркер `(-1,-1)` в UV2 (`CrystalMeshStrategy`), фрагментный шейдер по маркеру сэмплирует `uModelTex` (unit 1) вместо атласа; иконки HUD и дроп кристалла рисуются отдельной привязкой той же текстуры. Ориентация крепления к грани — вариант 0..5, выбирается при установке в `Game.Mining` по нормали грани; меш строит `CrystalMeshStrategy`. Новый блок такой схемы обязан: BlockId + определение в `AllBlocks` + запись в пекаре клиента; его PNG-текстура НЕ должна попадать в `AtlasConfig.TexturePaths`, если размер ≠ 16×16.

## Warnings"
- Nullable dereference warnings (CS8602) in Game partials — known, not blocking (~79 total, pre-existing)

## Multiplayer World Streaming (Server-Authoritative)
В мультиплеере мир генерирует ТОЛЬКО хост (сервер). Клиент **вообще не имеет генератора** — `VoxelWorld.CreateClientWorld()` (вызывается из `Game.StartGame` при `_isMultiplayer && !_isHost`) создаёт мир с `_generator == null`, поэтому `GetSurfaceHeight`/`GenerateChunk`/`GenerateLodChunk` на клиенте физически недоступны. Seed мира клиенту неизвестен.

### Координатная обфускация (per-player, ротируемая)
- Хост каждому игроку выдаёт **персональный случайный offset** (чанк-выровненный, кратен `Chunk.Size=32`), ротируется раз в 5 минут (`CoordOffsetRangeXZ=10000`). Все позиции/чанки/выстрелы/дропы, отправляемые клиенту, складываются с его offset; обратный пакет клиента → вычитается. **КРИТИЧНО**: offset **чётко кратен 32** — иначе `SendChunkData` (Round до чанка) и дех-обфускация блоков (сырой offset) разойдутся → мир «моргает» (приходят чанки чужого мира поверх своих).
- **КРИТИЧНО #2: вертикаль (Y) НЕ обфусцируется никогда** (`RandomCoordOffset` возвращает Y=0). Мир жёстко ограничен по высоте (`MinChunkY=-2..MaxChunkY=3`, всего 6 слоёв чанков): любой ненулевой Y-сдвиг выносит серверные слои за границу клиентского мира — чанки приходят и даже мешатся, но `GetBlock` вне диапазона возвращает Air → коллизии исчезают → клиент проваливается сквозь «незагруженные» чанки (спавн при этом тоже уезжает по Y на ±256). Горизонтальная плоскость не ограничена — обфусцируется только она.
- Счётчик ротаций `MultiplayerPeer.CoordOffsetVersion` — на клиенте каждый кадр сравнивается с `_lastCoordOffsetVersion`; при смене клиент полностью сбрасывает пространство: `world.ClearClientSpace()` (очищает `_chunks`/`_chunkLod`/`_expectedServerChunks`/очереди), `renderer.DestroyAllChunkBuffers()`, `world.InvalidateClientChunkCache()`. Иначе рендер показывает наложение двух миров.

### Пакеты
`PlayerCommand.cs` / `MultiplayerPeer.cs`: `ServerConfig` (id=16, серверный SimulationDistance), `ChunkData` (id=18, RLE-сжатые `uint[]` вокселей), `BlockChange` (id=5, **двусторонний** — клиент → хост = предложение, хост → клиент = авторитетное подтверждение), `ServerState` (id=12, позиции/velocity/grounded/dead всех игроков с offset'ами), `Respawn` (id=11), `Shot`, `ItemDrop`, `Damage`, `Death`, `Action`, `SpawnRequest`, `JumpEvent`, `Chat`, `AssignId`, `PlayerLeft`. Пакета `ChunkRequest` (клиент → хост) нет: клиент ничего не запрашивает, сервер сам решает, что рассылать.

### Жизненный цикл изменения блока (anti-flicker)
1. Клиент киркой ломает блок → `Game.Mining` шлёт `BlockChange` на хост + локально заносит позицию в `_pendingBlocks` (`PendingBlockChangeTracker`, блокирует повторную отправку).
2. Хост принимает пакет → `Game.cs OnUpdate` → `ApplyClientBlockChange` (валидация дистанции ≤ 8, типа блока, Y-границ) → применяет к миру хоста, **подавляет ретрансляцию через `_broadcastSuppressor` (`BlockBroadcastSuppressor`)** → `OnWorldBlockChanged` видит suppress-флаг и **не** ретранслирует → `SendBlockChange` шлёт изменение всем ОСТАЛЬНЫМ клиентам (их offset'ы прибавлены per-recipient).
3. Клиент-билдер получает BlockChange → `ApplyRemoteBlockChange` применяет у себя + снимает с `_pendingBlocks` → блок окончательно ломается в обфусцированном пространстве билдера.
4. Клиент-наблюдатель получает тот же BlockChange → `ApplyRemoteBlockChange` с уже прибавленным его offset'ом → применяет в его пространство.
Без suppress-флага возникал feedback-loop: `OnWorldBlockChanged` → `SendBlockChange` → клиент применяет по СВОИМ координатам → опять `BlockChange` → мир «моргает».

### Синхронизация позиций (anti-drift)
Хост раз в `StateSyncInterval=0.1с` шлёт `SendServerState` с позициями ВСЕХ игроков (включая локального) в их offset'ах. Клиент:
- **локального игрока**: безусловно зеркалит сервер (SetPlayerPosition/SetPlayerVelocity). Раньше было `Vector3.Lerp` + порог 2 м → накапливался дрейф, позиции «не совпадали с сервером»;
- **других игроков**: кладёт в `_serverTargetStates`, а каждый кадр `Vector3.Lerp(current, target, 1-e^(-12*dt))` — фреймрейт-независимая плавность без пересимуляции чужих игроков.

### Подключение клиента (anti-«падает в пустоту»)
- **`MultiplayerPeer.JoinWorldReady`** — булев латч, выставляется при первом полученном `Respawn`/`ServerState`/`ChunkData` (т.е. когда у клиента есть реальный ID и хоть какое-то авторитетное состояние). До этого `Game` **не вызывает `StartGame`** — в `StartMultiplayer(false,...)` клиент переходит в состояние `_clientWaitingForWorld`, `OnUpdate` рано выходит (сеть/UI продолжают дышать), мир и физика не создаются.
- Раньше клиент делал `StartGame` сразу после `Connect` (до `AssignId`) → создавал мир с `LocalPlayerId = -1`→0 (фантом), стартовал в `Vector3.Zero` без offset'а, хост стримил чанки вокруг другой точки → локальный игрок падал в пустоту, пока не приходил `Respawn` (а до него ещё успевал умереть). Теперь спавн происходит в уже-обфусцированном пространстве после первого мирового пакета.
- **Ротация offset'а** (сверху) дополнительно шлёт `_multiplayer.SendSpawnRequest(localId)` — хост отвечает новым `Respawn` и делает `_chunkBroadcast.ResetPlayer(playerId)`, что перезапускает рассылку чанков вокруг новой позиции (иначе дедуп `_chunkBroadcast` молчал бы, считая «всё уже отправлено» в старых координатах).
- Гонка `OnPlayerJoinedCallback` (сетевой поток, `MultiplayerPeer`) → `_newPlayers` (`NewPlayerQueue`, потокобезопасна): реальная отправка в `TickServerConfigBroadcast` делает `TryDrain` на главном потоке.
- **Форс полного ServerState при входе**: дельта-сжатие `ServerState` держит одну общую историю `_lastSentServerState` (`ServerStateDeltaHistory`), поэтому для только что подключившегося клиента она врёт — если хост стоит на месте (пороги 0.01 м / 0.05 м/с не превышены), список пуст и пакет вообще не уходит; чанки тоже не шлются (сущности клиента на хосте ещё нет), а `Respawn` уходит лишь в ответ на `SpawnRequest`. Клиент тогда навечно висит на «Assigned id» (`JoinWorldReady` не выставляется). Поэтому `TickServerConfigBroadcast`, обработав нового подписчика, сбрасывает `_lastSentServerState.Clear()` — следующий тик синка уходит ПОЛНЫЙ снимок всем, и клиент гарантированно получает первый мировой пакет ≤0.2 с после подключения.
- **Клиентский дисковый кэш чанков** (`ClientChunkDiskCache`, `World/ClientChunkDiskCache.cs`): каждый пришедший от сервера чанк (`ApplyServerChunk`) сбрасывается на диск в фоне (`SemaphoreSlim(2)`, raw 128 КБ на чанк, файлы `x_y_z.bin`). Корень — `world-cache/<Host>_<Port>/`. Кэш **не очищается** между сессиями — один и тот же хост отдаёт одни и те же чанки на тех же позициях (записи до перехода на Y=0-обфускацию лежат под старыми координатами и просто никогда не совпадут — мёртвый груз, можно снести папку). **При ротации offset'а кэш инвалидируется** (`InvalidateClientChunkCache`) — иначе LOD-подъём выдаст мусор из чужого мира.
- **Клиентские пустышки**: `GetOrCreateChunk` на клиенте возвращает `Chunk` с `IsModified=false`, добавляет её в `_chunks` и помечает `_expectedServerChunks`. `IsExpectedChunk` в `ProcessChunkColumn` отличает такую пустышку от реального чанка, чтобы не считать слот «уже загруженным» — иначе стриминг навсегда застрял бы в дырах (Air), которые игрок создал, идя по миру без серверных данных.
- **LOD-подъём из кэша** (`BuildClientLodChunkCore`, вызывается из `EnqueueGeneration` для LOD>0 и из `UpdateChunkLod` при LOD>0→LOD>0): только из дискового кэша. Если чанк в кэш не попадал (сервер ни разу не прислал его за эту сессию/прошлые) — клиент его просто не рисует (честная «чёрная дыра» вместо фейкового мира). Кэш **не используется** в зоне LOD-0: там должен быть только настоящий серверный чанк.
- **SimulationDistance**: хост — владелец значения. Он ставит игрока в очередь `NewPlayerQueue` через `OnPlayerJoinedCallback` и рассылает через `TickServerConfigBroadcast`. На клиенте `ApplySettings` **не трогает** `SimulationDistance`/`RenderDistance`; приём пакета в `Game.cs` записывает `_world.ServerSimulationDistance = serverSim` и локальное `_world.SimulationDistance` клампит сверху через `EffectiveSimulationDistance` (min от клиентской настройки и серверного лимита). Так клиент может поставить меньше серверного для FPS, но не больше — сервер всё равно обслуживает полный круг своего `SimulationDistance`.
- **Мультиплеерный клиент не сохраняет мир**: `SaveGame` рано выходит, если `_isMultiplayer && !_isHost` (GeneratorSettings == null, чанки в обфусцированном пространстве).

