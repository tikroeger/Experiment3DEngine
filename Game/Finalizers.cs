using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;

/// <summary>
/// Keeps a fault in Godot's C# binding from ending the game. Always there (project.godot, autoload).
///
/// What the garbage collector finds unused is destroyed on a thread of its own. For an Array, a Dictionary, a Variant, a StringName or a NodePath the binding then hands Godot the
/// address of a field inside the object without pinning it. If the next collection moves the object in that moment, Godot writes its zero to where the object was, and something
/// else is damaged: "Disposable not registered" some time later, or a crash (godotengine/godot#123707). So after each collection the game waits until all is destroyed, before it
/// makes enough garbage for the next one. Two collections within one frame are not covered; therefore what is large is let go of at once and not left to the collector
/// (<see cref="Surfaces.Put"/>, <see cref="Surfaces.Free"/>). To be thrown out when the binding pins.
/// </summary>
public sealed partial class Finalizers : Node
{
    private int _seen;
    /// <summary>What each wait has cost, in ms, when it was, and how much there was to destroy.</summary>
    private readonly List<(double Cost, double At, long Things)> _waits = new();
    /// <summary>`--finalizers` prints at the end how long the game has waited, and when longest.</summary>
    private readonly bool _tells = OS.GetCmdlineUserArgs().Contains("--finalizers");

    public override void _Ready() => (ProcessMode, ProcessPriority) = (ProcessModeEnum.Always, int.MinValue);

    public override void _Process(double delta)
    {
        int count = GC.CollectionCount(0);
        if (count == _seen) return;
        long things = _tells ? GC.GetGCMemoryInfo().FinalizationPendingCount : 0, from = Stopwatch.GetTimestamp();
        GC.WaitForPendingFinalizers();
        _seen = count;
        if (_tells) _waits.Add((Stopwatch.GetElapsedTime(from).TotalMilliseconds, Time.GetTicksMsec() / 1000.0, things));
    }

    public override void _ExitTree()
    {
        if (_tells && _waits.Count > 0)
            GD.Print(FormattableString.Invariant($"finalizers: {GC.CollectionCount(0)} collections, waited {_waits.Count} times, {_waits.Average(w => w.Cost):0.00} ms each; longest: ")
                + string.Join(", ", _waits.OrderByDescending(w => w.Cost).Take(6).Select(w => FormattableString.Invariant($"{w.Cost:0.0} ms for {w.Things} at {w.At:0} s"))));
    }
}
