namespace Sim;

/// <summary>
/// Where a large thing is worked at: the bearing 2 m up, the fire door, the valves on top. Whoever has to do something of <see cref="For"/>, or to mend
/// a fault that is there (<see cref="FaultDef.Place"/>), stands beside <see cref="At"/>, and so needs a floor or a platform at that height. Everything no
/// place names is done from around the foot of the thing, as with things that name none. <see cref="EntityDef.WorkPlaces"/>.
/// </summary>
/// <param name="Name">What it is called, once in a type.</param>
/// <param name="At">The cell of the thing it is about, as it stands at rotation 0, from its lowest corner.</param>
public sealed record WorkPlace(string Name, Int3 At)
{
    /// <summary>Verbs and jobs (<see cref="JobNames"/>) that are done here: "toggle", "load", "repair".</summary>
    public IReadOnlyList<string> For { get; init; } = Array.Empty<string>();
    /// <summary>
    /// The cells one can stand in for it, beside <see cref="At"/> on one of its four sides and at most one level up or down, given as that is. None, the
    /// default: every side on the same level that the thing does not take up itself.
    /// </summary>
    public IReadOnlyList<Int3> From { get; init; } = Array.Empty<Int3>();
}

/// <summary>Whether somebody can get to a <see cref="WorkPlace"/>.</summary>
public enum WorkPlaceState : byte
{
    Reached,
    /// <summary>There is nothing to stand on beside it, or no room: it wants a platform.</summary>
    NoFooting,
    /// <summary>One could stand there, but there is no way: it wants a ladder.</summary>
    NoWay,
}

/// <summary>A work place as it is in the world, or would be.</summary>
/// <param name="Entity">The thing; null for one that is only thought of (<see cref="Builder.WorkPlaces"/>).</param>
/// <param name="At">The cell that is worked at.</param>
/// <param name="From">The cells one would stand in, whether or not one can.</param>
public sealed record WorkPlaceView(EntityDef Def, Entity? Entity, WorkPlace Place, Int3 At, IReadOnlyList<Int3> From, WorkPlaceState State);

public sealed partial class Simulation
{
    /// <summary>More cells than this nobody looks through for a way to a work place.</summary>
    private const int MostToLookThrough = 200_000;

    /// <summary>
    /// Where on a thing something is done: a verb, or a job of <see cref="JobNames"/>, for <see cref="JobNames.Mend"/> with the name of the fault.
    /// Empty if anywhere around it will do.
    /// </summary>
    public IReadOnlyList<WorkPlace> WorkPlacesFor(Entity target, string action, string fault = "") =>
        !target.Alive ? Array.Empty<WorkPlace>() : PlacesFor(World.Entities.Outermost(target), action, fault) ?? (IReadOnlyList<WorkPlace>)Array.Empty<WorkPlace>();

    /// <summary>As <see cref="InteractionSpots(Entity)"/>, for one verb or job: where the thing says that is done, if it does.</summary>
    public List<Int3> InteractionSpots(Entity target, string action, string fault = "")
    {
        if (!target.Alive) return new();
        var e = World.Entities.Outermost(target);
        if (PlacesFor(e, action, fault) is not { } places) return InteractionSpots(target);
        var spots = new List<Int3>();
        foreach (var place in places) SpotsAt(e.Def, e.Cell, e.Rotation, place, spots);
        return spots;
    }

    /// <summary>Is the agent where a verb is done to the entity? As <see cref="CanReach(Agent, Entity)"/> for things that do not say where.</summary>
    public bool CanReach(Agent agent, Entity target, string verb)
    {
        if (!target.Alive) return false;
        if (PlacesFor(World.Entities.Outermost(target), verb, "") == null) return CanReach(agent, target);
        return InteractionSpots(target, verb).Contains(agent.Cell);
    }

    private List<WorkPlace>? PlacesFor(Entity e, string action, string fault)
    {
        var all = e.Def.WorkPlaces;
        if (all.Count == 0 || e.Placement != EntityPlacement.Cells) return null;
        if (action == JobNames.Mend && _machines?.Faults.DefOf(fault)?.Place is { } named)
            foreach (var place in all)
                if (place.Name == named) return new() { place };
        List<WorkPlace>? places = null;
        foreach (var place in all)
            for (int i = 0; i < place.For.Count; i++)
                if (place.For[i] == action) { (places ??= new()).Add(place); break; }
        return places;
    }

    private List<WorkPlace>? PlacesFor(WorkOrder job) =>
        job.Target.Entity is not { Alive: true } target ? null
        : PlacesFor(World.Entities.Outermost(target), job.Name == JobNames.Interact ? job.Data.AsText : job.Name, job.Name == JobNames.Mend ? job.Data.AsText : "");

    /// <summary>Says of a job that cannot be got to whether it is a work place that is out of reach.</summary>
    private Reason AtItsPlace(WorkOrder? job, Reason why) =>
        job != null && (why == Reason.Unreachable || why == Reason.OutOfReach) && PlacesFor(job) != null ? Reason.WorkPlaceOutOfReach : why;

    /// <summary>The cells one can work from at a place of a thing of a type that stands, or would stand, somewhere.</summary>
    private void SpotsAt(EntityDef def, Int3 origin, int rotation, WorkPlace place, List<Int3> into)
    {
        var at = origin + Turning.Cell(place.At, def.Size, rotation);
        if (place.From.Count > 0)
            foreach (var from in place.From) Add(origin + Turning.Cell(from, def.Size, rotation));
        else
            foreach (var (dx, dz) in Around)
                if (!EntityStore.Covers(def, place.At + new Int3(dx, 0, dz))) Add(origin + Turning.Cell(place.At + new Int3(dx, 0, dz), def.Size, rotation));

        void Add(Int3 spot)
        {
            var beside = new Int3(spot.X, at.Y, spot.Z);
            if (beside != at && (World.WallBetween(beside, at) || World.Entities.FaceShuts(FaceRef.Between(beside, at)))) return;
            // Not through the floor: neither the one one stands on nor the one above.
            if (spot.Y > at.Y && World.HasFloorIn(spot) || spot.Y < at.Y && World.HasFloorIn(beside)) return;
            if (!into.Contains(spot)) into.Add(spot);
        }
    }

