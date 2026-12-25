using Sim;
using Sim.Ai;
using Sim.Levels;

namespace Sim.Tests;

/// <summary>Ladders and steep stairs (<see cref="ClimbRules"/>): ways, prices, loads, hatches, meeting on them, losing them, saves, building, hauling.</summary>
public class LadderTests
{
    private const int Low = 1, High = 5;

    internal static EntityDefTable Defs()
    {
        var defs = EntityTestWorld.Defs();
        defs.Add(new EntityDef("ladder") { FaceMounted = true, Climb = ClimbRules.Ladder });
        defs.Add(new EntityDef("free ladder") { Climb = ClimbRules.Ladder });
        defs.Add(new EntityDef("steep stairs") { Climb = ClimbRules.SteepStairs });
        defs.Add(new EntityDef("hatch")
        {
            FaceMounted = true, BlocksMovement = true, BlocksSight = true, Openable = true, PassableWhenOpen = true, Carries = true,
            Verbs = new VerbDef[] { new(VerbNames.Open, 0.4, 1), new(VerbNames.Close, 0.4, 1), new(VerbNames.Unlock, 0.8, 2) },
        });
        defs.Add(new EntityDef("ballast") { Carriable = true, Weight = 5, Stack = 50 });
        defs.Add(new EntityDef("plank") { Carriable = true, Weight = 1, Unwieldy = true });
        defs.Add(new EntityDef("crate box") { BlocksMovement = true, Slots = 4 });
        return defs;
    }

