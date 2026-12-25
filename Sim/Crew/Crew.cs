namespace Sim;

/// <summary>Where goods are hauled from or to: a machine or box, or a cell, which is the belt in it or the ground.</summary>
public readonly record struct HaulPlace
{
    private HaulPlace(int entity, Int3? cell) => (EntityId, Cell) = (entity, cell);

    /// <summary>The machine or box, 0 for none.</summary>
    public int EntityId { get; }
    public Int3? Cell { get; }
    /// <summary>As a source: wherever some are, the nearest first.</summary>
    public static HaulPlace Anywhere => default;
    public bool IsAnywhere => EntityId == 0 && Cell == null;

    public static implicit operator HaulPlace(Entity machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        return new(machine.Id, null);
    }
    public static implicit operator HaulPlace(Int3 cell) => new(0, cell);
    internal static HaulPlace Of(int entity, Int3? cell) => new(entity, cell);
    public override string ToString() => EntityId != 0 ? $"#{EntityId}" : Cell is { } c ? $"{c}" : "anywhere";
}

/// <summary>Something to be carried: so many of a kind of goods from one place to another, once or as a level to be kept up.</summary>
public sealed class Haul
{
    internal Haul(int id, int player, int good, string name, int count, bool keep, HaulPlace from, HaulPlace to) =>
        (Id, Player, GoodId, Good, Count, Keeps, From, To) = (id, player, good, name, count, keep, from, to);

    internal readonly int GoodId;
    public int Id { get; }
    public int Player { get; }
    public string Good { get; }
    /// <summary>How many are to be brought, or if it <see cref="Keeps"/> how many should be there; 0 then for as many as fit.</summary>
    public int Count { get; }
    /// <summary>It is never done: whenever there are fewer than <see cref="Count"/> more are brought.</summary>
    public bool Keeps { get; }
    public HaulPlace From { get; }
    public HaulPlace To { get; }
    /// <summary>The highest is done first, before and after plans of <see cref="Builder.Sites"/> alike; among equals the oldest.</summary>
    public int Priority { get; set; }
    /// <summary>How many have arrived.</summary>
    public long Brought { get; internal set; }

    public override string ToString() => $"{(Keeps ? "keep" : "bring")} {Count} {Good} {From} -> {To} ({Brought})";
}

/// <summary>What a worker is about.</summary>
public enum CrewTask : byte { None, Haul, Supply, Build }

/// <summary>An agent who takes on whatever there is to do for a player.</summary>
public sealed class CrewWorker
{
    internal CrewWorker(int agent, int player) => (AgentId, Player) = (agent, player);

    public int AgentId { get; }
    public int Player { get; }
    public CrewTask Task { get; internal set; }
    /// <summary>The <see cref="Haul"/> or <see cref="BuildSite"/> it is about, by its number.</summary>
    public int TaskId { get; internal set; }
    /// <summary>On the way with the goods, not to them.</summary>
    public bool Delivers { get; internal set; }
    /// <summary>So many are on their way through this worker.</summary>
    public int Count { get; internal set; }
    /// <summary>Where the worker fetches them.</summary>
    public HaulPlace Source { get; internal set; }

    internal int Good = -1;
    /// <summary>What it has in hand for a task, also when that has gone; −1 for nothing.</summary>
    internal int InHand = -1;
    /// <summary>An order was given and nothing has come of it yet.</summary>
    internal bool Ordered;
    /// <summary>World steps until it looks for something to do again.</summary>
    internal int Pause;
    /// <summary>What did not work, for a while: tasks by kind and number, sources by <see cref="CrewTask.None"/>.</summary>
    internal readonly List<(CrewTask Kind, int Id, HaulPlace Source, int Steps)> Avoid = new();

    internal void Release()
    {
        (Task, TaskId, Delivers, Count, Source, Good, Ordered) = (CrewTask.None, 0, false, 0, default, -1, false);
    }
}

