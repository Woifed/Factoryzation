using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using Silk.NET.OpenGL;
using Silk.NET.Input;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Common.Items;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

/// <summary>
/// Standalone spray-pattern editor. Launch with:  Factoryzation.Client.exe --spray-editor
/// Hold the left mouse button and move to draw the spray trajectory by hand — any shape
/// you like. The path is sampled into ShotCount points. Tweak shot count / randomness,
/// preview randomized spray trails and save the result to spray_patterns.json
/// (loaded by the game). Press C to clear the drawing, Esc to quit.
/// </summary>
public sealed class SprayEditor : IDisposable
{
    private IWindow _window = null!;
    private GL _gl = null!;
    private uint _program;
    private uint _lineVao;
    private uint _lineVbo;
    private TextRenderer _text = null!;

    private SprayPatternSet _set = null!;
    private readonly string[] _weapons = ["MP5", "Spear"];
    private int _weaponIndex;

    private bool _drawing;
    private Vector2 _lastDrawPoint;
    private const float MinDrawDist = 0.5f;

    // Snapshot of the saved/loaded pattern for the current weapon. Drawn as the
    // static green line; it only updates on load / save / weapon switch, never
    // while you are drawing.
    private SprayPattern _currentPattern = SprayPattern.Default;

    private const float Scale = 0.035f;
    private const float PickRadius = 0.12f;

    private int _width;
    private int _height;

    private double _time;
    private string _status = "";
    private double _statusUntil;

    public void Run()
    {
        var options = WindowOptions.Default with
        {
            Size = new Vector2D<int>(1000, 720),
            Title = "Spray Pattern Editor",
            API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.Default, new APIVersion(4, 1)),
            VSync = true,
            WindowState = WindowState.Normal,
        };

