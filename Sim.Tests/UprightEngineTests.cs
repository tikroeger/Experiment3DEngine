using Sim;
using Sim.Levels;
using Steam;

namespace Sim.Tests;

/// <summary>
/// The upright engine (<see cref="LargeMachines.UprightType"/>) in the house it was made for, the mill of the steam game: it stands in the cellar in front of the engine floor, over the foot of the stairs, and is oiled from up there.
/// </summary>
public class UprightEngineTests
{
    /// <summary>Its lowest corner in the mill: on the ground it takes x 4 to 6 and z 11 to 12, and its front bearing is over the stairs at (5, 5, 10).</summary>
    private static readonly Int3 Place = new(4, 1, 10), Edge = new(5, 5, 9), BearingAt = new(5, 5, 10), SteamAt = new(7, 2, 11), ShaftAt = new(5, 6, 10), Boiler = new(10, 2, 12);
    private static readonly Int3[] Steam = { SteamAt, new(7, 4, 11), new(7, 4, 12), new(12, 4, 12) }, Shaft = { ShaftAt, new(5, 11, 10), new(5, 11, 3) };

    /// <summary>The map as it is in the game, or, as long as that is not there, its cells and pipes as they were when this was written.</summary>
    private static string Map()
    {
        string path = Path.Combine(LevelSupport.LevelsFolder(), "steam-mill.level");
        return File.Exists(path) ? File.ReadAllText(path) : Copy;
    }

    private static Simulation Mill(bool upright = true, Func<BuildDef, BuildDef?>? build = null)
    {
        var map = LevelReader.Read(Map(), new LevelReadOptions { Materials = MaterialTables.CreateFlammable(), NewWorld = m => new World(m, SteamDefs.Entities()) });
        var sim = new Simulation(map.World);
        SteamDefs.AddTo(sim, SteamLevel.Read("steam-yard"), name => name == LargeMachines.Upright ? null : 1); // here it is put in below
        if (upright) LargeMachines.AddUprightTo(sim, build);
        sim.Machines.Faults.Add(PlantFaults.DryBearing with { On = upright ? new[] { SteamDefs.SmallEngine, LargeMachines.Upright } : new[] { SteamDefs.SmallEngine } });
        Assert.Empty(LevelPlant.Spawn(sim, map));
        return sim;
    }

    /// <summary>A run of pipe or shaft over its corners, as the hand of a player lays it.</summary>
    private static void Lay(Simulation sim, string kind, params Int3[] corners)
    {
        var items = corners.Zip(corners.Skip(1)).SelectMany(c => sim.Building.Line(kind, c.First, c.Second, 0)).DistinctBy(i => i.Cell).ToList();
        var check = sim.Building.Build(new BuildOrder(items));
        Assert.True(check.Ok, $"{kind}: {check.First}");
    }

    private static Entity Built(Simulation sim)
    {
        var engine = PlantBuildTests.Put(sim, LargeMachines.Upright, Place);
        Lay(sim, "steam_pipe", Steam);
        Lay(sim, "shaft", Shaft);
        return engine;
    }

    /// <summary>The set "boiler" of the game: the second one in the cellar, beside the first, with which it is one.</summary>
    private static Entity SecondBoiler(Simulation sim)
    {
        var fire = PlantBuildTests.Put(sim, "firebox", new(8, 1, 12), 2);
        PlantBuildTests.Put(sim, "boiler", new(8, 2, 12));
        PlantBuildTests.Put(sim, "ash_pan", new(9, 1, 14));
        PlantBuildTests.Put(sim, "safety_valve", new(8, 3, 13));
        return fire;
    }

    private static Entity Named(Simulation sim, string name) => sim.Entities.All.Single(e => e.Get(InstrumentKeys.Name).ToString() == name);
    private static NetworkNode Node(Simulation sim, Entity e) => sim.Machines.Of(e)!.Node!;
    private static NetworkState At(Simulation sim, Int3 cell, string kind) => sim.Networks.StateAt(cell, sim.Networks.Catalog.KindId(kind));

