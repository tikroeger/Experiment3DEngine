using System.Diagnostics;
using Sim;
using Sim.Ai;
using Sim.Levels;
using static Sim.Tests.PlantWorld;

namespace Sim.Tests;

public class CrewTests
{
    private static Agent Hand(Simulation sim, string name, Int3 cell, int player = 0)
    {
        var a = sim.Spawn(name, cell);
        sim.Crew.Enlist(a, player);
        return a;
    }

    private static Entity Box(Simulation sim, Int3 cell, string good, int count)
    {
        var box = sim.Entities.Spawn("box", cell)!;
        if (count > 0) Assert.Equal(count, sim.Machines.Put(box, sim.Good(good), count));
        return box;
    }

    [Fact]
    public void Two_people_share_a_haul_and_bring_exactly_what_is_wanted()
    {
        var sim = New();
        var from = Box(sim, new(3, 1, 3), "ore", 30);
        var to = Box(sim, new(20, 1, 20), "ore", 0);
        Hand(sim, "a", new(5, 1, 5));
        Hand(sim, "b", new(6, 1, 5));
        var ended = new List<(Haul, bool)>();
        sim.Crew.HaulEnded += (h, done) => ended.Add((h, done));
        var haul = sim.Crew.Add(sim.Good("ore"), 23, from, to);
        sim.Steps(3);
        Assert.All(sim.Crew.Workers, w => Assert.Equal((CrewTask.Haul, haul.Id), (w.Task, w.TaskId)));
        for (int i = 0; i < 2000 && ended.Count == 0; i++) sim.Steps(1);
        Assert.Equal((haul, true), Assert.Single(ended));
        Assert.Empty(sim.Crew.Hauls);
        Assert.Equal((7, 23), (sim.Machines.CountOf(from, sim.Good("ore")), sim.Machines.CountOf(to, sim.Good("ore"))));
        Assert.Equal(30, All(sim, "ore"));
        Assert.All(sim.Agents, a => Assert.Empty(sim.Entities.HeldBy(a)));
    }

    [Fact]
    public void A_small_works_run_by_hand()
    {
        var sim = New();
        Box(sim, new(3, 1, 3), "ore", 20);
        sim.Entities.SpawnGoods(sim.Good("coal"), new(3, 1, 12), 12);
        var smelter = sim.Entities.Spawn("smelter", new(12, 1, 8))!;
        Hand(sim, "a", new(5, 1, 5));
        sim.Crew.Add(sim.Good("ore"), 0, HaulPlace.Anywhere, smelter, keep: true);
        sim.Crew.Add(sim.Good("coal"), 2, HaulPlace.Anywhere, smelter, keep: true);
        sim.Crew.Add(sim.Good("plate"), 12, smelter, new Int3(20, 1, 4), priority: -1);
        for (int i = 0; i < 4000 && sim.Crew.Hauls.Count == 3; i++) sim.Steps(1);
        Assert.Equal(2, sim.Crew.Hauls.Count);
        Assert.Equal(12, sim.Entities.At(new(20, 1, 4)).Sum(e => sim.Entities.CountOf(e)));
        Assert.Equal(20, All(sim, "ore") + All(sim, "plate"));
    }

    [Fact]
    public void Plans_are_supplied_and_built_by_priority()
    {
        var sim = New();
        Box(sim, new(3, 1, 3), "plate", 25);
        Box(sim, new(3, 1, 5), "gear", 3);
        var b = sim.Building;
        var late = b.Build(new BuildOrder(new BuildItem("press", new(10, 1, 4))) { AsPlan = true, Priority = 1 }).Sites[0];
        var first = b.Build(new BuildOrder(new BuildItem("press", new(10, 1, 12))) { AsPlan = true, Priority = 2 }).Sites[0];
        var others = b.Build(new BuildOrder(new BuildItem("sofa", new(20, 1, 12))) { AsPlan = true, Priority = 9, Player = 1 }).Sites[0];
        Hand(sim, "a", new(5, 1, 5));
        Hand(sim, "b", new(5, 1, 6));
        var order = new List<int>();
        b.SiteEnded += (s, done) => { Assert.True(done); order.Add(s.Id); };
        for (int i = 0; i < 5000 && order.Count < 2; i++) sim.Steps(1);
        Assert.Equal(new[] { first.Id, late.Id }, order);
        Assert.Equal(others, Assert.Single(b.Sites)); // another player's
        Assert.Equal((5L, 1L), (All(sim, "plate"), All(sim, "gear")));
    }

