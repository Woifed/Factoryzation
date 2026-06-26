using System;
using System.IO;

namespace Factoryzation.Core.Models;

public sealed class ResourceLocator
{
    private readonly string _baseDirectory;

    public ResourceLocator()
    {
        _baseDirectory = AppContext.BaseDirectory;
    }

    public ResourceLocator(string baseDirectory)
    {
        _baseDirectory = baseDirectory;
    }

    public string Resolve(string relativePath)
    {
        string fullPath = Path.Combine(_baseDirectory, relativePath);
        if (File.Exists(fullPath)) return fullPath;

        string projectDir = Path.GetFullPath(Path.Combine(_baseDirectory, "..", "..", ".."));
        fullPath = Path.Combine(projectDir, relativePath);
        if (File.Exists(fullPath)) return fullPath;

        throw new FileNotFoundException($"Resource not found: {relativePath}");
    }

    public bool Exists(string relativePath)
    {
        string fullPath = Path.Combine(_baseDirectory, relativePath);
        if (File.Exists(fullPath)) return true;

        string projectDir = Path.GetFullPath(Path.Combine(_baseDirectory, "..", "..", ".."));
        fullPath = Path.Combine(projectDir, relativePath);
        return File.Exists(fullPath);
    }
}
