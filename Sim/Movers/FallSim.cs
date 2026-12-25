namespace Sim;

/// <summary>A fall that has begun or ended.</summary>
/// <param name="Agent">Who fell, or null.</param>
/// <param name="Entity">What fell, or null.</param>
/// <param name="From">The cell it stood in.</param>
/// <param name="To">The cell it is in now.</param>
/// <param name="Millimetres">How deep it fell, exactly.</param>
/// <param name="Into">The fill (snow, sand, water) it fell into, or null for hard ground.</param>
/// <param name="Depth">How much of that there was, in 1/255 of a cell (metre), over everything it lies in or on; a game softens the fall by it.</param>
/// <param name="Mover">The moving mover it landed on, or null.</param>
public readonly record struct Fall(Agent? Agent, Entity? Entity, Int3 From, Int3 To, int Millimetres, string? Into = null, int Depth = 0, Mover? Mover = null);

/// <summary>
/// Agents and entities that have nothing under them fall, over time and under gravity, to the
/// next thing that holds them. What took the floor away does not matter: a mover that left, a
/// block that was dug out, a ceiling that came down. The game learns how deep and into what
/// (<see cref="Landed"/>) and decides what that does.
///
/// Agents are looked at every tick: one that does not stand on a full block, a thin floor, a
/// half block, granular fill packed to the top, a solid entity or a mover, falls. Entities are
/// looked at when they are put down or something next to them changes: one put into the air
/// falls, but one that hung there before falling was switched on stays until its surroundings
/// change. Entities mounted on faces do not fall.
///
/// Runs as the system "falling" in <see cref="StepPhase.AfterAgents"/> at order 20, after the
/// movers. In turn-based mode a fall is an action: time runs until it is over.
/// Off until <see cref="Enabled"/> is set or the first mover is added; saved with the world.
/// </summary>
public sealed partial class FallSim
{
    public const string SystemName = "falling";
    public const int SystemOrder = 20;

    /// <summary>9.81 m/s², in units of <see cref="Mover.UnitsPerCell"/> per tick per tick.</summary>
    internal const long Gravity = 9810;
    /// <summary>50 m/s. Less than a cell per tick, so nothing is ever fallen through.</summary>
    internal const long TopSpeed = 3_000_000;
    /// <summary>What falls below this height has left the world, as for fill (<see cref="MaterialSim.KillY"/>).</summary>
    public const int KillY = MaterialSim.KillY;

    private const long Unit = Mover.UnitsPerCell;

    internal struct Faller
    {
        public int Id;
        public Int3 From, Cell;
        public long FromY, Y, Speed;
        /// <summary>Has fallen out of the world. An agent stays there until the game takes care of it; an entity goes on the next tick.</summary>
        public bool Lost;
    }

