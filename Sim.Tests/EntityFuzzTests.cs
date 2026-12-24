using Sim;
using Xunit.Abstractions;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Randomized play: orders, doors, locks, items, both time modes, checked for invariants and exact saves.</summary>
public class EntityFuzzTests(ITestOutputHelper output)
{
    private const int Ops = 120;
    private static readonly string[] CellTypes = { "chest", "key", "coin", "bag", "machine", "altar", "stove", "anvil" };
    private static readonly string[] AllVerbs = { "open", "close", "lock", "unlock", "take", "put", "toggle", "pray", "use" };

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    private static Simulation Build(int seed)
    {
        var rng = new Random(seed);
        var w = Floor();
        ushort brick = w.Materials.Id("brick"), snow = w.Materials.Id("snow");
        // Two crossing walls with several gaps, some two cells wide so that diagonal steps occur.
        for (int i = 0; i < Size; i++)
        for (int y = 1; y <= 3; y++)
        {
            if (i % 6 is not (2 or 3) || y == 3) { w.SetFace(new(12, y, i), Axis.X, brick); w.SetFace(new(i, y, 12), Axis.Z, brick); }
        }
        for (int i = 0; i < 40; i++) w.SetFill(new(rng.Next(Size), 1, rng.Next(Size)), snow, (byte)rng.Next(20, 255));
        var sim = NewSim(w);
        sim.Snowfall = 1;
        for (int i = 0; i < 4; i++) sim.Spawn($"a{i}", new(3 + 6 * (i % 2) + i, 1, 5 + 4 * i)).Initiative = rng.Next(3);
        for (int g = 2; g < Size; g += 6)
        for (int d = 0; d < 2; d++)
        {
            if (rng.Next(3) > 0) Lockable(w.Entities.SpawnOnFace(rng.Next(6) == 0 ? "window" : "door", new(12, 1, g + d), Axis.X), rng);
            if (rng.Next(3) > 0) Lockable(w.Entities.SpawnOnFace("door", new(g + d, 1, 12), Axis.Z), rng);
        }
        for (int i = 0; i < 14; i++) Lockable(w.Entities.Spawn(CellTypes[rng.Next(CellTypes.Length)], new(rng.Next(Size), 1, rng.Next(Size)), rng.Next(4)), rng);
        return sim;
    }

    private static void Lockable(Entity? e, Random rng)
    {
        if (e == null) return;
        if (rng.Next(2) == 0) e.Set(StateKeys.Key, rng.Next(2) == 0 ? "red" : "blue");
        if (e.Def.Openable && rng.Next(3) == 0) e.Set(StateKeys.Locked, true);
    }

    /// <summary>One random action, a function of the seed, the index and the state only.</summary>
    private static void Act(Simulation sim, int seed, int op, bool removeEntities)
    {
        var rng = new Random(seed * 7919 + op);
        var store = sim.Entities;
        var all = store.All.ToList();
        var agent = sim.ActiveAgent is { } active && rng.Next(5) > 0 ? active : sim.Agents[rng.Next(sim.Agents.Count)];
        Entity Any() => all[rng.Next(all.Count)];
        Int3 Cell() => new(rng.Next(Size), 1, rng.Next(Size));
        Entity? Held() => store.HeldBy(agent) is { Count: > 0 } h ? h[rng.Next(h.Count)] : null;
        switch (rng.Next(removeEntities ? 18 : 17))
        {
            case 0 or 1 or 2: sim.OrderMove(agent, Cell()); break;
            case 3 or 4 or 5:
            {
                var e = Any();
                string verb = e.Def.Verbs.Count > 0 ? e.Def.Verbs[rng.Next(e.Def.Verbs.Count)].Name : AllVerbs[rng.Next(AllVerbs.Length)];
                sim.OrderInteract(agent, e, verb, rng.Next(2) == 0 ? Held() : null);
                break;
            }
            case 6: { var e = Any(); sim.Interact(agent, e, AllVerbs[rng.Next(AllVerbs.Length)], Held()); break; }
            case 7 or 8:
                for (int i = 0; i < 60; i++)
                    if (sim.OrderShovel(agent, Cell())) break;
                break;
            case 9: if (Held() is { } h1) sim.Drop(agent, h1); break;
            case 10: if (Held() is { } h2) sim.Give(agent, sim.Agents[rng.Next(sim.Agents.Count)], h2); break;
            case 11: { var e = Any(); if (e.Def.Openable) e.Set(rng.Next(2) == 0 ? StateKeys.Open : StateKeys.Locked, rng.Next(2) == 0); break; }
            case 12: { var e = Any(); if (e.Def.IsContainer) store.PutInto(e, Any()); else store.GiveTo(agent, e); break; }
            case 13:
            {
                var e = Any();
                var c = Cell();
                if (e.Def.BlocksMovement && !e.Def.FaceMounted && sim.Agents.Any(a => Math.Abs(a.Cell.X - c.X) < 4 && Math.Abs(a.Cell.Z - c.Z) < 4)) break;
                if (e.Def.FaceMounted) store.PlaceOnFace(e, c, rng.Next(2) == 0 ? Axis.X : Axis.Z);
                else store.PlaceInCells(e, c, rng.Next(4));
                break;
            }
            case 14:
                if (sim.Mode == TimeMode.TurnBased) { if (rng.Next(3) == 0) sim.LeaveTurnMode(); else sim.EndTurn(); }
                else if (rng.Next(3) == 0) sim.EnterTurnMode();
                break;
            case 15: if (rng.Next(3) == 0) sim.Stop(agent); else store.Unplace(Any()); break;
            case 16: if (rng.Next(2) == 0) store.Spawn(CellTypes[1 + rng.Next(3)], Cell()); else store.SpawnOnFace("door", Cell(), Axis.X); break;
            case 17:
            {
                // Now and then the very thing somebody is on the way to, or means to use there.
                var busy = sim.Agents.Select(a => a.Work).FirstOrDefault(j => j?.Name == JobNames.Interact);
                store.Remove(busy != null && rng.Next(2) == 0 ? (busy.With is { Alive: true } with ? with : busy.Target.Entity!) : Any());
                break;
            }
        }
    }