/// <summary>
/// Work for whoever is free: goods to be carried and plans to be supplied and built. A player's people are enlisted, and
/// from then on take the most important thing they can do whenever they have nothing to do: fetch as much as
/// they can carry and as is wanted, bring it, look for the next. Several share a task without fetching the same goods twice.
/// An order given to a worker in the meantime goes first; afterwards it goes on. What a worker holds when its
/// task is gone it uses for another or puts down.
///
/// In real time it goes by itself. On their turn agents do nothing unasked: <see cref="Work"/> gives them the next thing. An NPC that has a
/// brain works while its brain runs the behaviour <see cref="Ai.Labour"/>, so that it may have better things to do.
/// </summary>
public sealed partial class Crew
{
    /// <summary>World steps between two looks for something to do, and until something that did not work is tried again.</summary>
    private const int LookEvery = 5, AvoidFor = 50;
    /// <summary>
    /// If a worker avoids more than so many places of goods that may come from anywhere, or tasks for which a search has given up, it leaves each further one alone for longer, or
    /// the first would come up again before the last has had its turn; but no longer than that.
    /// </summary>
    private const int ManyAvoided = 40, AvoidForLongest = 1000;
    /// <summary>Goods with so few places that are left alone do not wait for the many places of others. (That and the half of its time a worker spends on the many leave some for what can be done.)</summary>
    private const int FewAvoided = 15;
    /// <summary>The most orders given in a world step; the others get theirs with the next.</summary>
    private const int OrdersPerStep = 2;
    /// <summary>After so many who have looked in vain for a way with a load the others wait for the next step.</summary>
    private const int MostInVain = 3;
    /// <summary>After so many searches for a way with a load that have given up, a worker leaves the other tasks for the next step.</summary>
    private const int MostGivenUp = 2;

    private readonly Simulation _sim;
    private readonly World _world;
    private readonly List<Haul> _hauls = new(); // ascending id
    private readonly List<CrewWorker> _workers = new(); // ascending agent
    private int _nextHaul = 1;

    internal Crew(Simulation sim)
    {
        (_sim, _world) = (sim, sim.World);
        _world.Reloaded += Clear;
        _world.AttachOptionalState(StateKey, StateVersion, Save, Prepare);
    }

    public IReadOnlyList<Haul> Hauls => _hauls;
    public Haul? HaulById(int id) => _hauls.Find(h => h.Id == id);
    public IReadOnlyList<CrewWorker> Workers => _workers;
    public CrewWorker? WorkerOf(Agent agent) => _workers.Find(w => w.AgentId == agent.Id);

    /// <summary>A haul is over: everything has been brought, or it was cancelled or its machine is gone (false).</summary>
    public event Action<Haul, bool>? HaulEnded;

    /// <summary>
    /// Has goods brought from one place to another. <paramref name="keep"/>: again and again, so that there are always
    /// <paramref name="count"/> there, or as many as fit for 0.
    /// </summary>
    public Haul Add(EntityDef good, int count, HaulPlace from, HaulPlace to, int priority = 0, int player = 0, bool keep = false)
    {
        if (!good.Carriable) throw new ArgumentException($"'{good.Name}' cannot be carried", nameof(good));
        if (count < (keep ? 0 : 1)) throw new ArgumentOutOfRangeException(nameof(count), count, "There has to be something to bring");
        if (to.IsAnywhere) throw new ArgumentException("It has to be brought somewhere", nameof(to));
        if (from == to) throw new ArgumentException("It is there already", nameof(to));
        foreach (var place in new[] { from, to })
            if (place.EntityId != 0 && (_world.Entities.Get(place.EntityId) is not { } e || _sim.Machines.Of(e) == null)) throw new ArgumentException($"Entity {place.EntityId} is no machine or box");
        var haul = new Haul(_nextHaul++, player, _world.EntityDefs.IndexOf(good.Name), good.Name, count, keep, from, to) { Priority = priority };
        _hauls.Add(haul);
        foreach (var w in _workers) w.Pause = 0;
        return haul;
    }

    /// <summary>Calls a haul off. What is under way is put down or used elsewhere.</summary>
    public bool Cancel(Haul haul) => End(haul, done: false);

    private bool End(Haul haul, bool done)
    {
        if (!Remove(haul)) return false;
        using (_world.Telling()) HaulEnded?.Invoke(haul, done);
        return true;
    }

    private bool Remove(Haul haul)
    {
        if (!_hauls.Remove(haul)) return false;
        foreach (var w in _workers) if (w.Task == CrewTask.Haul && w.TaskId == haul.Id) w.Release();
        return true;
    }

    /// <summary>From now on the agent works for a player.</summary>
    public CrewWorker Enlist(Agent agent, int player = 0)
    {
        if (WorkerOf(agent) is { } there && there.Player == player) return there;
        Dismiss(agent);
        var w = new CrewWorker(agent.Id, player);
        int i = _workers.FindIndex(o => o.AgentId > agent.Id);
        _workers.Insert(i < 0 ? _workers.Count : i, w);
        return w;
    }

