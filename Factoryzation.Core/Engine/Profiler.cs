using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Runtime.InteropServices;

namespace Factoryzation.Core.Engine;

public sealed class Profiler : IDisposable
{
    private struct Span
    {
        public string Name;
        public double Milliseconds;
    }

    private readonly object _lock = new();
    private readonly List<Span> _updateSections = new();
    private readonly List<Span> _renderSections = new();
    private readonly Stopwatch _frameSw = new();
    private readonly Stopwatch _sw = new();
    private readonly Timer _reportTimer;
    private bool _enabled;

    // Aggregate CPU section times between reports (avg per frame), so the report
    // shows the average cost of each section instead of a single (arbitrary) frame.
    private readonly Dictionary<string, double> _aggUpdate = new();
    private readonly Dictionary<string, double> _aggRender = new();
    private long _aggFrames;

    private double _lastFrameMs;
    private readonly Queue<double> _frameTimes = new();
    private readonly Queue<double> _frameWall = new();
    private readonly Stopwatch _wallSw = new();
    private double _maxFrameMs;

    // Whole-process CPU usage: compares process user+system time against
    // wall-clock time between reports. This is the single most useful number
    // for the "why is the CPU at 80%?" question.
    private TimeSpan _prevProcTime;
    private double _prevWallCpu;
    private double _cpuPercent;

    // Background-thread cumulative cost (gen/mesh workers), read independently of frame sections.
    private double _bgGenMs;
    private double _bgMeshMs;
    private long _bgGenCalls;
    private long _bgMeshCalls;

    // Gen "wasted" work: a coord reached the worker but was already loaded.
    // A high rate here means the main thread keeps re-enqueueing already
    // generated chunks (the infinite catch-up loop that pins the CPU).
    private long _bgGenDuplicates;
    private long _bgGenEnqueued;
    private long _bgGenFailed;
    private long _bgGenTotal;

    // Live queue diagnostics for the gen channel: how many coords are
    // sitting in the dedup set vs actually buffered in the channel.
    // A large gap (set >> channel) means coords are stuck in the set
    // and will never be picked up by a worker -> pending gen never drains.
    private int _genSetCount;
    private int _genChannelCount;
    private string? _genSample;
    private int _genChunksCount;

    // GPU side. Created lazily from Game after the GL context is initialized
    // (OnInit). Until then the GPU column simply shows "no data".
    public GpuProfiler? Gpu { get; set; }

    public void BeginFrame()
    {
        if (!_enabled) return;
        lock (_lock)
        {
            _updateSections.Clear();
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
            _updateSections.Add(new Span { Name = name, Milliseconds = _sw.Elapsed.TotalMilliseconds });
        }
        _sw.Restart();
    }

    public void BeginRender()
    {
        if (!_enabled) return;
        lock (_lock)
        {
            _renderSections.Clear();
        }
        _sw.Restart();
    }

