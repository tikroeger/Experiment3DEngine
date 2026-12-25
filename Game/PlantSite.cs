using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sim;

/// <summary>
/// The yard of the plant sandbox as a simulation, without anything to see: what there is to build and what it costs, goods, a few
/// people, and a small finished plant as a list of what is put where. Reads and writes nothing of Godot, so that it can be run without a window.
/// </summary>
public sealed class PlantSite
{
    public const int Size = 36;
    public const string Money = "iron";
    private const int Iron = 600, Coal = 300;
    /// <summary><see cref="NetworkNode.Opening"/> of what is all the way open.</summary>
    public const int Open = 1000;

    public Simulation Sim { get; }
    public World World => Sim.World;

    private PlantSite(Simulation sim) => Sim = sim;

    /// <summary>Written on the depot if the yard came with a plant in it.</summary>
    public const string Given = "given";

    /// <summary>What flies when a boiler goes up.</summary>
    public const string Plate = "boiler_plate", Shard = "torn_pipe", LostGauge = "lost_gauge", Ember = "glowing_coal";

    /// <summary>What there is to build, in the order and under the headings of the list on the screen.</summary>
    public static readonly (string Heading, string[] Things)[] Catalogue =
    {
        ("Fire and steam", new[] { "firebox", "boiler", "electric_heater", "safety_valve", "whistle", "coal_hopper", "ash_pan" }),
        ("Power", new[] { "engine", "open_engine", "turbine", "generator", "clutch", "gearbox_up", "gearbox_down" }),
        ("Water", new[] { "well", "pump", "electric_pump", "hand_pump", "tank", "tap", "condenser", "cooling_tower" }),
        ("Pipes, shafts, wires", new[] { "water_pipe", "thin_water_pipe", "steam_pipe", "wrapped_steam_pipe", "radiator", "shaft", "wire" }),
        ("Valves", new[] { "steam_valve", "water_valve", "one_way_valve", "reducing_valve", "radiator_valve", "thin_fitting", "steam_trap" }),
        ("Gauges and control", new[] { "pressure_gauge", "water_glass", "thermometer", "tachometer", "power_meter", "regulator", "handwheel", "lever" }),
        ("Goods", new[] { "box", "arm", "belt", "belt_up", "belt_down", "belt_lift", "belt_splitter", "lathe" }),
    };

    private static readonly Dictionary<string, int> Prices = new()
    {
        ["boiler"] = 20, ["engine"] = 20, ["open_engine"] = 16, ["turbine"] = 40, ["generator"] = 20, ["cooling_tower"] = 16, ["condenser"] = 12, ["firebox"] = 12,
        ["lathe"] = 12, ["belt"] = 1, ["belt_up"] = 1, ["belt_down"] = 1, ["belt_lift"] = 2, ["belt_splitter"] = 2, ["box"] = 4,
        ["pressure_gauge"] = 2, ["water_glass"] = 2, ["thermometer"] = 2, ["tachometer"] = 2, ["power_meter"] = 2, ["handwheel"] = 2, ["lever"] = 2,
    };

    /// <summary>The boxes that are there from the start. Without the depot nothing could be paid any more, not even undoing that, and the others are what the tasks and the crew go by.</summary>
    private static readonly string[] YardBoxes = { "depot", "coal", "ashes", "store" };
    /// <summary>Why one of them cannot be taken down.</summary>
    public static readonly Reason BelongsToYard = new("this box belongs to the yard, what is built is paid and supplied out of it");

    // ---- definitions: at every start, also before a load ----