    private static readonly Int3[] Around = { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1) };

    private readonly Simulation _sim;
    private readonly SortedDictionary<int, Faller> _agents = new();
    private readonly SortedDictionary<int, Faller> _entities = new();
    private readonly List<int> _entityIds = new(); // of those, for ListFalling
    private bool _entityIdsStale;
    /// <summary>Cells where something changed that may have held an entity up; looked at on the next tick.</summary>
    private readonly SortedSet<Int3> _look = new(Comparer<Int3>.Create(MoverSim.Compare));
    private bool _enabled;

    // What has happened and not been told yet; saved with everything else.
    private readonly Queue<Told> _events = new();
    private bool _telling;

    private enum Kind : byte { Started, Landed, Lost, Struck }

    /// <summary>A <see cref="Fall"/> on its way to the listeners, by ids; -1 for none.</summary>
    private readonly record struct Told(Kind Kind, int AgentId, int EntityId, Int3 From, Int3 To, int Millimetres, string? Into, int Depth, int MoverId, int StruckId);

    internal FallSim(Simulation sim)
    {
        _sim = sim;
        sim.World.Reloaded += Reset; // the file's own block follows, if it has one
        sim.World.ChangedNow += Look;
        sim.Ice.LidGone = Look;
        sim.World.Entities.BlockingChangedNow += Look;
        sim.World.Entities.Now += (what, e, _) => { if (what is World.Event.Added or World.Event.Moved) Placed(e); };
    }

    /// <summary>Takes charge of the state block, and of one that is waiting for it. Once it is in the simulation, which that needs.</summary>
    internal void Attach() => World.AttachOptionalState(StateKey, StateVersion, w => { if (Used) Save(w); }, Prepare);

    private World World => _sim.World;

    /// <summary>Whether things that lose their hold fall. Switching it off leaves what is falling hanging where it is.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            if (value) return;
            _agents.Clear();
            _entities.Clear();
            _entityIdsStale = true;
            _look.Clear();
        }
    }

    // Events are raised when what they tell is in place, one at a time and never from the
    // middle of anything: a handler may order, teleport, save, load a file or throw.

    /// <summary>An agent or entity has begun to fall. Its orders are gone.</summary>
    public event Action<Fall>? Started;
    /// <summary>It has come down.</summary>
    public event Action<Fall>? Landed;
    /// <summary>It has fallen out of the world. An entity is removed after this; an agent stays below until the game teleports or removes it.</summary>
    public event Action<Fall>? Lost;
    /// <summary>An entity that blocks movement has come down on an agent, who is moved aside if there is room; how deep it fell so far.</summary>
    public event Action<Fall, Agent>? Struck;

    public bool IsFalling(Agent agent) => _agents.ContainsKey(agent.Id);
    public bool IsFalling(Entity entity) => _entities.ContainsKey(entity.Id);

    /// <summary>For drawing a falling entity: how far, in metres, it is above the cells it counts as being in (never below).</summary>
    public double HeightAbove(Entity entity) =>
        _entities.TryGetValue(entity.Id, out var f) && f.Cell == entity.Cell ? (f.Y - f.Cell.Y * Unit) / (double)Unit : 0;

    /// <summary>
    /// The ids of the entities that are falling now, in order: those for which <see cref="HeightAbove"/> may be more than
    /// zero. For a view, once a frame: the list is emptied first, and nothing is allocated once it is long enough.
    /// </summary>
    public void ListFalling(List<int> into)
    {
        if (_entityIdsStale)
        {
            _entityIds.Clear();
            _entityIds.AddRange(_entities.Keys);
            _entityIdsStale = false;
        }
        into.Clear();
        into.AddRange(_entityIds);
    }

    private void StopEntity(int id)
    {
        _entities.Remove(id);
        _entityIdsStale = true;
    }

    internal bool Used => _enabled || _events.Count > 0 || _sim.AnyEndedJobs; // whoever has ended jobs tells of them

    /// <summary>Is anything on its way down? Then time passes in turn-based mode.</summary>
    internal bool Active
    {
        get
        {
            if (_entities.Count > 0) return true;
            foreach (var f in _agents.Values) if (!f.Lost) return true;
            return false;
        }
    }

    internal void Forget(Agent agent) => _agents.Remove(agent.Id);

    private void Reset()
    {
        _events.Clear();
        Enabled = false;
    }

    /// <summary>Something has changed in a cell, or the ice on it is gone: who is in it or on it is looked at in the next step.</summary>
    internal void Look(Int3 c)
    {
        if (!_enabled || World.PuttingStateInPlace || World.Entities.Count == 0) return;
        if (World.Entities.At(c).Count > 0 || World.Entities.At(c + Int3.Up).Count > 0) _look.Add(c);
        if (World.Climbs == null) return;
        // Steep stairs lean on what is beside them, a cell up or down.
        foreach (var s in Around)
            for (int dy = -1; dy <= 1; dy++)
                if (World.Climbs.SteepStairsIn(c + s + new Int3(0, dy, 0)) != null) _look.Add(c + s + new Int3(0, dy, 0));
    }

    private void Placed(Entity e)
    {
        if (_enabled && !World.PuttingStateInPlace && e.Placement == EntityPlacement.Cells) _look.Add(e.Cell);
    }

    internal void Step(StepInfo info)
    {
        int loads = World.LoadCount;
        Tell(); // what a handler caused last time, or what a file saved by one still had to tell
        // What has fallen out of the world goes, now that this has been told.
        foreach (int id in _entities.Keys.ToArray())
        {
            if (loads != World.LoadCount) return;
            if (!_entities.TryGetValue(id, out var f) || !f.Lost) continue;
            StopEntity(id);
            if (World.Entities.Get(id) is { Placement: EntityPlacement.Cells } e && e.Cell == f.Cell) World.Entities.Remove(e);
        }
        if (!_enabled || loads != World.LoadCount) return;

        World.BeginChange();
        try { Work(info.Elapsed); }
        finally { World.EndChange(); }
        if (loads != World.LoadCount) return; // a handler has loaded a file: nothing of this is left to tell
        Tell();
        if (loads == World.LoadCount) _sim.MoversIfAny?.Tell(); // who has come down on one
    }

    /// <summary>All of a step, for everybody. Nothing calls out meanwhile.</summary>
    private void Work(int ticks)
    {
        // Who has lost their hold is noticed even while a player thinks; that makes time pass.
        foreach (var a in _sim.Agents)
            if (!a.TakenOut && !a.OffTheGround && !_agents.ContainsKey(a.Id) && !(a.InLeap is { } leap && a.Cell == leap.From) && !Holds(a)) Begin(a); // (in the air nobody needs what they have leapt from)
        if (_look.Count > 0) LookAround();
        for (int t = 0; t < ticks && _agents.Count + _entities.Count > 0; t++)
        {
            foreach (int id in _agents.Keys.ToArray()) StepAgent(_agents[id]);
            foreach (int id in _entities.Keys.ToArray()) StepEntity(_entities[id]);
        }
    }

    private void Note(Kind kind, Agent? agent, Entity? entity, Int3 from, Int3 to, long depth = 0, (string? Into, int Depth) soft = default, Mover? mover = null, int struck = -1) =>
        _events.Enqueue(new Told(kind, agent?.Id ?? -1, entity?.Id ?? -1, from, to, Millimetres(depth), soft.Into, soft.Depth, mover?.Id ?? -1, struck));

    /// <summary>As <see cref="MoverSim.Tell"/>: one item at a time, and what handlers cause waits for the next round.</summary>
    private void Tell()
    {
        if (_telling || !World.IsWhole) return;
        _telling = true;
        using var telling = World.Telling();
        try
        {
            int loads = World.LoadCount, events = _events.Count;
            if (!_sim.TellEndedJobs()) return;
            for (; events > 0 && loads == World.LoadCount; events--) Raise(_events.Dequeue());
        }
        finally { _telling = false; }
    }

    private void Raise(Told t)
    {
        // Whom it is about may be gone by the time it is told.
        var agent = t.AgentId >= 0 ? _sim.MoverAgent(t.AgentId) : null;
        var entity = t.EntityId >= 0 ? World.Entities.Get(t.EntityId) : null;
        if (agent == null && entity == null) return;
        var fall = new Fall(agent, entity, t.From, t.To, t.Millimetres, t.Into, t.Depth, t.MoverId >= 0 ? _sim.MoversIfAny?.Get(t.MoverId) : null);
        switch (t.Kind)
        {
            case Kind.Started: Started?.Invoke(fall); break;
            case Kind.Landed: Landed?.Invoke(fall); break;
            case Kind.Lost: Lost?.Invoke(fall); break;
            default: if (_sim.MoverAgent(t.StruckId) is { } struck) Struck?.Invoke(fall, struck); break;
        }
    }

    // ---- what holds ----

    /// <summary>Is there something in or under the cell to stand on: structure, granular fill packed to the top, or ice? Ice too thin gives way through <see cref="IceSim"/>, and only then does it hold nobody.</summary>
    private bool Floor(Int3 c)
    {
        if (World.EntityDefs.AnyCarries && World.Entities.CarriesOver(c)) return true;
        if (World.CoverAt(c) != ColumnCover.None) return true; // a half block or a thin floor; or built over: stuck, not falling
        var below = c + Int3.Down;
        if (World.IsFullSolid(below)) return true;
        var (mat, amt) = World.GetFill(below);
        if (amt == 255 && World.Materials[mat].Kind == MaterialKind.Granular) return true;
        return World.Materials.CanFreeze && World.IceUnder(c, out _, out int thickness, out _) && thickness >= IceSim.CarriesGrains;
    }

    private bool Holds(Agent a)
    {
        var c = a.Cell;
        if (Floor(c) || OnEntity(c, null) || Nav.IsPerch(World, c)) return true;
        if (World.Claims == null) return false;
        return World.ClaimedByMover(c) || World.ClaimedByMover(c + Int3.Down) || _sim.MoversIfAny?.MoverUnder(a) is { InGrid: false };
    }

    /// <summary>Does an entity that blocks movement stand right under the cell?</summary>
    private bool OnEntity(Int3 c, Entity? except)
    {
        if (World.Blockers == null) return false;
        foreach (var e in World.Entities.At(c + Int3.Down))
            if (e != except && e.Def.BlocksMovement && !e.Def.FaceMounted && e.Blocking) return true;
        return false;
    }

    /// <summary>Is this one of the cells an entity stands on something with?</summary>
    internal static bool StandsIn(Entity e, Int3 cell)
    {
        if (e.Def.Foundation == null) return cell.Y == e.Cell.Y;
        var feet = new List<Int3>();
        EntityStore.Feet(e.Def, e.Cell, e.Rotation, feet);
        return feet.Contains(cell);
    }

    private bool Holds(Entity e)
    {
        if (_sim.ForcesIfAny?.KeepsUp(e) == true) return true;
        foreach (var c in World.Entities.CellsOf(e))
        {
            if (!StandsIn(e, c)) continue;
            if (Floor(c) || OnEntity(c, e) || World.ClaimedByMover(c) || World.ClaimedByMover(c + Int3.Down)) return true;
        }
        if (e.Def.Climb != null && World.Entities.ClimbHolds(e.Def, e.Cell, e.Rotation, e)) return true;
        return false;
    }

    private void LookAround()
    {
        foreach (var c in _look.ToArray())
        {
            _look.Remove(c);
            for (int up = 0; up <= 1; up++)
            {
                var at = c + new Int3(0, up, 0);
                if (World.Entities.At(at).Count == 0) continue;
                foreach (var e in World.Entities.At(at))
                {
                    // (What rolls falls by itself, see RollSim, and lies still while it is wedged.)
                    if (e.Placement != EntityPlacement.Cells || e.Def.Rolls != null || !StandsIn(e, at) || _entities.ContainsKey(e.Id) || Holds(e)) continue;
                    long y = e.Cell.Y * Unit;
                    _entityIdsStale = true;
                    _entities[e.Id] = new Faller { Id = e.Id, From = e.Cell, Cell = e.Cell, FromY = y, Y = y };
                    Note(Kind.Started, null, e, e.Cell, e.Cell);
                }
            }
        }
    }

    // ---- agents ----

    private static long Units(double metres) => (long)Math.Round(metres * Unit);
    private static int Millimetres(long units) => (int)Math.Min(int.MaxValue, units / (Unit / 1000));

    private void Begin(Agent a)
    {
        long y = Units(a.Y);
        _sim.DropPath(a);
        _sim.MoversIfAny?.EndTrip(a, Reason.Falling);
        _agents[a.Id] = new Faller { Id = a.Id, From = a.Cell, Cell = a.Cell, FromY = y, Y = y };
        Note(Kind.Started, a, null, a.Cell, a.Cell);
    }

    private void StepAgent(Faller f)
    {
        // Gone, or put somewhere else by the game: that fall is over.
        if (_sim.MoverAgent(f.Id) is not { } a || a.Cell != f.Cell || Units(a.Y) != f.Y) { _agents.Remove(f.Id); return; }
        if (f.Lost) return;
        if (a.Path != null || a.Work != null) _sim.DropPath(a);

        // It may have been between two cells when the floor went: it drifts to the middle of the one it falls down.
        a.X = Drift(a.X, f.Cell.X + 0.5);
        a.Z = Drift(a.Z, f.Cell.Z + 0.5);
        if (OverEdge(a, f))
        {
            f.Speed = 0;
            Keep(a, f);
            return;
        }

        long before = f.Y;
        f.Speed = Math.Min(f.Speed + Gravity, TopSpeed);
        f.Y -= f.Speed;

        while (true)
        {
            var c = f.Cell;
            if (c.Y < KillY)
            {
                f.Lost = true;
                f.Speed = 0;
                Keep(a, f);
                Note(Kind.Lost, a, null, f.From, c, f.FromY - f.Y);
                return;
            }
            if (_sim.MoversIfAny is { } movers && movers.DeckUnder(c, before) is { } deck)
            {
                // Down to the deck of something on the move, which takes it along from there.
                if (f.Y > deck.Top)
                {
                    if (f.Y >= c.Y * Unit || c.Y <= deck.Mover.Origin.Y + deck.Offset.Y) break;
                    f.Cell = c + Int3.Down; // between the walls of a cabin
                    continue;
                }
                _agents.Remove(a.Id);
                a.Cell = deck.Mover.Origin + deck.Offset;
                movers.Catch(deck.Mover, a, deck.Offset);
                Note(Kind.Landed, a, null, f.From, a.Cell, f.FromY - deck.Top, mover: deck.Mover);
                return;
            }
            bool stairs = World.Climbs?.SteepStairsIn(c) != null, floor = Floor(c) || stairs; // (past a ladder they fall)
            if (floor || OnEntity(c, null) || World.ClaimedByMover(c + Int3.Down))
            {
                long top = c.Y * Unit + (stairs || World.GetSolid(c) != MaterialTable.Air && World.GetShape(c) == CellShape.Slab ? Unit / 2 : 0);
                if (f.Y > top) break;
                if (!floor && Beside(a, c) is { } side)
                {
                    // On top of a chest or the like there is no place to stand: off it, and on down.
                    // Only from its middle: nobody is ever more than a cell from the one they are in.
                    f.Y = top;
                    if (a.X == c.X + 0.5 && a.Z == c.Z + 0.5) f.Cell = side;
                    else f.Speed = 0;
                    Keep(a, f);
                    return;
                }
                if (!floor && !OnEntity(c, null))
                {
                    // On a moving body, but not where one can ride: it rests there until that has passed.
                    f.Y = top;
                    f.Speed = 0;
                    break;
                }
                f.Y = top;
                Land(a, f);
                return;
            }
            if (f.Y >= c.Y * Unit) break;
            f.Cell = c + Int3.Down;
        }
        Keep(a, f);
    }

    /// <summary>Is some of the body still over something beside the way down, that it would sink into?</summary>
    private bool OverEdge(Agent a, Faller f)
    {
        const double r = 0.2;
        if (Math.Abs(a.X - f.Cell.X - 0.5) <= 0.5 - r && Math.Abs(a.Z - f.Cell.Z - 0.5) <= 0.5 - r) return false;
        int y = (int)Math.Floor((f.Y - f.Speed - Gravity) / (double)Unit);
        for (int x = (int)Math.Floor(a.X - r); x <= (int)Math.Floor(a.X + r); x++)
        for (int z = (int)Math.Floor(a.Z - r); z <= (int)Math.Floor(a.Z + r); z++)
        {
            if (x == f.Cell.X && z == f.Cell.Z) continue;
            var c = new Int3(x, y, z);
            if (World.IsFullSolid(c) || World.ClaimedByMover(c) || OnEntity(c + Int3.Up, null)) return true;
        }
        return false;
    }

    private static double Drift(double v, double to) => Math.Abs(to - v) <= 0.05 ? to : v + Math.Sign(to - v) * 0.05;

    private void Keep(Agent a, Faller f)
    {
        a.Cell = f.Cell;
        a.Y = f.Y / (double)Unit;
        _agents[f.Id] = f;
    }

    private void Land(Agent a, Faller f)
    {
        _agents.Remove(a.Id);
        a.Cell = f.Cell;
        a.Y = Nav.FeetHeight(World, f.Cell);
        if (a.X != f.Cell.X + 0.5 || a.Z != f.Cell.Z + 0.5) _sim.ForceStep(a, f.Cell);
        Note(Kind.Landed, a, null, f.From, f.Cell, f.FromY - f.Y, Soft(f.Cell));
    }

    /// <summary>The fill in and above the cell, and under it as far as it is packed full.</summary>
    private (string? Into, int Depth) Soft(Int3 c)
    {
        ushort mat = 0;
        int depth = 0;
        for (int y = c.Y; y < c.Y + 64; y++)
        {
            var (m, amt) = World.GetFill(c with { Y = y });
            if (amt == 0 || (mat != 0 && m != mat)) break;
            mat = m;
            depth += amt;
        }
        if (World.CoverAt(c) == ColumnCover.None)
            for (int y = c.Y - 1; y > c.Y - 64; y--)
            {
                var at = c with { Y = y };
                var (m, amt) = World.GetFill(at);
                if (amt == 0 || (mat != 0 && m != mat)) break;
                mat = m;
                depth += amt;
                if (World.CoverAt(at) != ColumnCover.None) break;
            }
        return mat == 0 ? (null, 0) : (World.Materials[mat].Name, depth);
    }

    /// <summary>A cell beside this one that a body fits in, with nothing in between.</summary>
    private Int3? Beside(Agent a, Int3 c)
    {
        foreach (var s in Around)
        {
            var to = c + s;
            bool free = true;
            for (int k = 0; k <= 1 && free; k++)
            {
                var from = new Int3(c.X, c.Y + k, c.Z);
                var at = from + s;
                free = World.GetSolid(at) == MaterialTable.Air && !World.WallBetween(from, at) && !(k == 1 && World.HasFloorIn(at))
                    && !World.Entities.BlocksCellMovement(at) && !World.Entities.FaceBlocksMovement(FaceRef.Between(from, at));
            }
            if (free && !OnEntity(to, null)) return to;
        }
        return null;
    }

    // ---- entities ----

    private void StepEntity(Faller f)
    {
        var store = World.Entities;
        if (store.Get(f.Id) is not { Placement: EntityPlacement.Cells } e || e.Cell != f.Cell) { StopEntity(f.Id); return; }
        if (f.Lost) return; // goes at the beginning of the next step
        f.Speed = Math.Min(f.Speed + Gravity, TopSpeed);
        f.Y -= f.Speed;
        while (true)
        {
            long level = f.Cell.Y * Unit;
            if (f.Cell.Y < KillY)
            {
                f.Lost = true;
                f.Speed = 0;
                Note(Kind.Lost, null, e, f.From, f.Cell, f.FromY - f.Y);
                break;
            }
            if (f.Y > level) break;
            if (Holds(e))
            {
                StopEntity(e.Id);
                Note(Kind.Landed, null, e, f.From, e.Cell, f.FromY - level, Soft(e.Cell), _sim.MoversIfAny?.MoverIn(e.Cell + Int3.Down));
                return;
            }
            if (f.Y == level) break;
            if (e.Def.BlocksMovement && !e.Def.FaceMounted && !MakeRoom(e, f))
            {
                // On somebody's head who has nowhere to go: there it stays until they do.
                f.Y = level;
                f.Speed = 0;
                break;
            }
            // What stands on it loses its hold, whether it blocks or not.
            foreach (var c in store.CellsOf(e)) _look.Add(c);
            f.Cell += Int3.Down;
            store.Hop(new List<Entity> { e }, Int3.Down);
        }
        _entities[e.Id] = f;
    }

    /// <summary>Is somebody with their feet in a cell in the way of an entity that comes down by one from the cells it is in?</summary>
    private bool Under(List<Int3> cells, Int3 feet, Agent who)
    {
        var head = Nav.HeadIn(World, feet, who);
        foreach (var c in cells)
        {
            var next = c + Int3.Down;
            if ((feet == next || head == next) && !cells.Contains(next)) return true;
        }
        return false;
    }

    /// <summary>Would a step take an agent out from under something that comes down on it?</summary>
    internal bool GetsOutOfTheWay(Agent agent, Int3 to)
    {
        foreach (int id in _entities.Keys)
            if (World.Entities.Get(id) is { Placement: EntityPlacement.Cells } e && e.Def.BlocksMovement && !e.Def.FaceMounted
                && World.Entities.CellsOf(e) is var cells && Under(cells, agent.Cell, agent) && !Under(cells, to, agent)) return true;
        return false;
    }

    /// <summary>Moves agents out from under a falling entity. False if one cannot get out of the way.</summary>
    private bool MakeRoom(Entity e, Faller f)
    {
        var cells = World.Entities.CellsOf(e);
        bool clear = true;
        foreach (var a in _sim.Agents)
        {
            if (!a.InTheWay) continue;
            if (!Under(cells, a.Cell, a) && !(a.Path is { } p && Under(cells, p[a.Next], a))) continue;
            clear = false; // until it has stepped out
            if (f.Speed > 2 * Gravity) Note(Kind.Struck, null, e, f.From, e.Cell, f.FromY - f.Y, struck: a.Id);
            if (IsFalling(a)) continue;
            if (a.Path != null)
            {
                // In the middle of a step: it finishes that first, and then makes room if it still has to.
                _sim.CutToStep(a);
                continue;
            }
            Int3? free = null, taken = null;
            var low = a.Crawl != null ? a : null;
            foreach (var s in Around)
            {
                var to = a.Cell + s;
                if (cells.Exists(c => c.X == to.X && c.Z == to.Z) || !Nav.IsStandable(World, to, ignoreFill: true, mover: low) || !Nav.CanStep(World, a.Cell, to, ignoreFill: true, mover: low)) continue;
                // Not through a shut door: opening one is an act of its own, with terms of its own.
                if (World.Entities.FaceBlocksMovement(FaceRef.Between(a.Cell, to)) || !Nav.LiesLow(World, a.Cell, a) && !Nav.LiesLow(World, to, a) && World.Entities.FaceBlocksMovement(FaceRef.Between(a.Cell + Int3.Up, to + Int3.Up))) continue;
                if (_sim.IsOccupied(to, a)) { taken ??= to; continue; } // only if there is no other place
                free = to;
                break;
            }
            if ((free ?? taken) is not { } aside) continue;
            _sim.MoversIfAny?.EndTrip(a, Reason.Cancelled);
            _sim.ForceStep(a, aside);
        }
        return clear;
    }
}