    public void MarkRender(string name)
    {
        if (!_enabled) return;
        _sw.Stop();
        lock (_lock)
        {
            _renderSections.Add(new Span { Name = name, Milliseconds = _sw.Elapsed.TotalMilliseconds });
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
            Aggregate(_updateSections, _aggUpdate);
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

    // The render pass happens after OnUpdate in the same frame. To include
    // "Render.*" sections in the per-frame breakdown we must keep the frame
    // open across both callbacks and close it here, at the very end of OnRender.
    public void EndRenderFrame()
    {
        if (!_enabled) return;
        _sw.Stop();
        _frameSw.Stop();
        _lastFrameMs = _frameSw.Elapsed.TotalMilliseconds;
        lock (_lock)
        {
            Aggregate(_updateSections, _aggUpdate);
            Aggregate(_renderSections, _aggRender);
            _aggFrames++;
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

    private static void Aggregate(List<Span> sections, Dictionary<string, double> agg)
    {
        foreach (Span s in sections)
        {
            agg.TryGetValue(s.Name, out double cur);
            agg[s.Name] = cur + s.Milliseconds;
        }
    }

    public void Enable()
    {
        _enabled = true;
        Gpu?.Enable();
        _reportTimer.Change(0, 1000);
    }

    public void Disable()
    {
        _enabled = false;
        Gpu?.Disable();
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

    // Called when the main thread offers a coord to the gen queue.
    public void AddGenEnqueue(long count = 1)
    {
        if (!_enabled) return;
        Interlocked.Exchange(ref _bgGenEnqueued, _bgGenEnqueued + count);
    }

    // Called when a gen worker receives a coord that is already loaded.
    public void AddGenDuplicate()
    {
        if (!_enabled) return;
        Interlocked.Increment(ref _bgGenDuplicates);
    }

    public void AddGenFailed()
    {
        if (!_enabled) return;
        Interlocked.Increment(ref _bgGenFailed);
    }

    public void AddGenTotal()
    {
        if (!_enabled) return;
        Interlocked.Increment(ref _bgGenTotal);
    }

    public void SetGenQueueStats(int inSet, int inChannel, string? sample = null, int inChunks = -1)
    {
        if (!_enabled) return;
        Interlocked.Exchange(ref _genSetCount, inSet);
        Interlocked.Exchange(ref _genChannelCount, inChannel);
        _genSample = sample;
        _genChunksCount = inChunks;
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
        long aggFrames;
        Dictionary<string, double> updSnapshot;
        Dictionary<string, double> rndSnapshot;
        lock (_lock)
        {
            count = _frameTimes.Count;
            avg = count == 0 ? 0 : _frameTimes.Average();
            max = _maxFrameMs;
            fps = count < 2 ? 0 : (count - 1) / (_frameWall.Last() - _frameWall.Peek());
            aggFrames = _aggFrames;
            updSnapshot = new Dictionary<string, double>(_aggUpdate);
            rndSnapshot = new Dictionary<string, double>(_aggRender);
            _aggUpdate.Clear();
            _aggRender.Clear();
            _aggFrames = 0;
        }

        // Whole-process CPU utilization between reports. On Windows this is
        // computed from GetProcessTimes; on other platforms it falls back to
        // a 0% read (the rest of the report is still valid).
        double wallCpu = _wallSw.Elapsed.TotalSeconds;
        double wallDelta = wallCpu - _prevWallCpu;
        _cpuPercent = 0;
        try
        {
            Process process = Process.GetCurrentProcess();
            TimeSpan cur = process.UserProcessorTime + process.PrivilegedProcessorTime;
            double cpuDelta = (cur - _prevProcTime).TotalSeconds;
            if (wallDelta > 0)
            {
                double cores = System.Environment.ProcessorCount;
                _cpuPercent = System.Math.Min(100.0, cpuDelta / (wallDelta * cores) * 100.0);
            }
            _prevProcTime = cur;
        }
        catch
        {
            _cpuPercent = 0;
        }
        _prevWallCpu = wallCpu;

        double gpuTotal = 0;
        int gpuFrames = 0;
        Dictionary<string, double>? gpuSections = null;
        if (Gpu != null)
        {
            Gpu.SnapshotAndReset();
            gpuFrames = Gpu.FramesMeasured;
            gpuSections = Gpu.LastResults;
            foreach (double v in gpuSections.Values) gpuTotal += v;
        }

        sb.AppendLine($"CPU: {_cpuPercent,6:F1}%   cores: {System.Environment.ProcessorCount}   FPS: {fps,6:F0}   frames sampled: {count,4}   avg frame: {avg,8:F2} ms   worst frame: {max,8:F2} ms   (budget 16.67ms @60fps)");

        if (aggFrames > 0)
        {
            sb.AppendLine($"  -- CPU per frame (avg over {aggFrames} frames) --");
            AppendCpuTable(sb, "Update", updSnapshot, aggFrames);
            AppendCpuTable(sb, "Render", rndSnapshot, aggFrames);
            double updateTotal = updSnapshot.Values.Sum() / aggFrames;
            double renderTotal = rndSnapshot.Values.Sum() / aggFrames;
            sb.AppendLine($"  {"TOTAL",-24} {updateTotal + renderTotal,8:F2} ms   (Update {updateTotal:F2} + Render {renderTotal:F2})");
        }
        else
        {
            sb.AppendLine("  (no frame sections recorded yet)");
        }

        if (gpuSections != null && gpuFrames > 0)
        {
            sb.AppendLine($"  -- GPU per frame (avg over {gpuFrames} frames, async GL_TIME_ELAPSED) --");
            foreach (var kv in gpuSections.OrderByDescending(kv => kv.Value))
            {
                double pct = gpuTotal > 0 ? kv.Value / gpuTotal * 100.0 : 0;
                string bar = new string('#', System.Math.Min(40, (int)(pct / 2.5)));
                sb.AppendLine($"  {kv.Key,-24} {kv.Value,8:F3} ms  {pct,5:F1}%  {bar}");
            }
            sb.AppendLine($"  {"GPU.Total",-24} {gpuTotal,8:F3} ms   (vs frame budget 16.67ms)");
        }
        else
        {
            sb.AppendLine("  GPU: no async timer data yet (first frames after enable)");
        }

        double bgGenMs, bgMeshMs;
        long bgGenCalls, bgMeshCalls;
        bgGenMs = Interlocked.Exchange(ref _bgGenMs, 0);
        bgMeshMs = Interlocked.Exchange(ref _bgMeshMs, 0);
        bgGenCalls = Interlocked.Exchange(ref _bgGenCalls, 0);
        bgMeshCalls = Interlocked.Exchange(ref _bgMeshCalls, 0);
        long bgGenDup = Interlocked.Exchange(ref _bgGenDuplicates, 0);
        long bgGenEnq = Interlocked.Exchange(ref _bgGenEnqueued, 0);
        double bgTotal = bgGenMs + bgMeshMs;
        if (bgTotal > 0 || bgGenEnq > 0)
        {
            double span = count < 2 ? 1 : (_frameWall.Last() - _frameWall.Peek());
            double genPerSec = bgGenMs / span;
            double meshPerSec = bgMeshMs / span;
            double genPct = bgTotal > 0 ? bgGenMs / bgTotal * 100.0 : 0;
            double meshPct = bgTotal > 0 ? bgMeshMs / bgTotal * 100.0 : 0;
            // Fraction of one CPU core consumed by the background workers.
            double genCore = genPerSec / 1000.0;
            double meshCore = meshPerSec / 1000.0;
            string genBar = new string('#', System.Math.Min(40, (int)(genPct / 2.5)));
            string meshBar = new string('#', System.Math.Min(40, (int)(meshPct / 2.5)));
            sb.AppendLine($"  -- background threads (per sec) --");
            sb.AppendLine($"  {"Thread.Gen",-24} {genPerSec,8:F2} ms/s  {genCore,6:F2} core  {bgGenCalls,6} calls  {genPct,5:F1}%  {genBar}");
            sb.AppendLine($"  {"Thread.Mesh",-24} {meshPerSec,8:F2} ms/s  {meshCore,6:F2} core  {bgMeshCalls,6} calls  {meshPct,5:F1}%  {meshBar}");
            sb.AppendLine($"  {"Thread.Total",-24} {genPerSec + meshPerSec,8:F2} ms/s  {genCore + meshCore,6:F2} core");
            // Wasted generation: coords enqueued but already loaded when the
            // worker picked them up. A high dup rate means the main thread is
            // re-offering already-generated chunks every frame -> CPU spin.
            double dupRate = bgGenCalls > 0 ? (double)bgGenDup / bgGenCalls * 100.0 : 0;
            sb.AppendLine($"  Gen enqueued: {bgGenEnq}   Gen wasted (already loaded): {bgGenDup} ({dupRate,5:F1}% of gen calls)");
            int setCnt = Interlocked.Exchange(ref _genSetCount, 0);
            int chanCnt = Interlocked.Exchange(ref _genChannelCount, 0);
            long failed = Interlocked.Exchange(ref _bgGenFailed, 0);
            long total = Interlocked.Exchange(ref _bgGenTotal, 0);
            string? sample = Interlocked.Exchange(ref _genSample, null);
            sb.AppendLine($"  Gen total generated (lifetime): {total}   chunks currently in _chunks: {_genChunksCount}");
            sb.AppendLine($"  Gen queue: {setCnt} in dedup-set, {chanCnt} buffered in channel   (gap {setCnt - chanCnt} = stuck/never-picked-up)");
            sb.AppendLine($"  Gen FAILED (exception): {failed}");
            if (sample != null)
                sb.AppendLine($"  Gen pending split: {sample}");
        }
        sb.AppendLine("================================");
        string text = sb.ToString();
        Console.WriteLine(text);
        try
        {
            File.AppendAllText("profiler.log", text);
        }
        catch
        {
            // Never let file IO break the profiler.
        }
        _maxFrameMs = 0;
    }

    private static void AppendCpuTable(StringBuilder sb, string label, Dictionary<string, double> sections, long frames)
    {
        double total = sections.Values.Sum() / frames;
        foreach (var kv in sections.OrderByDescending(kv => kv.Value))
        {
            double msPerFrame = kv.Value / frames;
            double pct = total > 0 ? msPerFrame / total * 100.0 : 0;
            string bar = new string('#', System.Math.Min(40, (int)(pct / 2.5)));
            sb.AppendLine($"  {kv.Key,-24} {msPerFrame,8:F2} ms  {pct,5:F1}%  {bar}");
        }
        sb.AppendLine($"  {label + ".Total",-24} {total,8:F2} ms");
    }

    public void Dispose()
    {
        _reportTimer?.Dispose();
        Gpu?.Dispose();
    }
}
