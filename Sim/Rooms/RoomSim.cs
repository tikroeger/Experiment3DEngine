using Sim.Levels;

namespace Sim;

/// <summary>One of the shapes a room can have: a fragment of a level, as it would be stamped into one.</summary>
public sealed record RoomVariant(string Name, Level Prefab);

/// <summary>
/// Parts of a level that can be exchanged for others while playing: a door that is not there any more, a corridor that has got
/// longer, a wall of eyes. A room is a box of the level and its variants, all of the size of that box.
///
/// Whoever or whatever is in the box is kept safe. Things in it (not those in somebody's hands) are put away with the variant that
/// goes, where nobody finds them, and are back in their places when it comes back; so are its walls, as they were, with every hole
/// dug into them. What a liquid source has standing there (<see cref="LiquidSources"/>) belongs to the place: it stands in the new variant as well, wherever
/// that has room for it, and is not put away. People are in the way, unless they may stay: then everybody has to be able to stand in the new variant
/// where they stand now, or nothing happens.
///
/// It is one change of the world: nobody hears of it while half of it is there, and structure, networks, light and zones follow from it as from any other.
/// Whatever hears of it, of its zones and markers as well, finds the whole new room, may save, and may fail without anything of the room being lost.
/// Rooms are rules of the game, defined again after a load; which variant is there, and what is put away, is in the save.
/// </summary>
public sealed class RoomSim
{
    internal const string StateKey = "rooms";
    internal const int StateVersion = 2; // 2: what is waiting
    internal const string SystemName = "rooms";
    /// <summary>In <see cref="StepPhase.AfterAgents"/>: after who sees what was looked at (42), before traps (45).</summary>
    internal const int SystemOrder = 44;
    /// <summary>Ticks of simulated time between two looks whether what is waiting can be done, and after one for which the new variant had to be tried out.</summary>
    private const int LookInterval = Simulation.MaterialInterval, LongInterval = 60;
    /// <summary>The most cells a room may have.</summary>
    public const int MaxCells = 1 << 20;
    /// <summary>How far around the box the world is looked at to tell where one can stand.</summary>
    private const int Margin = 2;

    private sealed record Room(string Name, Box3 Box, string First, LevelTransform Transform, bool SharedNames, Dictionary<string, Level> Variants);

    /// <summary>A cell with the thin walls on its low sides.</summary>
    private readonly record struct Piece(CellKind Kind, ushort WallX, ushort WallZ);
    private readonly record struct Spot(int Thing, bool OnFace, Int3 Cell, byte Turn, FaceSide Side);

    /// <summary>A variant that has been there and is not now. Its cells, with those just beyond the far sides for the walls there, are in runs of equal ones.</summary>
    private sealed record Kept(Int3 Size, List<(Piece Piece, int Count)> Cells, List<Spot> Things);

    private sealed class State
    {
        public string Current = "";
        public readonly SortedDictionary<string, Kept> Away = new(StringComparer.Ordinal);
    }

    private sealed class Waiting(string variant, bool withPeople, Viewers? unseenBy)
    {
        public readonly string Variant = variant;
        public readonly bool WithPeople = withPeople;
        public readonly Viewers? UnseenBy = unseenBy;
        /// <summary>Not before this (<see cref="Simulation.Time"/>).</summary>
        public long Next;
    }

    private readonly Simulation _sim;
    private readonly SortedDictionary<string, Waiting> _waiting = new(StringComparer.Ordinal);
    private bool _triedOut;
    private readonly SortedDictionary<string, Room> _rooms = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, State> _states = new(StringComparer.Ordinal);

    internal RoomSim(Simulation sim)
    {
        _sim = sim;
        World.Reloaded += () =>
        {
            _states.Clear();
            _waiting.Clear();
        };
        World.AttachOptionalState(StateKey, StateVersion, Save, (r, version) =>
        {
            var saved = Read(r, World.Materials, version);
            return () =>
            {
                _states.Clear();
                foreach (var (name, state) in saved.Rooms) _states.Add(name, state);
                _waiting.Clear();
                foreach (var (name, waiting) in saved.Waiting) _waiting.Add(name, waiting);
            };
        });
        sim.AddRoomSystem(info => Step(info.Elapsed));
    }

    private World World => _sim.World;

    /// <summary>A room has another variant now: its name and that of the variant.</summary>
    public event Action<string, string>? Exchanged;