    private static EntityDefTable Goods()
    {
        var defs = EntityDefTable.CreateDefault();
        VerbDef[] take = { new(VerbNames.Take, 0.2, 1) }, box = { new(VerbNames.Load, 0.5, 1), new(VerbNames.Unload, 0.5, 1) };
        defs.Add(new EntityDef("coal") { Carriable = true, Weight = 1, Stack = 50, Bulk = "coal", BulkUnits = 51, Verbs = take });
        defs.Add(new EntityDef("ash") { Carriable = true, Weight = 1, Stack = 50, Bulk = "ash", BulkUnits = 51, Verbs = take });
        foreach (string good in new[] { "iron", "part" }) defs.Add(new EntityDef(good) { Carriable = true, Weight = 1, Stack = 100, Verbs = take });
        // What is left of a boiler that has gone up, thrown about the yard. The coals burn for the better part of a minute.
        defs.Add(new EntityDef(Plate) { Carriable = true, Weight = 20, Verbs = take, Flies = new() { Bounce = 30, Noise = 25 } });
        defs.Add(new EntityDef(Shard) { Carriable = true, Weight = 6, Verbs = take, Flies = new() { Bounce = 40, Noise = 18 } });
        defs.Add(new EntityDef(LostGauge) { Carriable = true, Weight = 2, Verbs = take, Flies = new() { Bounce = 35, Noise = 12 } });
        defs.Add(new EntityDef(Ember)
        {
            Carriable = true, Weight = 1, FuelUnits = 130, Flies = new() { Bounce = 20 },
            Burn = new Flammability(400) { FlameC = 600, HeatStepC = 60, OutC = -300, LightRadius = 3, Gives = new[] { new GasYield("smoke", 6) } },
        });
        defs.Add(new EntityDef("box") { BlocksMovement = true, Verbs = box });
        defs.Add(new EntityDef("arm") { BlocksMovement = true });
        defs.Add(new EntityDef("lathe") { Size = new(2, 1, 1), BlocksMovement = true, Verbs = box });
        return defs;
    }

    private static PlantSite Define()
    {
        var w = new World(MaterialTables.CreateFlammable(), Goods());
        var sim = new Simulation(w) { WeatherArea = (0, 0, Size - 1, Size - 1, 8) };
        BuildDef Priced(BuildDef d) => d with
        {
            Cost = new GoodsAmount[] { new(Money, Prices.TryGetValue(d.Name, out int price) ? price : d.Form is BuildForm.Pipe or BuildForm.Belt ? 1 : 8) },
        };
        // Gauges can be torn off by a blast; as the engine makes them nothing breaks them.
        foreach (var (name, reads) in new[]
        {
            (PlantMachines.PressureGauge, NetworkQuantity.Pressure), (PlantMachines.WaterGlass, NetworkQuantity.Level), (PlantMachines.Thermometer, NetworkQuantity.Temperature),
        })
        {
            w.EntityDefs.Add(new EntityDef(name) { Verbs = new VerbDef[] { new(VerbNames.Toggle, 0.2, 1) } });
            sim.Machines.Add(new MachineDef(name) { Reads = reads, HitPoints = 40, FallsApart = true });
        }
        PlantMachines.AddTo(sim, build: Priced);
        PlantHands.AddTo(sim);
        sim.Machines.Add(new MachineDef("box") { Slots = 6 });
        sim.Machines.Add(new MachineDef("arm") { Arm = new ArmDef(new(0, 0, 1), new(0, 0, -1)) });
        sim.Machines.Add(new MachineDef("lathe")
        {
            Connections = new MachineConnection[] { new("wire", default, NetworkSides.All) },
            Recipes = new Recipe[]
            {
                new("part") { In = new GoodsAmount[] { new("iron", 1) }, Out = new GoodsYield[] { new("part", 1) }, Drive = new MediumAmount[] { new("power", 8) }, Seconds = 3 },
            },
        });
        sim.Belts.AddKind(new BeltDef("belt"));
        foreach (string s in new[] { "box", "arm", "lathe" }) sim.Building.Add(Priced(new BuildDef(s, BuildForm.Stands, s) { Keeps = new[] { StateKeys.Recipe, StateKeys.On, InstrumentKeys.Name } }));
        foreach (var belt in new BuildDef[]
        {
            new("belt", BuildForm.Belt, "belt"), new("belt_up", BuildForm.Belt, "belt") { Way = BeltWay.Up }, new("belt_down", BuildForm.Belt, "belt") { Way = BeltWay.Down },
            new("belt_lift", BuildForm.Belt, "belt") { Way = BeltWay.Lift }, new("belt_splitter", BuildForm.Belt, "belt") { Splits = true },
        }) sim.Building.Add(Priced(belt));
        sim.Building.Bounds = (new(0, 0, 0), new(Size - 1, 12, Size - 1));
        sim.Building.Funds = new BoxFunds(sim, _ => sim.Entities.All.Where(e => e.Get(InstrumentKeys.Name).AsText == "depot"));
        sim.Building.TakeDownRule = (_, thing) => thing.Entity is { Def.Name: "box" } box && YardBoxes.Contains(box.Get(InstrumentKeys.Name).AsText) ? BelongsToYard : Reason.None;
        sim.Networks.Alarm += alarm => Shatter(sim, alarm);
        // Nothing burns in the air; coals flare up where they come down, and boil away what the boiler has spilled there.
        sim.Flights.Happened += news =>
        {
            if (news is { Kind: FlightNewsKind.Landed, Type: Ember, Thing: { } coal })
            {
                Dry(w, news.Cell);
                sim.Fire.Ignite(coal);
            }
        };
        return new PlantSite(sim);
    }