        _window = Window.Create(options);
        _window.Load += OnInit;
        _window.Update += OnUpdate;
        _window.Render += OnRender;
        _window.Resize += OnResize;
        _window.Closing += OnClose;
        _window.Run();
    }

    private void OnInit()
    {
        _gl = GL.GetApi(_window);
        var size = _window.Size;
        _width = size.X;
        _height = size.Y;
        _gl.Viewport(0, 0, (uint)_width, (uint)_height);

        _program = ShaderHelper.CompileProgram(_gl, "Shaders/hud.vert", "Shaders/hud.frag");
        _lineVao = _gl.GenVertexArray();
        _lineVbo = _gl.GenBuffer();

        _text = new TextRenderer(_gl, _program, _lineVao, _lineVbo);

        _set = SprayPatternSet.Load();
        SnapshotCurrent();

        var input = _window.CreateInput();
        if (input.Keyboards.Count > 0)
        {
            input.Keyboards[0].KeyDown += OnKeyDown;
            input.Keyboards[0].KeyChar += OnKeyChar;
        }
        if (input.Mice.Count > 0)
        {
            var mouse = input.Mice[0];
            mouse.MouseDown += OnMouseDown;
            mouse.MouseUp += OnMouseUp;
            mouse.MouseMove += OnMouseMove;
        }
    }

    private void OnUpdate(double dt)
    {
    }

    private void OnResize(Vector2D<int> size)
    {
        _width = size.X;
        _height = size.Y;
        _gl.Viewport(0, 0, (uint)_width, (uint)_height);
    }

    private void OnClose()
    {
        Dispose();
    }

    private SprayPattern Pattern => _set.GetOrAdd(_weapons[_weaponIndex]);

    private Vector2 NdcToDeg(Vector2 n) => new(n.X / Scale, n.Y / Scale);

    private void OnMouseDown(IMouse mouse, MouseButton button)
    {
        if (button != MouseButton.Left) return;
        Vector2 deg = NdcToDeg(PixelToNdc(mouse.Position));
        deg.X = SprayMath.Clamp(deg.X, -30f, 30f);
        deg.Y = SprayMath.Clamp(deg.Y, -10f, 40f);

        // Start a fresh freehand drawing.
        _drawing = true;
        Pattern.Points.Clear();
        Pattern.Points.Add(deg);
        _lastDrawPoint = deg;
    }

    private void OnMouseUp(IMouse mouse, MouseButton button)
    {
        if (button != MouseButton.Left) return;
        _drawing = false;
    }

    private void OnMouseMove(IMouse mouse, Vector2 pos)
    {
        if (!_drawing) return;
        Vector2 deg = NdcToDeg(PixelToNdc(pos));
        deg.X = SprayMath.Clamp(deg.X, -30f, 30f);
        deg.Y = SprayMath.Clamp(deg.Y, -10f, 40f);

        if (Vector2.Distance(deg, _lastDrawPoint) >= MinDrawDist)
        {
            Pattern.Points.Add(deg);
            _lastDrawPoint = deg;
        }
    }

    private Vector2 PixelToNdc(Vector2 pos)
    {
        float nx = (pos.X / _width) * 2f - 1f;
        float ny = 1f - (pos.Y / _height) * 2f;
        return new Vector2(nx, ny);
    }

    private void OnKeyDown(IKeyboard keyboard, Key key, int code)
    {
        switch (key)
        {
            case Key.Escape:
                _window.Close();
                return;

            // Physical keys (layout-independent — works on RU/EN layouts).
            case Key.S:
                _set.Save();
                SnapshotCurrent();
                SetStatus("Saved");
                break;
            case Key.L:
                _set = SprayPatternSet.Load();
                SnapshotCurrent();
                SetStatus("Loaded");
                break;
            case Key.C:
                Pattern.Points.Clear();
                SetStatus("Cleared");
                break;
            case Key.Comma:
                _weaponIndex = (_weaponIndex - 1 + _weapons.Length) % _weapons.Length;
                SnapshotCurrent();
                break;
            case Key.Period:
                _weaponIndex = (_weaponIndex + 1) % _weapons.Length;
                SnapshotCurrent();
                break;
        }
    }

    /// <summary>Capture the current weapon's pattern as the static green reference.</summary>
    private void SnapshotCurrent() => _currentPattern = Pattern.Clone();

    private void OnKeyChar(IKeyboard keyboard, char c)
    {
        switch (c)
        {
            case '[':
                Pattern.ShotCount = SprayMath.Max(2, Pattern.ShotCount - 1);
                break;
            case ']':
                Pattern.ShotCount = SprayMath.Min(120, Pattern.ShotCount + 1);
                break;
            case '-':
                Pattern.Spread = SprayMath.Max(0f, Pattern.Spread - 0.05f);
                break;
            case '=':
                Pattern.Spread = SprayMath.Min(5f, Pattern.Spread + 0.05f);
                break;
        }
    }

    private void SetStatus(string s)
    {
        _status = s;
        _statusUntil = _time + 2.0;
    }

    private unsafe void OnRender(double dt)
    {
        _time += dt;
        _gl.ClearColor(0.08f, 0.09f, 0.13f, 1f);
        _gl.Clear(ClearBufferMask.ColorBufferBit);
        _gl.Disable(EnableCap.DepthTest);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        DrawGrid();
        DrawCurve();
        DrawStroke();
        DrawSprayDots();
        DrawHud();

        _gl.Disable(EnableCap.Blend);
        _gl.Enable(EnableCap.DepthTest);
    }

    private Vector2 DegToNdc(Vector2 d) => new(d.X * Scale, d.Y * Scale);

    private unsafe void DrawGrid()
    {
        var lines = new List<Vector2>();
        for (int g = -30; g <= 30; g += 5)
        {
            float x = g * Scale;
            lines.Add(new Vector2(x, -1f));
            lines.Add(new Vector2(x, 1f));
            float y = g * Scale;
            lines.Add(new Vector2(-1f, y));
            lines.Add(new Vector2(1f, y));
        }
        DrawLines(lines.ToArray(), new Vector4(0.18f, 0.2f, 0.28f, 0.6f), PrimitiveType.Lines);

        // Origin axes.
        DrawLines([
            new Vector2(-1f, 0f), new Vector2(1f, 0f),
            new Vector2(0f, -1f), new Vector2(0f, 1f),
        ], new Vector4(0.35f, 0.4f, 0.55f, 0.9f), PrimitiveType.Lines);
    }

    // Static, dim green line: the current (saved/loaded) pattern. Does not change
    // while drawing.
    private void DrawCurve() =>
        DrawPatternLine(_currentPattern, new Vector4(0.25f, 0.55f, 0.35f, 0.45f));

    // Bright white line: the pattern you are drawing/editing right now.
    private void DrawStroke() =>
        DrawPatternLine(Pattern, new Vector4(1f, 1f, 1f, 0.9f));

    private void DrawPatternLine(SprayPattern p, Vector4 color)
    {
        // Only draw hand-drawn polylines; skip the legacy Bézier fallback so no
        // stray line appears before a shape has been drawn.
        if (!p.HasCustomShape) return;

        var pts = new Vector2[p.Points.Count];
        for (int i = 0; i < p.Points.Count; i++)
            pts[i] = DegToNdc(p.Points[i]);
        DrawLines(pts, color, PrimitiveType.LineStrip);
    }

    /// <summary>
    /// Per-shot color: multi-stop gradient from the first shot to the last —
    /// cyan -> green -> yellow -> orange -> red.
    /// </summary>
    private static (float r, float g, float b) ShotColor(float t)
    {
        t = SprayMath.Clamp(t, 0f, 1f);
        (float r, float g, float b)[] stops =
        [
            (0.2f, 0.8f, 1.0f), // cyan
            (0.2f, 0.9f, 0.3f), // green
            (1.0f, 0.95f, 0.2f), // yellow
            (1.0f, 0.6f, 0.1f), // orange
            (1.0f, 0.2f, 0.2f), // red
        ];

        float scaled = t * (stops.Length - 1);
        int i = (int)MathF.Floor(scaled);
        if (i >= stops.Length - 1) return stops[stops.Length - 1];
        float f = scaled - i;
        var a = stops[i];
        var b = stops[i + 1];
        return (a.r + (b.r - a.r) * f,
                a.g + (b.g - a.g) * f,
                a.b + (b.b - a.b) * f);
    }

    private void DrawSprayDots()
    {
        var p = Pattern;
        // Only show dots for a hand-drawn shape; no Bézier fallback.
        if (!p.HasCustomShape) return;
        int n = SprayMath.Max(p.ShotCount, 2);
        for (int i = 0; i < p.ShotCount; i++)
        {
            Vector2 c = DegToNdc(p.SampleAt(i / (float)(n - 1)));
            var (r, g, b) = ShotColor(i / (float)(n - 1));
            _text.DrawQuad(c.X - 0.006f, c.Y - 0.006f, 0.012f, 0.012f, r, g, b, 1f);
        }
    }

    private void DrawHud()
    {
        var p = Pattern;
        float sx = 0.02f;
        _text.DrawText("SPRAY PATTERN EDITOR  (" + _weapons[_weaponIndex] + ")", -0.97f, 0.95f, sx, 1f, 0.9f, 0.4f);

        string shape = p.HasCustomShape ? $"{p.Points.Count} drawn points" : "empty (draw a shape)";
        string info =
            $"Shots: {p.ShotCount}   Spread: {p.Spread:F2}   Shape: {shape}";
        _text.DrawText(info, -0.97f, 0.82f, 0.011f, 0.8f, 0.85f, 0.9f);

        string help =
            "White = pattern you draw   Green = current saved pattern\n" +
            "[ ] shots   - = random   , . weapon   C clear\n" +
            "S save   L load   Esc quit";
        _text.DrawText(help, -0.97f, -0.95f, 0.010f, 0.6f, 0.65f, 0.7f);

        if (_time < _statusUntil)
            _text.DrawText(_status, 0.0f, 0.0f, 0.04f, 0.4f, 1f, 0.5f);
    }

    private unsafe void DrawLines(Vector2[] pts, Vector4 color, PrimitiveType type)
    {
        if (pts.Length == 0) return;
        float[] data = new float[pts.Length * 6];
        for (int i = 0; i < pts.Length; i++)
        {
            data[i * 6 + 0] = pts[i].X;
            data[i * 6 + 1] = pts[i].Y;
            data[i * 6 + 2] = color.X;
            data[i * 6 + 3] = color.Y;
            data[i * 6 + 4] = color.Z;
            data[i * 6 + 5] = color.W;
        }

        _gl.UseProgram(_program);
        _gl.BindVertexArray(_lineVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _lineVbo);
        fixed (float* p = data)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(data.Length * sizeof(float)), p, BufferUsageARB.StreamDraw);
        _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 24, (void*)0);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, 24, (void*)8);
        _gl.EnableVertexAttribArray(1);
        _gl.DrawArrays(type, 0, (uint)pts.Length);
        _gl.BindVertexArray(0);
    }

    public void Dispose()
    {
        if (_lineVao != 0) _gl.DeleteVertexArray(_lineVao);
        if (_lineVbo != 0) _gl.DeleteBuffer(_lineVbo);
        if (_program != 0) _gl.DeleteProgram(_program);
    }
}