    /// <summary>The agent takes on nothing more. What it is doing just now it does to the end.</summary>
    public bool Dismiss(Agent agent) => _workers.RemoveAll(w => w.AgentId == agent.Id) > 0;

    // ---- the step ----

    internal void Step()
    {
        if (_workers.Count == 0 && _hauls.Count == 0) return;
        int loads = _world.LoadCount;
        List<Exception>? errors = null;
        foreach (var haul in _hauls.ToArray())
            if (Gone(haul.From) || Gone(haul.To))
            {
                try { End(haul, done: false); }
                catch (Exception e) { World.Note(e, ref errors); }
                if (_world.LoadCount != loads) { World.Throw(errors); return; }
            }
        int orders = 0;
        _stepping = true;
        foreach (var w in _workers.ToArray())
        {
            for (int i = w.Avoid.Count - 1; i >= 0; i--)
                if (w.Avoid[i].Steps <= 1) w.Avoid.RemoveAt(i);
                else w.Avoid[i] = w.Avoid[i] with { Steps = w.Avoid[i].Steps - 1 };
            if (!_workers.Contains(w)) continue;
            if (_sim.AgentById(w.AgentId) is not { } agent) { _workers.Remove(w); continue; }
            if (!agent.Present || !agent.CanWork) { w.Release(); continue; }
            if (Busy(agent) || _sim.GoesByTurns(agent)) continue;
            if (w.Pause > 0) { w.Pause--; continue; }
            bool brain = _sim.HasBrain(agent);
            if (!brain && orders >= OrdersPerStep) continue; // its turn comes: whoever is before it has something to do then
            // So that nobody waits for ever behind others who search in vain, everybody has a step of their own now and then.
            if (_look is { InVain: >= MostInVain } && (_sim.Tick / Simulation.MaterialInterval + w.AgentId) % 16 != 0) continue;
            try
            {
                if (!Choose(agent, w)) w.Pause = _look is { LeftOut: true } ? 0 : LookEvery; // what it has left out comes next
                else if (!brain)
                {
                    orders++;
                    Go(agent, w);
                }
            }
            catch (Exception e) { World.Note(e, ref errors); }
            if (_world.LoadCount != loads) break;
        }
        (_stepping, _look) = (false, null);
        World.Throw(errors);

        bool Gone(HaulPlace place) => place.EntityId != 0 && _world.Entities.Get(place.EntityId) == null;
    }

    private static bool Busy(Agent agent) => agent.Work != null || agent.Moving;

    /// <summary>
    /// Has a worker go on with the next thing now, on its turn for instance. It walks and works as with any order. The answer
    /// is <see cref="Reason.NothingToDo"/> if there is nothing (or nothing left) for it, or says why it cannot.
    /// </summary>
    public OrderResult Work(Agent agent)
    {
        if (WorkerOf(agent) is not { } w) return Reason.Refused;
        if (Busy(agent)) return OrderResult.Ok;
        return Choose(agent, w) ? Go(agent, w) : Reason.NothingToDo;
    }

    /// <summary>Is there something for a worker to do, or is it at it?</summary>
    public bool HasWork(Agent agent)
    {
        if (WorkerOf(agent) is not { } w) return false;
        if (w.Task != CrewTask.None) return true;
        return _sim.GoesByTurns(agent) && !Busy(agent) && Choose(agent, w);
    }

    // ---- choosing ----

    private bool Avoids(CrewWorker w, CrewTask kind, int id) => w.Avoid.Exists(a => a.Kind == kind && a.Id == id && a.Kind != CrewTask.None);

    private static int AmongMany(int avoided) => avoided <= ManyAvoided ? AvoidFor : Math.Min(2 * avoided, AvoidForLongest);

    private void Shun(CrewWorker w)
    {
        bool oneOfMany = !w.Delivers && (w.Task == CrewTask.Supply || w.Task == CrewTask.Haul && HaulById(w.TaskId)?.From.IsAnywhere == true);
        int steps = oneOfMany ? AmongMany(w.Avoid.Count(a => a.Kind == CrewTask.None)) : AvoidFor;
        if (steps > AvoidFor && IsOfFew(w)) steps = AvoidFor;
        w.Avoid.Add(w.Task is CrewTask.Haul or CrewTask.Supply && !w.Delivers ? (CrewTask.None, 0, w.Source, steps) : (w.Task, w.TaskId, default, steps));
        w.Release();
    }