    /// <summary>
    /// Says what can be in a part of the level. The variant <paramref name="first"/> is the one that is there to begin with, stamped into the level
    /// under the room's name (<c>stamp corridor_short 4,1,2 as=corridor</c>) or built in any other way. Throws <see cref="ArgumentException"/> if a
    /// variant is of another size, uses what this world does not have, or holds things that do not fit or reach out of the box.
    /// </summary>
    /// <param name="at">The lowest corner of the box.</param>
    /// <param name="sharedNames">The things of a variant keep their names, as with <c>names=shared</c>, so that one rule speaks of the lamps of all shapes of
    /// the room. Otherwise they are called "room.name", as those the first was stamped with.</param>
    public void Define(string room, Int3 at, string first, IReadOnlyList<RoomVariant> variants, LevelTransform transform = default, bool sharedNames = false)
    {
        ArgumentNullException.ThrowIfNull(variants);
        if (Scenarios.Scenario.NameProblem(room, "room") is { } bad) throw new ArgumentException(bad, nameof(room));
        Int3? size = null;
        var byName = new Dictionary<string, Level>(StringComparer.Ordinal);
        foreach (var v in variants)
        {
            if (string.IsNullOrEmpty(v?.Name) || v.Prefab == null || !byName.TryAdd(v.Name, v.Prefab)) throw new ArgumentException($"A variant of '{room}' has no name of its own or no prefab");
            if (v.Name.Contains('.')) throw new ArgumentException($"The variant '{v.Name}' of '{room}': no dots in the names of variants");
            var its = transform.MapSize(v.Prefab.Bounds.Size);
            if ((size ??= its) != its) throw new ArgumentException($"The variant '{v.Name}' of '{room}' is {its}, others are {size}; all have to be of one size");
        }
        if (size is not { } s || !byName.ContainsKey(first)) throw new ArgumentException($"'{room}' has no variant '{first}' to begin with", nameof(first));
        if ((long)s.X * s.Y * s.Z > MaxCells) throw new ArgumentException($"'{room}' is too large");
        var made = new Room(room, Box3.Of(at, at + s - new Int3(1, 1, 1)), first, transform, sharedNames, byName);
        foreach (var other in _rooms.Values)
            if (other.Name != room && Meets(other.Box, made.Box)) throw new ArgumentException($"'{room}' and '{other.Name}' overlap");
        // Each is built once where nobody sees it.
        foreach (var (name, prefab) in byName)
        {
            var world = new World(World.Materials, World.Entities.Defs);
            try
            {
                SpawnAll(Stamp(world, made, prefab, cells: true, new()));
                foreach (var e in world.Entities.All)
                    if (e.Placement is EntityPlacement.Cells or EntityPlacement.Face && Belongs(world, e, made.Box) != Part.All)
                        throw new ArgumentException($"its {e.Def.Name} at {CellText.Of(e.Cell - at)} reaches out of it");
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException) { throw new ArgumentException($"The variant '{name}' of '{room}': {e.Message}", e); }
        }
        _rooms[room] = made;
    }

    /// <summary>All rooms a level file defines (<c>room corridor 4,1,2 short=corridor_short long=corridor_long</c>); the reader has built the first variant of each into the level.</summary>
    public void Define(Level level)
    {
        ArgumentNullException.ThrowIfNull(level);
        foreach (var r in level.Rooms) Define(r.Name, r.At, r.Variants[0].Name, r.Variants, r.Transform, r.SharedNames);
    }

    public bool Has(string room) => _rooms.ContainsKey(room);
    public bool Has(string room, string variant) => _rooms.TryGetValue(room, out var r) && r.Variants.ContainsKey(variant);
    /// <summary>The variant a room has now.</summary>
    public string Current(string room) => _states.TryGetValue(room, out var s) ? s.Current : Known(room).First;
    public Box3 BoxOf(string room) => Known(room).Box;

    /// <summary>Where a marker of a room is ("corridor.middle"), whichever variant stands: that of the first, or of the others in their order.</summary>
    internal Int3? MarkerCell(string name)
    {
        foreach (var r in _rooms.Values)
        {
            if (!name.StartsWith(r.Name + ".", StringComparison.Ordinal)) continue;
            foreach (string variant in r.Variants.Keys.OrderBy(v => v != r.First).ThenBy(v => v, StringComparer.Ordinal))
                if (r.Variants[variant] is var prefab && prefab.Markers.TryGet(name[(r.Name.Length + 1)..], out var marker))
                    return r.Transform.MapCell(marker.Cell - prefab.Bounds.Min, prefab.Bounds.Size) + r.Box.Min;
        }
        return null;
    }

    /// <summary>What keeps a room from getting a variant now; <see cref="Reason.None"/> if nothing does. Changes nothing.</summary>
    /// <param name="withPeople">Whether people may be in the box; each has to be able to stand in the new variant where they are.</param>
    /// <param name="unseenBy">Who must not see it: nobody of them may see any cell of the box.</param>
    public Reason WhyNot(string room, string variant, bool withPeople = false, Viewers? unseenBy = null) => Check(room, variant, withPeople, unseenBy, out _);

