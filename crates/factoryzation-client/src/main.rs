// Перенос `Program.cs` — точка входа клиента: разбор аргументов,
// запуск редактора спрея (`--spray-editor`) или игры.
//
// Нативные резолверы C# (glfw3.dll embedded, DllImportResolver,
// AssemblyLoadContext.ResolvingUnmanagedDll) здесь не нужны: GLFW
// поставляется крейтом winit (win32-бэкенд), а .NET-рантайма нет.

use factoryzation_client::engine::Game;
use factoryzation_client::engine::spray_editor::SprayEditor;

fn main() {
    let args: Vec<String> = std::env::args().collect();

    if args.len() > 1 && args[1] == "--spray-editor" {
        let editor = SprayEditor::new();
        editor.run();
        return;
    }

    // NoGCRegion + SustainedLowLatency в C# удерживали кучу от full-GC во
    // время игры; в Rust эквивалента нет — управление памятью без GC.

    let enable_profiler = args.iter().any(|a| a == "--profile");

    let game = Game::new(enable_profiler);
    game.run();
}
