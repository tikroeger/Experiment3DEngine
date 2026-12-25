using Sim;
using Sim.Levels;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>A sea (<see cref="LiquidSource"/>) meets rooms that are exchanged (<see cref="RoomSim"/>) and bodies that float (<see cref="AgentBody"/>).</summary>
public class SeaRoomTests
{
    private const int M = LiquidSource.Metre;
    private static readonly Box3 Sea = new(new(0, 1, 0), new(3, 7, 9));
    /// <summary>A part of the room beside the sea, and one of the sea itself.</summary>
    private static readonly Box3 Hall = new(new(6, 0, 2), new(11, 3, 7)), Pier = new(new(1, 0, 3), new(2, 3, 5));

    /// <summary>The sea at x 0..3, a wall at x 4 with a gate two cells wide and high, a room x 5..15.</summary>
    private static Simulation Coast()
    {
        var w = new World(MaterialTable.CreateDefault(), EntityTestWorld.Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, -1, 0), new(16, 0, 9), stone);
        w.SetSolidBox(new(4, 1, 0), new(16, 7, 9), stone);
        w.SetSolidBox(new(5, 1, 1), new(15, 6, 8), 0);
        w.SetSolidBox(new(4, 1, 4), new(4, 2, 5), 0);
        var sim = new Simulation(w);
        sim.Materials.Bounds = (0, 0, 16, 9);
        sim.Materials.LiquidWalls = WorldSides.All;
        Define(sim);
        return sim;
    }

    private static void Define(Simulation sim)
    {
        const string legend = "legend\n# = solid stone\n~ = fill water 100\nend\n";
        const string hall = "level 1\nsize 6 4 6\n" + legend + "box # 0,0,0..5,0,5\n", pier = "level 1\nsize 2 4 3\n" + legend + "box # 0,0,0..1,0,2\n";
        sim.Rooms.Define("hall", Hall.Min, "wide", [Of("wide", hall), Of("pillars", hall + "box # 1,1,1..2,3,2\nbox # 4,1,3..4,1,4\n"), Of("puddle", hall + "box ~ 0,1,0..5,1,0\n")]);
        sim.Rooms.Define("pier", Pier.Min, "open", [Of("open", pier), Of("stones", pier + "box # 0,1,0..1,1,2\nbox # 0,2,1..0,3,1\n")]);
        static RoomVariant Of(string name, string text) => new(name, LevelReader.Read(text));
    }

    private static int Total(Simulation sim)
    {
        int sum = 0;
        foreach (var c in new Box3(new(0, 0, 0), new(16, 7, 9)).Cells()) sum += sim.World.GetFill(c).Amt;
        return sum;
    }

    private static long Books(Simulation sim) => sim.Liquids.All.Sum(s => s.Given - s.Taken);

    private static byte[] Save(Simulation sim)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(sim.World, ms);
        return ms.ToArray();
    }

    private static Simulation Load(byte[] file)
    {
        var sim = Coast();
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        return sim;
    }

    private static void Calm(Simulation sim)
    {
        for (int i = 0; i < 20_000 && !(sim.Liquids.Settled && sim.Materials.AwakeCount == 0); i++) sim.Step();
        Assert.True(sim.Liquids.Settled && sim.Materials.AwakeCount == 0);
    }

    private static void LevelEverywhere(Simulation sim, int level)
    {
        foreach (var c in new Box3(new(0, 1, 0), new(15, 6, 8)).Cells())
            if (c.X != 4 && !(c.X > 4 && c.Z == 0) && !sim.World.IsFullSolid(c))
                Assert.True(sim.World.GetFill(c).Amt == Math.Clamp(level - c.Y * M, 0, M), $"{c}: {sim.World.GetFill(c).Amt} at {level}");
    }

    [Fact]
    public void TheSeaStandsInWhateverShapeTheRoomHas_AndIsNotPutAwayWithIt()
    {
        var sim = Coast();
        var sea = sim.Liquids.Add("sea", "water", Sea, 3);
        Calm(sim);
        LevelEverywhere(sim, 3 * M);
        int before = Total(sim);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "pillars"));
        Assert.Equal(before - (4 * 2 + 2) * M, Total(sim)); // at once, but where the pillars are
        Assert.Equal(Books(sim), Total(sim));
        LevelEverywhere(sim, 3 * M);
        Calm(sim);
        sea.SetLevel(1.4);
        Calm(sim);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "wide"));
        Assert.Equal(Books(sim), Total(sim));
        Assert.Equal(0, sim.World.GetFill(new(7, 2, 3)).Amt); // not the water of before
        Calm(sim);
        LevelEverywhere(sim, sea.Level);
        Assert.Equal(Books(sim), Total(sim));
    }

    [Fact]
    public void WhatIsNotOfTheSeaIsPutAwayWithTheRoom()
    {
        var sim = Coast();
        ushort snow = sim.World.Materials.Id("snow");
        sim.World.SetFill(new(7, 1, 3), snow, 90);
        var sea = sim.Liquids.Add("sea", "water", Sea, 1.0); // up to its brim it does not come in
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "puddle"));
        Assert.Equal(6 * 100, Total(sim) - Books(sim)); // the room's own
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "wide"));
        Assert.Equal((snow, (byte)90), sim.World.GetFill(new(7, 1, 3)));
        Assert.Equal(90, Total(sim) - Books(sim));
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "puddle"));
        Assert.Equal(100, sim.World.GetFill(new(8, 1, 2)).Amt);
        Assert.True(sea.Open);
    }

    [Fact]
    public void AMouthInARoomGivesNothingWhereItIsSolid_AndIsFullAgainAfterwards()
    {
        var sim = Coast();
        var sea = sim.Liquids.Add("sea", "water", Sea, 2.6);
        Calm(sim);
        int before = Total(sim);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("pier", "stones"));
        Assert.Equal(before - 6 * (sea.Level >= 2 * M ? M : 0) - (sea.Level - 2 * M), Total(sim));
        Assert.Equal(Books(sim), Total(sim));
        Calm(sim);
        LevelEverywhere(sim, sea.Level);
        Assert.Equal(Books(sim), Total(sim));
        Assert.Equal(Reason.None, sim.Rooms.Exchange("pier", "open"));
        Calm(sim);
        LevelEverywhere(sim, sea.Level);
        Assert.Equal((before, before), (Total(sim), (int)Books(sim)));
    }

    /// <summary>Something that listens in throws at every single change of an exchange in turn, also while the sea is put into the new cells.</summary>
    [Fact]
    public void AnExchangeThatFailsAnywhereLeavesTheSeaTheRoomAndTheBooksAsTheyWere()
    {
        var sim = Coast();
        var w = sim.World;
        var sea = sim.Liquids.Add("sea", "water", Sea, 2.6);
        Calm(sim);
        var coin = sim.Entities.Spawn("coin", new(7, 1, 6))!;
        (ushort, byte, ushort)[] Look() => [.. new Box3(new(0, 0, 0), new(16, 7, 9)).Cells().Select(c => (w.GetFill(c).Mat, w.GetFill(c).Amt, w.GetSolid(c)))];
        var look = Look();
        var books = (sea.Given, sea.Taken);
        int at = 0;
        for (bool failed = true; failed; at++)
        {
            int left = at;
            void Fail(Int3 _) { if (left-- == 0) throw new InvalidOperationException("told"); }
            w.ChangedNow += Fail;
            failed = false;
            try { Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "pillars")); }
            catch (InvalidOperationException e) when (e.Message == "told") { failed = true; }
            finally { w.ChangedNow -= Fail; }
            Assert.Equal(failed ? "wide" : "pillars", sim.Rooms.Current("hall"));
            if (!failed) break;
            Assert.Equal(books, (sea.Given, sea.Taken));
            Assert.True(look.AsSpan().SequenceEqual(Look()), $"failed at change {at}");
            Assert.Equal((EntityPlacement.Cells, new Int3(7, 1, 6)), (coin.Placement, coin.Cell));
        }
        Assert.True(at > 100, $"{at}");
        Assert.Equal(Books(sim), Total(sim));
    }

    /// <summary>What is in the mouth of a source that is shut is put away with the room. The sea may stand there when it comes back: then both are there, and what is too much is counted.</summary>
    [Fact]
    public void WaterThatComesBackToWhereTheSeaStandsByNowIsNotLost()
    {
        var sim = Coast();
        var sea = sim.Liquids.Add("sea", "water", Sea, 2.6);
        Calm(sim);
        sea.Open = false;
        Calm(sim);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("pier", "stones"));
        Assert.True(Books(sim) > Total(sim)); // put away
        sea.Open = true;
        Calm(sim);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("pier", "open"));
        Assert.Equal(Books(sim), Total(sim));
        Calm(sim);
        LevelEverywhere(sim, sea.Level);
        Assert.Equal(Books(sim), Total(sim));
    }

    [Theory]
    [InlineData(1.3)] [InlineData(2.6)]
    public void APuddleOfTheNewVariantIsAddedToTheSea(double level)
    {
        var sim = Coast();
        var sea = sim.Liquids.Add("sea", "water", Sea, level);
        Calm(sim);
        foreach (string variant in new[] { "puddle", "wide", "puddle" }) // (once it is in the sea it is the sea's)
        {
            Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", variant));
            Assert.Equal(6 * 100, Total(sim) - Books(sim));
            Calm(sim);
            LevelEverywhere(sim, sea.Level);
            Assert.Equal(6 * 100, Total(sim) - Books(sim));
        }
    }

    /// <summary>Rooms exchanged at any time while the sea comes and goes; one game is saved and loaded now and then, also right before an exchange, and nobody can tell.</summary>
    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(26)]
    public void TheBooksAreRightAndASaveGoesOnTheSame(int seed)
    {
        var (sim, twin) = (Coast(), Coast());
        foreach (var s in new[] { sim, twin })
        {
            s.Liquids.Add("sea", "water", Sea, 2.2);
            s.Liquids.Add("spring", "water", new Box3(new(14, 1, 7), new(15, 2, 8)), 1.3);
        }
        var r = new Random(seed);
        int exchanged = 0;
        // A puddle that hangs together with nothing of the sea is put away with its room, and comes back with it.
        var away = new Dictionary<string, long>();
        for (int round = 0; round < 60; round++)
        {
            int steps = r.Next(1, 120), what = r.Next(6), level = r.Next(2, 45);
            bool open = r.Next(3) > 0;
            if (r.Next(2) == 0) twin = Load(Save(twin));
            foreach (var s in new[] { sim, twin })
            {
                long missing = Books(s) - Total(s);
                Assert.Equal(away.Values.Sum(), missing);
                var was = (Pier: s.Rooms.Current("pier"), Hall: s.Rooms.Current("hall"));
                switch (what)
                {
                    case 0: s.Liquids["sea"].SetLevel(level / 10.0); break;
                    case 1: s.Liquids["sea"].MoveTo(level / 10.0, 5); break;
                    case 2: s.Liquids["spring"].Open = open; break;
                    case 3:
                        if (s.Rooms.Exchange("pier", s.Rooms.Current("pier") == "open" ? "stones" : "open").IsNone) exchanged++;
                        break;
                    default:
                        if (s.Rooms.Exchange("hall", s.Rooms.Current("hall") == "wide" ? "pillars" : "wide").IsNone) exchanged++;
                        break;
                }
                var (left, came) = was.Pier != s.Rooms.Current("pier") ? (was.Pier, s.Rooms.Current("pier")) : (was.Hall, s.Rooms.Current("hall"));
                var next = new Dictionary<string, long>(away);
                if (left != came) (next[left], next[came]) = (Books(s) - Total(s) - missing + away.GetValueOrDefault(came), 0);
                Assert.Equal(next.Values.Sum(), Books(s) - Total(s));
                Assert.All(next.Values, v => Assert.InRange(v, 0, M));
                for (int i = 0; i < steps; i++) s.Step();
                Assert.Equal(next.Values.Sum(), Books(s) - Total(s));
                if (s == twin) away = next;
            }
            Assert.Equal(Save(sim), Save(twin));
        }
        Assert.True(exchanged > 30, $"{exchanged}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhoFloatsGoesOverTheSeaAndThroughIt_AndWhoWalksDoesNot(bool turns)
    {
        var sim = Coast();
        var w = sim.World;
        sim.Falls.Enabled = true;
        var sea = sim.Liquids.Add("sea", "water", Sea, 3.3);
        Calm(sim);
        var ghost = sim.Spawn("g", new(1, 1, 1));
        var walker = sim.Spawn("w", new(1, 1, 7));
        var shy = sim.Spawn("s", new(14, 5, 2));
        sim.Spirits.SetBody(ghost, new AgentBody { Walls = true, Floats = true });
        sim.Spirits.SetBody(walker, new AgentBody { Walls = true });
        sim.Spirits.SetBody(shy, new AgentBody { Floats = true, StoppedBy = ["water"] });
        foreach (var a in sim.Agents) (a.TakesTurns, a.MaxActionPoints) = (true, 80);
        Int3 high = new(2, 5, 7), deep = new(8, 1, 4);
        Assert.False(Nav.IsStandable(w, deep, mover: walker));
        Assert.Null(Nav.FindPath(w, walker.Cell, deep, mover: walker));
        // Neither into it nor right over it, and higher up it may: water stands to y 3.
        Assert.False(Nav.IsStandable(w, new(8, 3, 4), mover: shy));
        Assert.False(Nav.IsStandable(w, new(8, 4, 4), mover: shy));
        Assert.True(Nav.IsStandable(w, new(8, 5, 4), mover: shy));
        Assert.DoesNotContain(Nav.FindPath(w, shy.Cell, new(6, 5, 7), mover: shy)!, c => c.Y < 5);

        if (turns) { sim.EnterTurnMode(); for (int i = 0; i < 9 && sim.ActiveAgent != ghost; i++) { sim.EndTurn(); sim.Step(); } Assert.Equal(ghost, sim.ActiveAgent); }
        foreach (var goal in new[] { high, deep })
        {
            Assert.True(sim.PreviewMove(ghost, goal, out var route).Accepted, $"{goal}");
            Assert.True(sim.OrderMove(ghost, goal).Accepted);
            sea.SetLevel(goal == high ? 1.2 : 4.5); // it does not mind a tide
            int ticks = 0;
            while (ghost.Moving && ticks++ < 3000) sim.Step();
            Assert.Equal(goal, ghost.Cell);
            Assert.Equal(goal.Y, ghost.Y);
            Assert.InRange(ticks * Simulation.TickSeconds, route!.Seconds - 0.1, route.Seconds + 0.1); // nor is it slower in it
        }
        for (int i = 0; i < 300; i++) sim.Step();
        Assert.Equal(deep, ghost.Cell); // it hangs where it is
        Assert.Equal(Books(sim), Total(sim));
    }
}
