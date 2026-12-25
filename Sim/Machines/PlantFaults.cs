namespace Sim;

/// <summary>
/// What goes wrong in a steam plant, ready-made. A game takes what it wants (<see cref="AddTo"/>, or single ones with <see cref="MachineFaults.Add"/>) and
/// changes numbers with <c>with</c>. Not part of <see cref="PlantMachines.AddTo"/>: without it nothing ever wears.
/// </summary>
public static class PlantFaults
{
    // First, because what follows is made of them.
    private static readonly string[] Pistons = { "condensing_engine", "slide_engine", "mill_engine", "fast_engine", "high_cylinder", "middle_cylinder", "low_cylinder" };
    private static readonly string[] Boilers = { "cornish_boiler", "lancashire_boiler", "water_tube_boiler" };
    private static readonly string[] Fires = Boilers.Prepend("furnace").ToArray();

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

    /// <summary>
    /// A big end that has worked loose: hard iron, twice in every turn. Slowly in every engine, in minutes in one that races. Left alone it wrecks the engine. The engine has to stand for it.
    /// </summary>
    public static readonly FaultDef Knock = new("knock")
    {
        On = Pistons, Causes = new[] { FaultCause.Running(150), FaultCause.Reading(NetworkQuantity.Speed, port: 1, at: 330, full: 420, minutes: 6) },
        Wastes = 150, Drags = 5, Breaks = true, MendStanding = true, MendPerUnit = 200,
    };

    /// <summary>Clinker between the bars: the fire gets less and less air, smokes and burns low, though the chimney draws as ever. A few strokes with the slice bar, while it burns.</summary>
    public static readonly FaultDef ChokedGrate = new("choked_grate")
    {
        On = Fires, Causes = new[] { FaultCause.Running(18) }, Chokes = 750, MendPerUnit = 500,
    };

    /// <summary>
    /// Scale on the plates of a boiler: the heat goes up the chimney and not into the water. Nobody hears it; the coal bill tells, and a flue that is hotter than it was. It is chipped off from inside,
    /// with the fire out and the boiler cold, so one needs a second boiler or a Sunday.
    /// </summary>
    public static readonly FaultDef Scale = new("scale")
    {
        On = Boilers, Causes = new[] { FaultCause.Running(300) }, HeardAt = 300, Wastes = 450, LeakPort = 1, MendStanding = true, MendBelow = 60, MendPerUnit = 100,
    };

    /// <summary>Soot on the tubes in the flue, of an economiser or a superheater. It is swept off at any time.</summary>
    public static readonly FaultDef Soot = new("soot")
    {
        On = new[] { "economiser", "superheater" }, Causes = new[] { FaultCause.Reading(NetworkQuantity.Temperature, port: 0, at: 100, full: 300, minutes: 40) }, Wastes = 700, MendPerUnit = 250,
    };

    /// <summary>
    /// A belt that has stretched: it holds less and less, slaps, and slips under a load it carried yesterday. Slipping burns the leather, so that it gets worse the faster the longer one looks on, until it flies off.
    /// It is shortened with the shaft standing.
    /// </summary>
    public static readonly FaultDef SlippingBelt = new("slipping_belt")
    {
        On = PlantKit.Belts.Select(b => b.Name).ToArray(), Causes = new[] { FaultCause.Running(90), FaultCause.Slipping(5) }, Wastes = 700, Breaks = true, MendStanding = true, MendPerUnit = 400,
    };

    /// <summary>
    /// A dynamo that gives more than four fifths of the most it can. It does so for some minutes, and that is what one sells a peak with; but its windings get hot, hum, smell, smoke, and burn through. Given less to do in
    /// time they cool down again by themselves. Nobody can mend it otherwise.
    /// </summary>
    public static readonly FaultDef HotWindings = new("hot_windings")
    {
        On = new[] { "generator", "great_generator" }, Causes = new[] { FaultCause.Loaded(800, 4) }, Heals = 6, Breaks = true, MendStanding = true, MendPerUnit = 50,
    };

    public static readonly IReadOnlyList<FaultDef> All = new[] { DryBearing, LeakingJoint, AirLeak, Knock, ChokedGrate, Scale, Soot, SlippingBelt, HotWindings };

    /// <summary>What else has bearings, in a plant with a vacuum (<see cref="PlantKit.AddCondensingTo"/>) or with <see cref="LargeMachines"/>.</summary>
    private static readonly string[] MoreBearings = Pistons.Concat(new[] { "condensing_turbine", "air_pump", "flue_fan", "great_turbine", "great_generator", LargeMachines.Engine, LargeMachines.Upright }).ToArray();

    /// <summary>Adds all of them, each to those of its machines that there are.</summary>
    public static void AddTo(Simulation sim)
    {
        foreach (var fault in All)
            if (sim.Machines.Faults.DefOf(fault.Name) == null && (fault == DryBearing ? fault.On.Concat(MoreBearings) : fault.On).Where(m => sim.Machines.DefOf(m) != null).ToArray() is { Length: > 0 } on)
                sim.Machines.Faults.Add(fault with { On = on });
    }
}