    [Fact]
    public void An_order_in_between_and_a_task_called_off_lose_nothing()
    {
        var sim = New();
        var from = Box(sim, new(3, 1, 3), "ore", 10);
        var to = Box(sim, new(25, 1, 3), "ore", 0);
        var hand = Hand(sim, "a", new(5, 1, 4));
        var haul = sim.Crew.Add(sim.Good("ore"), 10, from, to);
        for (int i = 0; i < 500 && sim.Entities.HeldBy(hand).Count == 0; i++) sim.Steps(1);
        var held = Assert.Single(sim.Entities.HeldBy(hand));
        sim.Steps(8);
        Assert.True(sim.OrderMove(hand, new(10, 1, 20)));
        for (int i = 0; i < 3000 && hand.Cell != new Int3(10, 1, 20); i++) sim.Step();
        Assert.True(held.Alive); // still in hand, and on it goes
        for (int i = 0; i < 2000 && sim.Machines.CountOf(to, sim.Good("ore")) == 0; i++) sim.Steps(1);
        Assert.True(sim.Machines.CountOf(to, sim.Good("ore")) > 0);

        for (int i = 0; i < 2000 && sim.Entities.HeldBy(hand).Count == 0 && sim.Crew.Hauls.Count > 0; i++) sim.Steps(1);
        if (sim.Crew.Hauls.Count > 0) Assert.True(sim.Crew.Cancel(haul));
        for (int i = 0; i < 300; i++) sim.Steps(1);
        Assert.Empty(sim.Entities.HeldBy(hand));
        Assert.Equal(10, All(sim, "ore"));
    }

    [Fact]
    public void What_cannot_be_reached_does_not_stop_the_rest()
    {
        var sim = New();
        var far = Box(sim, new(20, 1, 20), "ore", 5);
        for (int x = 18; x <= 22; x++)
            for (int z = 18; z <= 22; z++)
                if (x is 18 or 22 || z is 18 or 22)
                    for (int y = 1; y < 4; y++) sim.World.SetSolid(new(x, y, z), sim.World.Materials.Id("stone"));
        var near = Box(sim, new(3, 1, 3), "plate", 5);
        var to = Box(sim, new(8, 1, 3), "ore", 0);
        Hand(sim, "a", new(5, 1, 5));
        sim.Crew.Add(sim.Good("ore"), 5, far, to, priority: 5);
        sim.Crew.Add(sim.Good("plate"), 5, near, to);
        for (int i = 0; i < 2000 && sim.Crew.Hauls.Count == 2; i++) sim.Steps(1);
        Assert.Equal("ore", Assert.Single(sim.Crew.Hauls).Good);
        sim.Entities.Remove(far);
        sim.Steps(2);
        Assert.Empty(sim.Crew.Hauls);
    }

    /// <summary>What was brought is counted in the change that brings it: a handler of the news about it may save or fail.</summary>
    [Theory]
    [InlineData("box", false)]
    [InlineData("box", true)]
    [InlineData("ground", false)]
    [InlineData("ground", true)]
    [InlineData("belt", false)]
    [InlineData("belt", true)]
    [InlineData("plan", false)]
    [InlineData("plan", true)]
    public void A_handler_of_the_news_that_fails_or_saves(string where, bool saves)
    {
        var sim = New();
        Box(sim, new(3, 1, 3), "ore", 40);
        var hand = Hand(sim, "a", new(5, 1, 5));
        var target = new Int3(9, 1, 5);
        if (where == "belt") for (int i = 0; i < 8; i++) sim.Belts.Add(target + new Int3(0, 0, i), "belt", 2);
        BuildSite? site = null;
        if (where == "plan") site = sim.Building.Build(new BuildOrder(sim.Building.Line("block", target, target + new Int3(1, 0, 0))) { AsPlan = true }).Sites[0];
        else sim.Crew.Add(sim.Good("ore"), 5, HaulPlace.Anywhere, where == "box" ? Box(sim, target, "ore", 0) : target);
        int ended = 0;
        sim.Crew.HaulEnded += (_, done) => { Assert.True(done); ended++; };
        byte[]? file = null;
        sim.Entities.Removed += e =>
        {
            if (e.Def.Name != "ore" || sim.Entities.HeldBy(hand).Count > 0) return;
            if (saves) file ??= Bytes(sim);
            else throw new InvalidOperationException("a handler");
        };
        int thrown = 0;
        for (int i = 0; i < 1500; i++)
            try { sim.Step(); }
            catch (Exception) { thrown++; }
        Assert.Equal(!saves, thrown > 0);
        Check(sim);
        if (where != "plan") Assert.Equal(1, ended);
        if (!saves) return;
        var other = Load(file!);
        other.Steps(300);
        Check(other);

        void Check(Simulation s)
        {
            Assert.Empty(s.Crew.Hauls);
            Assert.Equal(40, All(s, "ore") + (where == "plan" ? 8 : 0));
            Assert.Equal(where == "plan" ? 32 : 35, s.Machines.CountOf(s.Entities.At(new(3, 1, 3))[0], s.Good("ore")));
        }
    }

