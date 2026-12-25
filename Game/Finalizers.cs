using System;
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
    private int _waits;
    private double _all, _worst;
    /// <summary>`--finalizers` prints at the end what the waiting has cost.</summary>
    private readonly bool _tells = OS.GetCmdlineUserArgs().Contains("--finalizers");

    public override void _Ready() => (ProcessMode, ProcessPriority) = (ProcessModeEnum.Always, int.MinValue);

    public override void _Process(double delta)
    {
        int count = GC.CollectionCount(0);
        if (count == _seen) return;
        long from = Stopwatch.GetTimestamp();
        GC.WaitForPendingFinalizers();
        _seen = count;
        double ms = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        (_waits, _all, _worst) = (_waits + 1, _all + ms, Math.Max(_worst, ms));
    }

    public override void _ExitTree()
    {
        if (_tells) GD.Print(FormattableString.Invariant($"finalizers: {GC.CollectionCount(0)} collections, waited {_waits} times, {_all / Math.Max(1, _waits):0.00} ms each, at worst {_worst:0.00} ms"));
    }
}
