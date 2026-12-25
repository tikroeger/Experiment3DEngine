using Sim.Ai;

namespace Sim;

// The simulation's side of the NPC layer (Sim/Ai). Nothing here runs unless EnableNpcs() was called.
public sealed partial class Simulation
{
    private NpcDirector? _npcs;

    /// <summary>Teams and how they regard each other. Every agent starts on team 0, the player's.</summary>
    public Factions Factions { get; } = new();

    /// <summary>
    /// The NPC service, or null while no NPCs were ever enabled. A file that holds NPC state
    /// enables them by itself when it is loaded, so a game need not know beforehand whether
    /// a save has NPCs in it; it registers its archetypes afterwards, and the brains of the
    /// file wait for them.
    /// </summary>
    public NpcDirector? Npcs => _npcs;

    /// <summary>
    /// Turns on computer-controlled agents and returns the service that runs them. The seed
    /// fixes every random choice NPCs make. Calling it again returns the same service — also
    /// when a loaded file has made it meanwhile, whose random state then stands and the seed
    /// given here is not used.
    /// </summary>
    public NpcDirector EnableNpcs(ulong seed = 1) => _npcs ??= new NpcDirector(this, seed);

    /// <summary>
    /// Puts the director's handlers in front of any the game subscribed earlier. What they
    /// note (a new turn, a verb carried out, a scoop thrown) is part of the saved state, so it
    /// must be noted before a handler of the game can save: otherwise a game saved from such a
    /// handler would load as if the verb had not been done.
    /// </summary>
    internal void ListenFirst(Action<Agent> turnStarted, Action<Agent, Entity, string> interacted, Action<Agent, int> scooped)
    {
        TurnStarted = turnStarted + TurnStarted;
        Interacted = interacted + Interacted;
        Scooped = scooped + Scooped;
    }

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
        budget < 0 ? new() : TurnSearch(start, budget, null, mover.WadeBonus, mover, maxExpanded).Routes.Costs();

    /// <summary>
    /// As above, with everything a noise can carry. A loudness of 0 or less makes no noise.
    /// Throws if the loudness or the position is not a finite number or the kind is not one
    /// of <see cref="NoiseKind"/>: a waiting noise is saved, and what is saved must load.
    /// </summary>
    public void EmitNoise(Noise noise)
    {
        if (double.IsNaN(noise.Loudness) || double.IsPositiveInfinity(noise.Loudness))
            throw new ArgumentOutOfRangeException(nameof(noise), noise.Loudness, "A noise's loudness must be a finite number");
        if (!double.IsFinite(noise.Position.X) || !double.IsFinite(noise.Position.Y) || !double.IsFinite(noise.Position.Z))
            throw new ArgumentOutOfRangeException(nameof(noise), noise.Position, "A noise's position must be finite");
        if (noise.Kind > NoiseKind.Report)
            throw new ArgumentOutOfRangeException(nameof(noise), noise.Kind, "Unknown kind of noise");
        if (!(noise.Loudness > 0)) return;
        // Queued before anybody is told: a handler that loads a file then leaves nothing of the old game behind in the new one.
        _npcs?.Enqueue(noise);
        RaiseNoise(noise);
    }

    /// <summary>Tells the game of a noise that is queued already.</summary>
    internal void RaiseNoise(in Noise noise)
    {
        using (World.As(null)) NoiseEmitted?.Invoke(noise);
    }
}
