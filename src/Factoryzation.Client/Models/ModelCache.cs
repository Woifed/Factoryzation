using System.Collections.Generic;

namespace Factoryzation.Client.Models;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public sealed class ModelCache
{
    private readonly Dictionary<string, BbModelData> _cache = new();
    private readonly IModelLoader _loader;

    public ModelCache(IModelLoader loader)
    {
        _loader = loader;
    }

    public BbModelData GetOrLoad(string path, int rootGroupIndex = -1)
    {
        string key = $"{path}:{rootGroupIndex}";
        if (_cache.TryGetValue(key, out var cached))
            return cached;

        var model = _loader.Load(path, rootGroupIndex);
        _cache[key] = model;
        return model;
    }

    public void Preload(string path, int rootGroupIndex = -1)
    {
        GetOrLoad(path, rootGroupIndex);
    }

    public bool TryGet(string path, int rootGroupIndex, out BbModelData? model)
    {
        string key = $"{path}:{rootGroupIndex}";
        return _cache.TryGetValue(key, out model);
    }

    public void Invalidate(string path, int rootGroupIndex = -1)
    {
        string key = $"{path}:{rootGroupIndex}";
        _cache.Remove(key);
    }

    public void Clear()
    {
        _cache.Clear();
    }
}