    private static void Work(Simulation sim, Agent a, int most = 6000)
    {
        for (int i = 0; i < most && (a.Job != null || a.Moving); i++) sim.Step();
        Assert.True(a.Job == null && !a.Moving, $"{a.Name} is still at it, at {a.Cell}");
    }

    private static int StepsTo(Simulation sim, Agent a, Int3 to, Action? each = null)
    {
        var order = sim.OrderMove(a, to);
        Assert.True(order.Accepted, $"{a.Name} to {to}: {order.Why}");
        int steps = 0;
        for (; steps < 6000 && a.Moving; steps++) { sim.Step(); each?.Invoke(); }
        Assert.Equal(to, a.Cell);
        return steps;
    }

    [Fact]
    public void ItIsBoughtForItsPlaceAndGivenBack()
    {
        var sim = Mill(build: d => d with { Cost = new GoodsAmount[] { new(SteamDefs.Crowns, 90) }, Refund = 50 });
        var purse = new Purse { Cents = 8000 };
        sim.Building.Funds = purse;
        Assert.Equal(BuildReason.TooExpensive, sim.Building.Check(LargeMachines.Upright, Place).First);
        purse.Cents = 10_000;
        var engine = PlantBuildTests.Put(sim, LargeMachines.Upright, Place);
        Assert.Equal(1000, purse.Cents);
        var cells = sim.Entities.CellsOf(engine);
        Assert.Equal((1, 6), (cells.Min(c => c.Y), cells.Max(c => c.Y)));
        // All of it stands in the free place, but for the bearing.
        Assert.Equal(BearingAt, Assert.Single(cells, c => c is not { X: >= 3 and <= 10, Z: >= 11 and <= 14 }));
        Assert.Equal(6, cells.Count(c => c.Y == 1));
        Assert.True(sim.Building.TakeDown(sim.Building.At(new(5, 6, 11))).Ok);
        Assert.Equal(5500, purse.Cents);
        // Any nearer to the wall it would stand in the steps.
        Assert.False(sim.Building.Check(LargeMachines.Upright, Place with { Z = Place.Z - 1 }).Ok);
    }

    [Fact]
    public void TheBearingIsOiledFromTheUpperFloorAndTheThrottleWorkedInTheCellar()
    {
        var sim = Mill();
        var engine = Built(sim);
        Assert.All(sim.WorkPlacesOf(engine), p => Assert.Equal(WorkPlaceState.Reached, p.State));
        Assert.Equal(2, sim.WorkPlacesOf(engine).Count);
        Assert.Equal(new[] { Edge }, sim.InteractionSpots(engine, JobNames.Mend, "dry_bearing"));
        Assert.All(sim.InteractionSpots(engine, PlantHands.OpenLess), c => Assert.Equal(1, c.Y));

        var up = sim.Spawn("up", new(12, 5, 8));
        var down = sim.Spawn("down", new(8, 1, 15));
        up.CanClimb = down.CanClimb = true;
        foreach (var fitter in new[] { up, down })
        {
            Assert.True(sim.Machines.Faults.Set(engine, "dry_bearing", 500));
            Assert.True(sim.OrderWork(fitter, JobNames.Mend, engine, data: "dry_bearing").Accepted);
            Work(sim, fitter);
            Assert.Equal(0, sim.Machines.Faults.Value(engine, "dry_bearing"));
            Assert.Equal(Edge, fitter.Cell); // whoever comes from the cellar goes up for it
            StepsTo(sim, fitter, fitter == up ? new(12, 5, 8) : new(8, 1, 15));
        }
        int was = Node(sim, engine).Opening;
        Assert.True(sim.OrderInteract(up, engine, PlantHands.OpenLess).Accepted);
        Work(sim, up);
        Assert.True(Node(sim, engine).Opening < was);
        Assert.Equal(1, up.Cell.Y); // and whoever is above comes down
        // With the stairs shut nobody in the cellar oils it, nor shuts anybody on the upper floor the throttle.
        for (int y = 4; y <= 6; y++) sim.World.SetSolid(new(8, y, 10), sim.World.Materials.Id("stone"));
        StepsTo(sim, down, new(3, 1, 14));
        Assert.True(sim.Machines.Faults.Set(engine, "dry_bearing", 500));
        Assert.Equal(Reason.WorkPlaceOutOfReach, sim.OrderWork(down, JobNames.Mend, engine, data: "dry_bearing").Why);
    }