    /// <summary>Whether this is a vessel that goes up when it bursts, whatever it is called: a boiler of any kind.</summary>
    public static bool IsBoiler(Simulation sim, MachineDef? def) =>
        def?.Vessel is { } vessel && sim.Networks.Catalog.TryKindId(vessel, out ushort kind) && sim.Networks.Catalog.Kinds[kind].Blast > 0;

    /// <summary>
    /// What a boiler that goes up does to the machines around it, and what it throws about; the engine leaves that to the game. It is told once, and each of the
    /// boiler's four cells does its part: so what stands close is broken at once and what is a little farther off is damaged for certain and broken only by a second one.
    /// The boiler itself is broken by the engine, since it has burst.
    /// </summary>
    private static void Shatter(Simulation sim, NetworkAlarm alarm)
    {
        if (alarm.What != NetworkAlarmKind.Burst || sim.Networks.Catalog.Kinds[alarm.Kind] is not { Blast: > 0 } kind) return;
        foreach (var cell in sim.Machines.CellsOf(alarm)) Shatter(sim, kind, cell);
    }

    private static void Shatter(Simulation sim, NetworkKindDef kind, Int3 from)
    {
        foreach (var m in sim.Machines.All.ToList())
        {
            if (m.Entity is not { Placement: EntityPlacement.Cells } e || m.Def is not { HitPoints: > 0 } def || m.Broken) continue;
            double x = e.Cell.X + e.Size.X / 2.0 - from.X - 0.5, y = e.Cell.Y + e.Size.Y / 2.0 - from.Y - 0.5, z = e.Cell.Z + e.Size.Z / 2.0 - from.Z - 0.5, far = Math.Sqrt(x * x + y * y + z * z);
            if (far >= kind.BlastRadius || def.Vessel == kind.Name && Covers(e, from)) continue;
            var (at, way) = (e.Cell, new Int3((int)(x / Math.Max(far, 0.1) * 5000), 6500, (int)(z / Math.Max(far, 0.1) * 5000)));
            if (sim.Machines.Hit(e, far < 2.6 ? 100 : 15) && def.FallsApart) Throw(sim, LostGauge, at, way);
        }
        // Eight ways around, a different quarter of them for each of its cells; plates far and high, coals close by.
        int turn = (from.X & 1) + 2 * (from.Z & 1);
        // From above the water that the boiler loses in the same moment, in the middle of the ball of fire.
        var top = from + new Int3(0, FliesFrom, 0);
        for (int i = 0; i < 8; i++)
        {
            double angle = (i * 4 + turn) * Math.Tau / 32;
            string what = i % 4 == 0 ? Plate : i % 4 == 2 ? Shard : Ember;
            double wide = what == Ember ? 1600 + 350 * ((i + turn) % 4) : 2600 + 700 * ((i + 2 * turn) % 5), high = what == Ember ? 5000 + 500 * turn : 8500 + 900 * ((i + turn) % 4);
            Throw(sim, what, top, new((int)(Math.Cos(angle) * wide), (int)high, (int)(Math.Sin(angle) * wide)));
        }
    }

