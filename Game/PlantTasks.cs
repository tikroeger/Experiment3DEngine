using System;
using System.Collections.Generic;
using System.Linq;
using Sim;

/// <summary>
/// What a yard proposes to somebody who sees it for the first time: a few things worth trying in the finished plant, or the way to a first small plant in the empty
/// one. Each knows by itself when it has been done, however it was done, and can do itself (<see cref="Task.Do"/>). Nothing of it is in the simulation or in a save.
/// </summary>
public sealed class PlantTasks
{
    /// <param name="Title">A few words, for the list.</param>
    /// <param name="How">What to click on, and what will come of it.</param>
    /// <param name="Where">The place it is about, if it is there.</param>
    /// <param name="Done">Whether it is so at the moment; once is enough.</param>
    /// <param name="Do">Does it for the player.</param>
    public sealed record Task(string Title, string How, Func<Int3?> Where, Func<bool> Done, Action Do);

    private readonly PlantSite _site;
    private const string Tried = "tried";
    private readonly bool[] _done;

    public string Heading { get; }
    /// <summary>What one is looking at, in a sentence.</summary>
    public string About { get; }
    public IReadOnlyList<Task> All { get; }
    public bool IsDone(int i) => _done[i];
    /// <summary>The first that has not been done; -1 after the last.</summary>
    public int Next => Array.IndexOf(_done, false);
    /// <summary>A boiler has gone up in this yard.</summary>
    public bool IsRuin { get; private set; }

    private Simulation Sim => _site.Sim;

    public PlantTasks(PlantSite site)
    {
        _site = site;
        // The finished plant is known by what is written on the depot, so it is recognised after a load too; in older files by a name that only its list of steps gives.
        bool finished = Find("depot") is { } yard && yard.Get(PlantSite.Given).AsText.Length > 0 || Find("drain") != null;
        Heading = finished ? "Worth trying" : "A first small plant";
        About = finished ? "A small power plant at work: coal makes steam, steam turns the engine, the engine a generator, and that drives a lathe."
            : "Build a small power plant: water and fire make steam, steam makes power, power drives a lathe.";
        All = finished ? Trials() : FirstPlant();
        _done = new bool[All.Count];
        // What was ticked is written on a box, and so it is in the save.
        int tried = Find("depot") is { } box && box.Get(Tried) is { Kind: EntityValueKind.Number } mark ? (int)mark.AsNumber : 0;
        for (int i = 0; i < _done.Length; i++) _done[i] = (tried >> i & 1) != 0;
        IsRuin = Of("boiler").Any(m => m.Broken);
        Sim.Networks.Alarm += a => IsRuin |= a.What == NetworkAlarmKind.Burst && Sim.Networks.Catalog.Kinds[a.Kind].Name == "boiler";
    }

    /// <summary>Looks what has been done since; true if there is something new.</summary>
    public bool Look()
    {
        bool news = false;
        for (int i = 0; i < _done.Length; i++)
            if (!_done[i] && All[i].Done()) news = _done[i] = true;
        if (news) Find("depot")?.Set(Tried, Enumerable.Range(0, _done.Length).Sum(i => _done[i] ? 1 << i : 0));
        return news;
    }

    private Entity? Find(string name) => Sim.Entities.All.FirstOrDefault(e => e.Get(InstrumentKeys.Name).AsText == name);
    /// <summary>The thing of that name, or if the player has built one anew, which has no name, any of its type.</summary>
    private Entity? Find(string name, string type) => Of(type).FirstOrDefault(m => m.Entity!.Get(InstrumentKeys.Name).AsText == name)?.Entity ?? Of(type).FirstOrDefault()?.Entity;
    private Entity? Main => Find("main", "steam_valve");
    private Entity? Fire => Find("fire", "firebox");
    private IEnumerable<Machine> Of(string type) => Sim.Machines.All.Where(m => m.Entity is { Placement: EntityPlacement.Cells } e && e.Def.Name == type);
    private Int3? PlaceOf(string type) => Of(type).FirstOrDefault()?.Entity?.Cell;
    private int LevelIn(Entity boiler) => Sim.Networks.StateAt(boiler.Cell, Sim.Networks.Catalog.KindId("boiler")).Level;