    /// <summary>
    /// Gives a room another variant. <see cref="Reason.None"/> if it has it now; otherwise nothing has changed:
    /// <see cref="Reason.AlreadyDone"/>, <see cref="Reason.Occupied"/> (people, lifts, things in the air),
    /// <see cref="Reason.InView"/>, <see cref="Reason.NoRoom"/> (something stands or hangs half in and half out of the box, or a thing of the new variant, or one that
    /// was put away with it, has no room), <see cref="Reason.PipeInTheWay"/> (the new variant is solid where a pipe runs) or <see cref="Reason.NameTaken"/> (the game has
    /// a zone, marker or route with the name of one of the new variant). An exception of a handler comes out of here when all have been told; the exchange stands then.
    /// </summary>
    public Reason Exchange(string room, string variant, bool withPeople = false, Viewers? unseenBy = null)
    {
        if (!World.IsWhole) return Reason.Refused;
        if (Check(room, variant, withPeople, unseenBy, out var things) is { IsNone: false } why) return why;
        var r = Known(room);
        int loads = World.LoadCount;
        var owed = new List<Action>();
        var failed = Reason.None;
        World.ChangeAndTell(() =>
        {
            string before = Current(room);
            var kept = _states.GetValueOrDefault(room)?.Away.GetValueOrDefault(variant);
            int firstNew = World.Entities.NextId;
            var sea = _sim.LiquidsIfAny?.StandingIn(r.Box) ?? []; // belongs to the place and not to the room
            var old = AsItIs(r, things, sea);
            Names? names = null;
            List<Spot> there = [];
            bool stands = false;
            try
            {
                foreach (var e in things) World.Entities.Unplace(e);
                names = TakeNames(r, r.Variants.GetValueOrDefault(before), owed);
                if (kept != null) there = kept.Things.Where(s => World.Entities.Get(s.Thing) is { Placement: EntityPlacement.None }).ToList();
                if (Build(World, r, variant, kept, id => World.Entities.Get(id), owed))
                {
                    if (sea.Count > 0) _sim.Liquids.StandAgain(sea);
                    stands = true;
                }
            }
            finally
            {
                // It was tried out before; should it fail all the same, or something that listens in while things are put away, the room is as it was.
                if (!stands)
                {
                    if (names != null) TakeNames(r, r.Variants[variant], owed);
                    owed.Clear();
                    for (int id = World.Entities.NextId - 1; id >= firstNew; id--)
                        if (World.Entities.Get(id) is { } made) World.Entities.Remove(made);
                    foreach (var s in there)
                        if (World.Entities.Get(s.Thing) is { } thing) World.Entities.Unplace(thing);
                    names?.PutBack(World);
                    PutBack(World, r, old, id => World.Entities.Get(id));
                    foreach (var s in sea) World.SetFill(s.Cell, s.Source.Liquid, s.Amount);
                    failed = Reason.NoRoom;
                }
            }
            if (!stands) return;
            _waiting.Remove(room); // the last word counts
            if (!_states.TryGetValue(room, out var state)) state = _states[room] = new State();
            state.Away.Remove(variant);
            state.Away[before] = old;
            state.Current = variant;
            _sim.NoteRoom(room, variant); // before anybody is told: whoever saves then has it in the file
        },
        () => Level.TellAll(World, owed, loads),
        _sim.TellRoom,
        () => { if (failed.IsNone) Exchanged?.Invoke(room, variant); });
        return failed;
    }

    /// <summary>Puts a variant where the one before was taken away, as it was left or for the first time. False if something of it has no room.</summary>
    private static bool Build(World world, Room r, string variant, Kept? kept, Func<int, Entity?> find, List<Action> owed)
    {
        // (The cells it was left with come at once: those of the prefab in between would tear pipes laid where somebody had dug.)
        var level = Stamp(world, r, r.Variants[variant], cells: kept?.Size != r.Box.Size, owed);
        if (kept != null) return PutBack(world, r, kept, find);
        try { SpawnAll(level); }
        catch (InvalidOperationException) { return false; }
        return true;
    }

    /// <summary>
    /// Gives a room another variant as soon as nothing keeps it from it: now, or, if somebody is in the way or looking, when that is over. Returns
    /// <see cref="Reason.None"/> if it is done, or what it waits for. A room waits for one variant at a time, the last one asked for;
    /// that ends when the room is exchanged in any other way, and with <see cref="CallOff"/>. It is in the save.
    /// </summary>
    public Reason ExchangeWhenPossible(string room, string variant, bool withPeople = false, Viewers? unseenBy = null)
    {
        if (!Known(room).Variants.ContainsKey(variant)) throw new ArgumentException($"'{room}' has no variant '{variant}'", nameof(variant));
        int loads = World.LoadCount;
        var why = Exchange(room, variant, withPeople, unseenBy);
        if (World.LoadCount != loads || why.IsNone) return why;
        _waiting.Remove(room);
        if (why != Reason.AlreadyDone) _waiting.Add(room, new Waiting(variant, withPeople, unseenBy));
        return why;
    }

