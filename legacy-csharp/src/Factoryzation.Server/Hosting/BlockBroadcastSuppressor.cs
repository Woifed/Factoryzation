using System.Collections.Generic;

namespace Factoryzation.Server.Hosting;

/// <summary>
/// Хост: координаты, где изменение мира — следствие клиентского запроса
/// и уже разослано явно через SendBlockChange. Нужно, чтобы
/// OnWorldBlockChanged не ретранслировал эти изменения повторно
/// (иначе feedback-loop и «моргание» мира у клиентов).
/// </summary>
public sealed class BlockBroadcastSuppressor
{
    private readonly HashSet<(int X, int Y, int Z)> _suppressed = new();

    public void Suppress(int x, int y, int z) => _suppressed.Add((x, y, z));

    /// <summary>Снять и сообщить, был ли блок под подавлением.</summary>
    public bool TryConsume(int x, int y, int z) => _suppressed.Remove((x, y, z));
}
