using Sim;
using Sim.Levels;
using static Sim.Tests.PlantWorld;

namespace Sim.Tests;

public class MachineTests
{
    private static void Motor(Simulation sim, Int3 shaftFrom, int length)
    {
        ushort shaft = sim.Networks.Catalog.KindId("shaft");
        for (int i = 0; i < length; i++) Assert.True(sim.Networks.AddSegment(shaftFrom + new Int3(i, 0, 0), shaft, NetworkSides.AlongX));
        sim.Networks.AddNode(MotorNode, shaftFrom);
    }

    private static Entity Press(Simulation sim, Int3? at = null, string recipe = "plates")
    {
        var press = sim.Entities.Spawn("press", at ?? new(10, 1, 10))!;
        sim.Machines.Choose(press, recipe);
        return press;
    }

    [Fact]
    public void A_machine_works_by_its_recipe_and_says_what_it_waits_for()
    {
        var sim = New();
        var press = Press(sim);
        var m = sim.Machines.Of(press)!;
        sim.Steps(1);
        Assert.Equal((MachineStatus.Waits, "ore"), (m.Status, m.For));

        Assert.Equal(4, sim.Machines.Put(press, sim.Good("ore"), 100)); // enough for two runs
        sim.Steps(1);
        Assert.Equal((MachineStatus.Waits, "rotation"), (m.Status, m.For));
        Assert.Equal("plates", m.Running!.Name);

        Motor(sim, new(6, 1, 11), 4); // up to the middle of its west side
        sim.Steps(2);
        Assert.True(m.Runs);
        Assert.True(m.Node!.Connected(0));
        int from = m.Progress;
        sim.Steps(3);
        Assert.Equal(from + 3, m.Progress);
        sim.Steps(20);
        Assert.Equal(2, m.RunsDone);
        Assert.Equal(2, sim.Machines.CountOf(press, sim.Good("plate")));
        Assert.Equal((MachineStatus.Blocked, "plate"), (m.Status, m.For));
        Assert.Equal(new GoodsLedger(2, 0, 0, 0), sim.Machines.Ledger(sim.Good("plate")));
        Assert.Equal(4, sim.Machines.Ledger(sim.Good("ore")).Used);
    }

