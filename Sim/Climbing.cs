namespace Sim;

/// <summary>
/// How one gets up and down on a type of entity (<see cref="EntityDef.Climb"/>): a ladder, or steep stairs. What cannot be is refused when it is set.
/// Pieces that go on from one another, cell by cell, are one way, so a ladder is as high as the number of them.
/// </summary>
public sealed record ClimbRules
{
    private readonly float _cost = 3.5f;
    private readonly int _points = 7;
    private readonly double _mostWeight = 10;

    /// <summary>
    /// False: a ladder. It leads from its cell to the one above, and one gets on or off it to any side, at the bottom, at the top or in between.
    /// True: steep stairs. They rise by one cell towards the side the thing is turned to (<see cref="Turning.Ahead"/>) and are walked on from their
    /// two ends only; the next piece goes one cell on and one up.
    /// </summary>
    public bool Slopes { get; init; }
    /// <summary>What going one cell up or down counts for, in cells of walking: in choosing a way as well as in the time it takes.</summary>
    public float Cost { get => _cost; init => _cost = value is >= 1 and <= 100 ? value : throw Bad(nameof(Cost), value, "1 to 100"); }
    /// <summary>Action points for a cell of it in turn mode. (A step on the level costs 2, a storey of 4 m on ordinary stairs 16.)</summary>
    public int Points { get => _points; init => _points = value is >= 1 and <= 10_000 ? value : throw Bad(nameof(Points), value, "1 to 10,000"); }
    /// <summary>Whoever carries more than this, all together, does not get on. Nor does anybody with something <see cref="EntityDef.Unwieldy"/> in their hands.</summary>
    public double MostWeight { get => _mostWeight; init => _mostWeight = value >= 0 ? value : throw Bad(nameof(MostWeight), value, "0 or more"); }

    /// <summary>A ladder: slow, and with a light load only.</summary>
    public static ClimbRules Ladder { get; } = new();
    /// <summary>Steep stairs, as in a ship: slower than ordinary ones, faster than a ladder, and one can carry something.</summary>
    public static ClimbRules SteepStairs { get; } = new() { Slopes = true, Cost = 2, Points = 5, MostWeight = 20 };

    /// <summary>On hands and knees, for <see cref="Agent.Crawl"/>.</summary>
    public static ClimbRules Crawling { get; } = new() { Cost = 3, Points = 6, MostWeight = 5 };

    private static ArgumentOutOfRangeException Bad(string name, object value, string range) => new(name, value, $"Must be {range}");
}

/// <summary>A step on a ladder or steep stairs that somebody is in the middle of: from which cell to which.</summary>
public readonly record struct ClimbInProgress(Int3 From, Int3 To);

public sealed partial class World
{
    /// <summary>The entities, if there is a ladder or steep stairs among them; null, and nothing is asked, in a world without.</summary>
    internal EntityStore? Climbs;
}

public sealed partial class EntityStore
{
    private readonly Dictionary<Int3, List<Entity>> _climbs = new();

    private double[]? _climbLimits;

    /// <summary>What one may carry at most on the things to climb on there are, each number once.</summary>
    internal double[] ClimbLimits => _climbLimits ??= _climbs.Values.SelectMany(l => l).Select(e => e.Def.Climb!.MostWeight).Distinct().Order().ToArray();

    /// <summary>A cell has lost something to climb on, or something shut to stand on. Called at once, so only to take note.</summary>
    internal Action<Int3>? ClimbGone;

    /// <summary>The ladder one can climb in a cell, up from it: one that stands there or hangs on a side of it. Null if there is none.</summary>
    public Entity? LadderIn(Int3 cell) => ClimbIn(cell, false);
    /// <summary>The steep stairs in a cell, or null.</summary>
    public Entity? SteepStairsIn(Int3 cell) => ClimbIn(cell, true);

    private Entity? ClimbIn(Int3 cell, bool slopes)
    {
        if (_climbs.Count == 0 || !_climbs.TryGetValue(cell, out var list)) return null;
        foreach (var e in list)
            if (e.Def.Climb!.Slopes == slopes) return e;
        return null;
    }

