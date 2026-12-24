using Sim.Ai;

namespace Sim;

// The simulation's side of the NPC layer (Sim/Ai). Nothing here runs unless EnableNpcs() was called.
public sealed partial class Simulation
{
    private NpcDirector? _npcs;

    /// <summary>Teams and how they regard each other. Every agent starts on team 0, the player's.</summary>
    public Factions Factions { get; } = new();

    /// <summary>The NPC service, or null while no NPCs were ever enabled.</summary>
    public NpcDirector? Npcs => _npcs;

    /// <summary>
    /// Turns on computer-controlled agents and returns the service that runs them. The seed
    /// fixes every random choice NPCs make. Calling it again returns the same service.
    /// </summary>
    public NpcDirector EnableNpcs(ulong seed = 1) => _npcs ??= new NpcDirector(this, seed);

    /// <summary>Raised for every noise, footsteps included (those only where NPCs are enabled).</summary>
    public event Action<Noise>? NoiseEmitted;

    /// <summary>
    /// Makes a noise at a point. NPCs within hearing receive it on the next tick, with its location.
    /// </summary>
    public void EmitNoise(Vec3d position, double loudness, Agent? source = null, NoiseKind kind = NoiseKind.Other) =>
        EmitNoise(new Noise(position, loudness, kind, source));

    /// <summary>
    /// What it costs to walk from a cell to every cell within a budget, in action points
    /// (<see cref="Nav.StepPoints"/>), whatever the time mode. Other agents are not in the way;
    /// doors are, as they are for <paramref name="mover"/> (closed ones cost extra, locked ones need its key).
    /// </summary>
    internal Dictionary<Int3, int> WalkCosts(Int3 start, int budget, Agent mover, int maxExpanded) =>
        TurnSearch(start, budget, null, mover.WadeBonus, mover, maxExpanded).Cost;

    public void EmitNoise(Noise noise)
    {
        if (!(noise.Loudness > 0)) return;
        NoiseEmitted?.Invoke(noise);
        _npcs?.Enqueue(noise);
    }
}