    [Fact]
    public void A_by_product_comes_with_every_third_run()
    {
        var sim = New();
        var press = Press(sim);
        Motor(sim, new(6, 1, 11), 4);
        for (int i = 0; i < 100; i++)
        {
            sim.Machines.Put(press, sim.Good("ore"), 2);
            sim.Machines.Take(press, sim.Good("plate"), 5);
            sim.Steps(2);
        }
        var runs = sim.Machines.Of(press)!.RunsDone;
        Assert.True(runs >= 6);
        // Nobody takes the slag away: after two of them it is blocked.
        Assert.Equal(6, runs);
        Assert.Equal("slag", sim.Machines.Of(press)!.For);
        sim.Machines.Take(press, sim.Good("slag"), 1);
        sim.Steps(2);
        Assert.True(sim.Machines.Of(press)!.Runs);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Connections_turn_with_the_machine(int rotation)
    {
        var sim = New();
        var engine = sim.Entities.Spawn("engine", new(10, 1, 10), rotation)!;
        var size = engine.Def.Size;
        var steam = engine.Cell + Turning.Cell(new(0, 0, -1), size, rotation);
        var shaftCell = engine.Cell + Turning.Cell(new(3, 0, 1), size, rotation);
        ushort pipe = sim.Networks.Catalog.KindId("steam pipe"), shaft = sim.Networks.Catalog.KindId("shaft");
        Assert.True(sim.Networks.AddSegment(steam, pipe));
        Assert.True(sim.Networks.AddSegment(shaftCell, shaft));
        sim.Networks.AddNode(BoilerNode, steam);
        sim.Networks.AddNode(new NetworkNodeDef("load", 30, NetworkPortDef.In("rotation", 1)), shaftCell);
        sim.Steps(10);
        var m = sim.Machines.Of(engine)!;
        Assert.True(m.Runs, m.ToString());
        Assert.True(m.Node!.Connected(0) && m.Node.Connected(1));
        Assert.Equal(2, sim.Networks.NetworkStatsAt(steam, pipe).Segments);

        // Nothing joins it from another side than the one it has.
        Assert.True(sim.Networks.AddSegment(engine.Cell + Turning.Cell(new(-1, 0, 0), size, rotation), pipe));
        Assert.Equal(2, sim.Networks.NetworkCount - 1);
    }

    [Fact]
    public void Moving_takes_the_pipes_off_and_keeps_what_is_inside()
    {
        var sim = New();
        var press = Press(sim);
        Motor(sim, new(6, 1, 11), 4);
        sim.Machines.Put(press, sim.Good("ore"), 4);
        sim.Steps(5);
        var m = sim.Machines.Of(press)!;
        int progress = m.Progress, segments = sim.Networks.SegmentCount;
        Assert.True(sim.Entities.PlaceInCells(press, new(10, 1, 20), 1));
        Assert.Same(m, sim.Machines.Of(press));
        Assert.Equal(segments, sim.Networks.SegmentCount); // its own piece went along
        Assert.Equal(0, sim.Networks.LeakCount);
        Assert.Equal(progress, m.Progress);
        sim.Steps(5);
        Assert.Equal("rotation", m.For);
        Assert.Equal(4, All(sim, "ore"));
        Assert.True(sim.Entities.PlaceInCells(press, new(10, 1, 10)));
        sim.Steps(30);
        Assert.Equal(2, m.RunsDone);
    }

    [Fact]
    public void A_machine_that_is_gone_leaves_its_goods_and_no_pipe()
    {
        var sim = New();
        var press = Press(sim);
        Motor(sim, new(6, 1, 11), 4);
        sim.Machines.Put(press, sim.Good("ore"), 4);
        sim.Steps(5);
        sim.Entities.Remove(press);
        Assert.Empty(sim.Machines.All);
        Assert.Equal(4, sim.Networks.SegmentCount);
        var ore = Assert.Single(sim.Entities.At(new(10, 1, 10)));
        Assert.Equal(("ore", 4), (ore.Def.Name, sim.Entities.CountOf(ore))); // those of the run under way as well
    }

    [Fact]
    public void A_destroyed_machine_leaves_open_pipes_and_tells()
    {
        var sim = New();
        ushort pipe = sim.Networks.Catalog.KindId("steam pipe");
        var engine = sim.Entities.Spawn("engine", new(10, 1, 10))!;
        for (int z = 9; z > 5; z--) sim.Networks.AddSegment(new(10, 1, z), pipe);
        var torn = new List<Int3>();
        sim.Networks.SegmentDestroyed += s => { torn.Add(s.Cell); Bytes(sim); };
        Assert.False(sim.Machines.Hit(engine, 99));
        Assert.True(sim.Machines.Hit(engine, 1));
        Assert.Equal(MachineStatus.Broken, sim.Machines.Of(engine)!.Status);
        sim.Machines.Destroy(engine);
        Assert.Contains(new Int3(10, 1, 10), torn);
        Assert.Equal(1, sim.Networks.LeakCount);
        Assert.Equal(4, sim.Networks.SegmentCount);
    }

    [Fact]
    public void Off_broken_and_mended()
    {
        var sim = New();
        var press = Press(sim);
        var m = sim.Machines.Of(press)!;
        var told = new List<string>();
        sim.Machines.StatusChanged += x => told.Add($"{x.Status} {x.For}".Trim());
        sim.Machines.Switch(press, false);
        sim.Steps(1);
        sim.Machines.Switch(press, true);
        sim.Steps(1);
        Assert.True(sim.Machines.Hit(press, 1000));
        Assert.Equal(40, m.Damage);
        sim.Steps(2);
        Assert.Equal(new[] { "Off", "Waits ore", "Broken" }, told);

        var smith = sim.Spawn("smith", new(9, 1, 9));
        Assert.True(sim.OrderWork(smith, JobNames.Repair, press));
        for (int i = 0; i < 600 && smith.Job != null; i++) sim.Step();
        Assert.Equal((0, false), (m.Damage, m.Broken));
        sim.Steps(1);
        Assert.Equal("ore", m.For);
        Assert.Equal(Reason.NothingToDo, sim.OrderWork(smith, JobNames.Repair, press).Why);
    }

    [Fact]
    public void People_feed_it_and_empty_it_by_hand()
    {
        var sim = New();
        var smelter = sim.Entities.Spawn("smelter", new(10, 1, 10))!;
        var hand = sim.Spawn("hand", new(5, 1, 5));
        sim.Entities.SpawnStack(sim.Good("ore"), new(5, 1, 6), 20);
        sim.Entities.SpawnStack(sim.Good("coal"), new(6, 1, 5), 5);
        foreach (string good in new[] { "ore", "coal" })
        {
            var stack = sim.Entities.All.First(e => e.Def.Name == good);
            Do(sim.OrderInteract(hand, stack, VerbNames.Take));
            Do(sim.OrderWork(hand, JobNames.Load, smelter, stack));
        }
        Assert.Equal(18, sim.Entities.CountOf(sim.Entities.HeldBy(hand).First(e => e.Def.Name == "ore")));
        sim.Steps(20);
        Do(sim.OrderWork(hand, JobNames.Unload, smelter, data: "plate:1"));
        Do(sim.OrderInteract(hand, smelter, VerbNames.Unload));
        var plates = sim.Entities.HeldBy(hand).Single(e => e.Def.Name == "plate"); // on top of the first
        Assert.Equal(2, sim.Entities.CountOf(plates));
        Assert.Equal(Reason.WrongGoods, sim.OrderWork(hand, JobNames.Load, smelter, plates).Why);
        Assert.Equal((18L, 3L, 2L), (All(sim, "ore"), All(sim, "coal"), All(sim, "plate")));

        void Do(OrderResult order)
        {
            Assert.True(order, order.ToString());
            for (int i = 0; i < 2000 && hand.Job != null; i++) sim.Step();
            Assert.Null(hand.Job);
        }
    }

    [Fact]
    public void Nobody_carries_more_than_he_can()
    {
        var sim = New();
        var box = sim.Entities.Spawn("box", new(10, 1, 10))!;
        sim.Machines.Put(box, sim.Good("gear"), 40);
        var hand = sim.Spawn("hand", new(9, 1, 10));
        hand.CarryCapacity = 25;
        for (int trip = 0; trip < 3; trip++)
        {
            sim.OrderWork(hand, JobNames.Unload, box, data: "gear");
            for (int i = 0; i < 200 && hand.Job != null; i++) sim.Step();
        }
        Assert.Equal(12, sim.Entities.HeldBy(hand).Sum(sim.Entities.CountOf)); // ten to a stack, two kilos each
        Assert.Equal(40, All(sim, "gear"));
    }

    [Fact]
    public void A_hopper_and_a_chute_turn_coal_to_goods_and_back_without_loss()
    {
        var sim = New();
        ushort coal = sim.World.Materials.Id("coal");
        var hopper = sim.Entities.Spawn("hopper", new(5, 1, 5))!;
        foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) sim.World.SetSolidBox(new(5 + dx, 1, 5 + dz), new(5 + dx, 4, 5 + dz), sim.World.Materials.Id("stone"));
        sim.World.SetFill(new(5, 2, 5), coal, 255);
        sim.World.SetFill(new(5, 3, 5), coal, 200);
        sim.Steps(40);
        Assert.Equal(455 / 51, sim.Machines.CountOf(hopper, sim.Good("coal")));
        Assert.Equal(455, Loose(sim) + 8 * 51 + sim.Machines.Of(hopper)!.LooseIn);

        var chute = sim.Entities.Spawn("chute", new(15, 1, 15), 1)!; // pours to the east
        sim.Machines.Take(hopper, sim.Good("coal"), 8);
        Assert.Equal(8, sim.Machines.Put(chute, sim.Good("coal"), 8));
        sim.Steps(60);
        Assert.Equal(455, Loose(sim) + sim.Machines.Of(hopper)!.LooseIn);
        Assert.True(sim.World.GetFill(new(16, 1, 15)).Amt > 0);

        long Loose(Simulation s) => s.World.Chunks.Values.Sum(c => Enumerable.Range(0, Chunk.Volume).Sum(i => c.FillMat[i] == coal ? (long)c.FillAmt[i] : 0));
    }