    /// <summary>
    /// Is what the worker did not get one of the goods of which it leaves alone only a few places? Together with all goods that have no more of them there may be <see cref="FewAvoided"/>:
    /// if each good went by its own places alone, a few goods would fill all its time, and what comes after them would never have its turn.
    /// </summary>
    private bool IsOfFew(CrewWorker w)
    {
        var places = new Dictionary<int, (int Count, int Last)> { [w.Good] = (1, -1) };
        for (int i = 0; i < w.Avoid.Count; i++)
        {
            if (w.Avoid[i] is not { Kind: CrewTask.None, Source: var place }) continue;
            if (place.Cell is { } cell)
            {
                foreach (var e in _world.Entities.At(cell)) if (_world.Entities.IsPlainGoods(e)) At(i, _world.EntityDefs.IndexOf(e.Def.Name));
            }
            else if (MachineAt(place) is { } m)
                for (int k = 0; k < m.Out.Kinds; k++) At(i, m.Out[k].Good);
        }
        int same = places[w.Good].Count;
        return places.Values.Sum(p => p.Count <= same ? p.Count : 0) <= FewAvoided;

        void At(int place, int good) // several stacks in a cell are one place
        {
            var (count, last) = places.GetValueOrDefault(good, (0, -1));
            if (last != place) places[good] = (count + 1, place);
        }
    }

    /// <summary>What several workers who look for something to do in the same step need to find out only once. Never kept longer.</summary>
    private sealed class Look
    {
        /// <summary>Where some of a kind of goods can be had: machines that have made or hold it, and stacks on the ground.</summary>
        public readonly Dictionary<int, List<Machine>> Holding = new();
        public Dictionary<int, List<Entity>>? Lying;
        /// <summary>Where hauls bring a kind of goods: nobody takes it away from there for another.</summary>
        public HashSet<(int Good, HaulPlace To)>? Targets;
        /// <summary>Players for whose people there is nothing to do, whoever asks.</summary>
        public readonly HashSet<int> Nothing = new();
        /// <summary>Goods of which the one who is choosing finds none anywhere, whatever haul they are for.</summary>
        public readonly HashSet<int> NoneOf = new();
        /// <summary>Somebody could not carry what there was.</summary>
        public bool TooHeavy;
        /// <summary>How far the one who is choosing gets with a load, where there are ladders and the like.</summary>
        public LoadWays? Ways;
        /// <summary>For it: where a kind of goods is, the nearest first.</summary>
        public readonly Dictionary<int, List<HaulPlace>> Near = new();
        /// <summary>For it: where it can stand to take something from a place.</summary>
        public readonly Dictionary<HaulPlace, HashSet<Int3>> Beside = new();
        /// <summary>Tasks for which it could bring nothing from anywhere, because of the way; and whether a search has given up on it.</summary>
        public readonly List<(CrewTask Kind, int Id, bool GaveUp)> NoWay = new();
        /// <summary>It has left out tasks, as it had searched enough.</summary>
        public bool LeftOut;

        /// <summary>How much all who were choosing have searched in vain: 1 for each who found no way for something, <see cref="MostInVain"/> for one who had to look over the whole map.</summary>
        public int InVain;

        /// <summary>The next one is choosing.</summary>
        public void Next()
        {
            TooHeavy = LeftOut = false;
            NoneOf.Clear();
            Ways = null;
            Near.Clear();
            Beside.Clear();
            NoWay.Clear();
        }
    }

    private Look? _look;
    private bool _stepping;

