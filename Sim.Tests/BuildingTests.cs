using Sim;
using Sim.Levels;
using static Sim.Tests.PlantWorld;

namespace Sim.Tests;

public class BuildingTests
{
    private static Entity Depot(Simulation sim, params (string Good, int Count)[] goods)
    {
        var box = sim.Entities.Spawn("box", new(1, 1, 1))!;
        foreach (var (good, count) in goods) Assert.Equal(count, sim.Machines.Put(box, sim.Good(good), count));
        sim.Building.Funds = new BoxFunds(sim, _ => new[] { box });
        return box;
    }

    private static BuildItem I(string def, int x, int y, int z, int rotation = 0) => new(def, new(x, y, z), rotation);

    [Fact]
    public void The_check_says_why_not()
    {
        var sim = New();
        var b = sim.Building;
        Assert.True(b.Check("press", new(5, 1, 5)).Ok);
        Assert.Equal(BuildReason.Unknown, b.Check("castle", new(5, 1, 5)).First);
        Assert.Equal(BuildReason.NoSpace, b.Check("press", new(5, 0, 5)).First);
        Assert.Equal(BuildReason.Unsupported, b.Check("press", new(5, 2, 5)).First);
        Assert.Equal(BuildReason.Unsupported, b.Check("press", new(31, 1, 5)).First); // half of it over the edge
        sim.World.SetFace(new(6, 1, 6), Axis.X, sim.World.Materials.Id("brick"));
        Assert.Equal(BuildReason.NoSpace, b.Check("press", new(5, 1, 5)).First); // a thin wall through the middle
        Assert.True(b.Check("press", new(6, 1, 6)).Ok); // and beside it
        sim.World.SetFill(new(10, 1, 10), sim.World.Materials.Id("sand"), 40);
        Assert.Equal(BuildReason.FillInTheWay, b.Check("sofa", new(9, 1, 10)).First);
        sim.Spawn("somebody", new(12, 1, 12));
        Assert.Equal(BuildReason.AgentInTheWay, b.Check("sofa", new(12, 1, 12)).First);
        Assert.True(b.Check("steam pipe", new(12, 1, 12)).Ok);
        Assert.Equal(BuildReason.Unsupported, b.Check("picture", new(15, 2, 15), 1).First);
        Assert.Equal(BuildReason.NoSpace, b.Check(new BuildOrder(I("sofa", 20, 1, 20), I("sofa", 21, 1, 20))).First);

        b.Bounds = (new(0, 0, 0), new(20, 8, 20));
        Assert.Equal(BuildReason.OutOfBounds, b.Check("press", new(20, 1, 5)).First);
        b.Unlocked = (player, def) => player == 1 || def.Name != "press";
        Assert.Equal(BuildReason.NotUnlocked, b.Check("press", new(5, 1, 9)).First);
        b.Rule = (_, item) => item.Cell.X > 15 ? new Reason("not your ground") : Reason.None;
        Assert.Equal("not your ground", b.Check("sofa", new(16, 1, 5)).First.Name);
        var far = sim.Spawn("builder", new(2, 1, 2));
        Assert.Equal(Reason.OutOfReach, b.Check(new BuildOrder(I("sofa", 14, 1, 5)) { By = far }).First);
        Assert.Empty(sim.Entities.All);
    }

    [Fact]
    public void A_room_with_a_machine_in_one_order()
    {
        var sim = New();
        var b = sim.Building;
        sim.Structure.Enabled = true;
        // A platform one level up on two pillars, a wall on it with a door and a picture, and a press on top.
        var items = new List<BuildItem>();
        items.AddRange(b.Line("block", new(5, 1, 5), new(5, 3, 5)));
        items.AddRange(b.Line("block", new(8, 1, 5), new(8, 3, 5)));
        items.AddRange(b.Area("planks", new(5, 4, 5), new(8, 4, 8)));
        items.AddRange(b.Line("wall", new(5, 4, 5), new(6, 4, 5)));
        items.Add(I("door", 7, 4, 5));
        items.Add(I("picture", 5, 4, 5));
        items.Add(I("press", 6, 4, 6));
        items.Reverse(); // in whatever order they are listed
        var check = b.Check(new BuildOrder(items));
        Assert.True(check.Ok, string.Join("; ", check.Items.Zip(check.Why).Where(p => !p.Second.IsNone)));
        Assert.Equal(items.Count, b.Build(new BuildOrder(items)).Built.Count);
        sim.Steps(30);
        Assert.Equal(0, sim.Structure.UnstableCount);
        Assert.NotNull(sim.Machines.Of(sim.Entities.All.Single(e => e.Def.Name == "press")));

        Assert.Equal(BuildReason.Unsupported, b.Check("planks", new(5, 4, 12)).First);
        // Without the pillars the rest of a platform hangs in the air.
        Assert.Equal(BuildReason.Unsupported, b.Check(new BuildOrder(b.Area("planks", new(15, 4, 15), new(18, 4, 18)))).First);

        // All of it goes again, and nothing is left.
        Assert.True(b.Undo().IsNone);
        Assert.Empty(sim.Entities.All);
        Assert.Equal(0, sim.World.GetSolid(new(5, 2, 5)));
        Assert.Equal(Reason.NothingToDo, b.Undo());
    }