    // ---- the finished plant ----

    private static readonly Int3 SecondLathe = new(19, 1, 16), WhistleAt = new(10, 3, 18);

    private Task[] Trials() => new Task[]
    {
        new("Shut the main valve", "Right click on it: Shut it at once. After some twenty seconds the lathe has no power. Then open it again.",
            () => Main?.Cell ?? Planned("main").Corners[0], () => Main is { } e && Sim.Machines.Of(e)?.Node is { Opening: 0 } && !Of("engine").Any(m => m.Runs),
            () =>
            {
                if (Main == null) _site.Do(Planned("main"));
                Set(Main, 0);
            }),
        new("Sound a whistle", "Put a whistle (under Fire) on top of the boiler. Right click on it: Open it at once. Shut it again, for it costs steam.",
            () => WhistleAt, () => Of("whistle").Any(m => m.Node != null && m.Node.Flow(0) != 0),
            () =>
            {
                Set(Main, PlantSite.Open);
                if (!Of("whistle").Any()) Build("whistle", WhistleAt);
                foreach (var m in Of("whistle")) m.Node!.Opening = PlantSite.Open;
            }),
        new("Build a second lathe", "Put it (under Goods) beside the first one, where it gets its power. Then right click on the box \"depot\": have iron brought to it.",
            () => SecondLathe, () => Of("lathe").Count(m => m.RunsDone > 0) > 1,
            () =>
            {
                Quiet();
                if (Of("lathe").Count() < 2) Build("lathe", SecondLathe);
                foreach (var m in Of("lathe").ToList())
                {
                    if (!Sim.Crew.Hauls.Any(h => h.To.EntityId == m.Id)) Haul("iron", 4, Find("depot"), m.Entity);
                    if (!Sim.Crew.Hauls.Any(h => h.From.EntityId == m.Id)) Haul("part", 0, m.Entity, Find("store"));
                }
            }),
        new("Let the fire roar", "Right click on the firebox: Open it at once. The pressure climbs until the safety valve on the boiler blows.",
            () => Fire?.Cell, () => Sim.Networks.Nodes.Any(n => n.Blowing),
            () => { Quiet(); LetGo(Fire); Set(Fire, PlantSite.Open); }),
        new("Now without the safety valve", "Open the fire, shut the main valve, take down the safety valve (K). The boiler creaks, and then it goes up. F7 begins anew.",
            () => PlaceOf("safety_valve") ?? PlaceOf("boiler"), () => IsRuin,
            () =>
            {
                foreach (var m in Of("safety_valve").Concat(Of("whistle")).ToList())
                    if (Sim.Building.ThingOf(m.Entity!) is { } thing) Sim.Building.TakeDown(new[] { thing });
                LetGo(Fire);
                Set(Fire, PlantSite.Open);
                Set(Main, 0);
            }),
    };

    // ---- the empty yard ----

    private static PlantSite.Step One(string def, int x, int y, int z, int turn = 0, string? name = null) => new(def, new Int3[] { new(x, y, z) }, turn, name);
    private static PlantSite.Step Lay(string def, params Int3[] corners) => new(def, corners);

    /// <summary>
    /// The smallest plant that runs by itself, a group of steps for each task. The engine puffs its steam into the open, so it needs no condenser.
    /// Where a player has a firebox already it is laid out around that one, see <see cref="Arrange"/>.
    /// </summary>
    public static readonly PlantSite.Step[][] First =
    {
        new[] { One("firebox", 12, 1, 20, name: "fire"), One("boiler", 12, 2, 20), One("safety_valve", 12, 3, 21) },
        new[] { One("well", 12, 1, 25), One("hand_pump", 12, 2, 22, 3), Lay("water_pipe", new(12, 1, 24), new(12, 1, 23), new(12, 2, 23)) },
        Array.Empty<PlantSite.Step>(),
        new[] { One("steam_valve", 14, 2, 20, name: "main"), Lay("steam_pipe", new(15, 2, 20), new(15, 1, 20)), One("open_engine", 16, 1, 20, name: "engine"), One("generator", 18, 1, 20, name: "generator") },
        new[] { Lay("wire", new Int3(19, 1, 20)), One("lathe", 20, 1, 20, name: "lathe") },
        new[] { One("pressure_gauge", 12, 2, 19, 2, "boiler"), One("regulator", 11, 1, 19) },
    };

