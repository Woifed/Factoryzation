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
    public int CursorPos { get; private set; }

    private readonly List<ChatMessage> _messages = new();
    private const int MaxInputLength = 100;
    private const int MaxMessages = 100;

    public IReadOnlyList<ChatMessage> Messages => _messages;

    public void Open()
    {
        IsOpen = true;
        CursorPos = 0;
    }

    public void Close()
    {
        IsOpen = false;
        Input = "";
        CursorPos = 0;
    }

    public void AppendChar(char c)
    {
        if (Input.Length < MaxInputLength)
        {
            Input = Input.Insert(CursorPos, c.ToString());
            CursorPos++;
        }
    }

    public void Backspace()
    {
        if (CursorPos > 0)
        {
            Input = Input.Remove(CursorPos - 1, 1);
            CursorPos--;
        }
    }

    public void MoveCursorLeft()
    {
        if (CursorPos > 0) CursorPos--;
    }

    public void MoveCursorRight()
    {
        if (CursorPos < Input.Length) CursorPos++;
    }

    public void MoveCursorLeftWord()
    {
        if (CursorPos == 0) return;
        int pos = CursorPos - 1;
        while (pos > 0 && char.IsWhiteSpace(Input[pos])) pos--;
        if (pos > 0 && char.IsLetterOrDigit(Input[pos]))
            while (pos > 0 && char.IsLetterOrDigit(Input[pos - 1])) pos--;
        else if (pos > 0)
            while (pos > 0 && !char.IsLetterOrDigit(Input[pos - 1]) && !char.IsWhiteSpace(Input[pos - 1])) pos--;
        CursorPos = pos;
    }

    public void MoveCursorRightWord()
    {
        if (CursorPos >= Input.Length) return;
        int pos = CursorPos;
        while (pos < Input.Length && char.IsWhiteSpace(Input[pos])) pos++;
        if (pos < Input.Length && char.IsLetterOrDigit(Input[pos]))
            while (pos < Input.Length && char.IsLetterOrDigit(Input[pos])) pos++;
        else if (pos < Input.Length)
            while (pos < Input.Length && !char.IsLetterOrDigit(Input[pos]) && !char.IsWhiteSpace(Input[pos])) pos++;
        CursorPos = pos;
    }

    public void BackspaceWord()
    {
        int oldPos = CursorPos;
        MoveCursorLeftWord();
        if (CursorPos < oldPos)
            Input = Input.Remove(CursorPos, oldPos - CursorPos);
    }

    public void MoveCursorHome()
    {
        CursorPos = 0;
    }

    public void MoveCursorEnd()
    {
        CursorPos = Input.Length;
    }

    public void SetInput(string newInput)
    {
        if (newInput == null) newInput = "";
        if (newInput.Length > MaxInputLength)
            newInput = newInput.Substring(0, MaxInputLength);
        Input = newInput;
        CursorPos = newInput.Length;
    }

    public string Submit()
    {
        string submittedText = Input;
        Input = "";
        CursorPos = 0;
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