    [Fact]
    public void A_line_of_pipe_joins_a_machine()
    {
        var sim = New();
        var b = sim.Building;
        Assert.Equal(BuildReason.NotConnected, b.Check("wired press", new(10, 1, 10)).First);
        var order = new BuildOrder(b.Line("shaft", new(6, 1, 13), new(9, 1, 11)).Append(I("wired press", 10, 1, 10)).ToList());
        Assert.Equal(new Int3(9, 1, 11), order.Items[^2].Cell);
        Assert.Equal(6, order.Items.Count - 1); // four along, two across
        Assert.True(b.Build(order).Ok);
        Assert.All(b.Connections("press", new(10, 1, 10)), c => Assert.True(c.Joined));
        sim.Networks.AddNode(MotorNode, new(6, 1, 13));
        sim.Steps(3);
        Assert.True(sim.Machines.All.Single().Node!.Connected(0));
    }

    [Fact]
    public void It_costs_and_part_comes_back()
    {
        var sim = New();
        var box = Depot(sim, ("plate", 25), ("gear", 3));
        var b = sim.Building;
        var check = b.Build(new BuildOrder(I("press", 5, 1, 5), I("press", 10, 1, 5), I("press", 15, 1, 5)));
        Assert.Equal((BuildReason.TooExpensive, "plate:5"), (check.First, string.Join(",", check.Missing)));
        Assert.Equal(25, sim.Machines.CountOf(box, sim.Good("plate")));
        var partly = b.Build(new BuildOrder(I("press", 5, 1, 5), I("press", 5, 1, 6), I("press", 10, 1, 5), I("press", 15, 1, 5)) { Partly = true });
        Assert.Equal(new[] { Reason.None, BuildReason.NoSpace, Reason.None, BuildReason.TooExpensive }, partly.Why);
        Assert.Equal((5, 1), (sim.Machines.CountOf(box, sim.Good("plate")), sim.Machines.CountOf(box, sim.Good("gear"))));

        // Half of it, and what was in it lies there.
        var press = partly.Built[0].Entity!;
        sim.Machines.Choose(press, "plates");
        sim.Machines.Put(press, sim.Good("ore"), 3);
        var down = b.TakeDown(b.At(new(6, 2, 7)));
        Assert.Equal("plate:5", string.Join(",", down.Cost));
        Assert.Equal((10, 1), (sim.Machines.CountOf(box, sim.Good("plate")), sim.Machines.CountOf(box, sim.Good("gear"))));
        Assert.Equal(3, sim.Entities.At(new(5, 1, 5)).Sum(sim.Entities.CountOf));

        // Undone it stands again, for what it brought, and works by the same recipe.
        Assert.True(b.Undo().IsNone);
        Assert.Equal(5, sim.Machines.CountOf(box, sim.Good("plate")));
        Assert.Equal("plates", sim.Machines.Of(sim.Entities.At(new(6, 2, 7))[0])!.Chosen!.Name);
        // And the order before it, for all it cost, though the one press is a new thing.
        Assert.True(b.Undo().IsNone);
        Assert.Equal((25, 3), (sim.Machines.CountOf(box, sim.Good("plate")), sim.Machines.CountOf(box, sim.Good("gear"))));
        Assert.Single(sim.Machines.All);
    }