    [Fact]
    public void A_haul_keeps_its_number_and_what_was_just_laid_down_is_seen()
    {
        var sim = New();
        var box = Box(sim, new(3, 1, 3), "ore", 0);
        sim.Crew.Cancel(sim.Crew.Add(sim.Good("ore"), 5, HaulPlace.Anywhere, box));
        var other = Load(Bytes(sim));
        Assert.Equal(2, other.Crew.Add(sim.Good("ore"), 5, HaulPlace.Anywhere, box).Id);

        var hand = Hand(sim, "a", new(5, 1, 5));
        sim.EnterTurnMode();
        sim.Crew.Add(sim.Good("ore"), 5, HaulPlace.Anywhere, box);
        Assert.Equal(Reason.NothingToDo, sim.Crew.Work(hand).Why);
        sim.Entities.SpawnGoods(sim.Good("ore"), new(6, 1, 5), 5);
        Assert.True(sim.Crew.Work(hand));
    }

    [Fact]
    public void From_a_belt_and_onto_one()
    {
        var sim = New();
        for (int x = 4; x < 10; x++) Assert.True(sim.Belts.Add(new(x, 1, 5), "belt", 1));
        for (int x = 4; x < 10; x++) Assert.True(sim.Belts.Add(new(x, 1, 15), "belt", 1));
        for (int x = 4; x < 9; x++) Assert.True(sim.Belts.Put(new(x, 1, 5), sim.Good("gear")));
        Hand(sim, "a", new(5, 1, 10));
        sim.Crew.Add(sim.Good("gear"), 5, new Int3(9, 1, 5), new Int3(4, 1, 15));
        for (int i = 0; i < 3000 && sim.Crew.Hauls.Count > 0; i++) sim.Steps(1);
        Assert.Empty(sim.Crew.Hauls);
        Assert.Equal((5, 5L), (Enumerable.Range(4, 6).Sum(x => sim.Belts.On(new(x, 1, 15)).Count), All(sim, "gear")));
    }

    [Fact]
    public void An_NPC_works_while_it_has_nothing_better_to_do()
    {
        var sim = New();
        var from = Box(sim, new(3, 1, 3), "ore", 12);
        var to = Box(sim, new(20, 1, 3), "ore", 0);
        var npcs = sim.EnableNpcs(7);
        var hand = Hand(sim, "a", new(5, 1, 5));
        hand.Team = sim.Factions.Define("workers"); // brains leave the player's own people alone
        bool called = false;
        npcs.Add(hand, new NpcArchetype
        {
            Behaviours = new Behaviour[] { new Idle(), new Labour(), new GoToAndInteract { Target = _ => called ? new Int3(5, 1, 20) : null } },
        });
        sim.Crew.Add(sim.Good("ore"), 12, from, to);
        for (int i = 0; i < 1000 && sim.Entities.HeldBy(hand).Count == 0; i++) sim.Steps(1);
        Assert.IsType<Labour>(npcs.BrainOf(hand)!.Current);
        called = true;
        for (int i = 0; i < 1000 && Math.Abs(hand.Cell.Z - 20) > 1; i++) sim.Steps(1);
        Assert.IsType<GoToAndInteract>(npcs.BrainOf(hand)!.Current);
        Assert.Single(sim.Entities.HeldBy(hand));
        called = false;
        for (int i = 0; i < 4000 && sim.Crew.Hauls.Count > 0; i++) sim.Steps(1);
        Assert.Equal(12, sim.Machines.CountOf(to, sim.Good("ore")));
        sim.Steps(20);
        Assert.IsType<Idle>(npcs.BrainOf(hand)!.Current);
    }