    [Fact]
    public void A_hopper_and_a_chute_that_go_leave_the_loose_part_of_a_piece()
    {
        var sim = New();
        ushort coal = sim.World.Materials.Id("coal");
        var hopper = sim.Entities.Spawn("hopper", new(5, 1, 5))!;
        sim.World.SetFill(new(5, 1, 5), coal, 130);
        var chute = sim.Entities.Spawn("chute", new(15, 1, 15))!;
        sim.Machines.Put(chute, sim.Good("coal"), 1);
        sim.Steps(1);
        Assert.Equal((40, 21), (sim.Machines.Of(hopper)!.LooseIn, sim.Machines.Of(chute)!.LooseOut));
        Assert.Equal(130 + 51, Loose());
        sim.Entities.Remove(hopper);
        sim.Machines.Destroy(chute);
        Assert.Empty(sim.Machines.All);
        Assert.Equal(130 + 51, sim.World.Chunks.Values.Sum(c => Enumerable.Range(0, Chunk.Volume).Sum(i => c.FillMat[i] == coal ? (long)c.FillAmt[i] : 0)));

        long Loose() => sim.World.Chunks.Values.Sum(c => Enumerable.Range(0, Chunk.Volume).Sum(i => c.FillMat[i] == coal ? (long)c.FillAmt[i] : 0))
            + sim.Machines.All.Sum(m => m.LooseIn + m.LooseOut);
    }