    /// <summary>Settles what a free worker does next. True if there is something.</summary>
    private bool Choose(Agent agent, CrewWorker w)
    {
        var look = _look ??= new Look();
        try
        {
            if (w.Task != CrewTask.None || w.InHand >= 0) look.Nothing.Clear(); // what it gives up is there for others
            else if (w.Avoid.Count == 0 && look.Nothing.Contains(w.Player)) return false;
            look.Next();
            bool any = Choose(agent, w, look);
            if (look.Ways is { } ways) look.InVain += ways.Searched > 0 ? MostInVain : look.NoWay.Count > 0 ? 1 : 0;
            // (Not if it is about the same plan after all: something else can be brought there, or it can be built.)
            foreach (var (kind, id, gaveUp) in look.NoWay)
                if (!(any && w.TaskId == id && w.Task == CrewTask.Haul == (kind == CrewTask.Haul)) && !Avoids(w, kind, id))
                    w.Avoid.Add((kind, id, default, gaveUp ? AmongMany(w.Avoid.Count(a => a.Kind != CrewTask.None)) : AvoidFor));
            if (any) return true;
            if (look.LeftOut && !_stepping) return Choose(agent, w); // who asks now wants to know now; what was in vain is left alone this time
            if (w.Avoid.Count == 0 && !look.TooHeavy) look.Nothing.Add(w.Player);
            return false;
        }
        finally { if (!_stepping) _look = null; }
    }

    private bool Choose(Agent agent, CrewWorker w, Look look)
    {
        if (w.Ordered) Shun(w); // it came to nothing
        var held = w.InHand < 0 ? null : HeldStack(agent, w.InHand);
        if (held == null) w.InHand = -1;
        int carrying = held == null ? 0 : _world.Entities.CountOf(held);
        w.Release();

        var tasks = new List<(int Priority, CrewTask Kind, int Id, Haul? Haul, BuildSite? Site)>();
        foreach (var h in _hauls)
            if (h.Player == w.Player && !Avoids(w, CrewTask.Haul, h.Id)) tasks.Add((h.Priority, CrewTask.Haul, h.Id, h, null));
        if (_sim.BuildingIfAny is { } building)
            foreach (var s in building.Sites)
                if (s.Player == w.Player && !Avoids(w, CrewTask.Supply, s.Id) && !Avoids(w, CrewTask.Build, s.Id)) tasks.Add((s.Priority, CrewTask.Supply, s.Id, null, s));
        tasks.Sort(static (a, b) => a.Priority != b.Priority ? b.Priority.CompareTo(a.Priority) : a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a.Id.CompareTo(b.Id));

        // First what it has in hand gets where it is wanted.
        if (carrying > 0)
        {
            foreach (var t in tasks)
                if (Wanted(w, t.Haul, t.Site, w.InHand) is > 0 and var wanted)
                {
                    (w.Task, w.TaskId, w.Delivers, w.Good, w.Count) = (t.Kind, t.Id, true, w.InHand, Math.Min(carrying, wanted));
                    return true;
                }
            if (!_sim.Drop(agent, held!)) return false; // on its turn that may cost too much
            w.InHand = -1;
        }
        foreach (var t in tasks)
        {
            if (t.Haul is { } haul)
            {
                if (Fetch(agent, w, look, haul, null, haul.GoodId, haul.From)) return true;
                continue;
            }
            var site = t.Site!;
            for (int i = 0; i < site.Needs.Kinds; i++)
                if (Fetch(agent, w, look, null, site, site.Needs[i].Good, default)) return true;
            if (!_sim.Building.WhyNotWork(site).IsNone || _workers.Count(o => o.Task == CrewTask.Build && o.TaskId == site.Id) >= site.Units - site.Done) continue;
            (w.Task, w.TaskId) = (CrewTask.Build, site.Id);
            return true;
        }
        return false;
    }

    private Entity? HeldStack(Agent agent, int good)
    {
        foreach (var e in _world.Entities.HeldBy(agent))
            if (e.Def == _world.EntityDefs.All[good] && _world.Entities.IsPlainGoods(e)) return e;
        return null;
    }

    /// <summary>How many of a kind a task can still do with, without those on the way through others.</summary>
    private int Wanted(CrewWorker w, Haul? haul, BuildSite? site, int good)
    {
        long wanted;
        if (site != null) wanted = site.MissingOf(good);
        else if (haul!.GoodId != good) return 0;
        else
        {
            wanted = RoomAt(haul.To, good);
            if (!haul.Keeps) wanted = Math.Min(wanted, haul.Count - haul.Brought);
            else if (haul.Count > 0) wanted = Math.Min(wanted, haul.Count - (long)StockAt(haul.To, good));
        }
        var (kind, id) = site != null ? (CrewTask.Supply, site.Id) : (CrewTask.Haul, haul!.Id);
        foreach (var other in _workers) if (other != w && other.Task == kind && other.TaskId == id && other.Good == good) wanted -= other.Count;
        return (int)Math.Clamp(wanted, 0, int.MaxValue);
    }