    private static void Dry(World w, Int3 around)
    {
        ushort water = w.Materials.Id("water");
        for (int y = -1; y <= 1; y++)
            for (int x = -3; x <= 3; x++)
                for (int z = -3; z <= 3; z++)
                {
                    var cell = around + new Int3(x, y, z);
                    if (x * x + z * z <= 10 && !Pond(cell) && w.GetFill(cell) is { Amt: > 0 } fill && fill.Mat == water) w.SetFill(cell, water, 0);
                }
    }

    /// <summary>The hole in the yard that is water from the start.</summary>
    private static bool Pond(Int3 cell) => cell is { X: >= 11 and <= 15, Z: >= 25 and <= 29 } && !((cell.X is 11 or 15) && (cell.Z is 25 or 29));

    private static bool Covers(Entity e, Int3 cell) =>
        cell.X >= e.Cell.X && cell.X < e.Cell.X + e.Size.X && cell.Y >= e.Cell.Y && cell.Y < e.Cell.Y + e.Size.Y && cell.Z >= e.Cell.Z && cell.Z < e.Cell.Z + e.Size.Z;

    /// <summary>How many cells above a boiler what it throws begins to fly.</summary>
    public const int FliesFrom = 3;

    private static void Throw(Simulation sim, string what, Int3 from, Int3 velocity) =>
        sim.Flights.Launch(what, new Vec3d(from.X + 0.5, from.Y + 0.3, from.Z + 0.5), velocity, cause: "boiler");

    // ---- the empty yard ----

    public static PlantSite Empty()
    {
        var site = Define();
        var (sim, w) = (site.Sim, site.World);
        w.SetSolidBox(new(0, -1, 0), new(Size - 1, 0, Size - 1), w.Materials.Id("grass"));
        w.SetSolidBox(new(1, 0, 1), new(Size - 6, 0, Size - 12), w.Materials.Id("stone"));
        w.AmbientTemperature = 15;
        for (int x = 11; x <= 15; x++)
            for (int z = 25; z <= 29; z++)
            {
                if (!Pond(new(x, 0, z))) continue;
                w.SetSolid(new(x, 0, z), MaterialTable.Air);
                w.SetFill(new(x, 0, z), w.Materials.Id("water"), 255);
            }
        foreach (var (name, cell, good, count) in new (string, Int3, string?, int)[]
            { ("depot", new(3, 1, 11), Money, Iron), ("coal", new(3, 1, 18), "coal", Coal), ("ashes", new(6, 1, 14), null, 0), ("store", new(24, 1, 15), null, 0) })
        {
            var box = sim.Entities.Spawn("box", cell)!;
            box.Set(InstrumentKeys.Name, name);
            if (good != null) sim.Machines.Put(box, w.EntityDefs[good], count);
        }
        sim.Spawn("Foreman", new Int3(13, 1, 14));
        // Four, so that a second lathe is served as well and does not wait behind the first.
        foreach (string name in new[] { "Stoker", "Ada", "Bert", "Cleo" }) sim.Crew.Enlist(sim.Spawn(name, new Int3(5 + sim.Crew.Workers.Count, 1, 15)));
        return site;
    }

    public void Save(Stream to) => WorldSerializer.Save(World, to);

    /// <summary>A yard out of a file. What is wrong with the file is thrown, and nothing on show has been touched.</summary>
    public static PlantSite Load(Stream from)
    {
        var site = Define();
        WorldSerializer.LoadInto(site.World, from);
        return site;
    }

    // ---- the small plant ----

    /// <summary>One thing somebody does while building: puts something down, or lays a line of it around corners.</summary>
    /// <param name="Name">What it is called afterwards; for what others point at.</param>
    public sealed record Step(string Def, Int3[] Corners, int Turn = 0, string? Name = null);

    /// <summary>A regulator: where it stands, what it goes by, what it sets, and what it holds.</summary>
    public sealed record Rule(Int3 At, string Gauge, string Sets, int Target, int Band);

    private const int Z = 8; // the plant of the tests, moved a little into the yard