    /// <summary>Enters something to climb on into its index, or takes it out. While it lies about as an item it is none.</summary>
    private void NoteClimb(Entity e, bool there)
    {
        if (e.Def.Climb == null || e.Def.FaceMounted != (e.Placement == EntityPlacement.Face)) return;
        if (e.Placement == EntityPlacement.Cells)
            foreach (var c in CellsOf(e)) Note(c);
        else if (e.Axis != Axis.Y)
            foreach (var f in FacesOf(e))
            {
                if (e.Side != FaceSide.Negative) Note(f.Cell);
                if (e.Side != FaceSide.Positive) Note(f.Opposite);
            }
        _world.Climbs = _climbs.Count > 0 ? this : null;
        _climbLimits = null;

        void Note(Int3 c)
        {
            if (there) Add(_climbs, c, e);
            else
            {
                Drop(_climbs, c, e);
                ClimbGone?.Invoke(c);
            }
        }
    }

    /// <summary>Something one could stand on (<see cref="EntityDef.Carries"/>) is open now, or goes.</summary>
    private void NoteOpened(Entity e)
    {
        if (e.Placement != EntityPlacement.Face || e.Axis != Axis.Y) return;
        foreach (var f in FacesOf(e)) ClimbGone?.Invoke(f.Cell);
    }

    // What keeps a ladder or steep stairs up. These ask about whole runs of pieces, so that one that spans an opening in the wall stays there, and
    // stairs reach from floor to floor. For building, more can be taken to be there already.

    /// <summary>
    /// Does something standing in cells that one climbs on hold on to its like? A ladder stands on the piece below; steep stairs lean on the floor at their foot or their head,
    /// or on pieces that do.
    /// </summary>
    /// <param name="ground">Is there a floor in a cell? Null: as the world is.</param>
    /// <param name="also">Is there such a piece in a cell besides those in the world, turned so (stairs), or a ladder (-1)?</param>
    internal bool ClimbHolds(EntityDef def, Int3 cell, int rotation, Entity? self, Func<Int3, bool>? ground = null, Func<Int3, int, bool>? also = null)
    {
        if (!def.Climb!.Slopes) return LadderIn(cell + Int3.Down) is { } below && below != self || also?.Invoke(cell + Int3.Down, -1) == true;
        ground ??= c => _world.HasFloorIn(c) || _world.IsFullSolid(c + Int3.Down);
        rotation &= 3;
        var ahead = Turning.Ahead(rotation);
        Int3 up = ahead + Int3.Up, down = new(-ahead.X, -1, -ahead.Z);
        for (var c = cell; ; c += up)
        {
            if (Leans(c)) return true;
            if (!Goes(c + up)) break;
        }
        for (var c = cell + down; Goes(c); c += down)
            if (Leans(c)) return true;
        return false;

        bool Leans(Int3 c) => ground(c) || ground(c + up) || ground(new(c.X - ahead.X, c.Y, c.Z - ahead.Z));
        bool Goes(Int3 c) => SteepStairsIn(c) is { } stairs && stairs != self && stairs.Rotation == rotation || also?.Invoke(c, rotation) == true;
    }

    /// <summary>
    /// Does a ladder on a face hang on something other than the wall there: on the side of a machine, or on the pieces above and below it, one of which hangs on a wall or a machine?
    /// </summary>
    /// <param name="walled">Does the wall hold a thing on these faces?</param>
    /// <param name="also">Is there such a piece on a face besides those in the world, that is held?</param>
    internal bool ClimbHangs(List<FaceRef> faces, FaceSide side, Entity? self, Func<List<FaceRef>, bool> walled, Func<FaceRef, bool>? also = null)
    {
        if (faces[0].Axis == Axis.Y) return false;
        if (OnMachine(faces)) return true;
        foreach (var way in new[] { Int3.Up, Int3.Down })
        {
            var run = faces;
            while (true)
            {
                var end = run[0];
                foreach (var f in run) if ((f.Cell.Y - end.Cell.Y) * way.Y > 0) end = f;
                end = end with { Cell = end.Cell + way };
                if (also?.Invoke(end) == true) return true;
                Entity? next = null;
                foreach (var e in OnFace(end.Cell, end.Axis)) if (e != self && e.Def.Climb != null && e.Side == side) next = e;
                if (next == null) break;
                run = FacesOf(next);
                if (walled(run) || OnMachine(run)) return true;
            }
        }
        return false;

        bool OnMachine(List<FaceRef> on)
        {
            if (side == FaceSide.Both) return false;
            foreach (var f in on)
                foreach (var e in At(side == FaceSide.Positive ? f.Opposite : f.Cell))
                    if (e != self && e.Def.BlocksMovement && !e.Def.FaceMounted) return true;
            return false;
        }
    }

