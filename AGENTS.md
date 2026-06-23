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
```

## Build & Publish

### Single-file exe (recommended for distribution)
```bash
dotnet publish Factoryzation.Core/Factoryzation.Core.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```
Output: `publish/Factoryzation.Core.exe` (~37 MB, single-file self-contained)
`Shaders/` and `Textures/` folders must be alongside the exe (loaded at runtime from disk).

### Framework-dependent (small exe, requires .NET 10 runtime)
```bash
dotnet publish Factoryzation.Core/Factoryzation.Core.csproj -c Release -o publish
```
Output: `publish/Factoryzation.Core.exe` (~160 KB) + DLLs + Shaders/ + Textures/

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
- `IncludeNativeLibrariesForSelfExtract=true` is REQUIRED — without it, Silk.NET cannot find `glfw3.dll` at runtime
- `glfw3.dll` is also embedded as a managed resource in Program.cs as a belt-and-suspenders approach
- `Shaders/` and `Textures/` must be on disk — they are loaded via `File.ReadAllText` / `File.ReadAllBytes`

### Resource Loading Pattern
Files are loaded from `AppContext.BaseDirectory` first, then fallback to project directory (`../../..`) for dev builds. See `GLRenderer.LoadShaderSource()`, `TextureAtlas.FindTexturePath()`.

## Warnings
- `Game.cs:497` and `Game.cs:872` have nullable dereference warnings (CS8602) — known, not blocking
