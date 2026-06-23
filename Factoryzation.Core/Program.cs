using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Factoryzation.Core.Engine;

namespace Factoryzation.Core;

public static class Program
{
    private static void ExtractEmbeddedNativeLib(string resourceName, string outputFileName)
    {
        string targetPath = Path.Combine(AppContext.BaseDirectory, outputFileName);
        if (File.Exists(targetPath)) return;
        using var stream = typeof(Program).Assembly.GetManifestResourceStream(resourceName);
        if (stream == null) return;
        using var fs = File.Create(targetPath);
        stream.CopyTo(fs);
    }

    private static IntPtr? TryLoadNative(string name)
    {
        string fileName = name.Contains('.') ? name : name + ".dll";
        string baseDir = AppContext.BaseDirectory;
        string? processDir = Path.GetDirectoryName(Environment.ProcessPath);

        var searchDirs = new List<string> { baseDir, Path.Combine(baseDir, "Code") };
        if (processDir != null && processDir != baseDir) searchDirs.Add(processDir);

        string runtimesDir = Path.Combine(baseDir, "runtimes", "win-x64", "native");
        if (Directory.Exists(runtimesDir)) searchDirs.Add(runtimesDir);

        string tempRoot = Path.GetTempPath();
        string dotNetDir = Path.Combine(tempRoot, ".net");
        if (Directory.Exists(dotNetDir))
        {
            foreach (string appDir in Directory.GetDirectories(dotNetDir))
                foreach (string hashDir in Directory.GetDirectories(appDir))
                    searchDirs.Add(hashDir);
        }

        foreach (string dir in searchDirs)
        {
            string candidate = Path.Combine(dir, fileName);
            if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out var handle))
                return handle;
        }
        return null;
    }

    private static IntPtr NativeResolver(string name, Assembly assembly, DllImportSearchPath? path)
    {
        return TryLoadNative(name) ?? IntPtr.Zero;
    }

    public static void Main(string[] args)
    {
        ExtractEmbeddedNativeLib("Factoryzation.Core.glfw3.dll", "glfw3.dll");

        NativeLibrary.SetDllImportResolver(typeof(Program).Assembly, NativeResolver);

        AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, name) =>
        {
            if (name != null)
            {
                var handle = TryLoadNative(name);
                if (handle.HasValue) return handle.Value;
            }
            return IntPtr.Zero;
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