    /// <summary>
    /// Ground at y 0 and a floor four metres up from x 6 on, carried by a wall in the plane x = 6. The way up is in the column (5, z 3):
    /// "ladder" on that wall, "free" standing before it, "hatch": inside the building at (8, 3), through a hatch. "stairs": from x 2 up to x 5.
    /// </summary>
    internal static Simulation Storeys(string way = "ladder", bool falling = false)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 8), stone);
        for (int z = 0; z <= 8; z++)
        {
            for (int x = 6; x <= 15; x++) w.SetFace(new(x, High, z), Axis.Y, stone);
            for (int y = Low; y < High; y++) if (way != "hatch" || z != 5 || y > 2) w.SetFace(new(6, y, z), Axis.X, stone);
        }
        var sim = new Simulation(w);
        if (falling) sim.Falls.Enabled = true;
        var e = w.Entities;
        for (int y = Low; y < High; y++)
            switch (way)
            {
                case "ladder": Assert.NotNull(e.SpawnOnFace("ladder", new(6, y, 3), Axis.X, FaceSide.Negative)); break;
                case "free": Assert.NotNull(e.Spawn("free ladder", new(5, y, 3))); break;
                case "stairs": Assert.NotNull(e.Spawn("steep stairs", new(1 + y, y, 3), 1)); break;
                case "hatch": Assert.NotNull(e.Spawn("free ladder", new(8, y, 3))); break;
            }
        if (way == "hatch")
        {
            w.SetFace(new(8, High, 3), Axis.Y, 0);
            Assert.NotNull(e.SpawnOnFace("hatch", new(8, High, 3), Axis.Y));
        }
        return sim;
    }

    private static readonly Int3 Below = new(1, Low, 3), Above = new(11, High, 3);

    private static int Walk(Simulation sim, Agent a, int most = 3000)
    {
        int ticks = 0;
        while (a.Moving && ticks++ < most) sim.Step();
        Assert.False(a.Moving);
        return ticks;
    }

    private static byte[] Save(Simulation sim)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(sim.World, ms);
        return ms.ToArray();
    }

    private static Simulation Load(byte[] file, bool falling = false)
    {
        var sim = new Simulation(new World(MaterialTable.CreateDefault(), Defs()));
        using var ms = new MemoryStream(file);
        WorldSerializer.LoadInto(sim.World, ms);
        return sim;
    }

    [Theory]
    [InlineData("ladder", false)]
    [InlineData("free", false)]
    [InlineData("hatch", false)]
    [InlineData("stairs", false)]
    [InlineData("ladder", true)]
    [InlineData("free", true)]
    [InlineData("hatch", true)]
    [InlineData("stairs", true)]
    public void OneGetsUpAndDownAgain(string way, bool turns)
    {
        var sim = Storeys(way, falling: true);
        var a = sim.Spawn("a", Below);
        a.MaxActionPoints = 200;
        if (turns) sim.EnterTurnMode();
        foreach (var goal in new[] { Above, Below })
        {
            Assert.True(sim.PreviewMove(a, goal, out var route).Accepted);
            int before = a.ActionPoints;
            Assert.True(sim.OrderMove(a, goal).Accepted);
            var cells = new HashSet<Int3> { a.Cell };
            double last = a.Y;
            int ticks = 0;
            while (a.Moving && ticks++ < 2000)
            {
                sim.Step();
                cells.Add(a.Cell);
                Assert.True(Math.Abs(a.Y - last) < 0.06); // no jumps
                last = a.Y;
            }
            Assert.Equal(goal, a.Cell);
            Assert.Null(a.InClimb);
            Assert.True(cells.SetEquals(route!.Cells));
            Assert.True(Math.Abs(ticks * Simulation.TickSeconds - route.Seconds) < 0.05, $"{ticks} ticks, {route.Seconds} s");
            if (!turns) continue;
            Assert.Equal(route.Points[^1], before - a.ActionPoints);
        }
        if (way == "hatch") Assert.True(sim.Entities.All.Single(e => e.Def.Name == "hatch").IsOpen);
    }

    [Fact]
    public void ALadderIsSlowerAndDearerThanSteepStairsAndTheseThanOrdinary()
    {
        // From the foot to the head: the same height, whatever the way along.
        double Seconds(string way, Int3 from, Int3 to, out int points)
        {
            var sim = Storeys(way);
            var a = sim.Spawn("a", from);
            Assert.True(sim.PreviewMove(a, to, out var route).Accepted);
            points = sim.SearchTurnRoutes(a).CostTo(to)!.Value;
            return route!.Seconds;
        }
        double ladder = Seconds("ladder", new(5, 1, 3), new(5, 5, 3), out int ladderPoints);
        double steep = Seconds("stairs", new(1, 1, 3), new(6, 5, 3), out int steepPoints);
        Assert.Equal(4 * 3.5 / 3.2, ladder, 3);
        Assert.Equal(28, ladderPoints);
        Assert.Equal(4 * 5 + 2, steepPoints);

        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort stone = w.Materials.Id("stone");
        for (int i = 0; i <= 8; i++)
        {
            w.SetSolid(new(i, i / 2, 0), stone);
            if (i % 2 == 1) w.SetSolid(new(i, i / 2 + 1, 0), stone, CellShape.Slab);
        }
        w.SetSolid(new(9, 4, 0), stone);
        var plain = new Simulation(w);
        var b = plain.Spawn("b", new(0, 1, 0));
        Assert.True(plain.PreviewMove(b, new(9, 5, 0), out var stairs).Accepted);
        Assert.True(stairs!.Seconds < steep && steep < ladder * 1.05, $"{stairs.Seconds} {steep} {ladder}");
        Assert.True(plain.SearchTurnRoutes(b).CostTo(new(9, 5, 0)) < steepPoints && steepPoints < ladderPoints);
    }

    [Fact]
    public void ALoadOrTheGameKeepsPeopleOffButNotFromGettingDown()
    {
        foreach (string way in new[] { "ladder", "stairs" })
        {
            var sim = Storeys(way);
            var a = sim.Spawn("a", Below);
            var ladder = sim.Entities.All.First(e => e.Def.Climb != null);
            var coins = Enumerable.Range(0, way == "ladder" ? 2 : 4).Select(_ => sim.Entities.Create("ballast")).ToList();
            foreach (var c in coins) Assert.True(sim.Entities.GiveTo(a, c));
            Assert.True(sim.PreviewMove(a, Above, out _).Accepted);
            var coin = sim.Entities.Create("coin");
            sim.Entities.GiveTo(a, coin);
            Assert.Equal(Reason.Unreachable, sim.OrderMove(a, Above).Why);
            Assert.Equal(Reason.TooHeavy, sim.WhyNotClimb(a, ladder));
            sim.Entities.Remove(coin);
            var plank = sim.Entities.Create("plank");
            foreach (var c in coins) sim.Entities.Remove(c);
            sim.Entities.GiveTo(a, plank);
            Assert.Equal(Reason.Unreachable, sim.OrderMove(a, Above).Why);
            sim.Entities.Remove(plank);
            a.CanClimb = false;
            Assert.Equal(Reason.CannotClimb, sim.WhyNotClimb(a, ladder));
            Assert.Equal(Reason.Unreachable, sim.OrderMove(a, Above).Why);
            a.CanClimb = true;
            Assert.True(sim.WhyNotClimb(a, ladder).IsNone);
            Assert.True(sim.OrderMove(a, Above).Accepted);
            while (!Nav.IsPerch(sim.World, a.Cell) || a.Y < 2.9) sim.Step();
            // Handed something heavy half way they still get off, either way.
            Assert.True(sim.Entities.GiveTo(a, sim.Entities.Create("anvil")));
            Assert.True(sim.OrderMove(a, Below).Accepted);
            Assert.True(sim.OrderMove(a, Above).Accepted);
            Walk(sim, a);
            Assert.Equal(Above, a.Cell);
            Assert.Equal(Reason.Unreachable, sim.OrderMove(a, Below).Why);
        }
    }

    [Theory]
    [InlineData("ladder")]
    [InlineData("free")]
    [InlineData("hatch")]
    [InlineData("stairs")]
    public void SearchesAgreeWithThePlainOnes(string way)
    {
        var r = new Random(way.Length);
        for (int seed = 0; seed < 12; seed++)
        {
            var sim = Storeys(way);
            var w = sim.World;
            for (int i = 0; i < 6; i++) w.SetFill(new(r.Next(12), r.Next(2) == 0 ? Low : High, r.Next(8)), w.Materials.Id("snow"), (byte)r.Next(120));
            for (int i = 0; i < 3; i++) w.Entities.Spawn("free ladder", new(r.Next(6), Low + i, r.Next(8)));
            if (seed % 3 == 0) w.Entities.Spawn("steep stairs", new(r.Next(1, 5), Low, r.Next(8)), r.Next(4));
            var a = sim.Spawn("a", Below);
            if (seed % 4 == 1) a.Leap = new LeapRules();
            if (seed % 4 == 2) a.CanClimb = false;
            if (seed % 4 == 3) sim.Spirits.SetBody(a, new AgentBody { Things = false });
            foreach (var from in new[] { Below, new(5, 3, 3), Above, new(3, Low, 6) })
            {
                if (!Nav.IsStandable(w, from, mover: a)) continue;
                sim.Teleport(a, from);
                foreach (var to in new[] { Above, Below, new(5, 4, 3), new(8, Low, 7), new(5, High, 3), new(8, High, 3) })
                    Assert.Equal(NavCellsTests.PlainPath(w, from, to, 20000, 0, a), Nav.FindPath(w, from, to, mover: a));
                var plain = NavCellsTests.PlainCosts(w, from, 60, a);
                Assert.Equal(plain.ToList(), sim.WalkCosts(from, 60, a, 20000).ToList());
            }
        }
    }

    [Fact]
    public void NobodyCutsACornerOrStandsAboutOnALadder()
    {
        var sim = Storeys("hatch");
        var w = sim.World;
        w.Entities.All.Single(e => e.Def.Name == "hatch").Set(StateKeys.Open, true);
        var hole = new Int3(8, High, 3);
        Assert.True(Nav.IsStandable(w, hole) && Nav.IsPerch(w, hole));
        Assert.False(Nav.CanStep(w, new(7, High, 3), new(8, High, 4))); // over the corner of the hole
        Assert.False(Nav.CanStep(w, new(7, High, 2), hole));
        Assert.True(Nav.CanStep(w, new(7, High, 3), hole));
        Assert.DoesNotContain(hole, Nav.NearbyStandable(w, new(7, High, 3), 30));
        Assert.Equal(30, Nav.NearbyStandable(w, new(7, High, 3), 30).Count);
        var group = Enumerable.Range(0, 5).Select(i => sim.Spawn("g" + i, new(i, Low, 1))).ToList();
        Assert.Equal(5, sim.OrderGroupMove(group, new(9, High, 3)));
        for (int i = 0; i < 4000 && group.Exists(g => g.Moving); i++) sim.Step();
        Assert.All(group, g => Assert.True(g.Cell.Y == High && !Nav.IsPerch(w, g.Cell)));
        Assert.Equal(5, group.Select(g => g.Cell).Distinct().Count());
        // Shut and locked it carries, and closes the way.
        var hatch = w.Entities.All.Single(e => e.Def.Name == "hatch");
        hatch.Set(StateKeys.Open, false);
        Assert.True(Nav.IsStandable(w, hole) && !Nav.IsPerch(w, hole));
        hatch.Set(StateKeys.Locked, true);
        Assert.Equal(Reason.Unreachable, sim.OrderMove(group[0], Below).Why);
    }

    [Fact]
    public void SteepStairsAreEnteredFromTheirEnds()
    {
        var sim = Storeys("stairs");
        var w = sim.World;
        Int3 first = new(2, 1, 3), second = new(3, 2, 3);
        Assert.Equal(1.5f, Nav.FeetHeight(w, first));
        Assert.True(Nav.CanStep(w, new(1, 1, 3), first));
        Assert.True(Nav.CanStep(w, first, second));
        Assert.True(Nav.CanStep(w, new(5, 4, 3), new(6, 5, 3))); // over the wall under the floor
        Assert.False(Nav.CanStep(w, new(2, 1, 2), first));
        Assert.False(Nav.CanStep(w, new(3, 1, 3), first));
        Assert.False(Nav.IsStandable(w, new(3, 1, 3))); // no head room under them
        Assert.True(Nav.IsStandable(w, new(4, 1, 3)));
    }

    [Theory]
    [InlineData("ladder")]
    [InlineData("stairs")]
    [InlineData("hatch")]
    public void SavedInAnyTickItGoesOnTheSame(string way)
    {
        foreach (bool turns in new[] { false, true })
        {
            var sim = Storeys(way, falling: true);
            var a = sim.Spawn("a", new(way == "stairs" ? 1 : way == "hatch" ? 7 : 4, Low, 3));
            var b = sim.Spawn("b", new(7, High, way == "hatch" ? 3 : 4));
            b.CanClimb = !turns;
            a.MaxActionPoints = 100;
            if (turns) sim.EnterTurnMode();
            Assert.True(sim.OrderMove(a, Above).Accepted);
            if (!turns) Assert.True(sim.OrderMove(b, Below).Accepted);
            bool climbed = false;
            for (int tick = 0; tick < 500; tick++)
            {
                if (tick % 7 == 0 && tick < 330)
                {
                    var file = Save(sim);
                    var other = Load(file);
                    Assert.Equal(file, Save(other));
                    var (one, two) = (Load(file), other);
                    climbed |= two.Agents[0].InClimb != null;
                    Assert.Equal(a.InClimb, two.Agents[0].InClimb);
                    Assert.Equal(b.CanClimb, two.Agents[1].CanClimb);
                    for (int i = 0; i < 90; i++) { one.Step(); two.Step(); }
                    if (tick % 28 == 0)
                    {
                        var straight = Load(file);
                        for (int i = 0; i < 45; i++) straight.Step();
                        straight = Load(Save(straight));
                        for (int i = 0; i < 45; i++) straight.Step();
                        Assert.Equal(Save(one), Save(straight));
                    }
                }
                sim.Step();
            }
            Assert.True(climbed);
            Assert.Equal(Above, a.Cell);
        }
    }

    [Fact]
    public void AWorldWithoutThemSavesNothingOfThem()
    {
        var sim = Storeys();
        sim.Spawn("a", Below);
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == "simulation.climbs");
        sim.Agents[0].CanClimb = false;
        Assert.Contains(sim.World.CollectState(), b => b.Key == "simulation.climbs");
        Assert.Null(Storeys("none").World.Climbs);
        Assert.Null(Storeys("none").World.Blockers);
    }

    [Fact]
    public void ADamagedBlockChangesNothingOrLoadsWhole()
    {
        var donor = Storeys();
        donor.OrderMove(donor.Spawn("a", Below), Above);
        donor.Spawn("b", new(3, Low, 3)).CanClimb = false;
        while (donor.Agents[0].Y < 2.8) donor.Step();
        donor.Entities.Remove(donor.Entities.LadderIn(new(5, 4, 3))!); // there is a cell to be told of as well
        var blocks = donor.World.CollectState();
        byte[] good = blocks.Single(b => b.Key == "simulation.climbs").Bytes;
        var sim = Storeys();
        sim.Spawn("a", Below);
        byte[] before = Save(sim);
        int refused = 0, taken = 0;

        void Try(byte[] bytes, bool mustFail)
        {
            byte[] file = OldFormats.Write(donor.World, 5, blocks.Select(b => b.Key == "simulation.climbs" ? (b.Key, b.Version, bytes) : b).ToArray());
            var ex = Record.Exception(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(file)));
            if (ex != null)
            {
                Assert.IsType<InvalidDataException>(ex);
                Assert.Equal(before, Save(sim));
                refused++;
                return;
            }
            Assert.False(mustFail);
            Load(Save(sim));
            for (int i = 0; i < 300; i++) sim.Step();
            Assert.Null(sim.Agents[0].InClimb);
            WorldSerializer.LoadInto(sim.World, new MemoryStream(before));
            taken++;
        }

        Try(good, false);
        for (int cut = 0; cut < good.Length; cut++) Try(good[..cut], true);
        Try(good.Append((byte)0).ToArray(), true);
        for (int i = 0; i < good.Length; i++)
            foreach (byte with in new byte[] { 0, 1, 128, 255 })
            {
                var bad = (byte[])good.Clone();
                bad[i] = with;
                Try(bad, false);
            }
        Assert.True(refused > good.Length + 30 && taken > 20, $"{refused} refused, {taken} taken");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhateverIsBuiltAndTakenAwayMeanwhileNobodyIsLost(bool falling)
    {
        int climbed = 0;
        for (int seed = 0; seed < 25; seed++)
        {
            var r = new Random(seed);
            var sim = Storeys(r.Next(2) == 0 ? "hatch" : "ladder", falling);
            var w = sim.World;
            for (int i = 0; i < 4; i++) sim.Spawn("a" + i, new(r.Next(12), Low, i)).Team = i / 3;
            for (int round = 0; round < 60; round++)
            {
                var who = sim.Agents[r.Next(4)];
                Int3 at = new(r.Next(14), r.Next(2) == 0 ? Low : High, r.Next(9)), way = r.Next(2) == 0 ? new(5, r.Next(1, 5), 3) : new(8, r.Next(1, 5), 3);
                switch (r.Next(8))
                {
                    case 0: if (w.Entities.LadderIn(way) is { } ladder) w.Entities.Remove(ladder); break;
                    case 1 or 2: if (w.Entities.LadderIn(way) == null) w.Entities.Spawn("free ladder", way); break;
                    case 3: foreach (var e in w.Entities.All.Where(e => e.Def.Name == "hatch")) e.Set(StateKeys.Open, r.Next(2) == 0); break;
                    case 4: if (r.Next(3) == 0) sim.Stop(who); break;
                    default: sim.OrderMove(who, at); break;
                }
                if (r.Next(6) == 0)
                {
                    var copy = Load(Save(sim));
                    int ticks = r.Next(40);
                    for (int i = 0; i < ticks; i++) { sim.Step(); copy.Step(); }
                    Assert.Equal(Save(sim), Save(copy));
                }
                for (int i = r.Next(60); i > 0; i--)
                {
                    sim.Step();
                    climbed += sim.Agents.Count(a => a.InClimb != null);
                }
            }
            for (int i = 0; i < 1500; i++) sim.Step();
            foreach (var a in sim.Agents)
            {
                Assert.Null(a.InClimb);
                Assert.False(a.Moving);
                Assert.True(Nav.IsStandable(w, a.Cell, ignoreFill: true), $"seed {seed}: {a.Cell}");
                Assert.Equal((a.Cell.X + 0.5, Nav.FeetHeight(w, a.Cell), a.Cell.Z + 0.5), (a.X, a.Y, a.Z));
            }
        }
        Assert.True(climbed > 2000, $"{climbed}");
    }

    [Theory]
    [InlineData("ladder")]
    [InlineData("stairs")]
    public void WhoIsOnItGoesFirstAndNobodyIsStuck(string way)
    {
        var sim = Storeys(way);
        var up = Enumerable.Range(0, 3).Select(i => sim.Spawn("u" + i, new(1, Low, 2 + i))).ToList();
        var down = Enumerable.Range(0, 3).Select(i => sim.Spawn("d" + i, new(8, High, 2 + i))).ToList();
        for (int i = 0; i < 3; i++)
        {
            Assert.True(sim.OrderMove(up[i], new(11, High, 1 + i)).Accepted);
            Assert.True(sim.OrderMove(down[i], new(0, Low, 1 + i)).Accepted);
        }
        int through = 0, ticks = 0;
        while (sim.Agents.Any(a => a.Moving) && ticks++ < 6000)
        {
            sim.Step();
            foreach (var u in up)
                foreach (var d in down)
                    if (u.Cell == d.Cell && Nav.IsPerch(sim.World, u.Cell) && u.Cell.Y is > Low and < High) through++;
        }
        Assert.True(ticks < 6000);
        Assert.All(up, a => Assert.Equal(High, a.Cell.Y));
        Assert.All(down, a => Assert.Equal(Low, a.Cell.Y));

        // Two alone never pass through each other on it.
        sim = Storeys(way);
        var one = sim.Spawn("one", way == "stairs" ? new(1, Low, 3) : new(5, Low, 3));
        var two = sim.Spawn("two", new(6, High, 3));
        sim.OrderMove(one, Above);
        sim.OrderMove(two, Below);
        for (ticks = 0; (one.Moving || two.Moving) && ticks < 3000; ticks++)
        {
            sim.Step();
            Assert.False(Nav.IsPerch(sim.World, one.Cell) && Nav.IsPerch(sim.World, two.Cell));
        }
        Assert.Equal((Above, Below), (one.Cell, two.Cell));
    }

    [Theory]
    [InlineData("ladder", true)]
    [InlineData("ladder", false)]
    [InlineData("free", false)]
    [InlineData("stairs", true)]
    [InlineData("stairs", false)]
    public void WhoseLadderIsTakenAwayComesDown(string way, bool falling)
    {
        for (double height = 1.6; height < 5; height += 0.45)
        {
            var sim = Storeys(way, falling);
            var a = sim.Spawn("a", Below);
            sim.OrderMove(a, Above);
            while (a.Y < height) sim.Step();
            foreach (var e in sim.Entities.All.Where(e => e.Def.Climb != null).ToArray()) sim.Entities.Remove(e);
            var saved = Load(Save(sim));
            for (int i = 0; i < 200; i++) { sim.Step(); saved.Step(); }
            Assert.Equal(Save(sim), Save(saved));
            Assert.Equal(a.Cell.X >= 6 ? High : Low, a.Cell.Y);
            Assert.Equal(a.Cell.Y, a.Y);
            Assert.True(Nav.IsStandable(sim.World, a.Cell));
            Assert.False(a.Moving);
        }
    }

    [Fact]
    public void WhatIsLetGoOfOnALadderLiesBelow()
    {
        foreach (bool falling in new[] { false, true })
        {
            var sim = Storeys("ladder", falling);
            var a = sim.Spawn("a", Below);
            var coin = sim.Entities.Create("coin");
            sim.Entities.GiveTo(a, coin);
            Assert.True(sim.OrderMove(a, new(5, 4, 3)).Accepted);
            Walk(sim, a);
            Assert.Equal(new(5, 4, 3), a.Cell);
            Assert.True(sim.Drop(a, coin));
            for (int i = 0; i < 120; i++) sim.Step();
            Assert.Equal(new(5, 1, 3), coin.Cell);
            Assert.Equal(new(5, 4, 3), a.Cell); // and they still hang there
        }
    }

    // ---- building ----

    private static Simulation Yard(string way = "none")
    {
        var sim = Storeys(way);
        sim.Building.Add(new BuildDef("ladder", BuildForm.OnWall, "ladder"));
        sim.Building.Add(new BuildDef("free ladder", BuildForm.Stands, "free ladder"));
        sim.Building.Add(new BuildDef("steep stairs", BuildForm.Stands, "steep stairs"));
        sim.Building.Add(new BuildDef("machine", BuildForm.Stands, "machine"));
        return sim;
    }

    private static BuildItem[] Run(string def, Int3 from, Int3 step, int count, int rotation = 0) =>
        Enumerable.Range(0, count).Select(i => new BuildItem(def, from + new Int3(step.X * i, step.Y * i, step.Z * i), rotation)).ToArray();

    [Fact]
    public void TheyAreBuiltTakenDownAndComeBack()
    {
        foreach (var (def, items) in new[]
        {
            ("ladder", Run("ladder", new(5, 1, 3), Int3.Up, 4, 1)),
            ("free ladder", Run("free ladder", new(5, 1, 3), Int3.Up, 4)),
            ("steep stairs", Run("steep stairs", new(2, 1, 3), new(1, 1, 0), 4, 1)),
        })
        {
            var sim = Yard();
            var b = sim.Building;
            var a = sim.Spawn("a", Below);
            Assert.False(sim.PreviewMove(a, Above, out _).Accepted);
            var check = b.Build(new BuildOrder(items));
            Assert.True(check.Ok, $"{def}: {check.First}");
            Assert.Equal(4, check.Built.Count);
            Assert.True(sim.PreviewMove(a, Above, out _).Accepted);
            Assert.Equal(BuildReason.NoSpace, b.Check(new BuildOrder(items[1])).First); // not twice
            Assert.True(b.Undo().IsNone);
            Assert.Empty(sim.Entities.All);
            Assert.False(sim.PreviewMove(a, Above, out _).Accepted);

            var things = b.Build(new BuildOrder(items)).Built;
            Assert.True(sim.OrderMove(a, Above).Accepted);
            while (a.Y < 3) sim.Step();
            Assert.Equal(BuildReason.AgentInTheWay, b.TakeDown(things).First);
            Assert.Equal(BuildReason.AgentInTheWay, b.Undo());
            Walk(sim, a);
            Assert.True(b.TakeDown(things).Ok);
            Assert.Empty(sim.Entities.All);
            Assert.Equal(Reason.Unreachable, sim.OrderMove(a, Below).Why);
            Assert.True(b.Undo().IsNone);
            Assert.Equal(4, sim.Entities.Count);
            Assert.True(sim.OrderMove(a, Below).Accepted);
        }
    }

    [Fact]
    public void TheyNeedSomethingToHoldThem()
    {
        var sim = Yard();
        var b = sim.Building;
        Assert.Equal(BuildReason.Unsupported, b.Check("ladder", new(3, 1, 3), 1).First); // no wall
        Assert.Equal(BuildReason.Unsupported, b.Check("free ladder", new(3, 2, 3)).First);
        Assert.Equal(BuildReason.Unsupported, b.Check("steep stairs", new(3, 3, 3), 1).First);
        Assert.True(b.Check("steep stairs", new(5, 4, 3), 1).Ok); // at its head there is the floor
        Assert.Equal(BuildReason.Unsupported, b.Check("steep stairs", new(5, 4, 3), 3).First); // turned round there is nothing
        // On the side of a machine; and further up on the piece below.
        Assert.True(b.Build(new BuildOrder(new BuildItem("machine", new(1, 1, 4)))).Ok);
        Assert.True(b.Build(new BuildOrder(Run("ladder", new(3, 1, 5), Int3.Up, 3, 3))).Ok);
        // Hung from above, the lowest first in the order, and again after undoing.
        for (int y = 1; y < 3; y++) sim.World.SetFace(new(6, y, 6), Axis.X, 0);
        Assert.Equal(BuildReason.Unsupported, b.Check("ladder", new(5, 1, 6), 1).First);
        var run = b.Build(new BuildOrder(Run("ladder", new(5, 1, 6), Int3.Up, 4, 1)));
        Assert.True(run.Ok);
        Assert.True(b.TakeDown(run.Built).Ok);
        Assert.True(b.Undo().IsNone);
        // Without what holds the topmost all of it goes.
        int before = sim.Entities.Count;
        sim.Structure.Remove(Piece.Face(new(6, 4, 6), Axis.X), BuildFlags.IgnoreAgents);
        Assert.Equal(before, sim.Entities.Count);
        sim.Structure.Remove(Piece.Face(new(6, 3, 6), Axis.X), BuildFlags.IgnoreAgents);
        Assert.Equal(before - 4, sim.Entities.Count);
    }

    [Fact]
    public void PeopleCarryNoMoreThanTheLadderAllows()
    {
        foreach (string way in new[] { "ladder", "stairs" })
        {
            var sim = Storeys(way);
            sim.World.Entities.PlaceInCells(sim.Entities.Create("ballast"), new(2, Low, 6));
            var stack = sim.Entities.All.Single(e => e.Def.Name == "ballast");
            stack.Set(StateKeys.Count, 13);
            var worker = sim.Spawn("w", Below);
            sim.Crew.Enlist(worker);
            var good = sim.World.EntityDefs["ballast"];
            var haul = sim.Crew.Add(good, 13, new Int3(2, Low, 6), new Int3(12, High, 6));
            double most = 0;
            int trips = 0, last = Low;
            for (int i = 0; i < 40000 && sim.Crew.Hauls.Count > 0; i++)
            {
                sim.Step();
                if (Nav.IsPerch(sim.World, worker.Cell)) most = Math.Max(most, sim.Entities.CarriedWeight(worker));
                if (worker.Cell.Y == High && last < High) trips++;
                last = worker.Cell.Y;
            }
            Assert.Empty(sim.Crew.Hauls);
            Assert.Equal(13, haul.Brought);
            Assert.Equal(way == "ladder" ? (10, 7) : (20, 4), (most, trips));
        }
    }

    [Fact]
    public void AHunterFollowsUpTheLadder()
    {
        var sim = Storeys("ladder");
        var prey = sim.Spawn("prey", new(5, 3, 3));
        var hunter = sim.Spawn("hunter", Below);
        prey.Team = 1;
        sim.EnableNpcs();
        var beside = sim.Npcs!.ApproachCell(hunter, prey.Cell);
        Assert.Equal(new Int3(5, 2, 3), beside);
        Assert.True(sim.OrderMove(hunter, beside!.Value).Accepted);
        Walk(sim, hunter);
        Assert.True(sim.Npcs!.IsAdjacent(hunter, prey));
        Assert.Null(sim.Entities.LadderIn(new(5, 6, 3)));
    }

    [Fact]
    public void LevelsListThemAsARun()
    {
        var sim = Storeys("none");
        var w = sim.World;
        Assert.Equal(new Int3(6, 1, 3), LevelEntities.SpawnOne(w, Object("ladder", new(5, 1, 3), null, Side.East, "4")).Cell);
        Assert.Equal(4, w.Entities.Count);
        Assert.True(sim.PreviewMove(sim.Spawn("a", Below), Above, out _).Accepted);
        LevelEntities.SpawnOne(w, Object("steep stairs", new(2, 1, 7), 90, null, "4"));
        Assert.Equal(8, w.Entities.Count);
        Assert.NotNull(w.Entities.SteepStairsIn(new(5, 4, 7)));
        foreach (string run in new[] { "0", "-1", "x", "257", "99999999999" })
            Assert.Contains("line 7", Assert.Throws<InvalidOperationException>(() => LevelEntities.SpawnOne(w, Object("free ladder", new(1, 1, 1), null, null, run))).Message);
        // Something is there already, further up: none of it is made.
        w.Entities.Remove(w.Entities.LadderIn(new(5, 1, 3))!);
        Assert.Throws<InvalidOperationException>(() => LevelEntities.SpawnOne(w, Object("ladder", new(5, 1, 3), null, Side.East, "2")));
        Assert.Equal(7, w.Entities.Count);

        static LevelObject Object(string type, Int3 cell, int? facing, Side? face, string run) =>
            new(type, cell, facing, face, new Dictionary<string, string> { ["run"] = run }) { Line = 7 };
    }

    [Fact]
    public void WhatCannotBeIsRefusedWhereItIsSet()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClimbRules { Cost = 0.5f });
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClimbRules { Points = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClimbRules { MostWeight = double.NaN });
        var defs = EntityDefTable.CreateDefault();
        Assert.Throws<ArgumentException>(() => defs.Add(new EntityDef("x") { Climb = ClimbRules.Ladder, BlocksMovement = true }));
        Assert.Throws<ArgumentException>(() => defs.Add(new EntityDef("x") { Climb = ClimbRules.SteepStairs, Size = new(2, 1, 1) }));
        Assert.Throws<ArgumentException>(() => defs.Add(new EntityDef("x") { Carries = true }));
    }
}