public sealed partial class MoverSim
{
    /// <summary>
    /// The deck of a mover on the way that somebody in a cell comes down on from an exact height,
    /// with that of its top. Of several one above the other, as the roof and the floor of a
    /// cabin, the highest that is not above them already.
    /// </summary>
    internal (Mover Mover, Int3 Offset, long Top)? DeckUnder(Int3 cell, long from)
    {
        if (World.Claims is not { } claims) return null;
        (Mover Mover, Int3 Offset, long Top)? best = null;
        for (int k = 0; k <= 1; k++)
        {
            var c = cell with { Y = cell.Y - k };
            if (claims.OwnerOf(c) is not (int id and > 0) || Get(id) is not { InGrid: false } m || !m.Spec.Carries) continue;
            var o = m.Origin;
            foreach (var deck in m.Deck)
            {
                if (o.X + deck.X != c.X || o.Z + deck.Z != c.Z) continue;
                long top = m.Position.Y + deck.Y * Unit + (m.SlabDeck.Contains(deck) ? Unit / 2 : 0);
                if (top <= from + Unit / 2 && (best is not { } b || top > b.Top)) best = (m, deck, top);
            }
        }
        return best;
    }

    /// <summary>An agent has come down on a mover on the way.</summary>
    internal void Catch(Mover m, Agent a, Int3 offset)
    {
        SeatAgent(m, a, offset);
        Carry(m);
    }
}
