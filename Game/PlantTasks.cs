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
            : "Build one yourself from the list on the left: water and fire make steam, steam makes power, power drives a lathe.";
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
        new("Shut the main valve", "Right click on it: Shut it at once. The engine runs down, and after some twenty seconds the lathe has no power. Open it again afterwards.",
            () => Main?.Cell ?? Planned("main").Corners[0], () => Main is { } e && Sim.Machines.Of(e)?.Node is { Opening: 0 } && !Of("engine").Any(m => m.Runs),
            () =>
            {
                if (Main == null) _site.Do(Planned("main"));
                Set(Main, 0);
            }),
        new("Sound a whistle", "Choose the whistle under Fire and steam and put it on top of the boiler. Then right click on it: Open it at once. Shut it again, for it costs steam.",
            () => WhistleAt, () => Of("whistle").Any(m => m.Node != null && m.Node.Flow(0) != 0),
            () =>
            {
                Set(Main, PlantSite.Open);
                if (!Of("whistle").Any()) Build("whistle", WhistleAt);
                foreach (var m in Of("whistle")) m.Node!.Opening = PlantSite.Open;
            }),
        new("Build a second lathe", "It is under Goods; put it beside the first one, it takes its power from there. Then right click on the box \"depot\": have iron brought to it.",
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
        new("Let the fire roar", "Right click on the firebox: Open it at once. The regulator lets go of it, the pressure climbs, and the safety valve on the boiler blows.",
            () => Fire?.Cell, () => Sim.Networks.Nodes.Any(n => n.Blowing),
            () => { Quiet(); LetGo(Fire); Set(Fire, PlantSite.Open); }),
        new("Now without the safety valve", "With the fire open and the main valve shut: press K and click on the safety valve on the boiler. The boiler creaks, and then it goes up. F7 begins anew.",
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

    /// <summary>The smallest plant that runs by itself, a group of steps for each task. The engine puffs its steam into the open, so it needs no condenser.</summary>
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
        new("A firebox, a boiler, a safety valve", "All under Fire and steam. The firebox goes on the ground near the pond, the boiler on top of it, the valve on top of the boiler.",
            () => PlaceOf("firebox") ?? First[0][0].Corners[0],
            () => Of("boiler").Any(b => Of("firebox").Any(f => f.Entity!.Cell == b.Entity!.Cell + Int3.Down)) && Of("safety_valve").Any(), () => Do(0)),
        new("Water", "Put a well on the pond and a hand pump against the boiler, its way out to the boiler (R turns it). Then draw water pipe from the well to the pump.",
            () => PlaceOf("well") ?? First[1][0].Corners[0], () => Of("boiler").Any(b => LevelIn(b.Entity!) >= 150), () => Do(1)),
        new("Coal", "Right click on the box \"coal\": Have coal brought from here to ..., and then click on the firebox. The fire lights by itself.",
            () => Find("coal")?.Cell, () => Of("firebox").Any(m => m.Runs), () => Haul("coal", 0, Find("coal"), Of("firebox").FirstOrDefault()?.Entity)),
        new("An engine and a dynamo", "A steam valve against the boiler, steam pipe from it down to the ground, an open engine, and a generator at its shaft. Right click on the valve: Open it at once.",
            () => PlaceOf("open_engine") ?? First[3][2].Corners[0], () => Of("generator").Any(m => m.Runs),
            () => { Do(3); Set(Main, PlantSite.Open); }),
        new("Something to drive", "A wire from the generator and a lathe on it. Right click on the box \"depot\": have iron brought to the lathe; and on the lathe: have its parts brought to the box \"store\".",
            () => PlaceOf("lathe") ?? First[4][1].Corners[0], () => Of("lathe").Any(m => m.RunsDone > 0),
            () =>
            {
                Do(4);
                Haul("iron", 4, Find("depot"), Find("lathe", "lathe"));
                Haul("part", 0, Find("lathe", "lathe"), Find("store"));
            }),
        new("Keep it from going up", "Put a pressure gauge against the boiler and a regulator beside it. At 3 bar click on the regulator, then on the gauge, then on the firebox: it holds what it has.",
            () => PlaceOf("pressure_gauge") ?? First[5][0].Corners[0], () => Of(PlantMachines.Regulator).Any(m => m.Control != null),
            () =>
            {
                Do(5);
                if (Of(PlantMachines.Regulator).FirstOrDefault()?.Entity is not { } regulator || Find("boiler", PlantMachines.PressureGauge) is not { } gauge || Fire is not { } fire) return;
                Sim.Machines.Point(regulator, gauge);
                Sim.Machines.Point(regulator, fire);
                Sim.Machines.Regulate(regulator, 330, 60); // below what the hand pump can still push against
            }),
    };

    // ---- doing it ----

    private void Do(int group)
    {
        foreach (var step in First[group])
            if (!Sim.Building.At(step.Corners[0]).Any(t => t.Def.Name == step.Def)) _site.Do(step);
    }

    private void Build(string def, Int3 cell)
    {
        var check = Sim.Building.Build(new BuildOrder(new[] { new BuildItem(def, cell, 0) }));
        if (!check.Ok) throw new PlantSite.CannotBuild(def, cell, check);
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