    [Fact]
    public void A_crate_with_something_in_it_is_not_counted_among_crates()
    {
        var sim = New();
        var crate = sim.Entities.Spawn("crate", new(5, 1, 5))!;
        var box = sim.Entities.Spawn("box", new(8, 1, 5))!;
        Assert.True(sim.Entities.IsPlainGoods(crate));
        sim.Machines.Put(crate, sim.Good("ore"), 7);
        Assert.False(sim.Entities.IsPlainGoods(crate));

        // Nobody puts it into a box, and carried about it keeps what it holds.
        var hand = sim.Spawn("hand", new(6, 1, 5));
        Assert.True(sim.Entities.GiveTo(hand, crate));
        Assert.Equal(Reason.WrongGoods, sim.OrderWork(hand, JobNames.Load, box, crate).Why);
        sim.Steps(5);
        Assert.True(sim.Entities.PlaceInCells(crate, new(5, 1, 8)));
        Assert.Equal(7, sim.Machines.CountOf(crate, sim.Good("ore")));

        // A file knows it as well, before the machines have had a step.
        var other = Load(Bytes(sim));
        Assert.False(other.Entities.IsPlainGoods(other.Entities.Get(crate.Id)!));
        Assert.True(sim.Entities.GiveTo(hand, crate));
        sim.Machines.Take(crate, sim.Good("ore"), 7);
        Assert.True(sim.OrderWork(hand, JobNames.Load, box, crate));
        sim.Steps(60);
        Assert.Equal(1, sim.Machines.CountOf(box, sim.Good("crate")));
    }

