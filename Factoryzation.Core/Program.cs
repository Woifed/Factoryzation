using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core;

public static class Program
{
    private static IntPtr NativeResolver(string name, Assembly assembly, DllImportSearchPath? path)
    {
        string[] candidates = [
            Path.Combine(AppContext.BaseDirectory, name + ".dll"),
            Path.Combine(AppContext.BaseDirectory, "Code", name + ".dll"),
        ];
        foreach (var c in candidates)
            if (File.Exists(c) && NativeLibrary.TryLoad(c, out var handle))
                return handle;
        return IntPtr.Zero;
    }

    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyLoad += (_, e) =>
        {
            try { NativeLibrary.SetDllImportResolver(e.LoadedAssembly, NativeResolver); }
            catch { }
        };

        Console.WriteLine("=== Factoryzation ===");
        Console.WriteLine("Minecraft + Factorio hybrid game");
        Console.WriteLine("Controls:");
        Console.WriteLine("  WASD - Move");
        Console.WriteLine("  Space - Jump");
        Console.WriteLine("  Ctrl - Sprint / Wall Run (hold + jump near wall)");
        Console.WriteLine("  Shift - Crouch");
        Console.WriteLine("  F - Toggle fly");
        Console.WriteLine("  Left Mouse - Break block");
        Console.WriteLine("  Right Mouse - Place block");
        Console.WriteLine("  F1 - Toggle mouse capture");
        Console.WriteLine("  F11 - Toggle fullscreen");
        Console.WriteLine("  Esc - Quit");
        Console.WriteLine("=====================");

        var game = new Game();
        game.Run();
    }
}