    /// <summary>The pieces that may have held on to one that is gone now, or has come down.</summary>
    internal void ClimbsAround(EntityDef def, Int3 cell, List<Entity> into)
    {
        if (_climbs.Count == 0) return;
        for (int dy = -1; dy <= def.Size.Y; dy++)
            foreach (var d in new Int3[] { new(0, dy, 0), new(1, dy, 0), new(-1, dy, 0), new(0, dy, 1), new(0, dy, -1) })
                if (_climbs.TryGetValue(cell + d, out var list)) into.AddRange(list);
    }

    /// <summary>Is there something shut in the opening under a cell that one can stand on (<see cref="EntityDef.Carries"/>)?</summary>
    internal bool CarriesOver(Int3 cell)
    {
        if (!Defs.AnyCarries || !_byFace.TryGetValue(new FaceRef(cell, Axis.Y), out var list)) return false;
        foreach (var e in list)
            if (e.Def.Carries && e.Blocking) return true;
        return false;
    }
}

// Ladders and steep stairs. A cell in which one is held by nothing but these is a perch: one can be there, stop there
// and be sent there, but nobody chooses it to work, to stand about or to put something down.
public static partial class Nav
{
    /// <summary>What holds somebody in a cell in which nothing else does: a ladder in it or just below, or the steep stairs there. Null if they stand on something, or could not be there.</summary>
    internal static Entity? Perch(World w, Int3 c)
    {
        if (w.Climbs is not { } climbs) return null;
        if (climbs.SteepStairsIn(c) is { } stairs) return stairs;
        var ladder = climbs.LadderIn(c) ?? climbs.LadderIn(c + Int3.Down);
        return ladder != null && !IsSlab(w, c) && !Supported(w, c) ? ladder : null;
    }

    /// <summary>Where something comes to rest that is let go of in a cell where only a ladder holds anybody.</summary>
    internal static Int3 GroundUnder(World w, Int3 c)
    {
        var at = c;
        while (at.Y > MaterialSim.KillY && !Supported(w, at) && !IsSlab(w, at) && !w.Entities.FaceBlocksMovement(at, Axis.Y)) at += Int3.Down;
        return at.Y > MaterialSim.KillY ? at : c;
    }

    /// <summary>Is a cell one where only a ladder or steep stairs hold somebody? They can be there, but it is no place to work or to put something down.</summary>
    public static bool IsPerch(World w, Int3 c) => Perch(w, c) != null;

    private static bool OnStairs(World w, Int3 c) => w.Climbs?.SteepStairsIn(c) != null;

    /// <summary>By what rules a step from one cell to the next goes, on a ladder or steep stairs or into a low place; null if it is an ordinary one. Whoever steps off or comes out is walking already.</summary>
    internal static ClimbRules? ClimbOf(World w, Int3 a, Int3 b, Agent? mover) =>
        mover is { Crawl: { } crawl, Spirit: null } && IsCrawlway(w, b) ? crawl : LadderOf(w, a, b, mover);

    /// <summary>The same for ladders and steep stairs only.</summary>
    private static ClimbRules? LadderOf(World w, Int3 a, Int3 b, Agent? mover)
    {
        if (w.Climbs is not { } climbs || mover?.OffTheGround == true || IsLeap(a, b)) return null;
        if (a.X != b.X || a.Z != b.Z) return Perch(w, b)?.Def.Climb;
        return a.Y == b.Y ? null : climbs.LadderIn(a.Y < b.Y ? a : b)?.Def.Climb;
    }

    internal static bool ClimbsTo(World w, Int3 a, Int3 b, Agent mover) => LadderOf(w, a, b, mover) != null;

