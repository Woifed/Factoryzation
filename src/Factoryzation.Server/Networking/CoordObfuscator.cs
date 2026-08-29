using System;
using System.Collections.Generic;
using System.Numerics;
using System.Security.Cryptography;
using Factoryzation.Common.World;

namespace Factoryzation.Server.Networking;

/// <summary>
/// Хост: пер-игроковая координатная обфускация с ротацией.
/// Каждому игроку выдаётся персональный случайный сдвиг (чанк-выровненный,
/// кратен <see cref="Chunk.Size"/>), который ротируется раз в 5 минут.
/// Все позиции/чанки/выстрелы, отправляемые клиенту, складываются с его
/// сдвигом; приходящие от клиента пакеты — симметрично очищаются вычитанием.
///
/// КРИТИЧНО: вертикаль (Y) никогда не сдвигается — мир ограничен по высоте,
/// ненулевой Y-сдвиг выносит серверные слои за границу клиентского мира.
/// </summary>
public sealed class CoordObfuscator : IDisposable
{
    private static readonly TimeSpan RotationInterval = TimeSpan.FromMinutes(5);
    private const float RangeXZ = 10000f;

    private readonly RandomNumberGenerator _rng = RandomNumberGenerator.Create();
    private readonly Dictionary<int, (Vector3 Offset, DateTime NextRotation)> _offsets = new();

    /// <summary>Счётчик ротаций: инкремент при каждой смене offset'а. Уходит
    /// клиенту внутри ChunkData/ServerState; клиент сравнивает со своим
    /// последним значением и по смене сбрасывает всё пространство.</summary>
    public int Version { get; private set; }

    /// <summary>Текущий сдвиг игрока (создаёт/ротирует при необходимости).</summary>
    public Vector3 Get(int playerId)
    {
        var now = DateTime.UtcNow;
        if (_offsets.TryGetValue(playerId, out var entry))
        {
            if (now >= entry.NextRotation)
            {
                entry = (RandomOffset(), now + RotationInterval);
                _offsets[playerId] = entry;
                Version++;
            }
            return entry.Offset;
        }
        var fresh = (Offset: RandomOffset(), NextRotation: now + RotationInterval);
        _offsets[playerId] = fresh;
        return fresh.Offset;
    }

    public bool TryGet(int playerId, out Vector3 offset)
    {
        if (_offsets.TryGetValue(playerId, out var entry))
        {
            offset = entry.Offset;
            return true;
        }
        offset = default;
        return false;
    }

    public void Remove(int playerId) => _offsets.Remove(playerId);

    private Vector3 RandomOffset()
    {
        Span<byte> buf = stackalloc byte[4];
        _rng.GetBytes(buf);
        float x = ((buf[0] | (buf[1] << 8)) / 65535f) * 2f * RangeXZ - RangeXZ;
        float z = ((buf[2] | (buf[3] << 8)) / 65535f) * 2f * RangeXZ - RangeXZ;
        // КРИТИЧНО #1: offset кратен Chunk.Size, иначе send-сдвиг (Round для
        // чанков) и recv-сдвиг (сырой offset) разойдутся — мир «моргает».
        float ix = MathF.Round(x / Chunk.Size) * Chunk.Size;
        float iz = MathF.Round(z / Chunk.Size) * Chunk.Size;
        // КРИТИЧНО #2: Y не сдвигаем никогда (см. summary класса).
        return new Vector3(ix, 0f, iz);
    }

    public void Dispose() => _rng.Dispose();
}
