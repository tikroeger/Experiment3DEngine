namespace Sim.Ai;

// Three everyday behaviours that came out of the first game and belong to no game in
// particular: clear a set of cells, stay somewhere while there is a reason to, and turn to
// somebody who comes near. What they are about — whose cells, what reason, what is said —
// comes in as lists and functions; per NPC through NpcParameters where one archetype is
// shared. Their own state is plain values, so it is saved by the default hook.

/// <summary>
/// Shovels a set of cells clear, the nearest first, until every one of them can be walked on.
/// The cells come from the NPC's own <see cref="NpcParameters.Cells"/> or, failing that, from
/// <see cref="Cells"/>. A cell that cannot be got at is left for a while and the next one tried.
/// </summary>
public sealed class WorkCells : Behaviour
{
    /// <summary>How many cells that could not be got at are remembered at a time; with more, the oldest is tried again early.</summary>
    public const int MaxBlocked = 16;

    private Int3? _target;
    // Cells that proved out of reach, oldest first, each with the clock at which it may be tried again.
    private List<(Int3 Cell, long Until)> _blocked = new();

    public WorkCells() { Priority = 10; }

    public IReadOnlyList<Int3> Cells { get; init; } = Array.Empty<Int3>();
    /// <summary>May the NPC work now? Asked at every think; null means always.</summary>
    public Func<NpcBrain, bool>? Allowed { get; init; }
    /// <summary>
    /// How many cells upward of each listed cell are cleared, from the bottom: with 2, once the
    /// listed cell is empty what lies in the one above (and drops down) is shovelled too.
    /// </summary>
    public int Depth { get; init; } = 2;

    /// <summary>The cell being shovelled or headed for.</summary>
    public Int3? Target => _target;

    public IReadOnlyList<Int3> CellsOf(NpcBrain brain) => brain.Parameters.Cells ?? Cells;

    public override double Score(NpcBrain brain) =>
        (Allowed == null || Allowed(brain)) && (_target != null || Pick(brain) != null) ? Priority : 0;

    public override void Enter(NpcBrain brain) => _target = null;

    public override void Relocated(NpcBrain brain)
    {
        _target = null;
        _blocked = new();
    }

    public override void Update(NpcBrain brain, double dt)
    {
        // Twice round at most: a cell that proves done or out of reach gives way to the next at once.
        for (int pass = 0; pass < 2; pass++)
        {
            _target ??= Pick(brain);
            if (_target is not { } target) return;
            var status = brain.Shovel(target);
            if (status is WorkStatus.Moving or WorkStatus.Working or WorkStatus.Pending) return;
            if (status == WorkStatus.Failed)
            {
                // A list of its own: the template's is shared by every NPC of the archetype.
                var blocked = new List<(Int3, long)>(_blocked.Count + 1);
                foreach (var entry in _blocked)
                    if (entry.Cell != target) blocked.Add(entry);
                if (blocked.Count >= MaxBlocked) blocked.RemoveAt(0);
                blocked.Add((target, Numbers.Later(brain.Director.Clock, NpcDirector.RetryTicks)));
                _blocked = blocked;
            }
            _target = null;
        }
    }

    /// <summary>The nearest listed cell that cannot be walked on yet and holds something to shovel, as the level to shovel at.</summary>
    private Int3? Pick(NpcBrain brain)
    {
        long now = brain.Director.Clock;
        if (_blocked.Count > 0 && _blocked.Exists(b => now >= b.Until))
        {
            var still = new List<(Int3, long)>();
            foreach (var entry in _blocked)
                if (now < entry.Until) still.Add(entry);
            _blocked = still;
        }
        Int3? best = null;
        double nearest = double.MaxValue;
        foreach (var cell in CellsOf(brain))
        {
            if (Nav.IsStandable(brain.World, cell)) continue;
            double distance = brain.DistanceTo(cell);
            if (distance >= nearest) continue;
            for (int up = 0; up < Math.Max(1, Depth); up++)
            {
                var level = new Int3(cell.X, cell.Y + up, cell.Z);
                if (IsBlocked(level) || !brain.HoldsLooseFill(level)) continue;
                (best, nearest) = (level, distance);
                break;
            }
        }
        return best;
    }

    private bool IsBlocked(Int3 cell)
    {
        foreach (var entry in _blocked)
            if (entry.Cell == cell) return true;
        return false;
    }

    // The list is not a simple value, so this behaviour writes its state itself.
    protected internal override void SaveState(BinaryWriter writer)
    {
        writer.Write(_target.HasValue);
        if (_target is { } t) NpcDirector.Write(writer, t);
        writer.Write(_blocked.Count);
        foreach (var (cell, until) in _blocked)
        {
            NpcDirector.Write(writer, cell);
            writer.Write(until);
        }
    }