    /// <summary><see cref="MoveCost"/> of a step between two cells, which may lead up a ladder.</summary>
    internal static float StepCost(World w, Int3 a, Int3 b, Agent? mover = null) =>
        ClimbOf(w, a, b, mover) is { } climb ? climb.Cost * MoveCost(w, b, mover) : MoveCost(w, b, mover);

    /// <summary>
    /// May somebody get on a ladder or steep stairs, with what they carry? Whoever is on them already gets off again with whatever has been put into their hands.
    /// </summary>
    private static bool MayClimb(World w, Int3 from, ClimbRules rules, Agent? mover) =>
        mover == null || WhyNotClimb(w, rules, mover).IsNone || Perch(w, from) != null;

    /// <summary>What keeps somebody from getting on a ladder or steep stairs.</summary>
    internal static Reason WhyNotClimb(World w, ClimbRules rules, Agent mover)
    {
        return mover.CanClimb ? WhyNotWith(w, rules, mover) : Reason.CannotClimb;
    }

    /// <summary>Is what somebody has with them too much?</summary>
    private static Reason WhyNotWith(World w, ClimbRules rules, Agent mover)
    {
        var held = w.Entities.HeldBy(mover);
        if (held.Count == 0 && mover.Burden == null) return Reason.None;
        double more = 0;
        if (mover.Burden is { } burden)
        {
            if (burden.Good.Unwieldy) return Reason.TooHeavy;
            more = burden.Good.Weight * burden.Count;
        }
        for (int i = 0; i < held.Count; i++)
            if (held[i].Def.Unwieldy) return Reason.TooHeavy;
        return w.Entities.CarriedWeight(mover) + more <= rules.MostWeight + 1e-9 ? Reason.None : Reason.TooHeavy;
    }

    /// <summary>Straight up or down a ladder. (Of both cells it is known that one can be there, and so that no floor and no block is in between.)</summary>
    private static bool Climbs(World w, Int3 a, Int3 b, Agent? mover) =>
        w.Climbs?.LadderIn(a.Y < b.Y ? a : b)?.Def.Climb is { } rules && MayClimb(w, a, rules, mover) && (w.Blockers == null || Portal(w, a, b, mover, out _, out _));

    /// <summary>The steps up and down a ladder.</summary>
    private static void AddClimbs(World w, Int3 a, List<(Int3 Cell, float Cost)> result, bool ignoreFill, int wadeBonus, Agent? mover)
    {
        if (w.Climbs == null) return;
        for (int dy = -1; dy <= 1; dy += 2)
        {
            var b = new Int3(a.X, a.Y + dy, a.Z);
            if (!CanStep(w, a, b, ignoreFill, wadeBonus, mover)) continue;
            Portal(w, a, b, mover, out float extra, out _);
            result.Add((b, StepCost(w, a, b, mover) + extra));
        }
    }

    /// <summary>
    /// For a step to the side that begins or ends on a ladder or steep stairs: may one get on, and is it at an end of the stairs? Null if it has nothing to do with these.
    /// </summary>
    private static bool? GetsOnOrOff(World w, Int3 a, Int3 b, Agent? mover)
    {
        if (w.Climbs is not { } climbs) return null;
        if (Perch(w, b)?.Def.Climb is { } rules && !MayClimb(w, a, rules, mover)) return false;
        var (from, to) = (climbs.SteepStairsIn(a), climbs.SteepStairsIn(b));
        if (from == null && to == null) return null;
        // The height of the edge on that side: of a piece of stairs its foot or its head, of anything else that of the floor.
        return Edge(from, a, b) is { } one && Edge(to, b, a) is { } other && Math.Abs(one - other) <= MaxStep + 0.001f;

        float? Edge(Entity? stairs, Int3 c, Int3 beyond)
        {
            if (stairs == null) return FeetHeight(w, c);
            var up = Turning.Ahead(stairs.Rotation);
            var way = new Int3(beyond.X - c.X, 0, beyond.Z - c.Z);
            return way == up ? c.Y + 1 : way == new Int3(-up.X, 0, -up.Z) ? c.Y : null;
        }
    }

