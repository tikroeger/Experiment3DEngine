using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Sim;

// Where the time of a frame goes: `-- --measure=frames` plays on from where the other arguments have led, prints a table and quits.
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
        foreach (var node in Scripted(this))
        {
            if (node == this || node.GetType().GetMethod("_Process")!.DeclaringType!.Namespace == "Godot") continue;
            node.SetProcess(false);
            if (node.IsInsideTree() && !node.IsQueuedForDeletion()) Timed($"node {node.GetType().Name}", () => node._Process(delta));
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

    private long _frameBegan;

    /// <summary>At the end of the frame's own work.</summary>
    private void MeasureEnd()
    {
        var root = GetViewport().GetViewportRid();
        if (_frames == 1) RenderingServer.ViewportSetMeasureRenderTime(root, true);
        long now = Stopwatch.GetTimestamp();
        if (_frameBegan != 0) Note("WHOLE FRAME", Stopwatch.GetElapsedTime(_frameBegan, now).TotalMilliseconds);
        _frameBegan = now;
        Note("draw, processor", RenderingServer.ViewportGetMeasuredRenderTimeCpu(root) + RenderingServer.GetFrameSetupTimeCpu());
        Note("draw, graphics card", RenderingServer.ViewportGetMeasuredRenderTimeGpu(root));
        if (_frames < _measure + 60) return;
        double M(Performance.Monitor m) => Performance.GetMonitor(m);
        GD.Print($"at {_game.Seconds:0} s, sea {_game.SeaLevel:0.00}, {_game.Sim.Mode}, floor {_shownFloor}, awake cells {_game.Sim.Materials.AwakeCount}, "
            + $"draw calls {M(Performance.Monitor.RenderTotalDrawCallsInFrame)}, objects {M(Performance.Monitor.RenderTotalObjectsInFrame)}, triangles {M(Performance.Monitor.RenderTotalPrimitivesInFrame)}, "
            + $"nodes {M(Performance.Monitor.ObjectNodeCount)}, screen {GetViewport().GetVisibleRect().Size} window {DisplayServer.WindowGetSize()}");
        foreach (var (part, all) in _times!.OrderByDescending(t => t.Value.Skip(60).Sum()))
        {
            var list = all.Skip(60).Order().ToList();
            if (list.Count > 0) GD.Print($"{part,-28} mean {list.Sum() / _measure,7:0.000}   middle {list[list.Count / 2],7:0.000}   95% {list[list.Count * 95 / 100],7:0.000}   worst {list[^1],7:0.000}");
        }
        GetTree().Quit();
    }
}