    protected internal override void LoadState(BinaryReader reader, NpcBrain brain)
    {
        byte has = reader.ReadByte();
        if (has > 1) throw new InvalidDataException("WorkCells: target is neither there nor not");
        Int3? target = has == 1 ? new Int3(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()) : null;
        int count = reader.ReadInt32();
        if (count < 0 || count > MaxBlocked) throw new InvalidDataException($"WorkCells: {count} blocked cells");
        var blocked = new List<(Int3, long)>(count);
        for (int i = 0; i < count; i++)
        {
            var cell = new Int3(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
            blocked.Add((cell, reader.ReadInt64()));
        }
        if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException("WorkCells: more state than it wrote");
        (_target, _blocked) = (target, blocked);
    }
}

/// <summary>
/// Goes to a place and stays there for as long as there is a reason to: shelter from the
/// weather, a post during an alarm, home at night. The place is the NPC's own
/// <see cref="NpcParameters.Post"/> or, failing that, <see cref="Place"/>.
/// </summary>
public sealed class StayWhile : Behaviour
{
    private bool _there;

    public StayWhile() { Priority = 15; }

    public Int3? Place { get; init; }
    /// <summary>Heading to hold once there (radians, 0 faces +Z).</summary>
    public double? Facing { get; init; }
    /// <summary>Is there a reason to be there now? Asked at every think.</summary>
    public Func<NpcBrain, bool> Needed { get; init; } = _ => false;

    /// <summary>True once the NPC has arrived, until the behaviour ends.</summary>
    public bool There => _there;

    public Int3? PlaceOf(NpcBrain brain) => brain.Parameters.Post ?? Place;

    public override double Score(NpcBrain brain) => PlaceOf(brain) != null && Needed(brain) ? Priority : 0;

    public override void Enter(NpcBrain brain) => _there = false;

    public override void Exit(NpcBrain brain) => _there = false;

    public override void Update(NpcBrain brain, double dt)
    {
        if (PlaceOf(brain) is not { } place) return;
        _there = brain.MoveTo(place) == MoveStatus.Arrived;
        if (_there && (brain.Parameters.PostFacing ?? Facing) is { } facing) brain.Face(facing);
    }
}

/// <summary>
/// Stops and turns to somebody who comes near and can be seen, for a moment, and lets the
/// game know (<see cref="NpcDirector.Acknowledged"/>, <see cref="OnAcknowledge"/>) — a greeting,
/// a nod, a salute; what is said is the game's. Not again before <see cref="CooldownSeconds"/>
/// have passed, and only when <see cref="When"/> agrees. Whom: the NPC's own
/// <see cref="NpcParameters.Subject"/> or, failing that, <see cref="Who"/>.
/// </summary>
public sealed class Acknowledge : Behaviour
{
    private long _until = -1, _notBefore;

    public Acknowledge() { Priority = 20; }

    public Agent? Who { get; init; }
    /// <summary>How near the other must be, metres.</summary>
    public double Range { get; init; } = 5;
    /// <summary>How long the NPC stays turned to the other.</summary>
    public double Seconds { get; init; } = 2.5;
    /// <summary>Seconds after one acknowledgement before the next. Infinity: once only (until the brain is reset).</summary>
    public double CooldownSeconds { get; init; } = 60;
    /// <summary>The game's own condition (once a day, only strangers, …): NPC, the other. Null means always.</summary>
    public Func<NpcBrain, Agent, bool>? When { get; init; }
    /// <summary>Called once as an acknowledgement begins: NPC, the other.</summary>
    public Action<NpcBrain, Agent>? OnAcknowledge { get; init; }

    public Agent? WhoOf(NpcBrain brain) => brain.Parameters.Subject ?? Who;

    public override double Score(NpcBrain brain)
    {
        if (WhoOf(brain) is not { } who || who == brain.Agent) return 0;
        long now = brain.Director.Clock;
        if (now < _until) return Priority;
        if (now < _notBefore || !(brain.DistanceTo(who) <= Range)) return 0;
        if (!Perception.HasLineOfSight(brain.World, Perception.EyePosition(brain.Agent), Perception.EyePosition(who))) return 0;
        return When == null || When(brain, who) ? Priority : 0;
    }

    public override void Enter(NpcBrain brain)
    {
        if (WhoOf(brain) is not { } who) return;
        long now = brain.Director.Clock;
        _until = Numbers.Later(now, Ticks(Seconds)); // without end, if so configured: never wraps round
        _notBefore = Numbers.Later(_until, Ticks(CooldownSeconds));
        brain.Director.RaiseAcknowledged(brain.Agent, who);
        OnAcknowledge?.Invoke(brain, who);
    }

    public override void Update(NpcBrain brain, double dt)
    {
        if (WhoOf(brain) is { } who) brain.FaceTowards(who.X, who.Z);
    }

    private static long Ticks(double seconds) =>
        seconds > 0 ? (seconds < 1e12 ? (long)Math.Ceiling(seconds / Simulation.TickSeconds) : long.MaxValue) : 0;
}
