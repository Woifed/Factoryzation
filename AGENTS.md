# AGENTS.md - Factoryzation

## Repository Overview
C# game project (Minecraft + Factorio hybrid) built with .NET 10, Silk.NET (OpenGL + GLFW), and Arch ECS.

## Tech Stack
- **.NET 10** (`net10.0`)
- **Silk.NET 2.22.0** — OpenGL, Windowing, Input (GLFW backend)
- **Arch 2.1.0** — ECS framework
- **StbImageSharp** — texture loading

## Project Structure
```
Factoryzation.Core/
  Program.cs          — entry point, native DLL resolver
  Engine/
    Game.cs           — main game loop, window creation
    GLRenderer.cs     — OpenGL rendering, shader compilation
    TextureAtlas.cs   — texture loading from disk
    MenuUI.cs         — main menu
  Ecs/
    Components/Components.cs
    Systems/           — MovementSystem, CollisionSystem, JumpSystem, CameraSyncSystem, etc.
  Shaders/             — GLSL shaders (.vert, .frag) — loaded at runtime via File.ReadAllText
  Textures/            — PNG textures — loaded at runtime via File.ReadAllBytes
  Models/              — .bbmodel 3D models — loaded at runtime via File.ReadAllBytes
```

## Build & Publish

### Single-file exe (recommended for distribution)
```bash
dotnet publish Factoryzation.Core/Factoryzation.Core.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```
Output: `publish/Factoryzation.Core.exe` (~39 MB, single-file self-contained)
`Shaders/`, `Textures/`, `Models/` folders must be alongside the exe (loaded at runtime from disk).

### Framework-dependent (small exe, requires .NET 10 runtime)
```bash
dotnet publish Factoryzation.Core/Factoryzation.Core.csproj -c Release -o publish
```
Output: `publish/Factoryzation.Core.exe` (~160 KB) + DLLs + Shaders/ + Textures/ + Models/

### Debug build (from IDE / `dotnet run`)
```bash
dotnet run --project Factoryzation.Core/Factoryzation.Core.csproj
```

## Key Notes

### Native DLL Resolver (Program.cs)
GLFW (`glfw3.dll`) is embedded as a resource (`EmbeddedResource` in csproj) and extracted to `AppContext.BaseDirectory` at startup. The `DllImportResolver` and `AssemblyLoadContext.ResolvingUnmanagedDll` event are used as fallbacks to search for native libraries in:
- `AppContext.BaseDirectory`
- `runtimes/win-x64/native/`
- `%TEMP%/.net/<app>/<hash>/` (single-file extraction dirs)

### Silk.NET + Single-file
- `Silk.NET.Windowing.Glfw` package is REQUIRED in csproj — without it, `Window.Create` throws `PlatformNotSupportedException` (GlfwPlatform not applicable)
- `glfw3.dll` must be placed in the project root (`Factoryzation.Core/glfw3.dll`, already in `.gitignore`) and declared as `<EmbeddedResource LogicalName="Factoryzation.Core.glfw3.dll">` in csproj
- `IncludeNativeLibrariesForSelfExtract=true` is REQUIRED — without it, Silk.NET cannot find `glfw3.dll` at runtime
- At startup, `Program.cs` extracts the embedded `glfw3.dll` to `AppContext.BaseDirectory` BEFORE `Window.Create` is called
- `Shaders/`, `Textures/`, `Models/` must be on disk — they are loaded via `File.ReadAllText` / `File.ReadAllBytes`

### Resource Loading Pattern
Files are loaded from `AppContext.BaseDirectory` first, then fallback to project directory (`../../..`) for dev builds. See `GLRenderer.LoadShaderSource()`, `TextureAtlas.FindTexturePath()`.

## Warnings
- `Game.cs:497` and `Game.cs:872` have nullable dereference warnings (CS8602) — known, not blocking
