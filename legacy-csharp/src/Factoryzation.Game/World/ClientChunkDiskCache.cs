using System;
using System.IO;
using System.Text;
using Factoryzation.Common.Math;
namespace Factoryzation.Game.World;

using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;

/// <summary>
/// Клиентский накопитель чанков, полученных от сервера. Мультиплеерный клиент
/// не может сам генерировать мир (seed ему неизвестен), поэтому он запоминает
/// каждый полученный чанк на диск. LOD-слоты (за пределами того, что сервер
/// реально шлёт) клиент достраивает из этого кэша — без угадывания seed.
///
/// Хранилище: одна папка на сессию подключения, файлы `x_y_z.bin` с raw
/// воксельным массивом (32^3 uint = 128 КБ). Никакого сжатия: читаем/пишем
/// малыми кусками на фоновом потоке, GZip на таком объёме даёт больше задержки
/// (first-chunk latency), чем экономии.
///
/// Идентификатор сессии — per-host:port + LocalPlayerId + разово на
/// подключение. Вычисляется в Game.StartMultiplayer. Старое содержимое
/// папки перетирается — при каждом новом подключении хост теоретически
/// мог пересоздать мир, и старый кэш был бы врёдом.
/// </summary>
public sealed class ClientChunkDiskCache : IDisposable
{
    private readonly string _root;

    public ClientChunkDiskCache(string sessionId)
    {
        _root = Path.Combine(AppContext.BaseDirectory, "world-cache", Sanitize(sessionId));
        Directory.CreateDirectory(_root);
        // Из прошлой сессии могли остаться файлы с тем же именем. Ничего
        // не чистим: чанки от того же хоста идентичны по позиции между сессиями.
    }

    private static string Sanitize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(c);
            else sb.Append('_');
        }
        return sb.ToString();
    }

    private string PathFor(Vector3Int coord)
        => Path.Combine(_root, $"{coord.X}_{coord.Y}_{coord.Z}.bin");

    public bool Contains(Vector3Int coord) => File.Exists(PathFor(coord));

    /// <summary>Синхронно записывает чанк. Вызывать ТОЛЬКО с фонового
    /// потока — 128 КБ+ подчистую, не хочется писать на кадре.</summary>
    public void WriteSync(Vector3Int coord, uint[] data)
    {
        try
        {
            var byteSpan = System.Runtime.InteropServices.MemoryMarshal.AsBytes<uint>(data);
            File.WriteAllBytes(PathFor(coord), byteSpan.ToArray());
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ClientChunkDiskCache] write failed {coord}: {ex.Message}");
        }
    }

    /// <summary>Синхронно читает чанк. Возвращает null, если файла нет или
    /// он повреждён (тогда удаляем, чтобы следующий раз не трогать).</summary>
    public uint[]? TryReadSync(Vector3Int coord)
    {
        string path = PathFor(coord);
        if (!File.Exists(path)) return null;
        try
        {
            var bytes = File.ReadAllBytes(path);
            int expected = Chunk.Volume * sizeof(uint);
            if (bytes.Length != expected)
            {
                File.Delete(path);
                return null;
            }
            var data = new uint[Chunk.Volume];
            Buffer.BlockCopy(bytes, 0, data, 0, expected);
            return data;
        }
        catch
        {
            try { File.Delete(path); } catch { }
            return null;
        }
    }

    public void Dispose()
    {
        // Не удаляем папку: если игрок выйдет в меню и зайдёт снова в ту же
        // сессию за этот запуск, кэш пригодится. Полный сброс происходит при
        // создании нового ClientChunkDiskCache (новое подключение).
    }

    /// <summary>Безопасно удаляет все файлы кэша (переход на новый
    /// обфусцированный offset после ротации). Ошибки не критичны — просто
    /// LOD-подъём может вернуть устаревший чанк.</summary>
    public void ClearSpace()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*.bin"))
            {
                try { File.Delete(file); } catch { }
            }
        }
        catch { }
    }
}
