using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;

namespace Factoryzation.Core.Engine;

// GPU timing via GL_TIME_ELAPSED timer queries (OpenGL 3.3+, available in the 4.1 core context).
// Each Begin() records a query object into a small ring buffer; the result is picked
// up N frames later when the driver signals availability (QueryCounterAvailable).
// This is async: the CPU never blocks waiting for the GPU, so the profiler
// adds zero render-stall overhead when enabled, and exactly zero when not.
public sealed class GpuProfiler : IDisposable
{
    private const int RingSize = 3;
    private const int MaxSections = 32;

    private struct PendingQuery
    {
        public string Name;
        public uint Query;
    }

    private readonly GL _gl;
    private readonly Queue<PendingQuery>[] _rings;
    private readonly Dictionary<string, double> _accum = new();
    private readonly Dictionary<string, int> _frames = new();
    private readonly Queue<uint> _freeQueries = new();
    private bool _enabled;
    private string? _openSection;
    private uint _openQuery;

    // Aggregated results (milliseconds), reset every time the CPU profiler drains them.
    public Dictionary<string, double> LastResults { get; } = new();
    public int FramesMeasured { get; private set; }

    public bool Enabled => _enabled;

    public GpuProfiler(GL gl)
    {
        _gl = gl;
        _rings = new Queue<PendingQuery>[RingSize];
        for (int i = 0; i < RingSize; i++) _rings[i] = new Queue<PendingQuery>();
    }

    public void Enable()
    {
        _enabled = true;
    }

    public void Disable()
    {
        _enabled = false;
        CloseOpen();
        DrainAll();
    }

    // Call at the very start of the render pass (after BeginRender).
    public void BeginFrame()
    {
        if (!_enabled) return;
        DrainOldestRing();
    }

    // Call at the very end of the render pass (Before SwapBuffers / Present).
    public void EndFrame()
    {
        if (!_enabled) return;
        CloseOpen();
    }

    public void Begin(string name)
    {
        if (!_enabled) return;
        CloseOpen();
        if (!_freeQueries.TryDequeue(out uint q))
        {
            q = _gl.GenQuery();
        }
        _gl.BeginQuery(QueryTarget.TimeElapsed, q);
        _openSection = name;
        _openQuery = q;
    }

    public void End()
    {
        if (!_enabled || _openSection == null) return;
        _gl.EndQuery(QueryTarget.TimeElapsed);
        _rings[RingSize - 1].Enqueue(new PendingQuery { Name = _openSection, Query = _openQuery });
        _openSection = null;
    }

    private void CloseOpen()
    {
        if (_openSection != null) End();
    }

    // Reads back the ring that is RingSize-1 frames old: by then the GPU has
    // almost certainly retired those queries, so QueryCounterAvailable is true
    // and GetQueryObject returns immediately without stalling the pipeline.
    private void DrainOldestRing()
    {
        var ring = _rings[0];
        for (int i = 0; i < RingSize - 1; i++) _rings[i] = _rings[i + 1];
        _rings[RingSize - 1] = ring;
        while (ring.Count > 0)
        {
            var p = ring.Dequeue();
            _gl.GetQueryObject(p.Query, QueryObjectParameterName.QueryResultAvailable, out int avail);
            if (avail == 0)
            {
                // GPU is more than RingSize frames behind (very unlikely); skip this sample.
                _freeQueries.Enqueue(p.Query);
                continue;
            }
            _gl.GetQueryObject(p.Query, QueryObjectParameterName.QueryResult, out long ns);
            double ms = ns / 1_000_000.0;
            _accum.TryGetValue(p.Name, out double cur);
            _accum[p.Name] = cur + ms;
            _frames.TryGetValue(p.Name, out int f);
            _frames[p.Name] = f + 1;
            _freeQueries.Enqueue(p.Query);
        }
    }

    private void DrainAll()
    {
        for (int i = 0; i < RingSize; i++)
        {
            var ring = _rings[i];
            while (ring.Count > 0)
            {
                var p = ring.Dequeue();
                _gl.GetQueryObject(p.Query, QueryObjectParameterName.QueryResultAvailable, out int avail);
                if (avail != 0)
                {
                    _gl.GetQueryObject(p.Query, QueryObjectParameterName.QueryResult, out long ns);
                    double ms = ns / 1_000_000.0;
                    _accum.TryGetValue(p.Name, out double cur);
                    _accum[p.Name] = cur + ms;
                }
                _freeQueries.Enqueue(p.Query);
            }
        }
    }

    // Called once per report tick by the CPU profiler. Moves accumulated sums into
    // LastResults (as averages per frame) so PrintReport can render the GPU column,
    // then resets the accumulators for the next interval.
    public void SnapshotAndReset()
    {
        FramesMeasured = 0;
        LastResults.Clear();
        foreach (var kv in _accum)
        {
            int f = _frames.TryGetValue(kv.Key, out int fc) ? fc : 0;
            if (f > 0)
            {
                LastResults[kv.Key] = kv.Value / f;
                FramesMeasured = System.Math.Max(FramesMeasured, f);
            }
        }
        _accum.Clear();
    }

    public void Dispose()
    {
        DrainAll();
        while (_freeQueries.Count > 0) _gl.DeleteQuery(_freeQueries.Dequeue());
    }
}