    private static Step One(string def, int x, int y, int z, int turn = 0, string? name = null) => new(def, new Int3[] { new(x, y, z + Z) }, turn, name);
    private static Step Lay(string def, params (int X, int Y, int Z)[] corners) => new(def, corners.Select(c => new Int3(c.X, c.Y, c.Z + Z)).ToArray());

    /// <summary>
    /// Boiler, engine and generator with their condenser, a well in the pond for the first filling and what is lost, and a lathe that uses the power.
    /// Each line can be built by itself, in this order.
    /// </summary>
    public static readonly IReadOnlyList<Step> SmallPlant = new[]
    {
        One("firebox", 10, 1, 10, name: "fire"),
        One("boiler", 10, 2, 10),
        One("safety_valve", 11, 3, 11),
        One("ash_pan", 10, 1, 9, name: "pan"),
        One("steam_valve", 12, 2, 10, name: "main"),
        Lay("steam_pipe", (13, 2, 10), (13, 1, 10), (14, 1, 10)),
        One("engine", 15, 1, 10, name: "engine"),
        One("generator", 17, 1, 10, name: "generator"),
        Lay("wrapped_steam_pipe", (15, 2, 10), (15, 2, 12), (15, 1, 12), (16, 1, 12)),
        Lay("wrapped_steam_pipe", (15, 3, 12), (15, 3, 13), (10, 3, 13), (10, 2, 13)), // over the supply and round it, for steam pipes join wherever they touch
        Lay("wrapped_steam_pipe", (14, 1, 12)),
        One("condenser", 17, 1, 12),
        One("electric_pump", 21, 1, 12, name: "cooling"),
        One("cooling_tower", 23, 1, 12),
        Lay("water_pipe", (20, 1, 12), (19, 1, 12), (19, 1, 14), (25, 1, 14), (25, 1, 12)),
        Lay("water_pipe", (22, 1, 12)),
        One("electric_pump", 10, 2, 12, 3, "feed"),
        One("electric_pump", 14, 1, 11, 1, "drain"),
        One("one_way_valve", 11, 2, 12, 3, "fill"),
        Lay("water_pipe", (18, 1, 14), (11, 1, 14), (11, 2, 14), (11, 2, 13)),
        One("well", 12, 1, 17),
        Lay("water_pipe", (12, 1, 16), (12, 1, 15)),
        Lay("wire", (10, 1, 12), (10, 0, 12), (10, 0, 11), (21, 0, 11), (21, 0, 12)),
        Lay("wire", (17, 0, 10)),
        Lay("wire", (19, 0, 10), (19, 0, 9)),
        One("lathe", 19, 1, 9, name: "lathe"),
        One("pressure_gauge", 10, 2, 9, 2, "boiler"),
        One("water_glass", 11, 2, 9, 2, "glass"),
        One("regulator", 8, 1, 12),
        One("regulator", 8, 1, 13),
        One("regulator", 8, 1, 14),
        // Coal comes by itself: out of its box, over a belt into a hopper that pours into the firebox.
        One("coal_hopper", 9, 1, 10, 1),
        Lay("belt", (5, 1, 10), (8, 1, 10)),
        One("arm", 4, 1, 10, 1),
    };

    public static readonly IReadOnlyList<Rule> Rules = new Rule[]
    {
        new(new(8, 1, 12 + Z), "boiler", "fire", 700, 150), new(new(8, 1, 13 + Z), "glass", "feed", 700, 50), new(new(8, 1, 14 + Z), "glass", "fill", 600, 0),
    };

    public Entity Named(string name) => Sim.Entities.All.First(e => e.Get(InstrumentKeys.Name).AsText == name);