    /// <summary>Whoever saves because a stack is gone, in the middle of the step, has in the file what was made in it.</summary>
    [Fact]
    public void What_was_made_is_noted_before_anybody_is_told_anything()
    {
        var sim = New();
        var smelter = sim.Entities.Spawn("smelter", new(5, 1, 5))!;
        sim.Entities.Spawn("arm", new(10, 1, 10));
        sim.Entities.Spawn("box", new(10, 1, 9));
        int noted = 0, both = 0;
        sim.GoodsMadeNoted += (_, ever) => noted = (int)ever;
        sim.Entities.Removed += _ =>
        {
            int made = (int)sim.Machines.Ledger(sim.Good("plate")).Made;
            if (made > 0 && sim.Machines.Of(smelter)!.Progress == 0) both++;
            Assert.Equal(made, noted);
        };
        for (int i = 0; i < 120; i++)
        {
            sim.Machines.Put(smelter, sim.Good("ore"), 1);
            sim.Machines.Put(smelter, sim.Good("coal"), 1);
            sim.Machines.Take(smelter, sim.Good("plate"), 1);
            if (sim.Entities.At(new(10, 1, 11)).Count == 0) sim.Entities.SpawnStack(sim.Good("ore"), new(10, 1, 11), 1);
            sim.Steps(1);
        }
        Assert.True(both > 0);
    }

    /// <summary>A machine the game no longer makes, gone, with goods for which there is no place: the file stays one that can be read.</summary>
    [Fact]
    public void A_machine_without_a_definition_goes_cleanly()
    {
        var sim = New();
        sim.Machines.Put(Press(sim), sim.Good("ore"), 3);
        sim.Steps(1);
        var late = new Simulation(Hall());
        WorldSerializer.LoadInto(late.World, new MemoryStream(Bytes(sim)));
        late.Steps(2);
        late.World.SetSolidBox(new(8, 1, 8), new(14, 6, 14), late.World.Materials.Id("stone"));
        late.Entities.Remove(late.Entities.All.Single());
        late.Steps(2);
        Assert.Single(late.Machines.All); // it still holds the ore
        var again = new Simulation(Hall());
        WorldSerializer.LoadInto(again.World, new MemoryStream(Bytes(late)));
        again.World.SetSolidBox(new(8, 1, 8), new(14, 6, 14), 0);
        again.Steps(2);
        Assert.Empty(again.Machines.All);
        Assert.Equal(3, again.Entities.All.Sum(again.Entities.CountOf));
    }

    [Fact]
    public void Arms_feed_a_machine_from_a_box_and_take_away_what_it_makes()
    {
        var sim = New();
        Entity Put(string what, int x) => sim.Entities.Spawn(what, new(x, 1, 10), what == "arm" ? 1 : 0)!; // arms turned to the east
        var store = Put("box", 3);
        Put("arm", 4);
        var smelter = Put("smelter", 5); // two cells long
        var last = Put("arm", 7);
        var end = Put("box", 8);
        sim.Machines.Put(store, sim.Good("gear"), 3); // nobody wants these
        sim.Machines.Put(store, sim.Good("ore"), 9);
        sim.Machines.Put(store, sim.Good("coal"), 30);
        var swings = new HashSet<double>();
        for (int i = 0; i < 60; i++)
        {
            sim.Steps(1);
            swings.Add(sim.Machines.All[1].Swing);
            Assert.Equal((9L, 30L), (All(sim, "ore") + sim.Machines.Ledger(sim.Good("ore")).Used, All(sim, "coal") + sim.Machines.Ledger(sim.Good("coal")).Used));
        }
        Assert.Equal(new[] { 0, 1 / 3.0, 2 / 3.0, 1 }, swings.Order());
        var twin = Load(Bytes(sim));
        sim.Steps(100);
        twin.Steps(100);
        Same(sim, twin);
        Assert.Equal(9, sim.Machines.CountOf(end, sim.Good("plate")));
        Assert.Equal(3, sim.Machines.CountOf(store, sim.Good("gear")));
        Assert.Equal(MachineStatus.Waits, sim.Machines.All[1].Status);

        // With a filter for something else it stands still; and one that is gone drops what it holds.
        last.Set(StateKeys.Filter, "slag");
        sim.Machines.Put(store, sim.Good("ore"), 2);
        sim.Steps(40);
        Assert.Equal((MachineStatus.Waits, "slag"), (sim.Machines.Of(last)!.Status, sim.Machines.Of(last)!.For));
        Assert.Equal(2, sim.Machines.CountOf(smelter, sim.Good("plate")));
        last.Set(StateKeys.Filter, default);
        sim.Steps(1);
        Assert.Equal(2, sim.Machines.Of(last)!.Holds);
        sim.Entities.Remove(end);
        sim.Steps(5);
        Assert.Equal((MachineStatus.Blocked, "plate"), (sim.Machines.Of(last)!.Status, sim.Machines.Of(last)!.For));
        sim.Entities.Remove(last);
        Assert.Equal(11, All(sim, "plate"));
    }