    /// <summary>
    /// The lowest level at which walls matter for a step between two cells. Of ordinary stairs that of the lower cell; at the head of steep
    /// stairs one is above it already, so the wall under the edge of the floor there is in nobody's way.
    /// </summary>
    internal static int LowestLevel(World w, Int3 a, Int3 b) =>
        a.Y != b.Y && w.Climbs != null && OnStairs(w, a.Y < b.Y ? a : b) ? Math.Max(a.Y, b.Y) : Math.Min(a.Y, b.Y);

    /// <summary>The faces in a floor that one passes on a ladder: the one between the cells and that over the head in the lower. What is shut there is opened once, when one comes to it: over the head, or
    /// where a ladder begins right under it at the feet as well.</summary>
    private static bool PortalAlong(World w, IWorldBlockers blockers, Int3 a, Int3 b, Agent? mover, out float cost, out int points)
    {
        var middle = a.Y > b.Y ? a : b;
        bool feet = blockers.FacePassage(middle, Axis.Y, mover, out float cost1, out int points1);
        bool head = blockers.FacePassage(middle + Int3.Up, Axis.Y, mover, out float cost2, out int points2);
        (cost, points) = b.Y < a.Y ? (cost1, points1) : w.Climbs!.LadderIn(a + Int3.Down) == null ? (cost1 + cost2, points1 + points2) : (cost2, points2);
        return feet && head;
    }
}

public sealed partial class Simulation
{
    /// <summary>Ticks somebody waits at a ladder for an ally who is on it and comes the other way.</summary>
    internal const int LadderWait = 600;

    // Where something to climb on has gone since the last step, or a hatch opened: whoever hung there or stood on it has to come down. Only used
    // where nothing falls (FallSim does it otherwise). Saved, in case that is before the step.
    private readonly SortedSet<Int3> _climbsGone = new(Comparer<Int3>.Create(MoverSim.Compare));

    /// <summary>What keeps somebody from getting on a ladder or steep stairs with what they carry now; <see cref="Reason.None"/> if nothing does, or if it is nothing to climb on.</summary>
    public Reason WhyNotClimb(Agent agent, Entity ladder) =>
        agent.Gone ? Reason.AgentAway : ladder.Def.Climb is { } rules && !agent.OffTheGround ? Nav.WhyNotClimb(World, rules, agent) : Reason.None;

    /// <summary>On a ladder or steep stairs, or in a low place.</summary>
    private bool IsNarrow(Agent agent, Int3 cell) => Nav.IsPerch(World, cell) || Nav.LiesLow(World, cell, agent);

    /// <summary>Is an ally on the ladder or steep stairs, or in the low place, that somebody is about to get on or into, coming towards them?</summary>
    private bool MeetsOnClimb(Agent agent, Int3 next)
    {
        if (!IsNarrow(agent, next) || IsNarrow(agent, agent.Cell)) return false;
        var path = agent.Path!;
        foreach (var other in _agents)
        {
            if (other == agent || !other.InTheWay || other.Path is not { } its) continue;
            var (from, to) = other.InClimb is { } climb ? (climb.From, climb.To) : (other.Cell, its[other.Next]);
            if (other.InClimb == null && !IsNarrow(other, from)) continue;
            // (Past the middle of a step in a low place it counts as being there already.)
            if (from == to && other.Next + 1 < its.Count) to = its[other.Next + 1];
            var before = agent.Cell;
            for (int i = agent.Next; i < path.Count; before = path[i++])
            {
                if (path[i] == from && before == to && Factions.Get(agent.Team, other.Team) == Ai.Relation.Ally) return true;
                if (!IsNarrow(agent, path[i])) break;
            }
        }
        return false;
    }