    /// <summary>The variant a room waits to get, or null.</summary>
    public string? WaitsFor(string room) => _waiting.TryGetValue(room, out var w) ? w.Variant : null;

    /// <summary>The room stays as it is after all. False if it waited for nothing.</summary>
    public bool CallOff(string room) => _waiting.Remove(room);

    private void Step(int elapsed)
    {
        if (elapsed <= 0 || _waiting.Count == 0) return;
        long now = _sim.Time;
        if (now / LookInterval == (now - elapsed) / LookInterval) return;
        int loads = World.LoadCount;
        foreach (string room in _waiting.Keys.ToArray())
        {
            // (A handler may have called it off; and a file may know a room this game does not.)
            if (!_waiting.TryGetValue(room, out var w) || w.Next > now || !Has(room, w.Variant)) continue;
            _triedOut = false;
            var why = Exchange(room, w.Variant, w.WithPeople, w.UnseenBy);
            if (World.LoadCount != loads) return;
            if (why == Reason.AlreadyDone) _waiting.Remove(room);
            else if (!why.IsNone && _triedOut) w.Next = now + LongInterval; // that was dear, and will not be otherwise in a moment
        }
    }

    private Room Known(string room) => _rooms.GetValueOrDefault(room) ?? throw new ArgumentException($"No room '{room}' is defined", nameof(room));

    private static bool Meets(Box3 a, Box3 b) =>
        a.Min.X <= b.Max.X && b.Min.X <= a.Max.X && a.Min.Y <= b.Max.Y && b.Min.Y <= a.Max.Y && a.Min.Z <= b.Max.Z && b.Min.Z <= a.Max.Z;

    // ---- may it? ----

    private Reason Check(string room, string variant, bool withPeople, Viewers? unseenBy, out List<Entity> things)
    {
        things = new();
        var r = Known(room);
        if (!r.Variants.TryGetValue(variant, out var prefab)) throw new ArgumentException($"'{room}' has no variant '{variant}'", nameof(variant));
        if (Current(room) == variant) return Reason.AlreadyDone;
        if (_sim.MovesIn(r.Box)) return Reason.Occupied;

        var people = new List<(Agent Agent, Int3 From, Int3 To)>();
        var around = new Box3(r.Box.Min - new Int3(1, 1, 1), r.Box.Max + new Int3(1, 1, 1));
        foreach (var a in _sim.AgentList)
        {
            if (!a.Present || a.Spirit is { Body.Walls: true }) continue; // it is not there, or may be in the middle of anything
            var from = _sim.FeetOf(a).Cell;
            var to = a.Path is { } path ? path[a.Next] : a.Cell;
            if (!Body(around, from) && !Body(around, to)) continue;
            if (!withPeople && (Body(r.Box, from) || Body(r.Box, to))) return Reason.Occupied;
            people.Add((a, from, to));
        }

        var beside = new List<Entity>();
        foreach (var e in World.Entities.All)
            switch (Belongs(World, e, r.Box))
            {
                case Part.All: things.Add(e); break;
                case Part.Beside: beside.Add(e); break;
                case Part.Half: return Reason.NoRoom;
            }
        if (NameTaken(r, r.Variants.GetValueOrDefault(Current(room)), prefab)) return Reason.NameTaken;
        if (unseenBy != null)
            foreach (var a in _sim.AgentList)
                if (a.Present && _sim.Sight.Belongs(a, unseenBy) && _sim.Sight.SeesInto(a, r.Box)) return Reason.InView;

        // Built once beside the world, with what surrounds it.
        _triedOut = true;
        var trial = new World(World.Materials, World.Entities.Defs);
        for (int y = r.Box.Min.Y - Margin; y <= r.Box.Max.Y + Margin; y++)
        for (int z = r.Box.Min.Z - Margin; z <= r.Box.Max.Z + Margin; z++)
        for (int x = r.Box.Min.X - Margin; x <= r.Box.Max.X + Margin; x++)
        {
            var c = new Int3(x, y, z);
            // What is not at the rim of the box is not looked at: other cells come there at once.
            if (x > r.Box.Min.X && x < r.Box.Max.X && y > r.Box.Min.Y && y < r.Box.Max.Y && z > r.Box.Min.Z && z < r.Box.Max.Z) { x = r.Box.Max.X - 1; continue; }
            Put(trial, c, new Piece(CellKind.At(World, c), World.GetFace(c, Axis.X), World.GetFace(c, Axis.Z)), walls: true);
        }
        foreach (var e in beside)
            if (e.Placement == EntityPlacement.Face) trial.Entities.PlaceOnFace(Double(trial, e), e.Cell, e.Axis, e.Side);
            else trial.Entities.PlaceInCells(Double(trial, e), e.Cell, e.Rotation);
        var kept = _states.GetValueOrDefault(room)?.Away.GetValueOrDefault(variant);
        if (!Build(trial, r, variant, kept, id => World.Entities.Get(id) is { Placement: EntityPlacement.None } e ? Double(trial, e) : null, new())) return Reason.NoRoom;
        foreach (var c in r.Box.Cells())
            if (_sim.TearsPipes(c) && trial.IsFullSolid(c)) return Reason.PipeInTheWay;
        foreach (var (a, from, to) in people)
            if (!Holds(a, from) || !Holds(a, to) || from != to && !a.OffTheGround && !Nav.CanStep(trial, from, to, ignoreFill: true, mover: a.Crawl != null ? a : null)) return Reason.Occupied;
        return Reason.None;

        static bool Body(Box3 box, Int3 feet) => box.Contains(feet) || box.Contains(feet + Int3.Up);
        bool Holds(Agent a, Int3 c)
        {
            if (!a.OffTheGround) return Nav.IsStandable(trial, c, ignoreFill: true, mover: a.Crawl != null ? a : null);
            var head = c + Int3.Up;
            return !trial.IsFullSolid(c) && trial.GetSolid(head) == MaterialTable.Air && trial.GetFace(head, Axis.Y) == MaterialTable.Air;
        }
    }

