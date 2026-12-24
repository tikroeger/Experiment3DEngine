namespace Sim.Ai;

// Three everyday behaviours that came out of the first game and belong to no game in
// particular: clear a set of cells, stay somewhere while there is a reason to, and turn to
// somebody who comes near. What they are about — whose cells, what reason, what is said —
// comes in as lists and functions; per NPC through NpcParameters where one archetype is
// shared. Their own state is plain values, so it is saved by the default hook.

/// <summary>
/// Shovels a set of cells clear, the nearest first, until every one of them can be walked on.
/// The cells come from the NPC's own <see cref="NpcParameters.Cells"/> or, failing that, from
/// <see cref="Cells"/>.
///
/// A cell is done when it can be walked on (<see cref="Nav.IsStandable"/>), not when it is
/// empty: the last of a deep drift slides in from next door for as long as there is any, and
/// a worker that waited for an empty cell would stand at the first all day. So it leaves a
/// cell the moment it is walkable, and the behaviour has nothing to do (scores 0) when every
/// listed cell is; what is still lying in walkable cells is left lying. A cell that is not
/// snow or sand, or holds nothing, is never work.
///
/// A cell that cannot be got at is passed over and the next nearest tried, however many
/// there are, and so is one that gets no emptier while it is shovelled (snow sliding in as
/// fast as it is thrown out); only when every cell left has been tried in vain does the NPC
/// give it a rest (<see cref="NpcDirector.RetryTicks"/>) and start over with the nearest.
/// </summary>
public sealed class WorkCells : Behaviour
{
    private Int3? _target;
    // The cells tried in vain in the round under way. No fixed number and no time on each:
    // a far cell that can be reached is got to behind any number of near ones that cannot.
    private List<Int3> _tried = new();
    private long _restUntil;
    // The least the cell at work has held, and when it got there: how the worker tells that it is getting nowhere.
    private int _low = int.MaxValue;
    private long _lowAt;

    public WorkCells() { Priority = 10; }

    /// <summary>
    /// The cells to clear. A copy is taken when the behaviour is made, as of
    /// <see cref="NpcParameters.Cells"/>: a list changed afterwards changes nothing here. To
    /// give an NPC other cells, give it other parameters or another archetype.
    /// </summary>
    public IReadOnlyList<Int3> Cells
    {
        get => _cells;
        init => _cells = (value ?? throw new ArgumentNullException(nameof(Cells))).ToArray();
    }

    private readonly Int3[] _cells = Array.Empty<Int3>();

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

    // The columns of a list, looked up at every scoop: worked out once for each list there is.
    // (Both kinds of list are copies nobody else holds, so one worked out stays right.)
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<Int3>, HashSet<(int, int)>> Columns = new();

    /// <summary>Is this column one of those the NPC is to clear?</summary>
    internal bool Lists(NpcBrain brain, Int3 column)
    {
        var cells = CellsOf(brain);
        var columns = Columns.GetValue(cells, static list =>
        {
            var set = new HashSet<(int, int)>();
            foreach (var c in list) set.Add((c.X, c.Z));
            return set;
        });
        return columns.Contains((column.X, column.Z));
    }

    public override double Score(NpcBrain brain) =>
        (Allowed == null || Allowed(brain)) && (_target != null || Pick(brain) != null) ? Priority : 0;

    public override void Enter(NpcBrain brain) => Leave();

    public override void Relocated(NpcBrain brain)
    {
        Leave();
        _tried = new();
        _restUntil = 0;
    }

    public override void Update(NpcBrain brain, double dt)
    {
        if (_target is { } at)
        {
            if (Walkable(brain, at))
            {
                // Clear enough to walk on is done, whatever still lies in it.
                if (_tried.Count > 0) _tried = new(); // got somewhere: what was closed may be open now
                Leave();
            }
            else if (brain.Agent.Shovelling && brain.Agent.ShovelTarget == at)
            {
                int holds = brain.World.GetFill(at).Amt;
                long now = brain.Director.Clock;
                if (holds < _low) (_low, _lowAt) = (holds, now);
                // Three scoops and a pause without the cell getting any emptier: tried in vain, for this round.
                else if (now - _lowAt > NpcDirector.RetryTicks + (long)Math.Min(3 * Numbers.Seconds(brain.Agent.ShovelSeconds) / Simulation.TickSeconds, 1e6))
                {
                    if (!_tried.Contains(at)) _tried = new List<Int3>(_tried) { at };
                    Leave();
                }
            }
            else _lowAt = brain.Director.Clock; // on the way there: the count starts with the shovelling
        }
        // Twice round at most: a cell that proves done or out of reach gives way to the next at once.
        for (int pass = 0; pass < 2; pass++)
        {
            _target ??= Pick(brain);
            if (_target is not { } target)
            {
                if (brain.Agent.ShovelTarget != null) brain.StopWorking(); // what it was at is done, and nothing else is to do
                return;
            }
            var status = brain.Shovel(target);
            if (status is WorkStatus.Moving or WorkStatus.Working or WorkStatus.Pending) return;
            // A list of its own each time: the template's is shared by every NPC of the archetype.
            if (status == WorkStatus.Failed && !_tried.Contains(target)) _tried = new List<Int3>(_tried) { target };
            else if (status == WorkStatus.Done && _tried.Count > 0) _tried = new(); // got somewhere: what was closed may be open now
            Leave();
        }
    }