    /// <summary>The agent sets out on a step, or goes on with it: notes whether that leads along a ladder, and turns it to face that. Returns the cell the step began in.</summary>
    private Int3 NoteClimb(Agent agent, Int3 target)
    {
        if (agent.InClimb == null && agent.Cell != target && World.Climbs != null && Nav.ClimbsTo(World, agent.Cell, target, agent)) agent.InClimb = new(agent.Cell, target);
        if (agent.InClimb is not { } climb) return agent.Cell;
        if (climb.From.X == climb.To.X && climb.From.Z == climb.To.Z && World.Entities.LadderIn(climb.From.Y < climb.To.Y ? climb.From : climb.To) is { } ladder)
        {
            // Hanging on a side of the cell it is that way; standing in it, the way it is turned.
            var way = Turning.Ahead(ladder.Rotation);
            if (ladder.Placement == EntityPlacement.Face)
            {
                int sign = ladder.Side == FaceSide.Negative || ladder.Side == FaceSide.Both && !Covers(ladder, climb.From.Y < climb.To.Y ? climb.From : climb.To) ? 1 : -1;
                way = ladder.Axis == Axis.X ? new(sign, 0, 0) : new(0, 0, sign);
            }
            agent.Facing = Math.Atan2(way.X, way.Z);
        }
        return climb.From;

        // On a face that is the low one of the cell.
        bool Covers(Entity e, Int3 cell) => e.Axis == Axis.X ? e.Cell.X == cell.X : e.Cell.Z == cell.Z;
    }

    /// <summary>
    /// What searches for a way with a load have come to know, for somebody who asks about several things at once: how far they get with one that
    /// as many kinds of ladders and the like allow as this one. Not to be kept.
    /// </summary>
    internal sealed class DeadEnds
    {
        private readonly List<(int Allowed, HashSet<Int3> Cells)> _seen = new();

        /// <summary>How many of these searches have seen everything there is to see: those are the dear ones.</summary>
        public int Count => _seen.Count;

        public void Add(int allowed, HashSet<Int3> cells) => _seen.Add((allowed, cells));

        /// <summary>Is it known that no way leads from any of some cells to any of the others? (Whoever gets to a cell gets to all one gets to from there.)</summary>
        public bool Know(int allowed, HashSet<Int3> from, HashSet<Int3> to)
        {
            foreach (var (some, cells) in _seen)
                if (some == allowed && from.IsSubsetOf(cells) && !to.Overlaps(cells)) return true;
            return false;
        }
    }

    /// <summary>How many of those searches have been made since the simulation was made. For tests.</summary>
    internal long LongLoadSearches { get; private set; }

    /// <summary>
    /// How many of some goods an agent may take along at most, if it is to get with them from beside one place to beside another: fewer than it could lift
    /// if the way leads up a ladder or through a low place; 0 if there is none even with one. As many as asked for where it does not depend on the load,
    /// which is found out without a search if everything one could climb or crawl through allows it.
    /// </summary>
    /// <param name="noWay">It is plain that there is none without the goods either.</param>
    internal int MostOnTheWay(Agent agent, EntityDef good, int count, List<Int3> from, List<Int3> to, DeadEnds known, out bool noWay)
    {
        noWay = false;
        if (World.Climbs == null && agent.Crawl == null || agent.OffTheGround || count <= 0) return count;
        var limits = Entities.ClimbLimits;
        if (agent.Crawl is { } crawl && !limits.Contains(crawl.MostWeight)) limits = [.. limits, crawl.MostWeight];
        bool full = false; // hands that hold something unwieldy already
        foreach (var held in Entities.HeldBy(agent)) full |= held.Def.Unwieldy;
        double has = Entities.CarriedWeight(agent);
        int free = Allowed(0);
        if (Allowed(count) == free) return count;

        var (starts, goals) = (Clean(from), Clean(to));
        if (starts.Count == 0 || goals.Count == 0) return count;
        Int3? start = null;
        if (Gets(count)) return count;
        if (start is null && !known.Know(Allowed(count), starts, goals)) return count; // it does not even get to the goods
        if (ShutIn())
        {
            noWay = !Rides();
            return noWay ? 0 : count;
        }
        if (!good.Unwieldy && good.Weight > 0)
        {
            int tried = count;
            foreach (double limit in limits.OrderDescending())
            {
                int n = (int)Math.Clamp(Math.Floor((limit - has) / good.Weight + 1e-9), 0, count);
                if (n == 0 || n >= tried) continue;
                if (Gets(n)) return n;
                tried = n;
            }
        }
        return Rides() ? count : 0;

        bool Rides() => _movers is { Used: true }; // a lift may take them

        // On how many kinds of ladders and the like one may get with so many. Nothing else about a load makes a difference to the way.
        int Allowed(int n)
        {
            if (full || n > 0 && good.Unwieldy) return 0;
            int allowed = 0;
            foreach (double limit in limits) if (has + good.Weight * n <= limit + 1e-9) allowed++;
            return allowed;
        }

        bool Gets(int n)
        {
            int allowed = Allowed(n);
            if (known.Know(allowed, starts, goals)) return false;
            start ??= Start();
            return start is { } s && Leads(s, goals, n, allowed);
        }

        // Is the place itself one that nobody gets to, load or not? A glance is enough: if it is not seen now, it will be said of each source by itself.
        bool ShutIn()
        {
            if (start is not { } from) return false;
            var cells = NavCells.Open(World, ignoreFill: false, agent.WadeBonus, agent);
            try { return cells.ClosedOff(from, goals, Nav.PenCheckCells, out _); }
            finally { cells.Close(); }
        }

        // Beside the goods, where it gets to without them.
        Int3? Start()
        {
            var at = RouteStart(agent);
            if (starts.Contains(at)) return at;
            foreach (var spot in starts.OrderBy(c => Nav.Heuristic(at, c)))
                if (Leads(at, [spot], 0, free)) return spot;
            return null;
        }

        bool Leads(Int3 at, HashSet<Int3> spots, int n, int allowed)
        {
            if (known.Know(allowed, [at], spots)) return false;
            if (n > 0) agent.Burden = (good, n);
            var cells = NavCells.Open(World, ignoreFill: false, agent.WadeBonus, agent);
            try
            {
                bool leads = cells.Leads(at, spots, TurnRoutes.MaxCells, out var seen);
                if (seen != null)
                {
                    known.Add(allowed, seen);
                    LongLoadSearches++;
                }
                return leads;
            }
            finally
            {
                cells.Close();
                agent.Burden = null;
            }
        }

        HashSet<Int3> Clean(List<Int3> spots) => spots.Where(c => Nav.IsStandable(World, c, wadeBonus: agent.WadeBonus, mover: agent) && !Nav.IsPerch(World, c)).ToHashSet();
    }