    private Machine? MachineAt(HaulPlace place) => place.EntityId != 0 && _world.Entities.Get(place.EntityId) is { } e ? _sim.Machines.Of(e) : null;

    private int RoomAt(HaulPlace place, int good) =>
        place.EntityId == 0 ? int.MaxValue : MachineAt(place) is { } m ? _sim.Machines.RoomFor(m.Entity!, _world.EntityDefs.All[good]) : 0;

    /// <summary>What a haul that keeps a level counts: what a box holds, a machine has as ingredients, lies in a cell or on its belt.</summary>
    private int StockAt(HaulPlace place, int good)
    {
        if (place.EntityId != 0) return MachineAt(place) is not { } m ? 0 : m.Def?.Slots > 0 ? m.Out.Of(good) : m.In.Of(good);
        var cell = place.Cell!.Value;
        var def = _world.EntityDefs.All[good];
        if (_sim.BeltsIfAny is { } belts && belts.Has(cell)) return belts.On(cell).Count(g => g == def);
        int sum = 0;
        foreach (var e in _world.Entities.At(cell)) if (e.Def == def && _world.Entities.IsPlainGoods(e)) sum += _world.Entities.CountOf(e);
        return sum;
    }

    /// <summary>What can be fetched from a place: what a machine has made, a box holds, or what is there.</summary>
    private int ReadyAt(HaulPlace place, int good) => place.EntityId != 0 ? MachineAt(place)?.Out.Of(good) ?? 0 : StockAt(place, good);

    private bool Fetch(Agent agent, CrewWorker w, Look look, Haul? haul, BuildSite? site, int good, HaulPlace from)
    {
        int wanted = Wanted(w, haul, site, good);
        if (wanted == 0) return false;
        var def = _world.EntityDefs.All[good];
        int count = Math.Min(wanted, _sim.MostToCarry(agent, def, out _));
        if (count == 0)
        {
            look.TooHeavy = true;
            return false;
        }
        if (from.IsAnywhere && look.NoneOf.Contains(good)) return false;
        var ways = _world.Climbs == null && agent.Crawl == null && !LoadWays.Pays(_sim, agent) ? null : look.Ways ??= new LoadWays(_sim, agent);
        int most = 0, before = ways?.GaveUp ?? 0;
        bool noWay = false;
        if (ways != null && ways.Matters(def, count))
        {
            if (ways.GaveUp >= MostGivenUp)
            {
                look.LeftOut = true;
                return false;
            }
            // With that in its hands it does not get everywhere it gets to without: the nearest place from which it does.
            var goals = ways.Places(site != null ? SpotsAt(site) : SpotsAt(haul!.To, JobNames.Load));
            if (!from.IsAnywhere) most = Takes(from);
            else
                foreach (var place in Near(agent, look, good))
                {
                    int gaveUp = ways.GaveUp;
                    var chosen = place;
                    if ((most = Takes(place)) <= 0)
                    {
                        if (ways.GaveUp == gaveUp) continue;
                        // Too far to be found. Of the others the one nearest to where it is to go has the best chance; if there is no way from there either, that is that.
                        var others = Near(agent, look, good).Where(p => p != place && Left(p) > 0).ToList();
                        if (others.Count == 0) break;
                        chosen = others.MinBy(p => goals.Min(g => Nav.Heuristic(p.Cell ?? _world.Entities.Get(p.EntityId)!.Cell, g)));
                        most = Takes(chosen);
                    }
                    if (most > 0) from = chosen;
                    break;
                }

            int Takes(HaulPlace place)
            {
                int left = Math.Min(count, Left(place));
                if (left <= 0) return 0;
                if (!look.Beside.TryGetValue(place, out var spots)) look.Beside[place] = spots = ways.Places(SpotsAt(place, JobNames.Unload));
                left = ways.Most(def, left, spots, goals);
                noWay |= left == 0;
                return left;
            }
        }
        else if (!from.IsAnywhere) most = Math.Min(count, Left(from));
        else
        {
            long nearest = long.MaxValue;
            var targets = Targets(look);
            foreach (var (place, far) in Places(agent, look, good))
                if (far < nearest && !targets.Contains((good, place)) && Left(place) is > 0 and var left) (nearest, from, most) = (far, place, Math.Min(count, left));
        }
        if (most <= 0)
        {
            if (noWay) look.NoWay.Add((haul != null ? CrewTask.Haul : CrewTask.Supply, haul?.Id ?? site!.Id, ways!.GaveUp > before));
            else if (from.IsAnywhere) look.NoneOf.Add(good);
            return false;
        }
        (w.Task, w.TaskId, w.Good, w.Count, w.Source) = (haul != null ? CrewTask.Haul : CrewTask.Supply, haul?.Id ?? site!.Id, good, most, from);
        return true;

        int Left(HaulPlace place)
        {
            // (What is left alone for longer is so only for those that may come from anywhere.)
            bool named = haul?.From.IsAnywhere == false;
            if (w.Avoid.Exists(a => a.Kind == CrewTask.None && a.Source == place && (!named || a.Steps <= AvoidFor))) return 0;
            int left = ReadyAt(place, good);
            if (left > 0)
                foreach (var o in _workers) if (o != w && o.Task != CrewTask.None && !o.Delivers && o.Good == good && o.Source == place) left -= o.Count;
            return left;
        }
    }