    /// <summary>Do the zones, markers and routes of the next variant have names that others have than those of the one before?</summary>
    private bool NameTaken(Room r, Level? before, Level next)
    {
        return next.Zones.All.Any(z => World.Zones.Has(r.Name + "." + z.Name) && before?.Zones.Has(z.Name) != true)
            || next.Markers.All.Any(m => World.Markers.Has(r.Name + "." + m.Name) && before?.Markers.Has(m.Name) != true)
            || next.Routes.All.Any(w => World.Routes.Has(r.Name + "." + w.Name) && before?.Routes.Has(w.Name) != true);
    }

    /// <summary>How much of a thing is in the box: nothing and not near it either, nothing but it is close by, some of it, all.</summary>
    private enum Part { None, Beside, Half, All }

    private static Part Belongs(World world, Entity e, Box3 box)
    {
        var near = new Box3(box.Min - new Int3(Margin, Margin, Margin), box.Max + new Int3(Margin, Margin, Margin));
        int inside = 0, all = 0;
        bool close = false;
        if (e.Placement == EntityPlacement.Cells)
            foreach (var c in world.Entities.CellsOf(e))
            {
                all++;
                if (box.Contains(c)) inside++;
                close |= near.Contains(c);
            }
        else if (e.Placement == EntityPlacement.Face)
            foreach (var f in world.Entities.FacesOf(e))
            {
                all++;
                bool high = box.Contains(f.Cell), low = box.Contains(f.Opposite);
                // It hangs on its side of the wall; what fills the opening belongs to either.
                if (e.Side != FaceSide.Negative && high || e.Side != FaceSide.Positive && low) inside++;
                close |= near.Contains(f.Cell) || near.Contains(f.Opposite);
            }
        return all > 0 && inside == all ? Part.All : inside > 0 ? Part.Half : close ? Part.Beside : Part.None;
    }

    /// <summary>A thing like another one, in a world that is only looked at.</summary>
    private static Entity Double(World world, Entity e)
    {
        var copy = world.Entities.Create(e.Def.Name);
        foreach (var (key, value) in e.State) copy.Set(key, value);
        return copy;
    }

    // ---- doing it ----

    /// <summary>
    /// Stamps a prefab over the box and returns the level it was stamped into, which then lists its objects where they belong; without the
    /// cells if they are put back as they were left. Nobody is told of its zones, markers and routes: that is owed.
    /// </summary>
    private static Level Stamp(World world, Room r, Level prefab, bool cells, List<Action> owed)
    {
        var level = new Level(world, r.Box);
        level.Stamp(prefab, r.Box.Min, r.Transform, StampMode.Replace, r.Name, r.SharedNames, cells, owed);
        return level;
    }

    private static void SpawnAll(Level level)
    {
        foreach (var o in level.Objects)
            if (level.World.EntityDefs.TryGet(o.Type, out _)) LevelEntities.SpawnOne(level.World, o);
    }

    private sealed class Names
    {
        public readonly List<Zone> Zones = new();
        public readonly List<Marker> Markers = new();
        public readonly List<Route> Routes = new();

