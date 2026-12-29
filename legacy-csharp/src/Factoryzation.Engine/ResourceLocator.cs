using System;
using System.IO;

namespace Factoryzation.Engine;

/// <summary>
/// Единая точка загрузки runtime-ассетов (шейдеры, текстуры, модели,
/// шрифты, звуки). Порядок поиска:
/// 1. <see cref="AppContext.BaseDirectory"/> — publish-сборка (файлы рядом с exe);
/// 2. каталог проекта (<c>../../../</c>) — dev-запуск из IDE.
/// </summary>
public static class ResourceLocator
{
    public static bool TryResolve(string relativePath, out string fullPath)
    {
        string candidate = Path.Combine(AppContext.BaseDirectory, relativePath);
        if (File.Exists(candidate))
        {
            fullPath = candidate;
            return true;
        }

        string projectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
        candidate = Path.Combine(projectDir, relativePath);
        if (File.Exists(candidate))
        {
            fullPath = candidate;
            return true;
        }

        fullPath = "";
        return false;
    }

    public static string Resolve(string relativePath)
        => TryResolve(relativePath, out string path)
            ? path
            : throw new FileNotFoundException($"Resource not found: {relativePath}");

    public static bool Exists(string relativePath) => TryResolve(relativePath, out _);
}
