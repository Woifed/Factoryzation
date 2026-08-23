using System;
using System.Collections.Generic;
using System.Numerics;

namespace Factoryzation.Game.Content;

using Factoryzation.Common;
using Factoryzation.Common.Items;

public readonly struct ChatMessage
{
    public readonly string Text;
    public readonly Vector3 Color;
    public readonly float Time;

    public ChatMessage(string messageText, Vector3 color, float time)
    {
        Text = messageText;
        Color = color;
        Time = time;
    }
}

public sealed class Chat
{
    public bool IsOpen { get; private set; }
    public string Input { get; private set; } = "";

    private readonly List<ChatMessage> _messages = new();
    private const int MaxInputLength = 100;
    private const int MaxMessages = 100;

    public IReadOnlyList<ChatMessage> Messages => _messages;

    public void Open()
    {
        IsOpen = true;
    }

    public void Close()
    {
        IsOpen = false;
        Input = "";
    }

    public void AppendChar(char c)
    {
        if (Input.Length < MaxInputLength)
            Input += c;
    }

    public void Backspace()
    {
        if (Input.Length > 0)
            Input = Input.Substring(0, Input.Length - 1);
    }

    public void SetInput(string newInput)
    {
        if (newInput == null) newInput = "";
        if (newInput.Length > MaxInputLength)
            newInput = newInput.Substring(0, MaxInputLength);
        Input = newInput;
    }

    public string Submit()
    {
        string submittedText = Input;
        Input = "";
        IsOpen = false;
        return submittedText;
    }

    public void AddMessage(string messageText, Vector3 color, float time)
    {
        // Обычные сообщения встают ПЕРЕД живыми (теми в конце списка), чтобы
        // не сдвигать их индексы.
        int insertAt = _messages.Count - _liveMessages.Count;
        _messages.Insert(insertAt, new ChatMessage(messageText, color, time));
        if (_messages.Count > MaxMessages)
            _messages.RemoveAt(0);
    }

    // "Живое" сообщение (например, прогресс-бар команды /genworld):
    // текст обновляется в той же строке, а не плодит новые.
    // Время фиксируется при первом показе — строка не "молодеет" при апдейтах.
    public void AddOrUpdateMessage(string key, string messageText, Vector3 color, float time)
    {
        if (!_liveMessages.TryGetValue(key, out int index))
        {
            _messages.Add(new ChatMessage(messageText, color, time));
            _liveMessages[key] = _messages.Count - 1;
            return;
        }
        _messages[index] = new ChatMessage(messageText, color, time);
    }

    // Освобождает слот живого сообщения: его последний текст остаётся в чате
    // как обычное финальное сообщение, а оставшиеся живые сдвигаются на строку
    // выше (индексы пересчитываются).
    public void ReleaseMessage(string key)
    {
        if (!_liveMessages.Remove(key, out int index)) return;
        var final = _messages[index];
        foreach (var otherKey in new List<string>(_liveMessages.Keys))
        {
            if (_liveMessages[otherKey] > index)
                _liveMessages[otherKey]--;
        }
        _messages.RemoveAt(index);
        AddMessage(final.Text, final.Color, final.Time);
    }

    private readonly Dictionary<string, int> _liveMessages = new();
}
