using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;

namespace Factoryzation.Core.Engine;

public sealed class Profiler : IDisposable
{
    private struct Span
    {
        public string Name;
        public double Milliseconds;
    }

    private readonly object _lock = new();
    private readonly List<Span> _current = new();
    private readonly Stopwatch _frameSw = new();
    private readonly Stopwatch _sw = new();
    private readonly Timer _reportTimer;
    private bool _enabled;

    private double _lastFrameMs;
    private readonly Queue<double> _frameTimes = new();
    private readonly Queue<double> _frameWall = new();
    private readonly Stopwatch _wallSw = new();
    private double _maxFrameMs;

    // Background-thread cumulative cost (gen/mesh workers), read independently of frame sections.
    private double _bgGenMs;
    private double _bgMeshMs;
    private long _bgGenCalls;
    private long _bgMeshCalls;

    public void BeginFrame()
    {
        if (!_enabled) return;
        lock (_lock)
        {
            _current.Clear();
        }
        _sw.Restart();
        _frameSw.Restart();
    }

    public void Mark(string name)
    {
        if (!_enabled) return;
        _sw.Stop();
        lock (_lock)
        {
            _current.Add(new Span { Name = name, Milliseconds = _sw.Elapsed.TotalMilliseconds });
        }
        _sw.Restart();
    }

    public void EndFrame()
    {
        if (!_enabled) return;
        _frameSw.Stop();
        _lastFrameMs = _frameSw.Elapsed.TotalMilliseconds;
        lock (_lock)
        {
            _maxFrameMs = System.Math.Max(_maxFrameMs, _lastFrameMs);
            double wall = _wallSw.Elapsed.TotalSeconds;
            _frameTimes.Enqueue(_lastFrameMs);
            _frameWall.Enqueue(wall);
            if (_frameTimes.Count > 300)
            {
                _frameTimes.Dequeue();
                _frameWall.Dequeue();
            }
        }
    }

    public void Enable()
    {
        _enabled = true;
        _reportTimer.Change(0, 1000);
    }

    public void Disable()
    {
        _enabled = false;
        _reportTimer.Change(Timeout.Infinite, Timeout.Infinite);
    }

    public bool Enabled => _enabled;

    public void AddBackground(string kind, double milliseconds)
    {
        if (!_enabled) return;
        if (kind == "Gen")
        {
            Interlocked.Exchange(ref _bgGenMs, _bgGenMs + milliseconds);
            Interlocked.Increment(ref _bgGenCalls);
        }
        else if (kind == "Mesh")
        {
            Interlocked.Exchange(ref _bgMeshMs, _bgMeshMs + milliseconds);
            Interlocked.Increment(ref _bgMeshCalls);
        }
    }

    public Profiler()
    {
        _reportTimer = new Timer(_ => PrintReport());
        _wallSw.Start();
    }

    private void PrintReport()
    {
        if (!_enabled) return;
        StringBuilder sb = new();
        sb.AppendLine();
        sb.AppendLine("===== PROFILER =====");
        double avg;
        double max;
        double fps;
        int count;
        lock (_lock)
        {
            count = _frameTimes.Count;
            avg = count == 0 ? 0 : _frameTimes.Average();
            max = _maxFrameMs;
            fps = count < 2 ? 0 : (count - 1) / (_frameWall.Last() - _frameWall.Peek());
        }
        sb.AppendLine($"FPS: {fps,6:F0}   frames sampled: {count,4}   avg frame: {avg,8:F2} ms   worst frame: {max,8:F2} ms   (budget 16.67ms @60fps)");

        List<Span> snapshot;
        lock (_lock)
        {
            snapshot = new List<Span>(_current);
        }
        if (snapshot.Count > 0)
        {
            double total = snapshot.Sum(s => s.Milliseconds);
            foreach (Span s in snapshot.OrderByDescending(s => s.Milliseconds))
            {
                double pct = total > 0 ? s.Milliseconds / total * 100.0 : 0;
                string bar = new string('#', System.Math.Min(40, (int)(pct / 2.5)));
                sb.AppendLine($"  {s.Name,-22} {s.Milliseconds,8:F2} ms  {pct,5:F1}%  {bar}");
            }
        }
        else
        {
            sb.AppendLine("  (no frame sections recorded yet)");
        }

        double bgGenMs, bgMeshMs;
        long bgGenCalls, bgMeshCalls;
        bgGenMs = Interlocked.Exchange(ref _bgGenMs, 0);
        bgMeshMs = Interlocked.Exchange(ref _bgMeshMs, 0);
        bgGenCalls = Interlocked.Exchange(ref _bgGenCalls, 0);
        bgMeshCalls = Interlocked.Exchange(ref _bgMeshCalls, 0);
        double bgTotal = bgGenMs + bgMeshMs;
        if (bgTotal > 0)
        {
            double span = count < 2 ? 1 : (_frameWall.Last() - _frameWall.Peek());
            double genPerSec = bgGenMs / span;
            double meshPerSec = bgMeshMs / span;
            double genPct = bgGenMs / bgTotal * 100.0;
            double meshPct = bgMeshMs / bgTotal * 100.0;
            string genBar = new string('#', System.Math.Min(40, (int)(genPct / 2.5)));
            string meshBar = new string('#', System.Math.Min(40, (int)(meshPct / 2.5)));
            sb.AppendLine($"  -- background threads (per sec) --");
            sb.AppendLine($"  {"Thread.Gen",-22} {genPerSec,8:F2} ms/s  {bgGenCalls,6} calls  {genPct,5:F1}%  {genBar}");
            sb.AppendLine($"  {"Thread.Mesh",-22} {meshPerSec,8:F2} ms/s  {bgMeshCalls,6} calls  {meshPct,5:F1}%  {meshBar}");
        }
        sb.AppendLine("================================");
        Console.WriteLine(sb.ToString());
        _maxFrameMs = 0;
    }

    public void Dispose()
    {
        _reportTimer?.Dispose();
    }
}
