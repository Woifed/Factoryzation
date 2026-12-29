using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;
using Silk.NET.Input;
using Factoryzation.Common.Math;
namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public sealed partial class MenuUI : IDisposable
{


    private unsafe void RenderMultiplayerConnect(float time)
    {
        string header = "MULTIPLAYER";
        float headerScale = 0.022f;
        _text.DrawText(header, -TextHelper.MeasureWidth(header, headerScale) / 2f, 0.65f + _text.LineHeight(headerScale) / 2f, headerScale, 0.9f, 0.9f, 0.9f);

        _text.DrawQuad(-0.38f, -0.5f, 0.76f, 1.0f, 0.15f, 0.15f, 0.2f, 0.8f);

        float labelScale = 0.009f;
        _text.DrawText("IP ADDRESS", -0.35f, 0.16f, labelScale, 0.6f, 0.6f, 0.7f);

        DrawInputField(ConnectIp, -0.35f, 0.02f, 0.7f, 0.09f, ConnectIpFocused);

        _text.DrawText("PORT", -0.35f, 0.05f, labelScale, 0.6f, 0.6f, 0.7f);

        DrawInputField(ConnectPort, -0.35f, -0.09f, 0.7f, 0.09f, ConnectPortFocused);

        DrawButton("CONNECT", -0.2f, -0.3f, 0.4f, 0.09f, 0.3f, 0.6f, 0.3f, time);
        DrawButton("HOST GAME", -0.2f, -0.42f, 0.4f, 0.09f, 0.4f, 0.4f, 0.7f, time);

        if (!string.IsNullOrEmpty(MultiplayerStatus))
        {
            float statusScale = 0.009f;
            _text.DrawText(MultiplayerStatus, -TextHelper.MeasureWidth(MultiplayerStatus, statusScale) / 2f, -0.55f, statusScale, 0.9f, 0.7f, 0.4f);
        }

        DrawButton("BACK", -0.35f, -0.7f, 0.25f, 0.07f, 0.4f, 0.4f, 0.5f, time);
    }
}
