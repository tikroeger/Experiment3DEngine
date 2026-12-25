namespace Sim;

public sealed partial class Simulation
{
    private HazardSim? _hazards;

    /// <summary>
    /// What agents are exposed to: flames, heat, cold, gas, explosions, falling debris. Created
    /// on first use, so a game that never touches it pays nothing. It is then the system "hazards"
    /// in <see cref="StepPhase.AfterWorld"/>, right behind the structure. In a tick without a step
    /// of the world, also while a player thinks, blows are told at its very end. A file that holds its state brings it back by itself.
    /// </summary>
    public HazardSim Hazards => _hazards ??= CreateHazards();

    private HazardSim CreateHazards()
    {
        var hazards = new HazardSim(this);
        AddEngineSystem(HazardSim.StateKey, StepPhase.AfterWorld, 0, rank: 1, _ => hazards.Step());
        return hazards;
    }

    /// <summary>Tells of the blows of a tick in which the world has not stepped. As inside a system: no Step, and turns end afterwards.</summary>
    private void TellBlows()
    {
        if (_hazards is not { HasNews: true } hazards) return;
        int loads = World.LoadCount;
        List<Exception>? errors = null;
        _runningSystems = true;
        try { hazards.Tell(); }
        catch (Exception e) { World.Note(e, ref errors); }
        finally { _runningSystems = false; }
        if (World.LoadCount == loads) PassOn();
        World.Throw(errors);
    }

    /// <summary>
    /// After loading a save made while a system told its events: the rest of them, before the
    /// systems that came after it. They count as inside a system, as they would have been.
    /// </summary>
    private void TellRest()
    {
        if (_runningSystems || !(GasFire.HasRest || _hazards is { HasRest: true } || _flights is { HasRest: true } || _rolling is { HasRest: true } || _traps is { HasRest: true })) return;
        _runningSystems = true;
        try
        {
            if (GasFire.HasRest) GasFire.TellRest(); // (a save is made in one of them, never in several)
            else if (_hazards is { HasRest: true }) _hazards.TellRest();
            else if (_flights is { HasRest: true }) _flights.TellRest();
            else if (_rolling is { HasRest: true }) _rolling.TellRest();
            else _traps!.TellRest();
        }
        finally { _runningSystems = false; }
    }
}
