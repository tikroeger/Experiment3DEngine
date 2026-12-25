using Sim;
using static Sim.Tests.PlantWorld;

namespace Sim.Tests;

/// <summary>The machines of the plant kit with footprints: placed, turned, joined, moved, taken down, burst and mended.</summary>
public class PlantBuildTests
{
    internal static EntityDefTable Goods()
    {
        var defs = EntityDefTable.CreateDefault();
        VerbDef[] take = { new(VerbNames.Take, 0.2, 1) }, box = { new(VerbNames.Load, 0.5, 1), new(VerbNames.Unload, 0.5, 1) };
        defs.Add(new EntityDef("coal") { Carriable = true, Weight = 1, Stack = 50, Bulk = "coal", BulkUnits = 51, Verbs = take });
        defs.Add(new EntityDef("ash") { Carriable = true, Weight = 1, Stack = 50, Bulk = "ash", BulkUnits = 51, Verbs = take });
        foreach (string good in new[] { "iron", "part" }) defs.Add(new EntityDef(good) { Carriable = true, Weight = 1, Stack = 100, Verbs = take });
        defs.Add(new EntityDef("box") { BlocksMovement = true, Verbs = box });
        defs.Add(new EntityDef("arm") { BlocksMovement = true });
        defs.Add(new EntityDef("lathe") { Size = new(2, 1, 1), BlocksMovement = true, Verbs = box });
        return defs;
    }

    internal static World BareWorld() => new(MaterialTables.CreateFlammable(), Goods());