    [Fact]
    public void On_their_turn_people_work_when_told_to()
    {
        var sim = New();
        var from = Box(sim, new(4, 1, 5), "ore", 4);
        var to = Box(sim, new(9, 1, 5), "ore", 0);
        var hand = Hand(sim, "a", new(5, 1, 6));
        sim.Crew.Add(sim.Good("ore"), 4, from, to);
        sim.EnterTurnMode();
        for (int i = 0; i < 300; i++) sim.Step();
        Assert.Empty(sim.Entities.HeldBy(hand)); // not by themselves
        for (int turn = 0; turn < 30 && sim.Crew.Hauls.Count > 0; turn++)
        {
            for (int i = 0; i < 20 && sim.ActiveAgent == hand && sim.Crew.Work(hand); i++)
                for (int k = 0; k < 2000 && (hand.Work != null || hand.Moving); k++) sim.Step();
            sim.EndTurn();
            for (int k = 0; k < 200 && sim.ActiveAgent != hand; k++) sim.Step();
        }
        Assert.Equal(4, sim.Machines.CountOf(to, sim.Good("ore")));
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
            object haul 9,1,9 good=ore keep=6 from=bunker priority=2
            object haul 9,1,9 good=coal count=3 to=bunker player=1
            object box 3,1,3 name=bunker stock=ore:10
            """;
        var level = LevelReader.Read(text, new LevelReadOptions { Materials = Hall().Materials, NewWorld = m => new World(m, Defs()) });
        var sim = New(level.World);
        Assert.Empty(LevelPlant.Spawn(sim, level));
        Assert.Equal(new[] { ("ore", 6, true, 2, 0), ("coal", 3, false, 0, 1) }, sim.Crew.Hauls.Select(h => (h.Good, h.Count, h.Keeps, h.Priority, h.Player)));
        Hand(sim, "a", new(5, 1, 5));
        sim.Steps(400);
        Assert.Equal(6, sim.Entities.At(new(9, 1, 9)).Sum(e => sim.Entities.CountOf(e)));
    }

    /// <summary>The small test factory: ore goes by belt and arms, coal by hand.</summary>
    [Fact]
    public void A_small_factory()
    {
        const string text = """
            level 1
            size 32 6 32
            legend
            # = solid stone
            end
            box # 0,0,0..31,0,31
            object box 3,1,5 name=mine stock=ore:20
            object arm 4,1,5 facing=e
            object belt 5,1,5 facing=e length=5
            object arm 10,1,5 facing=e
            object smelter 11,1,5 name=smelter
            object arm 13,1,5 facing=e filter=plate
            object box 14,1,5 name=store
            object box 3,1,12 name=bunker stock=coal:30
            object haul 0,1,0 good=coal keep=4 from=bunker to=smelter
            """;
        var level = LevelReader.Read(text, new LevelReadOptions { Materials = Hall().Materials, NewWorld = m => new World(m, Defs()) });
        var sim = New(level.World);
        Assert.Empty(LevelPlant.Spawn(sim, level));
        var hand = sim.Spawn("a", new(5, 1, 10));
        sim.EnableNpcs(3).Add(hand, new NpcArchetype { Behaviours = new Behaviour[] { new Labour() } }); // the player's own: the brain is not driven
        sim.Crew.Enlist(hand);
        sim.Steps(150);
        Assert.InRange(sim.Belts.ItemCount, 1, 20);
        var store = sim.Entities.All.Single(e => e.Get("name").AsText == "store");
        for (int i = 0; i < 3000 && sim.Machines.CountOf(store, sim.Good("plate")) < 20; i++) sim.Steps(1);
        Assert.Equal(20, sim.Machines.CountOf(store, sim.Good("plate")));
        Assert.Equal((0L, 10L), (All(sim, "ore"), All(sim, "coal")));
    }

    /// <summary>A game may save in the news of any part, so after some of them have had their share of the step and others have not: steam, belts, machines, plans and people.</summary>
    [Fact]
    public void A_file_written_between_any_two_parts_goes_on_the_same()
    {
        var orders = new[] { -25, 0, 15, 25, 35, 45 };
        var files = new List<(int Order, long Tick, byte[] File)>();
        Simulation Works(Func<Simulation, int, Action<StepInfo>> between)
        {
            var made = New();
            foreach (int order in orders) made.AddSystem("between " + order, StepPhase.AfterWorld, order, between(made, order));
            return made;
        }
        var sim = Works((s, order) => step =>
        {
            if (step.Tick / Simulation.MaterialInterval % 11 == Array.IndexOf(orders, order)) files.Add((order, step.Tick, Bytes(s)));
        });
        sim.Entities.Spawn("engine", new(5, 1, 5));
        sim.Networks.AddSegment(new(5, 1, 4), sim.Networks.Catalog.KindId("steam pipe"));
        sim.Networks.AddNode(BoilerNode, new(5, 1, 4));
        var press = sim.Entities.Spawn("press", new(12, 1, 5))!;
        press.Set("recipe", "plates");
        sim.Machines.Put(press, sim.Good("ore"), 4);
        for (int x = 4; x < 14; x++) sim.Belts.Add(new(x, 1, 12), "belt", 1);
        sim.Entities.Spawn("arm", new(14, 1, 12), 1);
        var store = Box(sim, new(15, 1, 12), "ore", 0);
        Hand(sim, "a", new(8, 1, 9));
        Hand(sim, "b", new(9, 1, 9));
        // People lay the shaft from the engine to the press, piece by piece, and put ore on the belt.
        sim.Building.Build(new BuildOrder(sim.Building.Line("shaft", new(8, 1, 6), new(11, 1, 6)).Concat(sim.Building.Line("shaft", new(8, 1, 7), new(11, 1, 7))).ToArray()) { AsPlan = true });
        sim.Crew.Add(sim.Good("ore"), 6, Box(sim, new(3, 1, 9), "ore", 10), new Int3(5, 1, 12), priority: 1);
        sim.Steps(260);
        Assert.Empty(sim.Building.Sites);
        Assert.True(sim.Machines.Of(press)!.RunsDone > 0, $"press {sim.Machines.Of(press)!.Status} {sim.Machines.Of(press)!.For}");
        Assert.True(sim.Machines.CountOf(store, sim.Good("ore")) > 0);
        Assert.Equal(orders.Order(), files.Select(f => f.Order).Distinct().Order());

        foreach (var (order, tick, file) in files)
        {
            var other = Works((_, _) => _ => { });
            WorldSerializer.LoadInto(other.World, new MemoryStream(file));
            while (other.Tick < sim.Tick) other.Step();
            try { Same(sim, other); }
            catch (Exception e) { throw new InvalidOperationException($"saved at {tick} before {order}", e); }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Random_work(int seed)
    {
        var random = new Random(seed);
        var sim = New();
        foreach (var cell in new Int3[] { new(3, 1, 3), new(20, 1, 3), new(3, 1, 20) }) Box(sim, cell, "ore", 10);
        for (int x = 8; x < 18; x++) sim.Belts.Add(new(x, 1, 12), "belt", 1);
        sim.Entities.Spawn("arm", new(18, 1, 12), 1); // off the end of the belt into a box
        Box(sim, new(19, 1, 12), "ore", 0);
        for (int i = 0; i < 4; i++) Hand(sim, "h" + i, new(10 + i, 1, 8), i % 2);
        Simulation? twin = null;
        for (int turn = 0; turn < 350; turn++)
        {
            int what = random.Next(14), a = random.Next(10000), x = random.Next(2, 28), z = random.Next(2, 28), n = random.Next(1, 25);
            foreach (var s in twin == null ? new[] { sim } : new[] { sim, twin })
            {
                Act(s, what, a, new(x, 1, z));
                for (int i = 0; i < n * 3 + turn % 5; i++) s.Step();
            }
            Assert.Equal(30, All(sim, "ore"));
            if (twin != null) Same(sim, twin);
            if (turn % 20 == 7) twin = Load(Bytes(sim));
        }
        Assert.True(sim.Crew.Workers.Count > 0);

        static void Act(Simulation s, int what, int a, Int3 cell)
        {
            var boxes = s.Entities.All.Where(e => e.Def.Name == "box").ToList();
            var hands = s.Agents;
            HaulPlace Place(int k) => k % 4 == 0 ? cell : k % 4 == 1 ? new Int3(8 + k % 10, 1, 12) : boxes[k % boxes.Count];
            switch (what)
            {
                case < 4:
                    var (from, to) = (a % 3 == 0 ? HaulPlace.Anywhere : Place(a), Place(a / 7));
                    if (from != to && s.Crew.Hauls.Count < 6) s.Crew.Add(s.Good("ore"), 1 + a % 9, from, to, a % 3, a % 2, a % 5 == 0);
                    break;
                case 4: if (s.Crew.Hauls.Count > 0) s.Crew.Cancel(s.Crew.Hauls[a % s.Crew.Hauls.Count]); break;
                case 5: s.OrderMove(hands[a % hands.Count], cell); break;
                case 6: s.Stop(hands[a % hands.Count]); break;
                case 7: if (s.Entities.HeldBy(hands[a % hands.Count]).FirstOrDefault() is { } held) s.Drop(hands[a % hands.Count], held); break;
                case 8: s.Crew.Enlist(hands[a % hands.Count], a / 10 % 2); break;
                case 9: if (a % 4 == 0) s.Crew.Dismiss(hands[a % hands.Count]); break;
                case 10: s.Building.Build(new BuildOrder(new BuildItem(a % 2 == 0 ? "sofa" : "slab", cell)) { AsPlan = true, Priority = a % 4, Player = a % 2, Partly = true }); break;
                case 11: if (a % 3 == 0) s.Entities.PlaceInCells(boxes[a % boxes.Count], cell); break;
            }
        }
    }

    [Fact]
    public void Damaged_blocks_are_refused()
    {
        var sim = New();
        var from = Box(sim, new(3, 1, 3), "ore", 10);
        Hand(sim, "a", new(5, 1, 5));
        Hand(sim, "b", new(25, 1, 25), 1);
        sim.Crew.Add(sim.Good("ore"), 8, from, new Int3(9, 1, 9));
        sim.Crew.Add(sim.Good("gear"), 0, HaulPlace.Anywhere, from, keep: true, player: 1);
        sim.Steps(4);
        byte[] block = sim.World.CollectState().Single(x => x.Key == "crew").Bytes;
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
                Crew.Check(sim.World, r, Crew.StateVersion);
                Assert.False(mustFail && r.BaseStream.Position == bytes.Length);
            }
            catch (Exception e) { Assert.True(e is InvalidDataException or EndOfStreamException or ArgumentException or FormatException, e.ToString()); }
        }
    }
}

[Collection("Timing")]
public class CrewTimingTests
{
    /// <summary>
    /// Thirty people with a hundred hauls in a hall of 96 by 96. While they are at it nearly all of the time goes into finding their ways, a few milliseconds each in a build
    /// for debugging; when there is nothing they can do, next to none.
    /// </summary>
    [Fact]
    public void Thirty_people_with_a_hundred_hauls_cost_little()
    {
        var sim = New(Hall(96));
        var to = new List<Entity>();
        for (int i = 0; i < 100; i++)
        {
            sim.Machines.Put(sim.Entities.Spawn("box", new(3 + i % 10 * 9, 1, 3 + i / 10 * 9))!, sim.Good("ore"), 80);
            to.Add(sim.Entities.Spawn("box", new(7 + i % 10 * 9, 1, 7 + i / 10 * 9))!);
        }
        for (int i = 0; i < 100; i++) sim.Crew.Add(sim.Good(i < 50 ? "ore" : "gear"), 60, HaulPlace.Anywhere, to[(i * 37 + 11) % 100], i % 3, keep: true);
        for (int i = 0; i < 30; i++) sim.Crew.Enlist(sim.Spawn("h" + i, new Int3(5 + i % 10 * 9, 1, 5 + i / 10 * 27)));
        var watch = new Stopwatch();
        sim.AddSystem("before the crew", StepPhase.AfterWorld, Simulation.CrewOrder - 1, _ => watch.Start());
        sim.AddSystem("after the crew", StepPhase.AfterWorld, Simulation.CrewOrder + 1, _ => watch.Stop());

        double busy = Best(15);
        Assert.True(sim.Crew.Hauls.Sum(h => h.Brought) > 200);
        foreach (var box in sim.Entities.All.Where(e => e.Def.Name == "box").ToList()) sim.Machines.Take(box, sim.Good("ore"), 1000);
        sim.Steps(400); // whoever has something in hand still brings it
        double idle = Best(0.5);
        Assert.True(busy < 15 && idle < 0.5, $"{busy:0.000} ms for a step at work, {idle:0.000} without any");

        // The first rounds run code that is not optimised yet, on a busy machine for a second or more. So on until it is fast enough, or clearly never will be.
        double Best(double enough)
        {
            double best = double.MaxValue;
            for (int round = 0; round < 5 || round < 60 && best >= enough; round++)
            {
                watch.Reset();
                sim.Steps(60);
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds / 60);
            }
            return best;
        }
    }
}
