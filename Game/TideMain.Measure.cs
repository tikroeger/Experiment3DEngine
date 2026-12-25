using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Sim;

// Where the time of a frame goes: `-- --measure=frames` plays on from where the other arguments have led, prints a table and quits.
// Together with --play it measures the whole evening, and tells of the slowest frames.
public partial class TideMain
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
    private int _told;
    /// <summary>What the script waits for, for the words in between.</summary>
    private string _doing = "";

    /// <summary>At the end of the frame's own work.</summary>
    private void MeasureEnd()
    {
        var root = GetViewport().GetViewportRid();
        if (_frames == 1) RenderingServer.ViewportSetMeasureRenderTime(root, true);
        NoteRedraw();
        long now = Stopwatch.GetTimestamp();
        if (_frameBegan != 0)
        {
            double whole = Stopwatch.GetElapsedTime(_frameBegan, now).TotalMilliseconds;
            Note("WHOLE FRAME", whole);
            Note(Turns ? "whole frame, turns" : _speed > 1 ? "whole frame, fast" : "whole frame, real time", whole);
            if (whole > 20 && _frames > 60)
                _slow.Add((whole, $"{whole:0.0} ms at {_game.Seconds:0.0} s {_game.Sim.Mode} floor {_shownFloor}: "
                    + string.Join(", ", _times!.Where(t => t.Value.Count == _frames && t.Value[^1] > 1 && !t.Key.StartsWith("whole", StringComparison.OrdinalIgnoreCase)).OrderByDescending(t => t.Value[^1]).Take(5).Select(t => $"{t.Key} {t.Value[^1]:0.0}"))));
        }
        _frameBegan = now;
        Note("draw, processor", RenderingServer.ViewportGetMeasuredRenderTimeCpu(root) + RenderingServer.GetFrameSetupTimeCpu());
        Note("draw, graphics card", RenderingServer.ViewportGetMeasuredRenderTimeGpu(root));
        if (_play != "" && Time.GetTicksMsec() > _nextWord)
        {
            _nextWord = Time.GetTicksMsec() + 10_000;
            string Of(string part) => _times!.TryGetValue(part, out var t) && t.Count > 0 ? $"{t.Skip(_told).DefaultIfEmpty(0).Average():0.0}" : "-";
            GD.Print($"... {_nextWord / 1000 - 10} s: frame {_frames}, game at {_game.Seconds:0} s {_game.Sim.Mode}, {_doing}; ms a frame {Of("WHOLE FRAME")}, card {Of("draw, graphics card")}, rules {Of("the rules, a step")}, world view {Of("node WorldView")}, hover {Of("own: hover")}");
            _told = _frames;
        }
        // A wrong name's leap of the sea, without the name.
        if (_frames == 60 && OS.GetCmdlineUserArgs().Contains("--leap"))
            typeof(Tide.TideGame).GetMethod("LeapUp", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(_game, null);
        if (_play != "" || _frames < _measure + 60) return;
        PrintTimes();
        GetTree().Quit();
    }

    private readonly List<(double Ms, string Text)> _slow = new();

    // What it takes to draw a moving sea anew: from the frame in which its surface was seen to have moved until nothing is rebuilt any more.
    private int _redraws, _redrawnChunks, _redrawFrames, _longestRedraw, _redrawing = -1, _seaSeen;
    private double _redrawMs;

    private void NoteRedraw()
    {
        int sea = _game.World.GetFill(new Int3(1, (int)System.Math.Ceiling(_game.SeaLevel) - 1, 0)).Amt;
        if (_frames <= 60)
        {
            _seaSeen = sea;
            return;
        }
        if (sea != _seaSeen)
        {
            (_seaSeen, _redrawing) = (sea, 0);
            _redraws++;
        }
        if (_redrawing < 0) return;
        _redrawnChunks += _view.LastRebuilt;
        _redrawMs += _view.LastFrameMs;
        _redrawFrames++;
        _longestRedraw = Math.Max(_longestRedraw, ++_redrawing);
        if (_view.LastRebuilt == 0 && _redrawing > 8) _redrawing = -1;
    }

    private void PrintTimes()
    {
        if (_times == null) return;
        double M(Performance.Monitor m) => Performance.GetMonitor(m);
        GD.Print($"at {_game.Seconds:0} s, sea {_game.SeaLevel:0.00}, {_game.Sim.Mode}, floor {_shownFloor}, awake cells {_game.Sim.Materials.AwakeCount}, "
            + $"draw calls {M(Performance.Monitor.RenderTotalDrawCallsInFrame)}, objects {M(Performance.Monitor.RenderTotalObjectsInFrame)}, triangles {M(Performance.Monitor.RenderTotalPrimitivesInFrame)}, "
            + $"nodes {M(Performance.Monitor.ObjectNodeCount)}, screen {GetViewport().GetVisibleRect().Size} window {DisplayServer.WindowGetSize()}");
        foreach (var (part, all) in _times!.OrderByDescending(t => t.Value.Skip(60).Sum()))
        {
            var list = all.Skip(60).Order().ToList();
            if (list.Count > 0) GD.Print($"{part,-28} mean {list.Average(),7:0.000}   middle {list[list.Count / 2],7:0.000}   95% {list[list.Count * 95 / 100],7:0.000}   worst {list[^1],7:0.000}");
        }
        foreach (var (_, text) in _slow.OrderByDescending(f => f.Ms).Take(25)) GD.Print(text);
        if (_redraws > 0)
            GD.Print($"the sea's surface moved {_redraws} times: {_redrawnChunks} chunks built anew in {_redrawMs:0} ms, {(double)_redrawnChunks / _redraws:0.0} chunks and {_redrawMs / _redraws:0.0} ms each time, "
                + $"{_redrawMs / Math.Max(_redrawnChunks, 1):0.00} ms a chunk; spread over {_redrawFrames} frames, at most {_longestRedraw} for one");
        GD.Print($"{_slow.Count} of {_frames} frames took more than 20 ms");
    }
}
