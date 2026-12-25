using System;
using System.Collections.Generic;

/// <summary>
/// What a machine tells its voice, read anew in every frame. The sounds know no machine: which value does what is said in
/// sounds/voices.json, so whoever has a new condition answers to a new name here and writes a line there.
/// </summary>
public interface IMachineSound
{
    /// <summary>Turns or strokes since it was built; it only grows, and it is the rhythm: beats fall where it passes their place in the turn.</summary>
    double Phase { get; }
    /// <summary>Turns or strokes in a second of the game.</summary>
    float Speed { get; }
    /// <summary>How strong a condition is, or how high a reading stands, 0 to 1000. 0 for a name the machine does not know.</summary>
    int Get(string name);
}

/// <summary>Values to set by hand: for a machine that has no simulation behind it, and for tests.</summary>
public sealed class MachineValues : IMachineSound
{
    private readonly Dictionary<string, int> _values = new();
    public double Phase { get; set; }
    public float Speed { get; set; }

    public int Get(string name) => _values.GetValueOrDefault(name);
    public void Set(string name, int value) => _values[name] = Math.Clamp(value, 0, 1000);
    public void Clear() => _values.Clear();

    /// <summary>Lets it run on for a while.</summary>
    public void Run(double seconds) => Phase += Speed * seconds;
}

/// <summary>
/// Makes an even phase and a speed out of a count that goes up in steps, as that of the cycles of a network node does ten times a second.
/// Beats straight from such a count would limp.
/// </summary>
public sealed class SteadyPhase
{
    private double _counted;
    private bool _started;
    public double Phase { get; private set; }
    public float Speed { get; private set; }

    /// <param name="counted">Turns so far, as counted.</param>
    /// <param name="seconds">Of the game, since the last time.</param>
    public void Follow(double counted, double seconds)
    {
        // A save was loaded, or the machine is another one.
        if (!_started || counted < _counted || counted - Phase > 3)
        {
            (_started, _counted, Phase, Speed) = (true, counted, counted, 0);
            return;
        }
        if (seconds <= 0) return;
        double now = (counted - _counted) / seconds;
        _counted = counted;
        Speed += (float)((now - Speed) * (1 - Math.Exp(-seconds / 0.35)));
        if (now == 0 && Speed < 0.02f) Speed = 0;
        // It runs at its speed and is drawn gently to the count, but never backwards.
        double next = Phase + Speed * seconds;
        next += (counted - next) * (1 - Math.Exp(-seconds / 0.5));
        Phase = Math.Max(Phase, next);
    }
}