    private HashSet<(int Good, HaulPlace To)> Targets(Look look) => look.Targets ??= _hauls.Select(h => (h.GoodId, h.To)).ToHashSet();

    /// <summary>Where there is some of a kind of goods, and how far from an agent that is.</summary>
    private IEnumerable<(HaulPlace Place, long Far)> Places(Agent agent, Look look, int good)
    {
        foreach (var m in Holding(look, good))
            if (m.Entity is { Placement: EntityPlacement.Cells } e && m.Out.Of(good) > 0) yield return (e, Far(e.Cell));
        foreach (var e in Lying(look, good)) yield return (e.Cell, Far(e.Cell));

        // Farther up or down is a longer way.
        long Far(Int3 cell) => Math.Abs(cell.X - agent.Cell.X) + Math.Abs(cell.Z - agent.Cell.Z) + 4L * Math.Abs(cell.Y - agent.Cell.Y);
    }

    /// <summary>The same places, the nearest first, without those hauls bring it to.</summary>
    private List<HaulPlace> Near(Agent agent, Look look, int good)
    {
        if (look.Near.TryGetValue(good, out var near)) return near;
        var targets = Targets(look);
        return look.Near[good] = Places(agent, look, good).Where(p => !targets.Contains((good, p.Place))).OrderBy(p => p.Far).Select(p => p.Place).Distinct().ToList();
    }

    /// <summary>Where one stands to take something from a place or bring it there.</summary>
    private List<Int3> SpotsAt(HaulPlace place, string job)
    {
        if (place.Cell is { } cell) return _sim.SpotsBeside(cell);
        return _world.Entities.Get(place.EntityId) is { } e ? _sim.InteractionSpots(e, job) : new();
    }

    private List<Int3> SpotsAt(BuildSite site)
    {
        var spots = new List<Int3>();
        _sim.Building.SpotsAt(site, spots);
        return spots;
    }

    private List<Machine> Holding(Look look, int good)
    {
        if (look.Holding.TryGetValue(good, out var list)) return list;
        look.Holding[good] = list = new();
        if (_sim.MachinesIfAny is { } machines)
            foreach (var m in machines.All) if (m.Out.Of(good) > 0) list.Add(m);
        return list;
    }

    private IEnumerable<Entity> Lying(Look look, int good)
    {
        if (look.Lying is not { } lying)
        {
            look.Lying = lying = new();
            foreach (var e in _world.Entities.All)
                if (e.Def.Carriable && e.Placement == EntityPlacement.Cells)
                {
                    int g = _world.EntityDefs.IndexOf(e.Def.Name);
                    if (!lying.TryGetValue(g, out var list)) lying[g] = list = new();
                    list.Add(e);
                }
        }
        if (!lying.TryGetValue(good, out var all)) yield break;
        foreach (var e in all) if (e.Alive && e.Placement == EntityPlacement.Cells && _world.Entities.IsPlainGoods(e)) yield return e;
    }

    // ---- going ----

    /// <summary>Gives the order for what was chosen.</summary>
    internal OrderResult Go(Agent agent, CrewWorker w)
    {
        if (w.Task == CrewTask.None) return Reason.NothingToDo;
        int loads = _world.LoadCount;
        w.Ordered = true;
        _sim.NeverEnoughPoints = false;
        var answer = Order(agent, w);
        if (answer || _world.LoadCount != loads) return answer;
        w.Ordered = false;
        // Not enough points left is no reason to do something else next turn, unless there will never be enough.
        if ((answer.Why != Reason.NotEnoughPoints || _sim.NeverEnoughPoints) && answer.Why != Reason.NotYourTurn) Shun(w);
        return answer;
    }

