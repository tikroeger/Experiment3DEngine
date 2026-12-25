namespace Sim;

/// <summary>
/// What goes wrong in a steam plant, ready-made. A game takes what it wants (<see cref="AddTo"/>, or single ones with <see cref="MachineFaults.Add"/>) and
/// changes numbers with <c>with</c>. Not part of <see cref="PlantMachines.AddTo"/>: without it nothing ever wears.
/// </summary>
public static class PlantFaults
{
    /// <summary>
    /// A bearing that wants oil. Some twenty minutes at full speed until it can be heard, an engine that has to work against it all the while, and at
    /// last it seizes. A pump that runs empty has it in a tenth of the time. Oiling is done while it turns, as it always was.
    /// </summary>
    public static readonly FaultDef DryBearing = new("dry_bearing")
    {
        On = new[] { "engine", "open_engine", "turbine", "generator", "pump", "steam_pump" },
        Causes = new[] { FaultCause.Running(120) with { UpTo = 300 }, FaultCause.Running(40) with { From = 300 }, FaultCause.RunningEmpty(12) },
        Slows = 300, Drags = 10, Breaks = true, MendPerUnit = 500, Place = LargeMachines.Bearing,
    };

    /// <summary>
    /// The joint behind a steam valve. Opening it further than a quarter before it has warmed through starts it, and never tears it open; from then on it grows by itself
    /// as long as there is pressure on it, the more the faster. It can be tightened only with the valve shut and the pipe empty.
    /// </summary>
    public static readonly FaultDef LeakingJoint = new("leaking_joint")
    {
        On = new[] { "steam_valve", "reducing_valve" },
        Causes = new[] { FaultCause.ColdStart(port: 1, at: 250, minutes: 0.6) with { UpTo = 350 }, FaultCause.Reading(NetworkQuantity.Pressure, port: 1, at: 50, full: 600, minutes: 25) with { From = 100 } },
        Leaks = 1, LeakPort = 1, MendBelow = 20,
    };

    /// <summary>
    /// A joint of the condenser that lets air in. Nothing comes out and nothing drips: the vacuum gets worse, day after day, and the engine wants more coal. It can be tightened while everything runs.
    /// </summary>
    public static readonly FaultDef AirLeak = new("air_leak")
    {
        On = new[] { "surface_condenser" },
        Causes = new[] { FaultCause.Reading(NetworkQuantity.Pressure, port: 0, at: -20, full: -95, minutes: 45) },
        Leaks = 3, LeakPort = 0, MendPerUnit = 200,
    };

    public static readonly IReadOnlyList<FaultDef> All = new[] { DryBearing, LeakingJoint, AirLeak };

    /// <summary>What else has bearings, in a plant with a vacuum (<see cref="PlantKit.AddCondensingTo"/>) or with <see cref="LargeMachines"/>.</summary>
    private static readonly string[] MoreBearings = { "condensing_engine", "condensing_turbine", "air_pump", LargeMachines.Engine };

    /// <summary>Adds all of them, each to those of its machines that there are.</summary>
    public static void AddTo(Simulation sim)
    {
        foreach (var fault in All)
            if (sim.Machines.Faults.DefOf(fault.Name) == null && (fault == DryBearing ? fault.On.Concat(MoreBearings) : fault.On).Where(m => sim.Machines.DefOf(m) != null).ToArray() is { Length: > 0 } on)
                sim.Machines.Faults.Add(fault with { On = on });
    }
}