    internal static Simulation Yard(int size = 24, bool costs = false)
    {
        var w = new World(MaterialTables.CreateFlammable(), Goods());
        w.SetSolidBox(new(0, -1, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        return Define(new Simulation(w) { WeatherArea = (0, 0, size - 1, size - 1, 8) }, costs);
    }

    internal static Simulation Define(Simulation sim, bool costs)
    {
        int Price(string name) => sim.Networks.Catalog.TryKindId(name, out _) && name is not ("boiler" or "tank") ? 1 : name is "boiler" or "engine" or "generator" ? 20 : 8;
        BuildDef Priced(BuildDef d) => costs ? d with { Cost = new GoodsAmount[] { new("iron", Price(d.Name)) } } : d;
        PlantMachines.AddTo(sim, build: Priced);
        PlantHands.AddTo(sim);
        sim.Machines.Add(new MachineDef("box") { Slots = 6 });
        sim.Machines.Add(new MachineDef("arm") { Arm = new ArmDef(new(0, 0, 1), new(0, 0, -1)) });
        sim.Machines.Add(new MachineDef("lathe")
        {
            Connections = new MachineConnection[] { new("wire", default, NetworkSides.All) },
            Recipes = new Recipe[] { new("part") { In = new GoodsAmount[] { new("iron", 1) }, Out = new GoodsYield[] { new("part", 1) }, Drive = new MediumAmount[] { new("power", 8) }, Seconds = 3 } },
        });
        sim.Belts.AddKind(new BeltDef("belt"));
        foreach (string s in new[] { "box", "arm", "lathe" }) sim.Building.Add(Priced(new BuildDef(s, BuildForm.Stands, s)));
        sim.Building.Add(Priced(new BuildDef("belt", BuildForm.Belt, "belt")));
        return sim;
    }

    internal static Entity Put(Simulation sim, string what, Int3 cell, int rotation = 0)
    {
        var check = sim.Building.Build(new BuildOrder(new BuildItem(what, cell, rotation)));
        Assert.True(check.Ok, $"{what} at {cell}: {check.First}");
        return sim.Entities.All.Last(e => e.Def.Name == what);
    }

    private static readonly (NetworkSides Side, Int3 Way)[] Ways =
    {
        (NetworkSides.None, default), (NetworkSides.XNeg, new(-1, 0, 0)), (NetworkSides.XPos, new(1, 0, 0)), (NetworkSides.YNeg, new(0, -1, 0)),
        (NetworkSides.YPos, new(0, 1, 0)), (NetworkSides.ZNeg, new(0, 0, -1)), (NetworkSides.ZPos, new(0, 0, 1)),
    };

    [Fact]
    public void Every_machine_can_be_built_turned_joined_moved_and_taken_down()
    {
        foreach (var node in PlantKit.Machines)
            for (int turn = 0; turn < 4; turn++)
            {
                var sim = Yard();
                string name = node.Name;
                var at = new Int3(10, name != "well" && sim.Building.DefOf(name)!.Floats ? 3 : 1, 10);
                var ahead = sim.Building.Connections(name, at, turn).Where(c => !c.World).ToList();
                Assert.True(ahead.Count > 0 && ahead.All(c => !c.Joined), name);
                // Where it is moved to for a while there has to be what it sits on as well.
                var other = at + new Int3(-6, 0, -6);
                if (sim.Building.DefOf(name)!.OnlyThere)
                    foreach (var foot in new[] { at, other })
                        if (name == "well")
                        {
                            sim.World.SetSolid(foot + Int3.Down, MaterialTable.Air);
                            sim.World.SetFill(foot + Int3.Down, sim.World.Materials.Id("water"), 200);
                        }
                        else sim.Networks.AddSegment(foot + Int3.Down, sim.Networks.Catalog.KindId("steam_pipe"));
                foreach (var c in ahead)
                {
                    var cell = c.Cell + Ways.Single(w => w.Side == c.Side).Way;
                    Assert.Equal(cell, c.Beyond);
                    string kind = sim.Networks.Catalog.TryKindId(c.Kind, out _) ? c.Kind : c.Kind switch { "water" => "water_pipe", "rotation" => "shaft", _ => "steam_pipe" };
                    sim.Networks.AddSegment(cell, sim.Networks.Catalog.KindId(kind));
                }
                var joined = sim.Building.Connections(name, at, turn).Where(c => !c.World).ToList();
                Assert.True(joined.All(c => c.Joined), $"{name} turned {turn}: {string.Join(", ", joined.Where(c => !c.Joined))}");
                int pipes = sim.Networks.SegmentCount;
                var e = Put(sim, name, at, turn);
                sim.Steps(1);
                void Plugged(Entity m)
                {
                    var n = sim.Machines.Of(m)!.Node!;
                    for (int p = 0; p < n.PortCount; p++) Assert.True(n.Def.Ports[p].World || n.Connected(p), $"{name} turned {turn}: port {p}");
                }
                Plugged(e);
                Assert.True(sim.Building.Move(e, other, turn).Ok, name);
                Assert.True(sim.Building.Move(e, at, turn).Ok, name);
                sim.Steps(1);
                Plugged(e);
                Assert.True(sim.Building.TakeDown(new[] { sim.Building.ThingOf(e)! }).Ok, name);
                Assert.Equal((pipes, 0), (sim.Networks.SegmentCount, sim.Networks.Nodes.Count));
                Assert.True(sim.Building.Undo().IsNone, name);
                sim.Steps(1);
                Plugged(sim.Entities.All.Single(x => x.Def.Name == name));
            }
    }

    [Fact]
    public void Numbers_are_those_of_the_kit()
    {
        foreach (var node in PlantKit.Machines)
        {
            var mine = PlantMachines.Around(node, node.Name, new(3, 2, 2)).Node!;
            Assert.Equal(node.Ports.Select(p => p with { Offset = default }), mine.Ports.Select(p => p with { Offset = default }));
            Assert.Equal((node.MaxCycles, node.Period, node.Rises, node.Falls, node.UsesHeat, node.Cools, node.Link), (mine.MaxCycles, mine.Period, mine.Rises, mine.Falls, mine.UsesHeat, mine.Cools, mine.Link));
        }
    }

    [Fact]
    public void A_boiler_that_burst_is_broken_until_it_is_mended()
    {
        var sim = Yard();
        var a = Put(sim, "boiler", new(4, 1, 4));
        Put(sim, "boiler", new(6, 1, 4));
        ushort kind = sim.Networks.Catalog.KindId("boiler");
        Assert.Equal(sim.Networks.NetworkAt(new(4, 1, 4), kind), sim.Networks.NetworkAt(new(7, 1, 5), kind)); // side by side they are one
        sim.Networks.DestroySegment(new(4, 1, 5), kind);
        sim.Steps(1);
        var m = sim.Machines.Of(a)!;
        Assert.Equal((MachineStatus.Broken, 7), (m.Status, sim.Networks.SegmentCount));
        var twin = Define(new Simulation(new World(MaterialTables.CreateFlammable(), Goods())) { WeatherArea = sim.WeatherArea }, false);
        WorldSerializer.LoadInto(twin.World, new MemoryStream(Bytes(sim)));
        foreach (var s in new[] { sim, twin })
        {
            s.Machines.Mend(s.Entities.Get(a.Id)!, 100);
            s.Steps(2);
            Assert.Equal(8, s.Networks.SegmentCount);
        }
        Same(sim, twin);
    }

    /// <summary>What works only on top of something is built only there: on what stands, on what is in the same order, or on the surface of a pond.</summary>
    [Fact]
    public void What_sits_on_something_is_built_nowhere_else()
    {
        var sim = Yard();
        var b = sim.Building;
        foreach (string what in new[] { "safety_valve", "whistle", "electric_heater", "well" }) Assert.Equal(BuildReason.NotOnItsPlace, b.Check(what, new(4, 1, 4)).First);
        Assert.True(b.Check("boiler", new(4, 1, 4)).Ok); // it belongs on a firebox, but may stand elsewhere

        var both = new BuildOrder(new BuildItem("safety_valve", new(5, 2, 5)), new BuildItem("boiler", new(4, 1, 4)));
        Assert.True(b.Check(both).Ok);
        Assert.True(b.Build(both).Ok);
        Assert.True(b.Sits("safety_valve", new(4, 2, 4)) && b.Sits("electric_heater", new(4, 2, 4)));
        Assert.False(b.Sits("safety_valve", new(6, 2, 4)) || b.Sits("boiler", new(4, 2, 4)) || b.Sits("engine", new(4, 2, 4)));
        var valve = sim.Entities.All.Single(e => e.Def.Name == "safety_valve");
        Assert.Equal(BuildReason.NotOnItsPlace, b.CheckMove(valve, new(8, 1, 8), 0).First);
        Assert.True(b.CheckMove(valve, new(4, 2, 5), 0).Ok);
        // A wrapped pipe is a steam pipe as well, a water pipe is none.
        Assert.True(b.Build(new BuildOrder(new BuildItem("wrapped_steam_pipe", new(9, 1, 9)), new BuildItem("water_pipe", new(11, 1, 9)))).Ok);
        Assert.True(b.Check("whistle", new(9, 2, 9)).Ok);
        Assert.Equal(BuildReason.NotOnItsPlace, b.Check("whistle", new(11, 2, 9)).First);
        Assert.True(b.Check("electric_heater", new(11, 2, 9)).Ok);

        // Half a firebox is not enough to sit on.
        Put(sim, "firebox", new(14, 1, 4));
        Assert.True(b.Sits("boiler", new(14, 2, 4)));
        Assert.False(b.Sits("boiler", new(15, 2, 4)));
        // Two deep: only on top.
        ushort water = sim.World.Materials.Id("water");
        foreach (int y in new[] { -1, 0 })
        {
            sim.World.SetSolid(new(4, y, 14), MaterialTable.Air);
            sim.World.SetFill(new(4, y, 14), water, 255);
        }
        Assert.False(b.Sits("well", new(4, 0, 14)));
        Assert.True(b.Check("well", new(4, 1, 14)).Ok);
        sim.World.SetFill(new(4, 1, 14), water, 40); // a little over the brim
        Assert.True(b.Check("well", new(4, 1, 14)).Ok);

        // A plan waits for it.
        var site = b.Build(new BuildOrder(new BuildItem("whistle", new(18, 2, 4))) { AsPlan = true }).Sites[0];
        while (site.Done < site.Units) Assert.True(b.WorkAt(site).IsNone);
        Assert.Equal(BuildReason.NotOnItsPlace, site.Blocked);
        Assert.True(b.Build(new BuildOrder(new BuildItem("steam_pipe", new(18, 1, 4)))).Ok);
        sim.Steps(1);
        Assert.Empty(b.Sites);

        // Taken down with what it sat on it comes back, whatever comes first.
        Assert.True(b.TakeDown(new[] { b.ThingOf(valve)!, b.ThingOf(sim.Entities.All.First(e => e.Def.Name == "boiler"))! }).Ok);
        Assert.True(b.Undo().IsNone);
        Assert.Throws<ArgumentException>(() => b.Add(new BuildDef("nowhere", BuildForm.Stands, "box") { OnlyThere = true }));
        Assert.Throws<ArgumentException>(() => b.Add(new BuildDef("a pipe on it", BuildForm.Pipe, "wire") { SitsOn = new[] { "box" } }));
    }

    [Fact]
    public void What_hangs_in_a_pipe_stays_up_when_it_is_turned()
    {
        var sim = Yard();
        var pump = Put(sim, "hand_pump", new(6, 3, 6));
        Assert.True(sim.Building.Move(pump, pump.Cell, 2).Ok);
        Assert.Equal((new Int3(6, 3, 6), 2), (pump.Cell, pump.Rotation));
        Assert.True(sim.Building.Undo().IsNone);
        Assert.Equal((new Int3(6, 3, 6), 0), (pump.Cell, pump.Rotation));
    }

    [Fact]
    public void Coal_brought_to_the_firebox_burns_and_the_pan_takes_the_ash()
    {
        var sim = Yard();
        var fire = Put(sim, "firebox", new(10, 1, 10), 1);
        Put(sim, "boiler", new(10, 2, 10), 1);
        Put(sim, "safety_valve", new(10, 3, 10));
        // Turned to the east its first cell is the one at the back on that side.
        var pan = Put(sim, "ash_pan", new(12, 1, 10));
        ushort kind = sim.Networks.Catalog.KindId("boiler");
        Assert.Equal(1000, sim.Networks.Put(new(10, 2, 10), kind, "water", 1000));
        sim.Machines.Put(fire, sim.Good("coal"), 5);
        sim.Steps(1500);
        Assert.True(sim.Networks.StateAt(new(10, 2, 10), kind).Celsius > 100, $"{sim.Networks.StateAt(new(10, 2, 10), kind)}");
        Assert.Equal(1, sim.Machines.CountOf(pan, sim.Good("ash")));
        var agent = sim.Spawn("a", new Int3(9, 1, 10));
        Assert.Equal(InteractResult.Done, sim.Interact(agent, fire, PlantHands.OpenLess));
        Assert.Equal(750, sim.Machines.Of(fire)!.Node!.Opening);
    }

    /// <summary>A game sets machines on its map that it does not sell. They are joined to pipes and shafts like any other, and whoever draws them has to know where.</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void What_nobody_can_build_has_connections_too(int rotation)
    {
        var (sold, given) = (Yard(), new Simulation(PlantWorld.Hall()));
        PlantMachines.AddTo(sold);
        PlantMachines.AddTo(given, ash: null, build: _ => null);
        var at = new Int3(6, 1, 6);
        foreach (string name in new[] { "generator", "steam_valve" })
        {
            var e = given.Entities.Spawn(name, at, rotation)!;
            Assert.Null(given.Building.ThingOf(e));
            Assert.Empty(given.Building.Connections(name, at, rotation));
            var ends = given.Building.Connections(e);
            Assert.NotEmpty(ends);
            Assert.Equal(sold.Building.Connections(name, at, rotation), ends);
            Assert.All(ends, c => Assert.False(c.Joined));
            var end = ends.First(c => !c.World);
            given.Networks.AddSegment(end.Beyond, given.Networks.Catalog.KindId(name == "generator" ? PlantKit.Shaft.Name : PlantKit.SteamPipe.Name));
            Assert.True(given.Building.Connections(e).First(c => c.Beyond == end.Beyond).Joined);
            given.Entities.Remove(e);
        }
    }
}