    /// <summary>Is somebody on this ladder or these steep stairs, with nothing else to stand on?</summary>
    internal bool AnybodyOn(Entity ladder)
    {
        foreach (var agent in _agents)
            if (!agent.TakenOut && !agent.OffTheGround && (On(agent.Cell) || agent.InClimb is { } climb && (On(climb.From) || On(climb.To)))) return true;
        return false;

        bool On(Int3 c) => Nav.Perch(World, c) == ladder;
    }

    /// <summary>Is somebody standing on something that is shut in a floor, who would have nothing under them without it?</summary>
    internal bool AnybodyStandsOn(Entity hatch)
    {
        if (!hatch.Def.Carries || !hatch.Blocking || hatch.Placement != EntityPlacement.Face) return false;
        foreach (var f in Entities.FacesOf(hatch)) if (BodyIn(f.Cell)) return true;
        return false;
    }

    /// <summary>Is somebody who hangs on a ladder or steep stairs, or stands over one, between two heights?</summary>
    private bool HalfWayUp(Agent agent) =>
        World.Climbs is { } climbs && !agent.OffTheGround && _movers?.Riding(agent) == null && Math.Abs(agent.Y - Nav.FeetHeight(World, agent.Cell)) > 1e-9
        && (climbs.LadderIn(agent.Cell) ?? climbs.LadderIn(agent.Cell + Int3.Down) ?? climbs.SteepStairsIn(agent.Cell)) != null
        && Nav.IsStandable(World, agent.Cell, ignoreFill: true, mover: agent);

    /// <summary>The cell something ends up in that an agent lets go of where it is. Not under it if it hangs on a ladder, unless things fall by themselves.</summary>
    private Int3 LetGoAt(Agent agent) =>
        World.Climbs != null && _falling is not { Enabled: true } && Nav.IsPerch(World, agent.Cell) ? Nav.GroundUnder(World, agent.Cell) : agent.Cell;