    [Fact]
    public void Stacks_split_and_join()
    {
        var sim = New();
        var store = sim.Entities;
        Assert.Equal(45, store.SpawnGoods(sim.Good("plate"), new(5, 1, 5), 45));
        Assert.Equal(new[] { 20, 20, 5 }, store.At(new(5, 1, 5)).Select(store.CountOf));
        Assert.Equal(3, store.SpawnGoods(sim.Good("plate"), new(5, 1, 5), 3));
        var last = store.At(new(5, 1, 5))[^1];
        Assert.Equal(8, store.CountOf(last));
        Assert.Equal(8, store.WeightOf(last));
        var part = store.Split(last, 7);
        Assert.Empty(last.State); // one is just one
        Assert.Equal(7, store.CountOf(part));
        part.Set("name", "marked");
        Assert.Equal(0, store.Merge(last, part)); // it is not like the others
    }

    [Fact]
    public void In_level_text()
    {
        const string text = """
            level 1
            size 32 6 32
            legend
            # = solid stone
            end
            box # 0,0,0..31,0,31
            prefab works
            size 12 3 4
            object press 6,0,0 recipe=plates stock=ore:4 name=first
            object shaft 0,0,1 facing=e length=6 sides=line
            object box 11,0,3 stock=plate:30,ore:5
            end prefab
            stamp works 2,1,2
            stamp works 20,1,10 rot=90 as=b
            object press 2,1,20 facing=s on=false damage=12 recipe=gears
            object lantern 9,1,20
            """;
        var level = LevelReader.Read(text, new LevelReadOptions { Materials = Hall().Materials, NewWorld = m => new World(m, Defs()) });
        var sim = New(level.World);
        var rest = LevelPlant.Spawn(sim, level);
        Assert.Equal("lantern", Assert.Single(rest).Type);
        var presses = sim.Machines.All.Where(m => m.Def!.Name == "press").ToList();
        Assert.Equal(3, presses.Count);
        foreach (var start in sim.Networks.Segments.GroupBy(s => s.Network).Where(g => g.Count() == 7).Select(g => g.First()).ToList())
            sim.Networks.AddNode(MotorNode, start.Cell);
        sim.Steps(5);
        Assert.True(presses[0].Runs && presses[1].Runs, string.Join("; ", presses));
        Assert.Equal((MachineStatus.Off, 12), (presses[2].Status, presses[2].Damage));

        var bad = LevelReader.Read(text.Replace("ore:4", "ore:9"), new LevelReadOptions { Materials = Hall().Materials, NewWorld = m => new World(m, Defs()) });
        Assert.Contains("room for 4", Assert.Throws<InvalidOperationException>(() => { LevelPlant.Spawn(New(bad.World), bad); }).Message);
    }