    private Task[] FirstPlant() => new Task[]
    {
        new("A firebox, a boiler, a safety valve", "All are under Fire. The firebox goes on the ground near the pond, the boiler on top of it, the valve on top of the boiler.",
            () => PlaceOf("firebox") ?? First[0][0].Corners[0],
            () => Of("boiler").Any(b => Of("firebox").Any(f => f.Entity!.Cell == b.Entity!.Cell + Int3.Down)) && Of("safety_valve").Any(), () => Do(0)),
        new("Water", "Put a well on the pond and a hand pump against the boiler, its way out to the boiler (R turns it). Lay water pipe from the well to the pump.",
            () => PlaceOf("well") ?? First[1][0].Corners[0], () => Of("boiler").Any(b => LevelIn(b.Entity!) >= 150), () => Do(1)),
        new("Coal", "Right click on the box \"coal\": Have coal brought from here to ... Then click on the firebox. It lights by itself.",
            () => Find("coal")?.Cell, () => Of("firebox").Any(m => m.Runs), () => Haul("coal", 0, Find("coal"), Hearth)),
        new("An engine and a dynamo", "A steam valve against the boiler, steam pipe down to the ground, an open engine, a generator at its shaft. Right click on the valve: Open it at once.",
            () => PlaceOf("open_engine") ?? PlaceOf("boiler") ?? First[3][2].Corners[0], () => Of("generator").Any(m => m.Runs),
            () => Set(Sim.Entities.At(Do(3)[0].Cell).FirstOrDefault(e => e.Def.Name == "steam_valve"), PlantSite.Open)),
        new("Something to drive", "A wire from the generator, and a lathe on it. Right click on the box \"depot\": iron to the lathe. Right click on the lathe: parts to the box \"store\".",
            () => PlaceOf("lathe") ?? PlaceOf("generator") ?? First[4][1].Corners[0], () => Of("lathe").Any(m => m.RunsDone > 0),
            () =>
            {
                Do(4);
                Haul("iron", 4, Find("depot"), Find("lathe", "lathe"));
                Haul("part", 0, Find("lathe", "lathe"), Find("store"));
            }),
        new("Keep it from going up", "A pressure gauge against the boiler, a regulator beside it. At 3 bar click the regulator, then the gauge, then the firebox: it holds what it has.",
            () => PlaceOf("pressure_gauge") ?? PlaceOf("boiler") ?? First[5][0].Corners[0], () => Of(PlantMachines.Regulator).Any(m => m.Control != null),
            () =>
            {
                Do(5);
                if (Of(PlantMachines.Regulator).FirstOrDefault()?.Entity is not { } regulator || Hearth is not { } fire || AtBoiler(fire.Cell + Int3.Up, PlantMachines.PressureGauge) is not { } gauge) return;
                Sim.Machines.Point(regulator, gauge);
                Sim.Machines.Point(regulator, fire);
                Sim.Machines.Regulate(regulator, 330, 60); // below what the hand pump can still push against
            }),
    };

    // ---- doing it ----

    /// <summary>Builds what is missing of a group, all of it or nothing. Returns the whole group as it stands then.</summary>
    private IReadOnlyList<BuildItem> Do(int group)
    {
        var plan = Arrange(group);
        if (plan.Blocked is { } not) throw new PlantSite.CannotBuild(not);
        if (plan.NoWater) throw new PlantSite.CannotBuild("There is no way for a water pipe from the pond to the pump at the boiler. Clear the ground between them (K)");
        if (plan.Missing.Count > 0 && Sim.Building.Build(new BuildOrder(plan.Missing)) is { Ok: false } check) throw new PlantSite.CannotBuild(check);
        foreach (var (e, item) in plan.Turned) Sim.Building.Move(e, item.Cell, item.Rotation);
        return plan.All;
    }

    // ---- around what the player has built ----

