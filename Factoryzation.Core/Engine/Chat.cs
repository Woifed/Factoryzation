using System;
using System.Collections.Generic;
using System.Numerics;

namespace Factoryzation.Core.Engine;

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

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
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
        _messages.Add(new ChatMessage(messageText, color, time));
        if (_messages.Count > MaxMessages)
            _messages.RemoveAt(0);
    }
}