    [Fact]
    public void Rules_of_a_scenario_read_machines()
    {
        var sim = New();
        var press = Press(sim);
        press.Set("name", "old_press");
        Motor(sim, new(6, 1, 11), 4);
        var s = sim.Scenario;
        s.LoadJson("""
            {
              "counters": { "starts": 0, "stops": 0, "told": 0 },
              "triggers": [
                { "name": "starts", "on": { "entity": "old_press", "state": "status", "becomes": true }, "do": [ { "add": "starts" } ] },
                { "name": "stops", "on": { "entity": "old_press", "state": "status" }, "if": "event.text == 'blocked'", "do": [ { "add": "stops" } ] },
                { "name": "two", "on": { "event": "made:plate" }, "if": "event.value >= 2 and made(plate) == 2", "do": [ { "add": "told" } ] }
              ]
            }
            """);
        Assert.False(s.Condition("runs(old_press)").Holds(s));
        sim.Machines.Put(press, sim.Good("ore"), 4);
        sim.Steps(8);
        Assert.True(s.Condition("runs(old_press) and status(old_press) == 'runs'").Holds(s));
        sim.Steps(30);
        Assert.True(s.Condition("made(plate) == 2 and used(ore) == 4 and stored(old_press, plate) == 2").Holds(s));
        Assert.Equal((1L, 1L, 1L), (s.State.Counter("starts"), s.State.Counter("stops"), s.State.Counter("told")));
        Assert.Throws<FormatException>(() => s.Condition("made(plates) > 1"));
    }

    [Fact]
    public void A_game_without_machines_has_nothing_of_them_in_its_file()
    {
        var plain = new Simulation(Hall());
        plain.Steps(3);
        byte[] before = Bytes(plain);
        _ = plain.Machines;
        Assert.Equal(before, Bytes(plain));
        Assert.Null(new Simulation(Hall()).MachinesIfAny);
    }

    [Fact]
    public void A_file_brings_machines_back_before_the_game_has_defined_them()
    {
        var sim = New();
        var press = Press(sim);
        Motor(sim, new(6, 1, 11), 4);
        sim.Machines.Put(press, sim.Good("ore"), 4);
        sim.Steps(7);
        byte[] file = Bytes(sim);

        var late = new Simulation(Hall());
        WorldSerializer.LoadInto(late.World, new MemoryStream(file));
        Assert.NotNull(late.MachinesIfAny);
        var m = Assert.Single(late.Machines.All);
        Assert.Null(m.Def);
        Assert.Equal(file, Bytes(late));
        Define(late);
        Assert.Same(m, late.Machines.All[0]);
        Assert.Equal("press", m.Def!.Name);
        sim.Steps(40);
        late.Steps(40);
        Assert.Equal(2, m.RunsDone);
        Assert.Equal(Bytes(sim), Bytes(late));
    }

    /// <summary>The words other readers of the networks use for their objects are left to them, even if a kind is called like one.</summary>
    [Fact]
    public void Objects_of_another_reader_are_left_to_it()
    {
        const string text = """
            level 1
            size 32 6 32
            object pipe 3,1,4 facing=e length=3
            object pipe 3,1,8 kind=shaft to=9;1;8
            object machine 5,1,12 type=motor name=e1 facing=e
            object gauge 3,1,4 name=p1 kind=shaft shows=pressure
            object control 0,0,0 gauge=p1 sets=e1 target=310
            object box 8,1,8 stock=ore:3
            """;
        var level = LevelReader.Read(text, new LevelReadOptions { Materials = Hall().Materials, NewWorld = m => new World(m, Defs()) });
        var sim = New(level.World);
        ushort pipe = sim.Networks.Catalog.AddKind(new NetworkKindDef("pipe", "steam"));
        var theirs = new List<string>();
        var factories = new LevelObjectFactories();
        foreach (string word in new[] { "pipe", "machine", "gauge", "control" }) factories.Register(word, (_, o) => theirs.Add(o.Type));

        Assert.Empty(LevelPlant.Spawn(sim, level, others: factories));
        Assert.Equal(new[] { "pipe", "machine", "gauge", "control" }, theirs);
        Assert.True(sim.Networks.TryGetSegment(new(5, 1, 4), pipe, out _));
        Assert.False(sim.Networks.TryGetSegment(new(3, 1, 8), pipe, out _));
        Assert.Equal(3, All(sim, "ore"));
    }