    /// <summary>The stairs go through under the bearing, for empty hands and for full ones, there and back, and as fast as before.</summary>
    [Fact]
    public void TheStairsUnderTheBearingStayFreeForWhoeverCarriesCoal()
    {
        var times = new List<int>();
        foreach (bool stands in new[] { false, true })
        {
            var sim = Mill();
            if (stands) { Built(sim); SecondBoiler(sim); }
            var stoker = sim.Spawn("s", new(3, 1, 13));
            foreach (bool loaded in new[] { false, true })
            {
                if (loaded)
                {
                    var coal = sim.Entities.Spawn("coal", new(3, 1, 13))!;
                    Assert.True(sim.OrderInteract(stoker, coal, VerbNames.Take).Accepted);
                    Work(sim, stoker);
                }
                Assert.Equal(loaded, sim.Entities.CarriedWeight(stoker) > 0);
                var under = new HashSet<Int3>();
                times.Add(StepsTo(sim, stoker, Edge, () => under.Add(stoker.Cell)));
                Assert.Contains(under, c => c is { X: 5, Z: 10 }); // right under it
                times.Add(StepsTo(sim, stoker, new(3, 1, 13)));
            }
        }
        Assert.Equal(times.Take(4), times.Skip(4));
    }

    /// <summary>What wants up to so much of rotation in a step, somewhere on the line shaft, and slows it down if it does not get it.</summary>
    private static NetworkNode Load(Simulation sim, int most, int x) =>
        sim.Networks.AddNode(new NetworkNodeDef("load", most, NetworkPortDef.In(PlantKit.Rotation, 1) with { From = 150, Full = 200 }), new(x, 11, 2));

    /// <summary>So much a step of the networks, of which there are ten in a second of sixty steps.</summary>
    private static (double Strokes, double Got) Rate(Simulation sim, Entity engine, NetworkNode load, int seconds, Action? each = null)
    {
        long strokes = Node(sim, engine).TotalCycles, got = load.TotalCycles;
        for (int i = 0; i < seconds * 60; i++) { each?.Invoke(); sim.Step(); }
        return ((Node(sim, engine).TotalCycles - strokes) / (seconds * 10.0), (load.TotalCycles - got) / (seconds * 10.0));
    }

    /// <summary>With 3 bar in the riser it makes 40 of 24. The shafts take some two of that, wherever on the line shaft one asks; up to 34 there it holds its 300 turns.</summary>
    [Theory]
    [InlineData(5)]
    [InlineData(17)]
    public void AtThreeBarItGivesFortyOutOfTwentyFour(int x)
    {
        foreach (int wanted in new[] { 34, 40 })
        {
            var sim = Mill();
            var engine = Built(sim);
            Node(sim, Named(sim, "engine")).Opening = 0;
            sim.Networks.AddNode(new NetworkNodeDef("steam", 60, NetworkPortDef.Out(PlantKit.Steam, 1) with { UpTo = 300 }), new(13, 4, 12));
            var load = Load(sim, wanted, x);
            Rate(sim, engine, load, 120);
            var (strokes, got) = Rate(sim, engine, load, 30);
            int turns = At(sim, new(x, 11, 2), "shaft").Speed;
            if (wanted == 34)
            {
                Assert.Equal(34, got, 0.1);
                Assert.InRange(turns, 295, 300);
            }
            else
            {
                Assert.InRange(strokes, 7.9, 8.0); // of 3 of steam, for 5 of rotation
                Assert.InRange(got, 37, 38);
            }
        }
    }

