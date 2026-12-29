using System.Collections.Generic;
using Factoryzation.Common.Math;

namespace Factoryzation.Server.Hosting;

/// <summary>
/// Хост: дедупликация рассылки чанков. Для каждого игрока хранит
/// фингерпринт последнего отправленного чанка (версия данных чанка +
/// версия координатного offset'а), чтобы не пересылать неизменённые
/// чанки в каждом цикле стриминга и автоматически переотправлять их
/// после ротации offset'ов.
/// </summary>
public sealed class ChunkBroadcastTracker
{
    private readonly Dictionary<int, Dictionary<Vector3Int, (int DataVer, int OffVer)>> _seen = new();

    public bool ShouldSend(int playerId, Vector3Int serverCoord, int chunkDataVersion, int coordOffsetVersion)
    {
        if (!_seen.TryGetValue(playerId, out var perPlayer))
            return true;
        if (!perPlayer.TryGetValue(serverCoord, out var last))
            return true;
        return last.DataVer != chunkDataVersion || last.OffVer != coordOffsetVersion;
    }

    public void MarkSent(int playerId, Vector3Int serverCoord, int chunkDataVersion, int coordOffsetVersion)
    {
        if (!_seen.TryGetValue(playerId, out var perPlayer))
        {
            perPlayer = new Dictionary<Vector3Int, (int, int)>();
            _seen[playerId] = perPlayer;
        }
        perPlayer[serverCoord] = (chunkDataVersion, coordOffsetVersion);
    }

    /// <summary>Сброс дедупа игрока: спавн в новом месте или ротация offset'а.</summary>
    public void ResetPlayer(int playerId) => _seen.Remove(playerId);

    public void Clear() => _seen.Clear();
}