    [Fact]
    public void Damaged_blocks_are_refused_and_change_nothing()
    {
        var sim = New();
        var press = Press(sim);
        sim.Machines.Put(press, sim.Good("ore"), 3);
        sim.Machines.Put(sim.Entities.Spawn("box", new(20, 1, 20))!, sim.Good("gear"), 13);
        sim.Steps(3);
        byte[] block = sim.World.CollectState().Single(b => b.Key == "machines").Bytes;
        for (int cut = 0; cut < block.Length; cut++) Try(block[..cut], mustFail: true);
        var random = new Random(5);
        for (int i = 0; i < 3000; i++)
        {
            var bad = (byte[])block.Clone();
            bad[random.Next(bad.Length)] ^= (byte)(1 << random.Next(8));
            Try(bad, mustFail: false);
        }

        void Try(byte[] bytes, bool mustFail)
        {
            using var r = new BinaryReader(new MemoryStream(bytes));
            try
            {
                MachineSim.Check(sim.World, r, 1);
                Assert.False(mustFail && r.BaseStream.Position == bytes.Length);
            }
            catch (Exception e) { Assert.True(e is InvalidDataException or EndOfStreamException or ArgumentException or FormatException, e.ToString()); }
        }
    }

    /// <summary>Saved before the block "machines" became version 2: a press in the middle of a run, two boxes, an arm on its way and an engine without steam.</summary>
    [Fact]
    public void A_file_of_the_first_version_goes_on()
    {
        using var packed = typeof(MachineTests).Assembly.GetManifestResourceStream("plant-47cd6f7.save.br")!;
        using var file = new MemoryStream();
        using (var open = new System.IO.Compression.BrotliStream(packed, System.IO.Compression.CompressionMode.Decompress)) open.CopyTo(file);
        var sim = Load(file.ToArray());
        Assert.Equal(new[] { "Runs", "Idle", "Runs", "Idle", "Waits steam" }, sim.Machines.All.Select(m => $"{m.Status} {m.For}".Trim()));
        Assert.Equal((6, true), (sim.Machines.All[0].Progress, sim.Machines.All[0].Running != null));
        var twin = Load(Bytes(sim));
        foreach (var s in new[] { sim, twin }) s.Steps(200);
        Same(sim, twin);
        Assert.Equal(2, sim.Machines.All[0].RunsDone);
        Assert.Equal(11, All(sim, "ore") + 2 * sim.Machines.All[0].RunsDone);
    }

    /// <summary>As when a game saves because something has caught fire: the networks have had their share of the step, the machines not yet.</summary>
    [Fact]
    public void A_file_written_between_the_networks_and_the_machines_goes_on_the_same()
    {
        var sim = New();
        sim.Entities.Spawn("engine", new(5, 1, 5));
        byte[]? file = null;
        sim.AddSystem("between", StepPhase.AfterWorld, 0, _ => file ??= sim.Tick < 30 ? null : Bytes(sim));
        while (file == null) sim.Step();
        var other = New();
        other.AddSystem("between", StepPhase.AfterWorld, 0, _ => { });
        WorldSerializer.LoadInto(other.World, new MemoryStream(file));
        sim.Steps(3);
        while (other.Tick < sim.Tick) other.Step();
        Assert.Single(other.Networks.Nodes);
        Same(sim, other);
    }
}