    [Fact]
    public void Moving_and_turning_and_back()
    {
        var sim = New();
        var b = sim.Building;
        var press = b.Build(new BuildOrder(I("press", 10, 1, 10))).Built[0].Entity!;
        sim.Machines.Choose(press, "gears");
        sim.Machines.Put(press, sim.Good("plate"), 4);
        Assert.True(b.CheckMove(press, new(11, 1, 10), 1).Ok); // over its own place
        Assert.Equal(BuildReason.NoSpace, b.CheckMove(press, new(11, 0, 10), 1).First);
        Assert.True(b.Move(press, new(11, 1, 10), 1).Ok);
        Assert.Equal((new Int3(11, 1, 10), 1), (press.Cell, press.Rotation));
        Assert.Equal(4, sim.Machines.CountOf(press, sim.Good("plate")));
        var blocker = sim.Entities.Spawn("box", new(10, 1, 11))!;
        Assert.Equal(BuildReason.NoSpace, b.Undo());
        Assert.Equal(2, b.UndoCount(0));
        sim.Entities.Remove(blocker);
        Assert.True(b.Undo().IsNone);
        Assert.Equal((new Int3(10, 1, 10), 0), (press.Cell, press.Rotation));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Copies_can_be_turned(int rotation)
    {
        var sim = New();
        var b = sim.Building;
        b.Build(new BuildOrder(b.Line("shaft", new(3, 1, 4), new(4, 1, 4)).Concat(new[] { I("press", 5, 1, 3), I("wall", 3, 1, 3), I("wall", 6, 1, 5, 1), I("picture", 3, 1, 3), I("planks", 3, 1, 5), I("door", 4, 1, 3) }).ToList()));
        sim.Machines.Choose(sim.Machines.All[0].Entity!, "gears");
        var print = b.Copy(new(3, 1, 3), new(6, 3, 5));
        Assert.Equal(8, print.Count);
        var made = b.Build(new BuildOrder(print.At(new(20, 1, 20), rotation)));
        Assert.True(made.Ok, string.Join(", ", made.Why));
        var again = b.Copy(new(20, 1, 20), new Int3(20, 1, 20) + ((rotation & 1) == 0 ? new Int3(3, 2, 2) : new Int3(2, 2, 3)));
        Assert.Equal(8, again.Count);
        var press = sim.Machines.All[1];
        Assert.Equal("gears", press.Chosen!.Name);
        Assert.Contains(again.At(default), i => i.Def == "door");
        sim.Steps(1);
        Assert.True(press.Node!.Connected(0));
        // Turned back it is the first again.
        b.Build(new BuildOrder(again.At(new(20, 1, 10), 4 - rotation)));
        Assert.Equal(print.At(default).Select(i => i.ToString()).Order(), b.Copy(new(20, 1, 10), new(23, 3, 12)).At(default).Select(i => i.ToString()).Order());
    }

    [Fact]
    public void Workers_carry_out_a_plan()
    {
        var sim = New();
        var b = sim.Building;
        var ended = new List<(string, bool)>();
        b.SiteEnded += (s, done) => ended.Add((s.Item.Def, done));
        var plan = b.Build(new BuildOrder(new BuildItem("press", new(10, 1, 10)) { State = new[] { ("recipe", (EntityValue)"gears") } }, I("block", 14, 1, 10)) { AsPlan = true });
        var (press, block) = (plan.Sites[0].Item.Def == "press" ? plan.Sites[0] : plan.Sites[1], plan.Sites[0].Item.Def == "press" ? plan.Sites[1] : plan.Sites[0]);
        Assert.Single(sim.Structure.Blueprints);
        Assert.Equal(BuildReason.AlreadyPlanned, b.Check(new BuildOrder(I("sofa", 10, 1, 11)) { AsPlan = true }).First);

        var worker = sim.Spawn("worker", new(3, 1, 3));
        sim.Entities.SpawnGoods(sim.Good("plate"), new(4, 1, 3), 20);
        sim.Entities.SpawnGoods(sim.Good("gear"), new(4, 1, 4), 1);
        sim.Entities.SpawnGoods(sim.Good("ore"), new(4, 1, 5), 4);
        Fetch("plate", press);
        Assert.Equal("gear:1", string.Join(",", b.MissingAt(press)));
        Assert.True(sim.OrderBuild(worker, press)); // told at once, but on arrival something is missing
        Run();
        Assert.Equal(0, press.Done);
        Fetch("gear", press);
        byte[] file = Bytes(sim);
        Assert.True(sim.OrderBuild(worker, press));
        Run();
        Assert.Equal("gears", sim.Machines.All.Single().Chosen!.Name);
        Assert.Equal(10, All(sim, "plate")); // ten are in the press, ten in the worker's hands

        Fetch("ore", block);
        Assert.InRange(sim.Structure.Blueprints.Single().Progress, 1, 254);
        var idler = sim.Spawn("idler", new(14, 1, 10));
        Assert.True(sim.OrderBuild(worker, block));
        Run();
        Assert.Equal(BuildReason.AgentInTheWay, block.Blocked);
        sim.OrderMove(idler, new(20, 1, 20));
        sim.Steps(30);
        Assert.Equal(new[] { ("press", true), ("block", true) }, ended);
        Assert.True(sim.World.IsFullSolid(new(14, 1, 10)));
        Assert.Empty(sim.Structure.Blueprints);
        Assert.Equal(1, b.BuiltEver("press"));

        // From the file, in the middle of it.
        var later = Load(file);
        Assert.Equal(2, later.Building.Sites.Count);
        var same = later.Building.Sites.Single(s => s.Item.Def == "press");
        Assert.True(same.Supplied);
        Assert.True(later.OrderBuild(later.Agents[0], same));
        later.Steps(200);
        Assert.Equal("gears", later.Machines.All.Single().Chosen!.Name);

        void Fetch(string good, BuildSite site)
        {
            var stack = sim.Entities.All.First(e => e.Def.Name == good);
            Assert.True(sim.OrderInteract(worker, stack, VerbNames.Take));
            Run();
            Assert.True(sim.OrderSupply(worker, site, stack));
            Run();
        }

        void Run()
        {
            for (int i = 0; i < 3000 && worker.Job != null; i++) sim.Step();
            Assert.Null(worker.Job);
        }
    }

    [Fact]
    public void Plans_given_up_and_plans_to_take_down()
    {
        var sim = New();
        var b = sim.Building;
        var site = b.Build(new BuildOrder(I("press", 10, 1, 10)) { AsPlan = true }).Sites[0];
        Assert.Equal(7, b.Bring(site, sim.Good("plate"), 7));
        Assert.Equal(0, b.Bring(site, sim.Good("ore"), 7));
        Assert.True(b.Undo().IsNone);
        Assert.Empty(b.Sites);
        Assert.Equal(7, All(sim, "plate"));

        // The blueprint of a wall is called off by somebody who knows only of blueprints.
        site = b.Build(new BuildOrder(I("block", 5, 1, 5)) { AsPlan = true }).Sites[0];
        b.Bring(site, sim.Good("ore"), 2);
        sim.Structure.Cancel(sim.Structure.Blueprints.Single().Id);
        sim.Steps(1);
        Assert.Empty(b.Sites);
        Assert.Equal(2, All(sim, "ore"));

        b.Funds = new BoxFunds(sim, _ => Array.Empty<Entity>()); // what comes back lies there
        var press = b.Build(new BuildOrder(I("press", 10, 1, 14)) { Quiet = true }).Built[0];
        site = b.TakeDown(new[] { press }, asPlan: true).Sites[0];
        Assert.Equal(BuildReason.AlreadyPlanned, b.CheckTakeDown(new[] { press }, asPlan: true).First);
        var worker = sim.Spawn("worker", new(3, 1, 3));
        Assert.True(sim.OrderBuild(worker, site));
        sim.Steps(200);
        Assert.False(press.Entity!.Alive);
        Assert.Equal(12, All(sim, "plate")); // half of the ten lies there
    }

    [Fact]
    public void Without_funds_nothing_was_paid_and_nothing_comes_back()
    {
        var sim = New();
        var b = sim.Building;
        var press = b.Build(new BuildOrder(I("press", 10, 1, 14))).Built;
        Assert.Empty(b.CheckTakeDown(press, asPlan: true).Cost);
        var site = b.TakeDown(press, asPlan: true).Sites[0];
        while (!site.Units.Equals(site.Done)) Assert.True(b.WorkAt(site).IsNone);
        Assert.Empty(sim.Entities.All);
    }

    [Fact]
    public void A_price_the_game_works_out()
    {
        var sim = New();
        var box = Depot(sim, ("plate", 25), ("gear", 3));
        var b = sim.Building;
        // Half price: of the one gear nothing is left.
        b.CostOf = (_, def) => def.Cost.Select(c => c with { Count = c.Count / 2 }).ToList();
        var order = new BuildOrder(I("press", 5, 1, 5));
        Assert.Equal("plate:5", string.Join(",", b.Check(order).Cost));
        Assert.True(b.Build(order).Ok);
        var site = b.Build(new BuildOrder(I("press", 10, 1, 5)) { AsPlan = true }).Sites[0];
        Assert.Equal("plate:5", string.Join(",", b.MissingAt(site)));
        b.TakeDown(b.At(new(5, 1, 5)));
        Same(sim, Load(Bytes(sim)));

        // What cannot be a price is refused before anything has happened.
        byte[] before = Bytes(sim);
        foreach (int count in new[] { -1, 1_000_001 })
        {
            b.CostOf = (_, _) => new GoodsAmount[] { new("plate", count) };
            foreach (bool plan in new[] { false, true })
                Assert.Contains("press", Assert.Throws<InvalidOperationException>(() => b.Build(order with { AsPlan = plan })).Message);
        }
        b.CostOf = (_, _) => new GoodsAmount[] { new("plate", 1), new("plate", 2) };
        Assert.Throws<InvalidOperationException>(() => b.Check(order));
        Assert.Equal(before, Bytes(sim));
    }

    [Fact]
    public void In_turns_it_costs_action_points()
    {
        var sim = New();
        var b = sim.Building;
        var builder = sim.Spawn("builder", new(8, 1, 8));
        builder.MaxActionPoints = 5;
        sim.EnterTurnMode();
        var order = new BuildOrder(I("sofa", 10, 1, 8), I("sofa", 10, 1, 10), I("sofa", 10, 1, 6)) { By = builder };
        Assert.Equal(Reason.NotEnoughPoints, b.Build(order).First); // two for each
        Assert.True(b.Build(order with { Items = order.Items.Take(2).ToList() }).Ok);
        Assert.Equal(1, builder.ActionPoints);
    }

    [Fact]
    public void In_level_text_and_in_the_rules_of_a_scenario()
    {
        const string text = """
            level 1
            size 32 6 32
            legend
            # = solid stone
            end
            box # 0,0,0..31,0,31
            object site 5,1,5 facing=e what=press recipe=gears brought=plate:4 priority=3
            """;
        var level = LevelReader.Read(text, new LevelReadOptions { Materials = Hall().Materials, NewWorld = m => new World(m, Defs()) });
        var sim = New(level.World);
        Assert.Empty(LevelPlant.Spawn(sim, level));
        var site = sim.Building.Sites.Single();
        Assert.Equal(("plate:6,gear:1", 1, 3), (string.Join(",", sim.Building.MissingAt(site)), site.Item.Rotation, site.Priority));

        var s = sim.Scenario;
        s.LoadJson("""
            { "counters": { "seen": 0 },
              "triggers": [ { "name": "first", "on": { "event": "built:press" }, "if": "built(press) == 1", "do": [ { "add": "seen" } ] } ] }
            """);
        sim.Building.Bring(site, sim.Good("plate"), 6);
        sim.Building.Bring(site, sim.Good("gear"), 1);
        while (sim.Building.Sites.Count > 0) Assert.True(sim.Building.WorkAt(site).IsNone);
        sim.Step();
        Assert.Equal(1, s.State.Counter("seen"));
        Assert.Throws<FormatException>(() => s.Condition("built(tower) > 0"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Random_building(int seed)
    {
        var random = new Random(seed);
        var sim = New();
        Depot(sim, ("plate", 40), ("gear", 9), ("ore", 20));
        Simulation? twin = null;
        string[] defs = { "press", "sofa", "box", "block", "slab", "wall", "planks", "door", "picture", "shaft", "steam pipe" };
        long plates = All(sim, "plate"), worth = Worth(sim);
        for (int turn = 0; turn < 350; turn++)
        {
            int what = random.Next(14), a = random.Next(1000), x = random.Next(2, 14), z = random.Next(2, 14), r = random.Next(4);
            string? first = null;
            foreach (var s in twin == null ? new[] { sim } : new[] { sim, twin })
            {
                string did = Act(s, what, a, x, z, r);
                first ??= did;
                Assert.Equal(first, did);
                s.Steps(turn % 3);
            }
            Assert.Equal(worth, Worth(sim));
            if (twin != null) Same(sim, twin);
            if (turn % 20 == 10)
            {
                twin = Load(Bytes(sim));
                var box = twin.Entities.Get(1)!;
                twin.Building.Funds = new BoxFunds(twin, _ => new[] { box });
                Same(sim, twin);
            }
        }

        // Plates wherever they are, and those that everything standing would bring if it gave back all.
        static long Worth(Simulation s)
        {
            long sum = All(s, "plate");
            foreach (var site in s.Building.Sites) sum += s.Building.BroughtTo(site).Where(g => g.Good == "plate").Sum(g => g.Count);
            foreach (var e in s.Entities.All) if (e.Def.Name == "press") sum += 10;
            return sum;
        }

        static string Act(Simulation s, int what, int a, int x, int z, int r)
        {
            var b = s.Building;
            string def = defsOf(a);
            var at = new Int3(x, 1 + a % 3 / 2, z);
            switch (what)
            {
                case <= 3: return Say(b.Build(new BuildOrder(new BuildItem(def, at, r)) { Partly = a % 2 == 0 }));
                case 4: return Say(b.Build(new BuildOrder(b.Line(def, at, at + new Int3(a % 5, 0, a % 4), r)) { Partly = true }));
                case 5 or 6: return Say(b.Build(new BuildOrder(new BuildItem(def, at, r)) { AsPlan = true, Priority = a % 3 }));
                case 7 or 8:
                    if (b.Sites.Count == 0) return "";
                    var site = b.Sites[a % b.Sites.Count];
                    foreach (var need in b.MissingAt(site).ToList())
                    {
                        int have = s.Machines.Take(s.Entities.Get(1)!, s.Good(need.Good), need.Count);
                        Assert.Equal(have, b.Bring(site, s.Good(need.Good), have));
                    }
                    return $"{b.WorkAt(site)} {site.Blocked}";
                case 9: return $"{b.Undo()}";
                case 10:
                    var things = b.At(at).Where(t => t.Entity?.Id != 1 && t.Def.Refund == 100).ToList();
                    return Say(b.TakeDown(things, asPlan: a % 4 == 0));
                case 11:
                    var e = s.Entities.All.Where(e => e.Id != 1 && b.ThingOf(e) != null).Skip(a % 7).FirstOrDefault();
                    return e == null ? "" : Say(b.Move(e, at, r));
                case 12: return b.Sites.Count > 0 && a % 3 == 0 ? $"{b.Cancel(b.Sites[a % b.Sites.Count])}" : "";
                default:
                    var print = b.Copy(at, at + new Int3(3, 2, 3));
                    return Say(b.Build(new BuildOrder(print.At(new(16 + x % 8, 1, 16 + z % 8), r)) { Partly = true }));
            }

            static string defsOf(int a) => new[] { "press", "sofa", "box", "block", "slab", "wall", "planks", "door", "picture", "shaft", "steam pipe" }[a % 11];
            static string Say(BuildCheck c) => $"{c.First} {string.Join(",", c.Why)} {string.Join(",", c.Cost)}";
        }
    }

    [Fact]
    public void A_handler_that_saves_loads_or_throws()
    {
        for (int kind = 0; kind < 3; kind++)
        {
            var sim = New();
            var b = sim.Building;
            var press = b.Build(new BuildOrder(I("press", 5, 1, 5))).Built[0];
            byte[] start = Bytes(sim);
            byte[]? seen = null;
            void On()
            {
                seen = Bytes(sim);
                if (kind == 1) WorldSerializer.LoadInto(sim.World, new MemoryStream(start));
                if (kind == 2) throw new InvalidOperationException("a handler");
            }
            sim.Entities.Added += _ => On();
            b.Built += (_, _) => On();
            sim.Structure.Placed += _ => On();
            var order = new BuildOrder(I("block", 9, 1, 9), I("sofa", 10, 1, 10), I("shaft", 11, 1, 9));
            if (kind == 2) Assert.ThrowsAny<Exception>(() => b.Build(order));
            else Assert.True(b.Build(order).Ok);
            Assert.Equal(kind == 1 ? 1 : 2, sim.Entities.Count);
            var then = Load(seen!);
            Assert.Equal(kind == 1 ? 1 : 2, sim.Building.UndoCount(0));
            Assert.Equal((2, 2), (then.Entities.Count, then.Building.UndoCount(0))); // whole already when it was told
        }
    }

    [Fact]
    public void Damaged_blocks_are_refused()
    {
        var sim = New();
        Depot(sim, ("plate", 40), ("gear", 3));
        var b = sim.Building;
        var press = b.Build(new BuildOrder(I("press", 10, 1, 10))).Built[0].Entity!;
        b.Move(press, new(15, 1, 10), 1);
        b.TakeDown(new[] { b.ThingOf(press)! });
        b.Bring(b.Build(new BuildOrder(I("press", 5, 1, 5), I("block", 9, 1, 9)) { AsPlan = true, Player = 3 }).Sites[1], sim.Good("plate"), 3);
        byte[] block = sim.World.CollectState().Single(x => x.Key == "building").Bytes;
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
                Builder.Check(sim.World, r, 1);
                Assert.False(mustFail && r.BaseStream.Position == bytes.Length);
            }
            catch (Exception e) { Assert.True(e is InvalidDataException or EndOfStreamException or ArgumentException or FormatException, e.ToString()); }
        }
    }

    [Fact]
    public void What_was_moved_was_the_same_thing_before()
    {
        var sim = New();
        var b = sim.Building;
        b.Move(b.Build(new BuildOrder(I("sofa", 10, 1, 10))).Built[0].Entity!, new(15, 1, 10), 1);
        byte[] block = sim.World.CollectState().Single(x => x.Key == "building").Bytes;
        int at = block.AsSpan().LastIndexOf("sofa"u8);
        block[at + 3] ^= 1;
        Assert.Throws<InvalidDataException>(() => Builder.Check(sim.World, new BinaryReader(new MemoryStream(block)), 1));
    }

    [Fact]
    public void Nothing_is_built_where_a_platform_passes_and_a_machine_on_it_rides_along()
    {
        var sim = New();
        ushort wood = sim.World.Materials.Id("wood");
        var lift = sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(2, 2, wood), new MoverPoint[] { new(new(6, 1, 5), "down"), new(new(6, 5, 5), "up") }))!;
        var smelter = sim.Entities.Spawn("smelter", new(6, 1, 5))!;
        sim.Machines.Put(smelter, sim.Good("ore"), 4);
        sim.Machines.Put(smelter, sim.Good("coal"), 2);
        Assert.Equal(BuildReason.NoSpace, sim.Building.Check("sofa", new(6, 1, 5)).First);
        Assert.True(sim.Movers.GoTo(lift, "up"));
        bool refused = false;
        for (int i = 0; i < 1200 && lift.CurrentStop != "up"; i++)
        {
            sim.Step();
            if (!lift.Moving) continue;
            refused = true;
            Assert.Equal(BuildReason.MoverInTheWay, sim.Building.Check("block", lift.Origin).First);
            Assert.Equal(BuildReason.MoverInTheWay, sim.Building.Check("sofa", lift.Origin).First);
        }
        Assert.True(refused);
        Assert.Equal(new Int3(6, 5, 5), smelter.Cell);
        sim.Steps(200);
        Assert.Equal((2, 0), (sim.Machines.CountOf(smelter, sim.Good("plate")), sim.Machines.CountOf(smelter, sim.Good("coal"))));
    }