        public void PutBack(World world)
        {
            foreach (var z in Zones) world.Zones.Put(z);
            foreach (var m in Markers) world.Markers.Put(m);
            foreach (var way in Routes) world.Routes.Put(way);
        }
    }

    /// <summary>The zones, markers and routes of a variant go. Returns them; that they are gone is still to be told.</summary>
    private Names TakeNames(Room r, Level? prefab, List<Action> owed)
    {
        var gone = new Names();
        if (prefab == null) return gone; // of a file in which the room could be what it cannot be now
        foreach (var z in prefab.Zones.All)
            if (World.Zones.TryGet(r.Name + "." + z.Name, out var zone) && World.Zones.Take(zone.Name))
            {
                gone.Zones.Add(zone);
                owed.Add(() => World.Zones.Tell(zone.Name));
            }
        foreach (var m in prefab.Markers.All)
            if (World.Markers.TryGet(r.Name + "." + m.Name, out var marker) && World.Markers.Take(marker.Name))
            {
                gone.Markers.Add(marker);
                owed.Add(() => World.Markers.Tell(marker.Name));
            }
        foreach (var way in prefab.Routes.All)
            if (World.Routes.TryGet(r.Name + "." + way.Name, out var route) && World.Routes.Take(route.Name))
            {
                gone.Routes.Add(route);
                owed.Add(() => World.Routes.Tell(route.Name));
            }
        return gone;
    }

    /// <summary>What there is to keep of the variant that goes, without what a liquid source has standing in it. Changes nothing.</summary>
    private Kept AsItIs(Room r, List<Entity> things, List<LiquidSources.Standing> sea)
    {
        var size = r.Box.Size;
        var cells = new List<(Piece Piece, int Count)>();
        var wet = sea.Select(s => s.Cell).ToHashSet();
        foreach (var c in Cells(r.Box.Min, size))
        {
            var piece = new Piece(CellKind.At(World, c), World.GetFace(c, Axis.X), World.GetFace(c, Axis.Z));
            if (wet.Contains(c)) piece = piece with { Kind = piece.Kind with { FillMat = MaterialTable.Air, FillAmt = 0 } };
            if (cells.Count > 0 && cells[^1].Piece == piece) cells[^1] = (piece, cells[^1].Count + 1);
            else cells.Add((piece, 1));
        }
        var spots = new List<Spot>();
        foreach (var e in things)
        {
            bool face = e.Placement == EntityPlacement.Face;
            spots.Add(new Spot(e.Id, face, e.Cell - r.Box.Min, face ? (byte)e.Axis : (byte)e.Rotation, face ? e.Side : FaceSide.Both));
        }
        return new Kept(size, cells, spots);
    }

    /// <summary>The box, and one more to each far side, whose low walls and floors are the far walls and the roof of the box.</summary>
    private static IEnumerable<Int3> Cells(Int3 min, Int3 size)
    {
        for (int y = 0; y <= size.Y; y++)
        for (int z = 0; z <= size.Z; z++)
        for (int x = 0; x <= size.X; x++) yield return min + new Int3(x, y, z);
    }

    /// <summary>
    /// The cells as they were left, and the things in their places. One whose place is taken goes into the nearest free cells of the box; false if there are none, or
    /// if it was on a wall: a door has only the one place.
    /// </summary>
    private static bool PutBack(World world, Room r, Kept kept, Func<int, Entity?> find)
    {
        if (kept.Size == r.Box.Size) // (or the game has changed the room since the file was saved: then it is as in the prefab)
        {
            int run = 0, left = kept.Cells.Count > 0 ? kept.Cells[0].Count : 0;
            foreach (var c in Cells(r.Box.Min, kept.Size))
            {
                while (left == 0) left = kept.Cells[++run].Count;
                left--;
                var piece = kept.Cells[run].Piece;
                bool x = c.X <= r.Box.Max.X, y = c.Y <= r.Box.Max.Y, z = c.Z <= r.Box.Max.Z;
                if (x && y && z) Put(world, c, piece, walls: true);
                else if (y && z) LevelOps.SetFace(world, c, Axis.X, piece.WallX);
                else if (y && x) LevelOps.SetFace(world, c, Axis.Z, piece.WallZ);
                else if (x && z) LevelOps.SetFace(world, c, Axis.Y, piece.Kind.Floor);
            }
        }
        bool all = true;
        foreach (var s in kept.Things)
        {
            if (find(s.Thing) is not { Placement: EntityPlacement.None } e) continue; // the game has used it elsewhere
            var cell = r.Box.Min + s.Cell;
            if (s.OnFace ? world.Entities.PlaceOnFace(e, cell, (Axis)s.Turn, s.Side) : world.Entities.PlaceInCells(e, cell, s.Turn)) continue;
            bool placed = false;
            if (!s.OnFace)
                foreach (var c in r.Box.Cells())
                    if (placed = world.Entities.PlaceInCells(e, c)) break;
            all &= placed;
        }
        return all;
    }