    /// <summary>
    /// The work places of a thing and whether somebody can get there: this agent, or without one anybody who works at all. In a world without people it is only
    /// asked whether one could stand there. Looks for the ways anew each time; not for every frame.
    /// </summary>
    public IReadOnlyList<WorkPlaceView> WorkPlacesOf(Entity thing, Agent? by = null) =>
        thing.Def.WorkPlaces.Count == 0 || thing.Placement != EntityPlacement.Cells ? Array.Empty<WorkPlaceView>()
            : LookAtPlaces(new[] { (thing.Def, (Entity?)thing, thing.Cell, thing.Rotation) }, by, null);

    /// <summary>All work places in the world that nobody can get to, to check a level with: a bearing without a platform, a platform without a ladder.</summary>
    public IReadOnlyList<WorkPlaceView> WorkPlacesOutOfReach(Agent? by = null)
    {
        if (!World.EntityDefs.AnyWorkPlaces) return Array.Empty<WorkPlaceView>();
        var things = World.Entities.All.Where(e => e.Def.WorkPlaces.Count > 0 && e.Placement == EntityPlacement.Cells).OrderBy(e => e.Id).Select(e => (e.Def, (Entity?)e, e.Cell, e.Rotation)).ToArray();
        return LookAtPlaces(things, by, null).Where(p => p.State != WorkPlaceState.Reached).ToArray();
    }

    /// <summary>The same for a thing that does not stand there yet: its own body is in the way as it would be.</summary>
    internal IReadOnlyList<WorkPlaceView> WorkPlacesAt(EntityDef def, Int3 cell, int rotation, Agent? by)
    {
        if (def.WorkPlaces.Count == 0) return Array.Empty<WorkPlaceView>();
        var body = new List<Int3>();
        if (def.BlocksMovement) EntityStore.Footprint(def, cell, rotation, body);
        return LookAtPlaces(new[] { (def, (Entity?)null, cell, rotation) }, by, new HashSet<Int3>(body));
    }

    private IReadOnlyList<WorkPlaceView> LookAtPlaces(IReadOnlyList<(EntityDef Def, Entity? Thing, Int3 Cell, int Rotation)> things, Agent? by, HashSet<Int3>? body)
    {
        var people = by != null ? new List<Agent> { by } : _agents.Where(a => a.Present && a.CanWork).ToList();
        bool crawlers = people.Exists(a => a.Crawl != null);
        var places = new List<(WorkPlaceView View, List<Int3> Standing)>();
        foreach (var (def, thing, cell, rotation) in things)
            foreach (var place in def.WorkPlaces)
            {
                var from = new List<Int3>();
                SpotsAt(def, cell, rotation, place, from);
                // (Whether snow lies there or somebody stands there does not count: that passes.)
                var standing = from.Where(c => Free(c) && (Nav.IsStandable(World, c, ignoreFill: true) || crawlers && Nav.IsCrawlway(World, c)) && !Nav.IsPerch(World, c)).ToList();
                var state = standing.Count == 0 ? WorkPlaceState.NoFooting : people.Count == 0 ? WorkPlaceState.Reached : WorkPlaceState.NoWay;
                places.Add((new(def, thing, place, cell + Turning.Cell(place.At, def.Size, rotation), from, state), standing));
            }
        foreach (var agent in people)
        {
            var open = places.Where(p => p.View.State == WorkPlaceState.NoWay).ToList();
            if (open.Count == 0) break;
            var got = Reached(agent, open.SelectMany(p => p.Standing).ToHashSet());
            for (int i = 0; i < places.Count; i++)
            {
                var (view, standing) = places[i];
                if (view.State != WorkPlaceState.NoWay) continue;
                bool there = standing.Exists(got.Contains);
                // By lift. (Of something that does not stand yet it is not asked whether it would be in the way of that.)
                if (!there && _movers != null) there = _movers.WayToWork(agent, RouteStart(agent), standing.ToList()) is { } way && (way.Under != null || way.Way != null);
                if (there) places[i] = (view with { State = WorkPlaceState.Reached }, standing);
            }
        }
        return places.Select(p => p.View).ToArray();

        bool Free(Int3 c) => body == null || !body.Contains(c) && !body.Contains(c + Int3.Up);

        // Which of the cells the agent gets to on foot.
        HashSet<Int3> Reached(Agent agent, HashSet<Int3> wanted)
        {
            var got = new HashSet<Int3>();
            var start = RouteStart(agent);
            var seen = new HashSet<Int3> { start };
            var next = new Queue<Int3>();
            next.Enqueue(start);
            var steps = new List<(Int3 Cell, float Cost)>();
            while (next.Count > 0 && got.Count < wanted.Count && seen.Count < MostToLookThrough)
            {
                var c = next.Dequeue();
                if (wanted.Contains(c)) got.Add(c);
                Nav.Neighbours(World, c, steps, wadeBonus: agent.WadeBonus, mover: agent);
                foreach (var (to, _) in steps)
                    if (Free(to) && seen.Add(to)) next.Enqueue(to);
            }
            return got;
        }
    }
}