    /// <summary>The networks put what a file says in place with their next step; whoever finishes a plan or places a machine before that has to know the pipes all the same.</summary>
    [Fact]
    public void Right_after_a_load_the_pipes_of_the_file_are_there_for_plans_and_the_cursor()
    {
        var sim = New();
        ushort pipe = sim.Networks.Catalog.KindId("shaft");
        sim.Networks.AddSegment(new(9, 1, 11), pipe);
        var site = sim.Building.Build(new BuildOrder(I("shaft", 8, 1, 11)) { AsPlan = true }).Sites[0];
        while (site.Done < site.Units - 1) Assert.True(sim.Building.WorkAt(site).IsNone);
        byte[] file = Bytes(sim);

        var other = Load(file);
        Assert.All(other.Building.Connections("press", new(10, 1, 10)), c => Assert.True(c.Joined));
        other = Load(file);
        foreach (var s in new[] { sim, other })
        {
            Assert.True(s.Building.WorkAt(s.Building.Sites[0]).IsNone);
            Assert.Empty(s.Building.Sites);
            Assert.True(s.Networks.TryGetSegment(new(8, 1, 11), pipe, out _));
            s.Steps(12);
            Assert.Equal(1, s.Networks.NetworkCount);
        }
        Same(sim, other);
    }
}