    private static void Put(World world, Int3 c, Piece piece, bool walls)
    {
        LevelOps.SetCell(world, c, piece.Kind);
        if (!walls) return;
        LevelOps.SetFace(world, c, Axis.X, piece.WallX);
        LevelOps.SetFace(world, c, Axis.Z, piece.WallZ);
    }

    // ---- saving ----

    // int count, rooms by name: text name, text variant that is there, int count, those put away by name:
    //   text name, size, int count and names of the materials in it, int count, runs: byte shape, amount, 5 ushort (index into the names + 1; 0 for none), int count
    //   int count, things: int id, byte on a face, cell within the box, byte turn or axis, byte side
    private void Save(BinaryWriter w)
    {
        if (_states.Count == 0 && _waiting.Count == 0) return;
        w.Write(_states.Count);
        foreach (var (name, state) in _states)
        {
            w.Write(name);
            w.Write(state.Current);
            w.Write(state.Away.Count);
            foreach (var (variant, kept) in state.Away)
            {
                w.Write(variant);
                Write(w, kept.Size);
                var names = new List<ushort>();
                ushort Index(ushort material)
                {
                    if (material == MaterialTable.Air) return 0;
                    int i = names.IndexOf(material);
                    if (i < 0) { names.Add(material); i = names.Count - 1; }
                    return checked((ushort)(i + 1));
                }
                foreach (var (p, _) in kept.Cells) { Index(p.Kind.Solid); Index(p.Kind.FillMat); Index(p.Kind.Floor); Index(p.WallX); Index(p.WallZ); }
                w.Write(names.Count);
                foreach (ushort id in names) w.Write(World.Materials[id].Name);
                w.Write(kept.Cells.Count);
                foreach (var (p, count) in kept.Cells)
                {
                    w.Write((byte)p.Kind.Shape); w.Write(p.Kind.FillAmt);
                    w.Write(Index(p.Kind.Solid)); w.Write(Index(p.Kind.FillMat)); w.Write(Index(p.Kind.Floor)); w.Write(Index(p.WallX)); w.Write(Index(p.WallZ));
                    w.Write(count);
                }
                w.Write(kept.Things.Count);
                foreach (var s in kept.Things)
                {
                    w.Write(s.Thing); w.Write(s.OnFace); Write(w, s.Cell); w.Write(s.Turn); w.Write((byte)s.Side);
                }
            }
        }
        // int count, by room: text room, text variant, bool with people, long not before, bool unseen, and if so: int count, tags, int count, ids of agents
        w.Write(_waiting.Count);
        foreach (var (name, x) in _waiting)
        {
            w.Write(name); w.Write(x.Variant); w.Write(x.WithPeople); w.Write(x.Next);
            w.Write(x.UnseenBy != null);
            if (x.UnseenBy is not { } viewers) continue;
            w.Write(viewers.Tags.Count);
            foreach (string tag in viewers.Tags) w.Write(tag);
            w.Write(viewers.Agents.Count);
            foreach (int id in viewers.Agents) w.Write(id);
        }
    }

    private static void Write(BinaryWriter w, Int3 c)
    {
        w.Write(c.X); w.Write(c.Y); w.Write(c.Z);
    }

    internal static void Check(BinaryReader r, MaterialTable materials, int version) => Read(r, materials, version);