    private static int Ticks(int seed, int op) => new Random(seed * 104729 + op).Next(0, 60);

    private static void Check(Simulation sim, List<string> problems, string at)
    {
        var w = sim.World;
        var store = w.Entities;
        int blocking = 0;
        void Say(string s) { if (problems.Count < 20) problems.Add($"{at}: {s}"); }
        foreach (var e in store.All)
        {
            if (!e.Alive || store.Get(e.Id) != e) Say($"{e} dead in list");
            switch (e.Placement)
            {
                case EntityPlacement.Cells:
                    foreach (var c in store.CellsOf(e)) if (!store.At(c).Contains(e)) Say($"{e} not indexed at {c}");
                    break;
                case EntityPlacement.Face:
                    foreach (var f in store.FacesOf(e)) if (!store.OnFace(f.Cell, f.Axis).Contains(e)) Say($"{e} not indexed on {f}");
                    break;
                case EntityPlacement.Held:
                    if (!store.HeldBy(e.HolderId).Contains(e)) Say($"{e} not held");
                    break;
                case EntityPlacement.Contained:
                    if (store.Get(e.HolderId) is not { } box || !store.ContentsOf(box).Contains(e)) Say($"{e} dangles in {e.HolderId}");
                    break;
            }
            if (e.Placement is EntityPlacement.Cells or EntityPlacement.Face && e.Def.CanBlock) blocking++;
            int steps = 0;
            for (var c = store.ContainerOf(e); c != null; c = store.ContainerOf(c)) if (++steps > 100) { Say($"{e} in a cycle"); break; }
            if (e.Def.IsContainer)
            {
                if (store.ContentsOf(e).Count > e.Def.Slots) Say($"{e} has too many things");
                if (store.ContentsOf(e).Sum(i => i.Def.Weight) > e.Def.Capacity + 1e-6) Say($"{e} too heavy inside");
            }
        }
        for (int x = 0; x < Size; x++) for (int z = 0; z < Size; z++)
        {
            var c = new Int3(x, 1, z);
            foreach (var e in store.At(c)) if (e.Placement != EntityPlacement.Cells || !store.CellsOf(e).Contains(c)) Say($"stale {e} at {c}");
            foreach (var axis in new[] { Axis.X, Axis.Z })
                foreach (var e in store.OnFace(c, axis)) if (e.Placement != EntityPlacement.Face || !store.FacesOf(e).Contains(new FaceRef(c, axis))) Say($"stale {e} on {c}");
        }
        if ((w.Blockers != null) != (blocking > 0)) Say($"blockers {w.Blockers != null} with {blocking} blocking entities");
        foreach (var a in sim.Agents)
        {
            if (store.HeldBy(a).Count > a.CarrySlots) Say($"{a.Name} holds too much");
            if (a.ActionPoints < 0) Say($"{a.Name} has {a.ActionPoints} points");
        }
    }

    /// <summary>Steps, watching that nobody changes cell through a face that is shut.</summary>
    private static void Step(Simulation sim, List<string>? problems, string at)
    {
        var before = problems == null ? null : sim.Agents.Select(a => a.Cell).ToArray();
        bool closing = false;
        void Watch(Entity e, string key) => closing |= key == StateKeys.Open && !e.IsOpen;
        if (problems != null) sim.Entities.StateChanged += Watch;
        sim.Step();
        if (problems == null) return;
        sim.Entities.StateChanged -= Watch;
        if (closing) return;
        for (int i = 0; i < before!.Length; i++)
        {
            Int3 a = before[i], b = sim.Agents[i].Cell;
            if (Math.Abs(a.X - b.X) + Math.Abs(a.Z - b.Z) != 1) continue;
            if (sim.Entities.FaceBlocksMovement(FaceRef.Between(a, new(b.X, a.Y, b.Z)))) problems.Add($"{at}: {sim.Agents[i].Name} went through a shut face {a} -> {b}");
        }
    }