    /// <summary>
    /// From 3 bar on, with the boiler kept filled. One fire boils for some 15 of rotation and no more, two for 30: with two boilers there is all it can give for a minute, and 24 for as long as one likes, at 300 turns.
    /// </summary>
    [Fact]
    public void WithOneFireItGivesFifteenAndWithTwoThirty()
    {
        foreach (var (boilers, wanted) in new[] { (1, 40), (2, 40), (2, 24) })
        {
            var sim = Mill();
            var engine = Built(sim);
            var fires = new List<Entity> { Named(sim, "fire") };
            if (boilers == 2) fires.Add(SecondBoiler(sim));
            Node(sim, Named(sim, "engine")).Opening = 0;
            Node(sim, Named(sim, "main")).Opening = 1000;
            Node(sim, engine).Opening = 0;
            var (net, coal) = (sim.Networks, sim.World.EntityDefs["coal"]);
            ushort vessel = net.Catalog.KindId("boiler");
            net.Put(Boiler, vessel, PlantKit.Water, 1000 * boilers, 100);
            var load = Load(sim, wanted, 9);
            void Tend()
            {
                foreach (var fire in fires)
                {
                    if (sim.Machines.CountOf(fire, coal) < 2) sim.Machines.Put(fire, coal, 2);
                    Node(sim, fire).Opening = 1000;
                }
                if (net.StateAt(Boiler, vessel).Level < 600) net.Put(Boiler, vessel, PlantKit.Water, 10, 12);
            }
            for (int i = 0; i < 9000 && net.StateAt(Boiler, vessel).Pressure < 300; i++) { Tend(); sim.Step(); }
            Assert.True(net.StateAt(Boiler, vessel).Pressure >= 300);
            Node(sim, engine).Opening = 1000;
            Rate(sim, engine, load, 5, Tend); // the wheel begins to turn
            var first = Rate(sim, engine, load, 15, Tend);
            Rate(sim, engine, load, 150, Tend);
            var then = Rate(sim, engine, load, 60, Tend);
            if (boilers == 1)
            {
                Assert.InRange(then.Strokes * 5, 14, 16);
                Assert.InRange(then.Got, 13, 15);
            }
            else
            {
                Assert.InRange(first.Strokes, 7.9, 8.1);
                if (wanted == 40) Assert.InRange(then.Got, 28, 30);
                else
                {
                    Assert.Equal(24, then.Got, 0.1);
                    Assert.InRange(At(sim, ShaftAt, "shaft").Speed, 295, 300);
                    Assert.True(net.StateAt(Boiler, vessel).Pressure > 200);
                }
            }
        }
    }

    [Fact]
    public void ItIsSavedAndGoesOnAsItWas()
    {
        var sim = Mill();
        var engine = Built(sim);
        engine.Set(InstrumentKeys.Name, "engine_2");
        var (net, vessel) = (sim.Networks, sim.Networks.Catalog.KindId("boiler"));
        net.Put(Boiler, vessel, PlantKit.Water, 1000, 100);
        var fire = Named(sim, "fire");
        sim.Machines.Put(fire, sim.World.EntityDefs["coal"], 6);
        Node(sim, fire).Opening = 1000;
        Node(sim, Named(sim, "main")).Opening = 1000;
        Node(sim, engine).Opening = 700;
        Assert.True(sim.Machines.Faults.Set(engine, "dry_bearing", 300));
        for (int i = 0; i < 9000 && At(sim, ShaftAt, "shaft").Speed < 100; i++) sim.Step();
        Assert.True(At(sim, ShaftAt, "shaft").Speed >= 100);
        var file = PlantWorld.Bytes(sim);
        var other = Mill();
        WorldSerializer.LoadInto(other.World, new MemoryStream(file));
        Assert.Equal(file, PlantWorld.Bytes(other));
        var again = Named(other, "engine_2");
        Assert.Equal((Place, 700), (again.Cell, Node(other, again).Opening));
        Assert.Equal(new[] { Edge }, other.InteractionSpots(again, JobNames.Mend, "dry_bearing"));
        for (int i = 0; i < 600; i++) { sim.Step(); other.Step(); }
        Assert.Equal(PlantWorld.Bytes(sim), PlantWorld.Bytes(other));
    }

