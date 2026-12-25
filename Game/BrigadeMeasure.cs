using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;

/// <summary>Where the time of a frame goes, for <c>-- --measure=frames</c>: written out as a table at the end.</summary>
public sealed class BrigadeMeasure(int frames, Rid viewport)
{
    private readonly SortedDictionary<string, List<double>> _times = new(StringComparer.Ordinal);
    private long _last;
    private int _seen;

    public void Add(string what, double ms)
    {
        if (!_times.TryGetValue(what, out var list)) _times[what] = list = new();
        list.Add(ms);
    }

    /// <summary>Once per frame. True when enough was seen.</summary>
    public bool Frame()
    {
        if (_seen == 0) RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
        long now = Stopwatch.GetTimestamp();
        if (_seen > 1)
        {
            Add("1 whole frame", Stopwatch.GetElapsedTime(_last, now).TotalMilliseconds);
            Add("7 drawing, processor", RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewport));
            Add("8 drawing, graphics chip", RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport));
        }
        _last = now;
        return ++_seen > frames;
    }

    public string Table() => $"{"in milliseconds",-28}{"mean",8}{"middle",8}{"95 %",8}{"99 %",8}{"worst",8}\n" + string.Join("\n", _times.Select(t =>
    {
        var sorted = t.Value.Order().ToList();
        double At(double part) => sorted[Math.Min(sorted.Count - 1, (int)(part * sorted.Count))];
        return $"{t.Key,-28}{sorted.Average(),8:0.00}{At(0.5),8:0.00}{At(0.95),8:0.00}{At(0.99),8:0.00}{sorted[^1],8:0.00}";
    }));
}
