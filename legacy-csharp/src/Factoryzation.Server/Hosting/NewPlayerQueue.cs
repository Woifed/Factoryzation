using System.Collections.Generic;

namespace Factoryzation.Server.Hosting;

/// <summary>
/// Очередь только что подключившихся игроков. Наполняется из сетевого
/// потока (OnPeerConnected), разбирается на главном потоке хоста —
/// реальная отправка ServerConfig выполняется вне сетевого лока.
/// </summary>
public sealed class NewPlayerQueue
{
    private readonly object _lock = new();
    private readonly List<int> _items = new();

    public void Enqueue(int playerId)
    {
        lock (_lock)
        {
            _items.Add(playerId);
        }
    }

    public bool TryDrain(out int[] snapshot)
    {
        lock (_lock)
        {
            if (_items.Count == 0)
            {
                snapshot = [];
                return false;
            }
            snapshot = _items.ToArray();
            _items.Clear();
            return true;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _items.Clear();
        }
    }
}