    /// <summary>A group as it can be built in the yard there is.</summary>
    private sealed class Plan
    {
        public IReadOnlyList<BuildItem> All = Array.Empty<BuildItem>();
        /// <summary>What of it is not there yet, and what is there but turned another way.</summary>
        public readonly List<BuildItem> Missing = new();
        public readonly List<(Entity Thing, BuildItem As)> Turned = new();
        /// <summary>What is in the way, if something is, or that no pipe gets to the pond.</summary>
        public BuildCheck? Blocked;
        public bool NoWater;
        public bool Fits => Blocked == null && !NoWater;
        public int Faults => (Blocked?.Why.Count(w => !w.IsNone) ?? 0) + (NoWater ? 1 : 0);
        /// <summary>How much of the whole plant stands in these places already, and whether there is room for the rest.</summary>
        public int There;
        public bool Goes;
    }

    private const int Water = 1, Drive = 4;
    private static readonly Int3 Hearth0 = First[0][0].Corners[0], Dynamo0 = First[3][3].Corners[0], Two = new(2, 1, 2), Single = new(1, 1, 1);

    /// <summary>The firebox the first plant is built around: one under a boiler, or else any.</summary>
    private Entity? Hearth => Of("firebox").Select(m => m.Entity!).OrderByDescending(f => BoilerOn(f.Cell) != null).ThenBy(f => f.Id).FirstOrDefault();
    private Entity? BoilerOn(Int3 fire) => Sim.Entities.At(fire + Int3.Up).FirstOrDefault(e => e.Def.Name == "boiler" && e.Cell == fire + Int3.Up);

    /// <summary>
    /// Finds places for a group. They are those of <see cref="First"/>, moved to where the player's firebox is and turned about it to a side with room, best for all
    /// that is still to come as well. Without a firebox any place near the planned one will do.
    /// </summary>
    private Plan Arrange(int group)
    {
        // Wire and lathe go to the dynamo, wherever that is.
        if (group == Drive && Find("generator", "generator") is { } dynamo)
            return Best(Enumerable.Range(0, 4).Select(i => (dynamo.Rotation + i) & 3).Select(turn => Fill(Turned(Drive, Dynamo0, Single, dynamo.Cell, turn), null)));
        if (Hearth is { } fire) return Best(Enumerable.Range(0, 4).Select(turn => Around(group, fire.Cell, turn)));
        var near = from x in Enumerable.Range(-8, 17) from z in Enumerable.Range(-8, 17) from turn in Enumerable.Range(0, 4) orderby x * x + z * z, turn select (At: Hearth0 + new Int3(x, 0, z), turn);
        return near.Select(n => Around(group, n.At, n.turn)).FirstOrDefault(p => p.Fits && p.Goes) ?? Best(Enumerable.Range(0, 4).Select(turn => Around(group, Hearth0, turn)));
    }

    /// <summary>One that can be built, if it can one that leaves room for the rest, then the side on which most of it stands already; and of those that cannot the one with least in the way.</summary>
    private static Plan Best(IEnumerable<Plan> plans) =>
        plans.OrderByDescending(p => p.Fits).ThenByDescending(p => p.Goes).ThenByDescending(p => p.There).ThenBy(p => p.Faults).First();

    private Plan Around(int group, Int3 fire, int turn)
    {
        var groups = Enumerable.Range(0, First.Length).Select(g => g == Water ? Turned(g, Hearth0, Two, fire, turn).Where(i => i.Def == "hand_pump").ToList() : Turned(g, Hearth0, Two, fire, turn)).ToArray();
        var taken = groups.SelectMany(g => g).SelectMany(CellsOf).ToHashSet();
        var plan = Fill(groups[group], fire);
        if (group == Water) AddWater(plan, fire, taken);
        // What comes later: somebody who stands there now will have gone by then.
        var later = Fill(groups.Skip(group).SelectMany(g => g).ToList(), fire);
        plan.Goes = later.Blocked == null || later.Blocked.Why.All(w => w.IsNone || w == BuildReason.AgentInTheWay);
        if (plan.Goes && group < Water)
        {
            var water = Fill(groups[Water], fire);
            AddWater(water, fire, taken);
            plan.Goes = !water.NoWater;
        }
        plan.There = groups.Skip(1).SelectMany(g => g).Count(i => Standing(i) != null);
        return plan;
    }