    /// <summary>It is asked for by itself: the two others bring it into no save, nor does it bring them. However it is turned, it is oiled from the front, 4 m up.</summary>
    [Fact]
    public void OnlyWhoAsksForItHasItAndItCanBeTurned()
    {
        Assert.False(WorkPlaceTests.Hall().World.EntityDefs.TryGet(LargeMachines.Upright, out _));
        Assert.False(Mill().World.EntityDefs.TryGet(LargeMachines.Engine, out _));
        for (int turn = 0; turn < 4; turn++)
        {
            var sim = PlantBuildTests.Yard();
            LargeMachines.AddUprightTo(sim);
            PlantFaults.AddTo(sim);
            var at = new Int3(8, 1, 8);
            Int3 Cell(int x, int y, int z) => at + Turning.Cell(new(x, y, z), LargeMachines.UprightType.Size, turn);
            var engine = PlantBuildTests.Put(sim, LargeMachines.Upright, at, turn);
            Assert.Equal(new[] { LargeMachines.Bearing }, sim.WorkPlacesOutOfReach().Select(p => p.Place.Name));
            var front = Cell(1, 4, -1);
            sim.World.SetFace(front, Axis.Y, sim.World.Materials.Id("wood"));
            Assert.Equal(new[] { front }, sim.InteractionSpots(engine, JobNames.Mend, "dry_bearing"));
            Assert.True(Nav.IsStandable(sim.World, Cell(1, 0, 0))); // under the bracket
        }
    }

    /// <summary>Levels/steam-mill.level of the steam game, without its words. Not looked at any more as soon as that is there; then it can go.</summary>
    private const string Copy = """
        level 1
        name "Monday morning"
        size 34 17 24
        ambient 12
        material cobble kind=solid color=0.36,0.33,0.31
        material yard_brick kind=solid color=0.44,0.17,0.11
        material hall_tile kind=solid color=0.27,0.095,0.070
        material hall_boards kind=solid color=0.34,0.21,0.12
        material stokehold kind=solid color=0.30,0.20,0.165
        legend
        c = solid cobble
        d = solid stokehold
        b = solid yard_brick
        t = solid hall_tile
        o = solid hall_boards
        end
        box c 0,0,0..33,0,23
        box d 2,0,10..20,0,15
        box b 2,1,1..20,3,9
        box t 2,4,1..20,4,9
        box b 2,5,1..20,7,4
        box o 2,8,1..20,8,4
        stairs yard_brick 3,1,10 e 8
        stairs yard_brick 13,5,5 e 8
        object firebox 10,1,12 facing=s name=fire
        object boiler 10,2,12
        object ash_pan 11,1,14 name=pan
        object pressure_gauge 11,2,14 facing=n name=boiler
        object water_glass 10,2,14 facing=n name=glass
        object old_safety_valve 10,3,13 name=safety
        object steam_valve 12,2,12 name=main
        object steam_pipe 13,2,12 up=6
        object steam_pipe 13,7,11 facing=n length=4
        object steam_pipe 13,5,7 up=3
        object steam_trap 13,5,6 facing=w name=trap
        object small_engine 14,5,7 name=engine
        object shaft 16,5,7 facing=e length=1
        object shaft 17,5,7 up=7
        object shaft 17,11,6 facing=n length=4
        object shaft 5,11,2 facing=e length=13
        box b 12,1,13
        object town_main 14,1,13 name=town
        object town_main 10,5,5 name=town_2
        object water_pipe 13,1,13 up=2
        object steam_pump 12,2,13 facing=s name=pump
        object water_pipe 13,1,12
        object water_pipe 13,1,11
        object water_pipe 13,1,10
        object water_pipe 13,2,10
        object water_pipe 12,2,10
        object water_pipe 11,2,10
        object filling_cock 11,2,11 facing=e name=cock
        object box 13,1,15 name=coal stock=coal:90
        object box 17,1,14 name=ashes
        marker foreman 15,1,15
        marker stoker 10,1,15
        marker fitter 11,5,8
        marker boiler 10,2,12
        """;
}
