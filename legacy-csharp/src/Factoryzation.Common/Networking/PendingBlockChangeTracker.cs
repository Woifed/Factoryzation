using System.Collections.Generic;
using System.Numerics;
using Factoryzation.Common.Math;

namespace Factoryzation.Common.Networking;

/// <summary>
/// Реестр отправленных клиентом BlockChange-предложений с TTL.
/// Пока координата «в ожидании», повторные предложения блокируются:
/// если эха от хоста нет до истечения TTL — сервер отклонил изменение,
/// и слот освобождается (иначе — вечная «дыра» в мире клиента).
/// </summary>
public sealed class PendingBlockChangeTracker
{
    private readonly Dictionary<Vector3Int, float> _pending = new();

    public void Track(Vector3Int position, float now, float ttlSeconds = 2f)
        => _pending[position] = now + ttlSeconds;

    public bool IsPending(Vector3Int position, float now)
    {
        if (!_pending.TryGetValue(position, out float expiry))
            return false;
        if (now > expiry)
        {
            _pending.Remove(position);
            return false;
        }
        return true;
    }

    public void Clear(Vector3Int position) => _pending.Remove(position);
}