    /// <summary>The things of a group with their places turned about something and moved to where it is.</summary>
    private List<BuildItem> Turned(int group, Int3 about, Int3 size, Int3 to, int turn) => First[group].SelectMany(_site.ItemsOf).Select(item =>
    {
        var low = item.Cell - about;
        var a = Turning.Cell(low, size, turn);
        var b = Turning.Cell(low + Sim.Building.SizeOf(item.Def, item.Rotation) - Single, size, turn);
        return item with { Cell = to + new Int3(Math.Min(a.X, b.X), low.Y, Math.Min(a.Z, b.Z)), Rotation = (item.Rotation + turn) & 3 };
    }).ToList();

    private IEnumerable<Int3> CellsOf(BuildItem item)
    {
        var size = Sim.Building.SizeOf(item.Def, item.Rotation);
        return from x in Enumerable.Range(0, size.X) from y in Enumerable.Range(0, size.Y) from z in Enumerable.Range(0, size.Z) select item.Cell + new Int3(x, y, z);
    }

    private BuiltThing? Standing(BuildItem item) => Sim.Building.At(item.Cell).FirstOrDefault(t => t.Def.Name == item.Def && t.Item.Cell == item.Cell);

    /// <summary>Sorts out what of these is there, turned the right way or another, or is served by something the player has put elsewhere at the boiler; and whether the rest fits.</summary>
    private Plan Fill(List<BuildItem> items, Int3? fire)
    {
        var plan = new Plan { All = items, Goes = true };
        foreach (var item in items)
        {
            if (Standing(item) is { } thing)
            {
                if (thing.Entity is { } e && item.Def is not ("firebox" or "boiler") && !SameEnds(item, e)) plan.Turned.Add((e, item));
                continue;
            }
            if (item.Def == PlantMachines.Regulator && Of(item.Def).Any()) continue;
            if (fire is { } hearth && item.Def is "safety_valve" or PlantMachines.PressureGauge && AtBoiler(hearth + Int3.Up, item.Def) != null) continue;
            if (fire is { } under && item.Def == "hand_pump" && PumpAt(under + Int3.Up) is { } pump)
            {
                if (pump.As.Rotation != pump.Thing.Rotation) plan.Turned.Add(pump);
                continue;
            }
            // A name that something else has already would only confuse the two.
            plan.Missing.Add(item.State.Any(s => s.Key == InstrumentKeys.Name && Find(s.Value.AsText) != null) ? item with { State = Array.Empty<(string, EntityValue)>() } : item);
        }
        plan.Blocked = Blocked(Sim.Building.Check(new BuildOrder(plan.Missing)));
        foreach (var (e, item) in plan.Turned) plan.Blocked ??= Blocked(Sim.Building.CheckMove(e, item.Cell, item.Rotation));
        return plan;
        // Too little money is another matter: that is so wherever it is built.
        static BuildCheck? Blocked(BuildCheck check) => check.Why.All(w => w.IsNone) ? null : check;
    }

    private IEnumerable<(Int3, NetworkPortRole)> Ends(string def, Int3 cell, int turn) => Sim.Building.Connections(def, cell, turn).Where(c => !c.World).Select(c => (c.Beyond, c.Role));
    private bool SameEnds(BuildItem item, Entity e) => Ends(item.Def, item.Cell, item.Rotation).ToHashSet().SetEquals(Ends(item.Def, e.Cell, e.Rotation));

    private static bool In(Int3 boiler, Int3 c) => c.Y == boiler.Y && c.X >= boiler.X && c.X < boiler.X + Two.X && c.Z >= boiler.Z && c.Z < boiler.Z + Two.Z;

    /// <summary>Something of a type that sits on a boiler or reads it.</summary>
    private Entity? AtBoiler(Int3 boiler, string type) => Of(type).Select(m => m.Entity!).FirstOrDefault(e => Ends(type, e.Cell, e.Rotation).Any(c => In(boiler, c.Item1)));

    /// <summary>A pump that stands against a boiler, as it has to be turned to give into it.</summary>
    private (Entity Thing, BuildItem As)? PumpAt(Int3 boiler)
    {
        foreach (var m in Of("hand_pump"))
            for (int turn = 0; turn < 4; turn += 2)
                if (m.Entity is { } e && Ends("hand_pump", e.Cell, e.Rotation + turn & 3).Any(c => c.Item2 == NetworkPortRole.Output && In(boiler, c.Item1)))
                    return (e, new BuildItem("hand_pump", e.Cell, e.Rotation + turn & 3));
        return null;
    }