    /// <summary>What an order for a step consists of. A corner is in two lines and is built once.</summary>
    public List<BuildItem> ItemsOf(Step step)
    {
        var items = new List<BuildItem>();
        for (int i = Math.Min(1, step.Corners.Length - 1); i < step.Corners.Length; i++)
        {
            var (from, to) = (step.Corners[Math.Max(0, i - 1)], step.Corners[i]);
            foreach (var item in Sim.Building.DefOf(step.Def)!.Form == BuildForm.Belt ? Sim.Building.BeltLine(step.Def, from, to, rotation: step.Turn) : Sim.Building.Line(step.Def, from, to, step.Turn))
                if (items.FindIndex(o => o.Cell == item.Cell) is >= 0 and var corner) items[corner] = item; // a belt has to run on from there
                else items.Add(item);
        }
        if (step.Name != null) items[0] = items[0] with { State = new (string, EntityValue)[] { (InstrumentKeys.Name, step.Name) } };
        return items;
    }

    /// <summary>The yard with the small plant in it, under steam and with the lathe at work.</summary>
    public static PlantSite Finished()
    {
        var site = Empty();
        site.Named("depot").Set(Given, "small");
        foreach (var step in SmallPlant) site.Do(step, given: true);
        site.Regulate();
        site.OrderHauls();
        site.Run(75);
        for (int i = 0; i < 60 && site.Sim.Networks.FindGauge("boiler") is { Value: < 450 }; i++) site.Run(1);
        if (site.Sim.Machines.Of(site.Named("main"))?.Node is { } main) main.Opening = PlantSite.Open;
        site.Run(40);
        return site;
    }

    /// <param name="given">It comes with the yard: nobody pays for it, and it is none of the orders a player can undo.</param>
    public void Do(Step step, bool given = false)
    {
        var check = Sim.Building.Build(new BuildOrder(ItemsOf(step)) { Quiet = given });
        if (!check.Ok) throw new CannotBuild(check);
    }

    /// <summary>Something that a list of steps or a task wants to build, and why it cannot be.</summary>
    public sealed class CannotBuild : InvalidOperationException
    {
        /// <summary>What speaks against the order; null if it is something else, which the message says.</summary>
        public BuildCheck? Check { get; }
        /// <summary>The first of its things that cannot be built, or simply the first if it is about all of them, as the price is.</summary>
        public BuildItem? Item => Check?.Items.Where((_, i) => !Check.Why[i].IsNone).Concat(Check.Items).FirstOrDefault();

        public CannotBuild(BuildCheck check) : base($"{check.Items.Where((_, i) => !check.Why[i].IsNone).Concat(check.Items).FirstOrDefault()}: {check.First}") => Check = check;
        public CannotBuild(string words) : base(words) { }
    }

    public void Regulate()
    {
        foreach (var rule in Rules)
        {
            var regulator = Sim.Entities.All.First(e => e.Def.Name == PlantMachines.Regulator && e.Cell == rule.At);
            foreach (string at in new[] { rule.Gauge, rule.Sets })
                if (Sim.Machines.Point(regulator, Named(at)) is { IsNone: false } not) throw new InvalidOperationException($"{regulator} to {at}: {not}");
            Sim.Machines.Regulate(regulator, rule.Target, rule.Band);
        }
    }

    /// <summary>What people do in the small plant: take the ash away and keep the lathe going.</summary>
    public void OrderHauls()
    {
        Sim.Crew.Add(World.EntityDefs["ash"], 0, Named("pan"), Named("ashes"), 3, keep: true);
        Sim.Crew.Add(World.EntityDefs["iron"], 4, Named("depot"), Named("lathe"), 1, keep: true);
        Sim.Crew.Add(World.EntityDefs["part"], 0, Named("lathe"), Named("store"), 1, keep: true);
    }

    public void Run(double seconds)
    {
        for (int i = 0; i < seconds * 60; i++) Sim.Step();
    }

    /// <summary>A name for people: "steam_valve" is a steam valve.</summary>
    public static string Title(string name) => name switch
    {
        "gearbox_up" => "gearbox 1 : 2", "gearbox_down" => "gearbox 2 : 1", "wrapped_steam_pipe" => "wrapped pipe", "belt_up" => "belt up", "belt_down" => "belt down",
        "thin_water_pipe" => "thin pipe", "belt_lift" => "goods lift", "open_engine" => "open engine", "belt_splitter" => "splitter", _ => name.Replace('_', ' '),
    };
}