    /// <summary>Brings down whoever hung on something that is gone or stood on it, also who is taken out: they lie at the bottom then. False if a file was loaded meanwhile.</summary>
    private bool LetGoOfClimbs()
    {
        var gone = _climbsGone.ToArray();
        _climbsGone.Clear();
        if (_falling is { Enabled: true }) return true;
        int loads = World.LoadCount;
        foreach (var agent in _agents.ToArray())
        {
            if (agent.Gone || agent.OffTheGround || _movers?.Riding(agent) != null || Array.TrueForAll(gone, c => !Hung(agent.Cell, c) && !(agent.InClimb is { } climb && (Hung(climb.From, c) || Hung(climb.To, c))))) continue;
            if (Nav.IsStandable(World, agent.Cell, ignoreFill: true, mover: agent))
            {
                // Where it is it can be, but it may be on its way to where it no longer can.
                if (agent.InClimb is { } on && !Nav.IsStandable(World, on.To, ignoreFill: true, mover: agent)) TurnBack(agent);
                continue;
            }
            Int3? below = null;
            for (var c = agent.Cell + Int3.Down; below == null && c.Y >= FallSim.KillY && !World.IsFullSolid(c); c += Int3.Down)
            {
                if (Nav.IsStandable(World, c, ignoreFill: true, mover: agent) && !Nav.IsPerch(World, c)) below = c;
                else if (World.HasFloorIn(c)) break; // it would go no farther, but there is no room for it
            }
            if ((below ?? Nav.SnapToStandable(World, agent.Cell, mover: agent)) is not { } ground) continue;
            Teleport(agent, ground);
            if (World.LoadCount != loads) return false;
        }
        return true;

        // In the cell or standing on top of it.
        static bool Hung(Int3 at, Int3 ladder) => at == ladder || at == ladder + Int3.Up;
    }

    private const string ClimbsKey = "simulation.climbs";

    private void AttachClimbs()
    {
        World.Entities.ClimbGone = c => { if (!World.PuttingStateInPlace) _climbsGone.Add(c); };
        World.Reloaded += () =>
        {
            _climbsGone.Clear();
            foreach (var a in _agents) (a.CanClimb, a.InClimb) = (true, null);
        };
        World.AttachOptionalState(ClimbsKey, 1,
            w =>
            {
                int count = 0;
                foreach (var a in _agents) if (!a.CanClimb || a.InClimb != null) count++;
                if (count == 0 && _climbsGone.Count == 0) return;
                w.Write(count);
                foreach (var a in _agents)
                {
                    if (a.CanClimb && a.InClimb == null) continue;
                    w.Write(a.Id);
                    w.Write((byte)((a.CanClimb ? 0 : 1) | (a.InClimb != null ? 2 : 0)));
                    if (a.InClimb is not { } climb) continue;
                    Write(w, climb.From);
                    Write(w, climb.To);
                }
                w.Write(_climbsGone.Count);
                foreach (var c in _climbsGone) Write(w, c);
            },
            (r, _) =>
            {
                var read = new List<(int Agent, bool Cannot, ClimbInProgress? Climb)>();
                for (int n = ReadCount(r); n > 0; n--)
                {
                    int id = r.ReadInt32();
                    int flags = r.ReadByte();
                    if (id < 0 || read.Count > 0 && id <= read[^1].Agent || flags is < 1 or > 3) throw Damaged("who can climb");
                    ClimbInProgress? climb = null;
                    if ((flags & 2) != 0)
                    {
                        var on = new ClimbInProgress(ReadInt3(r), ReadInt3(r));
                        if (on.From == on.To || !Beside(on.From, on.To)) throw Damaged("a climb");
                        climb = on;
                    }
                    read.Add((id, (flags & 1) != 0, climb));
                }
                var gone = new List<Int3>();
                for (int n = ReadCount(r); n > 0; n--)
                {
                    gone.Add(ReadInt3(r));
                    if (gone.Count > 1 && MoverSim.Compare(gone[^2], gone[^1]) >= 0) throw Damaged("where a ladder was");
                }
                // The agents are in place by now: their key comes first.
                return () =>
                {
                    foreach (var (id, cannot, climb) in read)
                    {
                        if (AgentById(id) is not { } agent) continue;
                        agent.CanClimb = !cannot;
                        if (climb is { } on && agent.Path is { } path && path[agent.Next] == on.To && (agent.Cell == on.From || agent.Cell == on.To)) agent.InClimb = on;
                    }
                    foreach (var c in gone) _climbsGone.Add(c);
                };
            });
    }
}