    /// <summary>Adds the way of the water: pipe from the pump by the shortest way to a well that is there, or else to the nearest place for one on the pond.</summary>
    private void AddWater(Plan plan, Int3 fire, HashSet<Int3> taken)
    {
        var b = Sim.Building;
        var pump = PumpAt(fire + Int3.Up)?.As ?? plan.All.First(i => i.Def == "hand_pump");
        var start = b.Connections(pump.Def, pump.Cell, pump.Rotation).First(c => c.Role == NetworkPortRole.Input).Beyond;
        ushort kind = Sim.Networks.Catalog.KindId("water_pipe");
        var wells = Of("well").Select(m => m.Entity!.Cell).Where(c => b.Sits("well", c)).Select(c => Sim.Networks.NetworkAt(c, kind)).Where(n => n >= 0).ToHashSet();
        var from = new Dictionary<Int3, Int3> { [start] = start };
        var next = new Queue<Int3>();
        next.Enqueue(start);
        (Int3 Cell, bool Dig)? end = null;
        while (next.TryDequeue(out var c))
        {
            if (wells.Contains(Sim.Networks.NetworkAt(c, kind))) { end = (c, false); break; }
            if (c != start && taken.Contains(c) || Sim.Entities.At(c).Any(e => e.Def.BlocksMovement)) continue;
            if (!Sim.Networks.TryGetSegment(c, kind, out _) && !b.Check("water_pipe", c).Why[0].IsNone) continue;
            if (end == null && b.Check("well", c).Why[0].IsNone)
            {
                end = (c, true);
                if (wells.Count == 0) break;
            }
            // Down first, so that it runs along the ground.
            foreach (var way in new Int3[] { new(0, -1, 0), new(0, 0, 1), new(0, 0, -1), new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0) })
                if (c.Y + way.Y >= 1 && c.Y + way.Y <= start.Y + 1 && from.TryAdd(c + way, c)) next.Enqueue(c + way);
        }
        if (end is not { } found)
        {
            plan.NoWater = true;
            return;
        }
        if (found.Dig) plan.Missing.Add(new BuildItem("well", found.Cell));
        for (var c = found.Cell; ; c = from[c])
        {
            if (!(found.Dig && c == found.Cell) && !Sim.Networks.TryGetSegment(c, kind, out _)) plan.Missing.Add(new BuildItem("water_pipe", c));
            if (c == from[c]) break;
        }
    }

    private void Build(string def, Int3 cell)
    {
        var check = Sim.Building.Build(new BuildOrder(new[] { new BuildItem(def, cell, 0) }));
        if (!check.Ok) throw new PlantSite.CannotBuild(check);
    }

    private void Haul(string good, int keep, Entity? from, Entity? to)
    {
        if (from != null && to != null && !Sim.Crew.Hauls.Any(h => h.Good == good && h.From.EntityId == from.Id && h.To.EntityId == to.Id)) Sim.Crew.Add(Sim.World.EntityDefs[good], keep, from, to, 1, keep: true);
    }

    private static PlantSite.Step Planned(string name) => PlantSite.SmallPlant.First(s => s.Name == name);

    private void Set(Entity? of, int opening)
    {
        if (of is { } e && Sim.Machines.Of(e)?.Node is { } node) node.Opening = opening;
    }

    private void Quiet()
    {
        foreach (var m in Of("whistle")) m.Node!.Opening = 0;
    }

    private void LetGo(Entity? of)
    {
        if (of is { } e && Holder(Sim, Sim.Machines.Of(e)) is { Entity: { } regulator }) Sim.Machines.Switch(regulator, false);
    }

    /// <summary>The regulator that sets a machine at the moment. Whoever wants to set it by hand has to switch that off first.</summary>
    public static Machine? Holder(Simulation sim, Machine? of) => of?.Node is not { } node ? null : sim.Machines.All.FirstOrDefault(m => m.Control is { Enabled: true } c && c.Node == node);
}