    private OrderResult Order(Agent agent, CrewWorker w)
    {
        var haul = w.Task == CrewTask.Haul ? HaulById(w.TaskId) : null;
        var site = w.Task != CrewTask.Haul ? _sim.BuildingIfAny?.SiteById(w.TaskId) : null;
        if (haul == null && site == null) return Reason.TargetGone;
        if (w.Task == CrewTask.Build) return _sim.OrderBuild(agent, site!);
        if (w.Delivers)
        {
            if (HeldStack(agent, w.Good) is not { } stack) return Reason.MissingItem;
            if (site != null) return _sim.OrderSupply(agent, site, stack);
            if (haul!.To.EntityId != 0) return _world.Entities.Get(haul.To.EntityId) is { } to ? _sim.OrderWork(agent, JobNames.Load, to, stack) : Reason.TargetGone;
            var cell = haul.To.Cell!.Value;
            return _sim.OrderWork(agent, _sim.BeltsIfAny?.Has(cell) == true ? JobNames.PutOn : JobNames.PutDown, cell, stack);
        }
        string what = new GoodsAmount(_world.EntityDefs.All[w.Good].Name, w.Count).ToString();
        if (w.Source.EntityId != 0) return _world.Entities.Get(w.Source.EntityId) is { } source ? _sim.OrderWork(agent, JobNames.Unload, source, data: what) : Reason.TargetGone;
        var place = w.Source.Cell!.Value;
        return _sim.OrderWork(agent, _sim.BeltsIfAny?.Has(place) == true ? JobNames.TakeOff : JobNames.PickUp, place, data: what);
    }

    /// <summary>An agent has taken goods in hand by one of the jobs.</summary>
    internal void Fetched(Agent agent, EntityDef good)
    {
        if (WorkerOf(agent) is not { } w) return;
        int g = _world.EntityDefs.IndexOf(good.Name);
        if (!w.Ordered || w.Delivers || w.Good != g) return; // for itself, or for somebody else's order
        (w.InHand, w.Delivers, w.Ordered) = (g, true, false);
    }

    /// <summary>An order has ended before its time. If somebody or something came between, the task is as good as before.</summary>
    internal void Interrupted(Agent agent, Reason why)
    {
        if (WorkerOf(agent) is { Ordered: true } w && (why == Reason.Replaced || why == Reason.Cancelled || why == Reason.TurnOver || why == Reason.NotEnoughPoints
            || why == Reason.AgentAway || why == Reason.CannotWork || why == Reason.Falling)) w.Ordered = false;
    }

    /// <summary>
    /// An agent brings goods somewhere by one of the jobs. The change that moves them is made here and counted for the task the agent is
    /// at before anybody is told of it: whoever saves then has both in the file, and whoever fails then does not undo the count.
    /// </summary>
    /// <param name="move">Moves the goods and says how many.</param>
    internal static void Deliver(Simulation sim, Agent agent, HaulPlace to, EntityDef good, Func<int> move)
    {
        Haul? done = null;
        sim.World.ChangeAndTell(() =>
        {
            int count = move();
            done = sim.CrewIfAny?.Delivered(agent, to, good, count);
        }, () =>
        {
            if (done != null) sim.CrewIfAny!.HaulEnded?.Invoke(done, true);
        });
    }

    /// <summary>Returns the haul if this was the last of it.</summary>
    internal Haul? Delivered(Agent agent, HaulPlace to, EntityDef good, int count)
    {
        if (WorkerOf(agent) is not { Delivers: true } w || w.Good != _world.EntityDefs.IndexOf(good.Name)) return null;
        w.Count = Math.Max(0, w.Count - count);
        if (w.Task == CrewTask.Haul && HaulById(w.TaskId) is { } haul && haul.To == to)
        {
            haul.Brought += count;
            if (!haul.Keeps && haul.Brought >= haul.Count)
            {
                Remove(haul);
                return haul;
            }
        }
        if (count > 0) w.Ordered = false;
        return null;
    }

    internal void Built(Agent agent)
    {
        if (WorkerOf(agent) is { Task: CrewTask.Build } w) w.Ordered = false;
    }
}
