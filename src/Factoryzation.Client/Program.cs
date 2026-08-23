using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Factoryzation.Client;
using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Common.World;
using Factoryzation.Engine;
using Factoryzation.Game.Content;
namespace Factoryzation.Client;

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

    private static void TryStartNoGCRegion()
    {
        try
        {
            // 256 МБ – запас с учётом ~4 МБ/с аллокаций при полёте через мир.
            // TotalSize = 256 МБ > Gen0 + LOH + SOH суммарно ограничены этим.
            System.GC.TryStartNoGCRegion(256L * 1024 * 1024);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[GC] TryStartNoGCRegion failed: {ex.Message}");
        }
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
        ExtractEmbeddedNativeLib("Factoryzation.Client.glfw3.dll", "glfw3.dll");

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

        if (args.Length > 0 && args[0] == "--spray-editor")
        {
            var editor = new Factoryzation.Client.SprayEditor();
            editor.Run();
            return;
        }

        // NoGCRegion + SustainedLowLatency: NoGCRegion отключает ВСЕ сборки
        // (включая Gen0), пока мы не выйдем из области. При 4 МБ/с выделений
        // 128 МБ хватает на ~2 мин игры. Если лимит исчерпан, GC делает
        // принудительный full-GC один раз, потом снова без пауз. SLL оставляем
        // как страховку на случай выхода из NoGCRegion.
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
        TryStartNoGCRegion();

        bool enableProfiler = args.Contains("--profile");

        var game = new Game(enableProfiler);
        game.Run();
    }
}
