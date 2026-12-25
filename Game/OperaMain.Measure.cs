using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Opera;
using Sim;

// Where the time of a frame goes: `-- --measure=frames` plays on from where the other arguments have led, prints a table and quits.
// Together with --play it measures the whole evening, and tells of the slowest frames.
public partial class OperaMain
{
    private int _measure;
    private Dictionary<string, List<double>>? _times;

    /// <summary>Runs a part of the frame, and in a measured run notes how long it took.</summary>
    private void Timed(string part, Action run)
    {
        if (_times == null)
        {
            run();
            return;
        }
        long start = Stopwatch.GetTimestamp();
        run();
        Note(part, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    private void Note(string part, double ms)
    {
        if (!_times!.TryGetValue(part, out var list)) _times[part] = list = new();
        // A part that runs more than once in a frame counts once, with the sum.
        while (list.Count < _frames - 1) list.Add(0);
        if (list.Count == _frames) list[^1] += ms;
        else list.Add(ms);
    }

    /// <summary>Does by hand, with a watch, what the engine would do with every node of ours in a frame.</summary>
    private void MeasureFrame(double delta)
    {
        // Looking through the tree is itself slow; what is new is caught within half a second.
        if (_frames % 30 == 1)
        {
            _ours.Clear();
            _ours.AddRange(Scripted(this).Where(n => n != this && n.GetType().GetMethod("_Process")!.DeclaringType!.Namespace != "Godot"));
            foreach (var node in _ours) node.SetProcess(false);
        }
        foreach (var node in _ours)
        {
            if (IsInstanceValid(node) && node.IsInsideTree() && !node.IsQueuedForDeletion()) Timed($"node {node.GetType().Name}", () => node._Process(delta));
        }

        static IEnumerable<Node> Scripted(Node root)
        {
            var all = new List<Node>();
            var open = new Stack<Node>([root]);
            while (open.TryPop(out var n))
            {
                if (n.GetType().Namespace != "Godot") all.Add(n);
                foreach (var child in n.GetChildren()) open.Push(child);
            }
            return all;
        }
    }

    private readonly List<Node> _ours = new();
    private long _frameBegan;
    private ulong _nextWord;
    private int _toldUpTo;
    /// <summary>What the script waits for, for the words in between.</summary>
    private string _doing = "";

    /// <summary>At the end of the frame's own work.</summary>
    private void MeasureEnd()
    {
        var root = GetViewport().GetViewportRid();
        if (_frames == 1) RenderingServer.ViewportSetMeasureRenderTime(root, true);
        long now = Stopwatch.GetTimestamp();
        if (_frameBegan != 0)
        {
            double whole = Stopwatch.GetElapsedTime(_frameBegan, now).TotalMilliseconds;
            Note("WHOLE FRAME", whole);
            Note(_game.Phase == Phase.Building ? "whole frame, morning" : _speed > 1 ? "whole frame, evening, fast" : "whole frame, evening", whole);
            if (whole > 20 && _frames > 60)
                _slow.Add((whole, $"{whole:0.0} ms at {Clock()}: "
                    + string.Join(", ", _times!.Where(t => t.Value.Count == _frames && t.Value[^1] > 1 && !t.Key.StartsWith("whole", StringComparison.OrdinalIgnoreCase)).OrderByDescending(t => t.Value[^1]).Take(5).Select(t => $"{t.Key} {t.Value[^1]:0.0}"))));
        }
        _frameBegan = now;
        Note("draw, processor", RenderingServer.ViewportGetMeasuredRenderTimeCpu(root) + RenderingServer.GetFrameSetupTimeCpu());
        Note("draw, graphics card", RenderingServer.ViewportGetMeasuredRenderTimeGpu(root));
        if (_play != "" && Time.GetTicksMsec() > _nextWord)
        {
            _nextWord = Time.GetTicksMsec() + 10_000;
            string Of(string part) => _times!.TryGetValue(part, out var t) && t.Count > 0 ? $"{t.Skip(_toldUpTo).DefaultIfEmpty(0).Average():0.0}" : "-";
            GD.Print($"... {_nextWord / 1000 - 10} s: frame {_frames}, game at {Clock()}, {_doing}; ms a frame {Of("WHOLE FRAME")}, card {Of("draw, graphics card")}, rules {Of("the rules, a step")}, world view {Of("node WorldView")}, hover {Of("own: hover")}");
            _toldUpTo = _frames;
        }
        if (_play != "" || _frames < _measure + 60) return;
        PrintTimes();
        GetTree().Quit();
    }

    private readonly List<(double Ms, string Text)> _slow = new();

    private string Clock() => $"evening {_game.EveningIndex + 1} {_game.Phase} {_game.Part} {_game.PartTicks / 60} s";

    private void PrintTimes()
    {
        if (_times == null) return;
        double M(Performance.Monitor m) => Performance.GetMonitor(m);
        GD.Print($"at {Clock()}, guests {_game.Guests.Count}, ushers {_game.Ushers.Count}, lamps {_game.LampCount}, "
            + $"draw calls {M(Performance.Monitor.RenderTotalDrawCallsInFrame)}, objects {M(Performance.Monitor.RenderTotalObjectsInFrame)}, triangles {M(Performance.Monitor.RenderTotalPrimitivesInFrame)}, "
            + $"nodes {M(Performance.Monitor.ObjectNodeCount)}, screen {GetViewport().GetVisibleRect().Size} window {DisplayServer.WindowGetSize()}");
        foreach (var (part, all) in _times!.OrderByDescending(t => t.Value.Skip(60).Sum()))
        {
            var list = all.Skip(60).Order().ToList();
            if (list.Count > 0) GD.Print($"{part,-28} mean {list.Average(),7:0.000}   middle {list[list.Count / 2],7:0.000}   95% {list[list.Count * 95 / 100],7:0.000}   worst {list[^1],7:0.000}");
        }
        foreach (var (_, text) in _slow.OrderByDescending(f => f.Ms).Take(25)) GD.Print(text);
        GD.Print($"{_slow.Count} of {_frames} frames took more than 20 ms");
    }
}