    private static void Run(Simulation sim, int seed, int from, int to, bool remove, List<string>? problems)
    {
        for (int op = from; op < to; op++)
        {
            Act(sim, seed, op, remove);
            for (int t = Ticks(seed, op); t > 0; t--) Step(sim, problems, $"seed {seed} op {op}");
            if (problems != null) Check(sim, problems, $"seed {seed} op {op}");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RandomPlay(bool remove)
    {
        const int Seeds = 24, First = 1000;
        var failures = new System.Collections.Concurrent.ConcurrentBag<(string Kind, string Text)>();
        var done = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        int opened = 0, turnSaves = 0, workSaves = 0;
        Parallel.For(First, First + Seeds, seed =>
        {
            try
            {
                var problems = new List<string>();
                var straight = Build(seed);
                straight.Interacted += (_, _, verb) => done.AddOrUpdate(verb, 1, (_, n) => n + 1);
                straight.Scooped += (_, _) => done.AddOrUpdate("scoop", 1, (_, n) => n + 1);
                straight.TurnStarted += _ => done.AddOrUpdate("turn", 1, (_, n) => n + 1);
                straight.Entities.StateChanged += (e, key) => { if (key == StateKeys.Open && e.IsOpen && e.Def.Name == "door") done.AddOrUpdate("door opened", 1, (_, n) => n + 1); };
                Run(straight, seed, 0, Ops, remove, problems);
                foreach (string p in problems) failures.Add(("invariant", p));
                byte[] end = Saved(straight.World);
                Interlocked.Add(ref opened, straight.Entities.All.Count(e => e.IsOpen));

                var again = Build(seed);
                Run(again, seed, 0, Ops, remove, null);
                if (!end.AsSpan().SequenceEqual(Saved(again.World))) failures.Add(("determinism", $"seed {seed}"));

                // Saved at three places, each loaded into a fresh world and into one in the middle of something else.
                for (int k = 0; k < 3; k++)
                {
                    int cut = new Random(seed * 31 + k).Next(5, Ops - 5);
                    var first = Build(seed);
                    Run(first, seed, 0, cut, remove, null);
                    int extra = new Random(seed * 37 + k).Next(0, 25);
                    Act(first, seed, cut, remove);
                    for (int t = 0; t < Math.Min(extra, Ticks(seed, cut)); t++) first.Step();
                    if (first.Mode == TimeMode.TurnBased) Interlocked.Increment(ref turnSaves);
                    if (first.Agents.Any(a => a.Work != null)) Interlocked.Increment(ref workSaves);
                    byte[] save = Saved(first.World);
                    bool stale = first.Agents.Any(a => a.Work is { Name: JobNames.Interact } i && (!i.Target.Entity!.Alive || i.With is { Alive: false }));

                    foreach (bool dirty in new[] { false, true })
                    {
                        Simulation resumed;
                        if (dirty)
                        {
                            resumed = Build(seed + 1);
                            Run(resumed, seed + 1, 0, 40, remove, null);
                        }
                        else resumed = NewSim(new World(MaterialTable.CreateDefault(), Defs()));
                        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
                        resumed.Snowfall = 1;
                        string where = $"seed {seed} cut {cut} dirty {dirty} order refers to something gone: {stale}";
                        if (!save.AsSpan().SequenceEqual(Saved(resumed.World))) failures.Add(("resave", where));
                        for (int t = Math.Min(extra, Ticks(seed, cut)); t < Ticks(seed, cut); t++) resumed.Step();
                        Run(resumed, seed, cut + 1, Ops, remove, null);
                        if (!end.AsSpan().SequenceEqual(Saved(resumed.World))) failures.Add((stale ? "continuation, stale order" : "continuation", where));
                    }
                }
            }
            catch (Exception ex)
            {
                failures.Add(("exception", $"seed {seed}: {ex}"));
            }
        });
        output.WriteLine($"{Seeds} seeds x {Ops} operations; {opened} things open at the end; saves in turn mode {turnSaves}, with work under way {workSaves}");
        output.WriteLine("carried out: " + string.Join(", ", done.OrderBy(d => d.Key).Select(d => $"{d.Key} {d.Value}")));
        foreach (var group in failures.GroupBy(f => f.Kind))
        {
            output.WriteLine($"{group.Key}: {group.Count()}");
            foreach (var (_, text) in group.OrderBy(f => f.Text).Take(6)) output.WriteLine("  " + text);
        }
        Assert.Empty(failures);
    }
}