    private static (List<(string Name, State State)> Rooms, List<(string Name, Waiting Waiting)> Waiting) Read(BinaryReader r, MaterialTable materials, int version)
    {
        var rooms = new List<(string, State)>();
        string before = "";
        for (int n = Count(); n > 0; n--)
        {
            string name = r.ReadString();
            var state = new State { Current = r.ReadString() };
            if (string.CompareOrdinal(name, before) <= 0 || state.Current.Length == 0) throw Damaged();
            before = name;
            string last = "";
            for (int k = Count(); k > 0; k--)
            {
                string variant = r.ReadString();
                if (string.CompareOrdinal(variant, last) <= 0 || variant == state.Current) throw Damaged();
                last = variant;
                state.Away.Add(variant, ReadKept());
            }
            rooms.Add((name, state));
        }
        var waiting = new List<(string, Waiting)>();
        before = "";
        for (int n = version >= 2 ? Count() : 0; n > 0; n--)
        {
            string name = r.ReadString(), variant = r.ReadString();
            bool withPeople = Flag();
            long next = r.ReadInt64();
            Viewers? unseenBy = null;
            if (Flag())
            {
                var tags = new List<string>();
                for (int k = Count(); k > 0; k--) tags.Add(r.ReadString());
                var agents = new List<int>();
                for (int k = Count(); k > 0; k--) agents.Add(r.ReadInt32());
                try { unseenBy = Viewers.From(tags, agents); }
                catch (ArgumentException) { throw Damaged(); }
            }
            if (string.CompareOrdinal(name, before) <= 0 || variant.Length == 0 || next < 0) throw Damaged();
            before = name;
            waiting.Add((name, new Waiting(variant, withPeople, unseenBy) { Next = next }));
        }
        return (rooms, waiting);

        bool Flag() => r.ReadByte() is var b && b <= 1 ? b == 1 : throw Damaged();

        Kept ReadKept()
        {
            var size = Cell();
            if (size.X < 1 || size.Y < 1 || size.Z < 1 || size.X > MaxCells || size.Y > MaxCells || size.Z > MaxCells || (long)size.X * size.Y > MaxCells || (long)size.X * size.Y * size.Z > MaxCells) throw Damaged();
            var ids = new List<ushort> { MaterialTable.Air };
            for (int k = Count(); k > 0; k--) ids.Add(materials.TryId(r.ReadString(), out ushort id) && id != MaterialTable.Air ? id : throw Damaged());
            var cells = new List<(Piece, int)>();
            long all = 0;
            for (int k = Count(); k > 0; k--)
            {
                byte shape = r.ReadByte(), amount = r.ReadByte();
                ushort solid = Material(), fill = Material(), floor = Material(), x = Material(), z = Material();
                int count = r.ReadInt32();
                if (shape > (byte)CellShape.Slab || count < 1 || solid == MaterialTable.Air && shape != 0 || (amount > 0) != (fill != MaterialTable.Air)) throw Damaged();
                all += count;
                cells.Add((new Piece(new CellKind(solid, (CellShape)shape, fill, amount, floor), x, z), count));
            }
            if (all != (size.X + 1L) * (size.Y + 1L) * (size.Z + 1L)) throw Damaged();
            var things = new List<Spot>();
            for (int k = Count(); k > 0; k--)
            {
                int id = r.ReadInt32();
                byte face = r.ReadByte();
                var cell = Cell();
                byte turn = r.ReadByte(), side = r.ReadByte();
                if (id < 0 || face > 1 || turn > (face == 1 ? 2 : 3) || side > 2 || cell.X < 0 || cell.Y < 0 || cell.Z < 0 || cell.X > size.X || cell.Y > size.Y || cell.Z > size.Z) throw Damaged();
                things.Add(new Spot(id, face == 1, cell, turn, (FaceSide)side));
            }
            return new Kept(size, cells, things);

            ushort Material() => r.ReadUInt16() is var i && i < ids.Count ? ids[i] : throw Damaged();
        }

        int Count() => r.ReadInt32() is var n && n >= 0 && n <= r.BaseStream.Length ? n : throw Damaged();
        Int3 Cell() => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        static InvalidDataException Damaged() => new("The rooms that can be exchanged are damaged");
    }
}

public sealed partial class Simulation
{
    private RoomSim? _rooms;

    /// <summary>Parts of the level that can be exchanged for others while playing. Made at first use, or by a file in which one was.</summary>
    public RoomSim Rooms => _rooms ??= new RoomSim(this);
    internal RoomSim? RoomsIfAny => _rooms;
    internal void AddRoomSystem(Action<StepInfo> run) => AddEngineSystem(RoomSim.SystemName, StepPhase.AfterAgents, RoomSim.SystemOrder, rank: 0, run);

    internal void NoteRoom(string room, string variant) => _scenario?.NoteRoom(room, variant);
    internal void TellRoom() => _scenario?.TellNoted();

    private void WatchRooms() =>
        OnDemand(RoomSim.StateKey, RoomSim.StateVersion, () => _rooms != null, () => _ = Rooms, (r, version) => RoomSim.Check(r, World.Materials, version));

    /// <summary>Is a mover in a box or right beside it, or something flying or rolling through it?</summary>
    internal bool MovesIn(Box3 box)
    {
        if (_movers != null)
            foreach (var m in _movers.All)
                foreach (var c in m.Spec.Body.Cells)
                {
                    var at = m.Origin + c.Offset;
                    if (at.X >= box.Min.X - 1 && at.X <= box.Max.X + 1 && at.Y >= box.Min.Y - 1 && at.Y <= box.Max.Y + 1 && at.Z >= box.Min.Z - 1 && at.Z <= box.Max.Z + 1) return true;
                }
        if (_flights != null)
            foreach (var f in _flights.All)
                if (box.Contains(f.Cell)) return true;
        if (_rolling != null)
            foreach (var roll in _rolling.All)
                if (box.Contains(roll.Thing.Cell)) return true;
        return false;
    }
}