    private void Leave()
    {
        _target = null;
        _low = int.MaxValue;
        _lowAt = 0;
    }

    /// <summary>Can the listed cell this level belongs to be walked on?</summary>
    private bool Walkable(NpcBrain brain, Int3 level)
    {
        int depth = Math.Max(1, Depth);
        foreach (var cell in CellsOf(brain))
            if (cell.X == level.X && cell.Z == level.Z && level.Y >= cell.Y && level.Y - (long)cell.Y < depth)
                return Nav.IsStandable(brain.World, cell);
        return true; // not on the list (any more): nothing to wait for
    }

    /// <summary>
    /// The nearest listed cell that cannot be walked on yet, holds something to shovel and was
    /// not tried in vain in this round, as the level to shovel at. When only cells tried in
    /// vain are left, the round is over: a rest, then all of them count as untried again.
    /// </summary>
    private Int3? Pick(NpcBrain brain)
    {
        if (brain.Director.Clock < _restUntil) return null;
        Int3? best = null;
        double nearest = double.MaxValue;
        bool skipped = false;
        foreach (var cell in CellsOf(brain))
        {
            if (Nav.IsStandable(brain.World, cell)) continue;
            double distance = brain.DistanceTo(cell);
            for (int up = 0; up < Math.Max(1, Depth); up++)
            {
                var level = new Int3(cell.X, cell.Y + up, cell.Z);
                if (!brain.HoldsLooseFill(level)) continue;
                if (_tried.Contains(level)) skipped = true;
                else if (distance < nearest) (best, nearest) = (level, distance);
                break;
            }
        }
        if (best == null && (skipped || _tried.Count > 0))
        {
            _tried = new();
            if (skipped) _restUntil = Numbers.Later(brain.Director.Clock, NpcDirector.RetryTicks);
        }
        return best;
    }

    // The list is not a simple value, so this behaviour writes its state itself.
    protected internal override void SaveState(BinaryWriter writer)
    {
        writer.Write(_target.HasValue);
        if (_target is { } t) NpcDirector.Write(writer, t);
        writer.Write(_restUntil);
        writer.Write(_tried.Count);
        foreach (var cell in _tried) NpcDirector.Write(writer, cell);
        writer.Write(_low);
        writer.Write(_lowAt);
    }

    protected internal override void LoadState(BinaryReader reader, NpcBrain brain)
    {
        byte has = reader.ReadByte();
        if (has > 1) throw new InvalidDataException("WorkCells: target is neither there nor not");
        Int3? target = has == 1 ? new Int3(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()) : null;
        long rest = reader.ReadInt64();
        int count = reader.ReadInt32();
        // (Before the worker noticed that a cell gets no emptier, the list was the end of it.)
        long after = reader.BaseStream.Length - reader.BaseStream.Position - 12L * count;
        if (count < 0 || (after != 0 && after != 12)) throw new InvalidDataException($"WorkCells: {count} cells tried");
        var tried = new List<Int3>(count);
        for (int i = 0; i < count; i++) tried.Add(new Int3(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()));
        int low = after == 12 ? reader.ReadInt32() : int.MaxValue;
        long lowAt = after == 12 ? reader.ReadInt64() : 0;
        if (low < 0 || lowAt < 0) throw new InvalidDataException("WorkCells: how much the cell at work has held");
        (_target, _restUntil, _tried, _low, _lowAt) = (target, rest, tried, low, lowAt);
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
        if (WhoOf(brain) is not { Present: true } who || who == brain.Agent) return 0;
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
