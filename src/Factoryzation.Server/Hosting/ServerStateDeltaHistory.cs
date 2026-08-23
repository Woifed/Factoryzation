using System.Collections.Generic;
using Factoryzation.Common.Networking;

namespace Factoryzation.Server.Hosting;

/// <summary>
/// История последнего отправленного снимка ServerState для дельта-сжатия.
/// Одна общая история для всех получателей: при подключении нового игрока
/// она сбрасывается, чтобы следующий тик ушёл ПОЛНЫЙ снимок.
/// </summary>
public sealed class ServerStateDeltaHistory
{
    private readonly Dictionary<int, ServerPlayerState> _last = new();

    public bool TryGet(int playerId, out ServerPlayerState state) => _last.TryGetValue(playerId, out state!);

    public void Set(int playerId, ServerPlayerState state) => _last[playerId] = state;

    public void Remove(int playerId) => _last.Remove(playerId);

    public void Clear() => _last.Clear();
}
