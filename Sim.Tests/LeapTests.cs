using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Leaping over a cell (<see cref="Agent.Leap"/>): ways, previews, prices, what happens if something breaks meanwhile, saves.</summary>
public class LeapTests
{
    private static World NewWorld() => new(MaterialTable.CreateDefault(), Defs());

    /// <summary>A floor at y 5 with a gap of <paramref name="wide"/> cells from x 6 on, all across, and ground at y 0.</summary>
    private static Simulation Gap(int wide = 1, bool falling = true, bool canLeap = true)
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(13, 0, 6), stone);
        w.SetSolidBox(new(0, 5, 0), new(5, 5, 6), stone);
        w.SetSolidBox(new(6 + wide, 5, 0), new(13, 5, 6), stone);
        var sim = new Simulation(w);
        if (falling) sim.Falls.Enabled = true;
        var a = sim.Spawn("a", new(2, 6, 3));
        if (canLeap) a.Leap = new LeapRules();
        return sim;
    }

    private static void Run(Simulation sim, int ticks) { for (int i = 0; i < ticks; i++) sim.Step(); }

    private static void UntilInTheAir(Simulation sim, double progress)
    {
        var a = sim.Agents[0];
        for (int i = 0; i < 600; i++)
        {
            if (a.InLeap is { } leap && leap.Progress >= progress) return;
            sim.Step();
        }
        Assert.Fail("no leap");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGapOfOneCellIsLeaptOverByWhoCan(bool turns)
    {
        var sim = Gap();
        var a = sim.Agents[0];
        a.MaxActionPoints = 30;
        var goal = new Int3(9, 6, 3);
        a.Leap = null;
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, goal).Why);
        a.Leap = new LeapRules { Points = 7 };
        if (turns) sim.EnterTurnMode();
        Assert.True(sim.PreviewMove(a, goal, out var route).Accepted);
        Assert.Equal(1, Enumerable.Range(1, route!.Cells.Count - 1).Count(i => Nav.IsLeap(route.Cells[i - 1], route.Cells[i])));
        Assert.DoesNotContain(route.Cells, c => c.X == 6);
        if (turns) Assert.Equal(3 * 2 + 7 + 2 * 2, route.Points[^1]);
        int before = a.ActionPoints, leaps = 0, ticks = 0;
        sim.Leapt += (who, from, to) => { leaps++; Assert.Equal((a, new Int3(5, 6, 3), new Int3(7, 6, 3)), (who, from, to)); };
        Assert.True(sim.OrderMove(a, goal).Accepted);
        double highest = 0;
        while (a.Moving && ticks++ < 1000)
        {
            sim.Step();
            Assert.NotEqual(6, a.Cell.X);
            highest = Math.Max(highest, a.Y);
        }
        Assert.Equal(goal, a.Cell);
        Assert.Equal(1, leaps);
        Assert.InRange(highest, 6.3, 6.36);
        Assert.Equal(6, a.Y);
        Assert.True(Math.Abs(ticks * Simulation.TickSeconds - route.Seconds) < 0.05, $"{ticks} ticks, {route.Seconds} s");
        if (turns) Assert.Equal(before - 17, a.ActionPoints);
    }

    [Fact]
    public void NobodyLeapsFurtherOrThroughSomething()
    {
        var goal = new Int3(9, 6, 3);
        var two = Gap(wide: 2);
        Assert.Equal(Reason.Unreachable, two.OrderMove(two.Agents[0], goal).Why);
        var sim = Gap();
        var w = sim.World;
        var a = sim.Agents[0];
        ushort stone = w.Materials.Id("stone");
        Int3 from = new(5, 6, 3), to = new(7, 6, 3);
        Assert.True(Nav.CanLeap(w, from, to));
        foreach (var c in new Int3[] { new(6, 6, 3), new(6, 7, 3) })
        {
            w.SetSolid(c, stone);
            Assert.False(Nav.CanLeap(w, from, to));
            w.SetSolid(c, MaterialTable.Air);
        }
        foreach (var c in new Int3[] { new(6, 7, 3), new(7, 6, 3) })
        {
            w.SetFace(c, Axis.X, stone);
            Assert.False(Nav.CanLeap(w, from, to));
            w.SetFace(c, Axis.X, MaterialTable.Air);
        }
        w.SetSolid(new(6, 4, 3), stone); // whatever is below
        Assert.True(Nav.CanLeap(w, from, to));
        Assert.False(Nav.CanLeap(w, from, new(7, 6, 5)));
        Assert.False(Nav.CanLeap(w, from, new(6, 6, 4)));
        // Where one can walk one walks.
        w.SetSolidBox(new(6, 5, 0), new(6, 5, 6), stone);
        Assert.True(sim.PreviewMove(a, goal, out var route).Accepted);
        Assert.Equal(8, route!.Cells.Count);
    }

    [Fact]
    public void AMissingTreadOfAStairIsLeaptOverUpAndDown()
    {
        for (int broken = 5; broken <= 7; broken++)
        {
            var w = NewWorld();
            ushort stone = w.Materials.Id("stone");
            w.SetSolidBox(new(0, 0, 0), new(4, 0, 2), stone);
            // Half a metre a cell: a half block, a full one, and so on.
            for (int i = 0; i < 6; i++)
            {
                int height = i + 1; // in halves above the ground's top
                var c = new Int3(5 + i, 1 + (height - 1) / 2, 1);
                if (height % 2 == 1) w.SetSolid(c, stone, CellShape.Slab);
                else w.SetSolid(c, stone);
            }
            w.SetSolidBox(new(11, 3, 0), new(13, 3, 2), stone);
            foreach (int y in new[] { 1, 2, 3 }) w.SetSolid(new(broken, y, 1), MaterialTable.Air);
            var sim = new Simulation(w);
            var a = sim.Spawn("a", new(3, 1, 1));
            Assert.Equal(Reason.Unreachable, sim.OrderMove(a, new(12, 4, 1)).Why);
            a.Leap = new LeapRules();
            foreach (var goal in new Int3[] { new(12, 4, 1), new(3, 1, 1) })
            {
                Assert.True(sim.OrderMove(a, goal).Accepted, $"tread {broken} to {goal}");
                Run(sim, 500);
                Assert.Equal(goal, a.Cell);
            }
        }
    }

    [Fact]
    public void IfTheFarSideBreaksTheyFallThere()
    {
        foreach (double when in new[] { 0.1, 0.6 })
        {
            var sim = Gap();
            var a = sim.Agents[0];
            Fall? landed = null;
            sim.Falls.Landed += f => landed = f;
            int leaps = 0;
            sim.Leapt += (_, _, _) => leaps++;
            sim.OrderMove(a, new(9, 6, 3));
            UntilInTheAir(sim, when);
            sim.World.SetSolid(new(7, 5, 3), MaterialTable.Air);
            Run(sim, 300);
            Assert.Equal(new Int3(7, 1, 3), a.Cell);
            Assert.Equal((7.5, 1.0, 3.5), (a.X, a.Y, a.Z));
            Assert.NotNull(landed);
            Assert.Equal(0, leaps);
            Assert.Null(a.InLeap);
        }
    }

    [Fact]
    public void IfWhatTheyLeaptFromBreaksTheyDoNotCare()
    {
        var sim = Gap();
        var a = sim.Agents[0];
        sim.OrderMove(a, new(9, 6, 3));
        UntilInTheAir(sim, 0.05);
        sim.World.SetSolid(new(5, 5, 3), MaterialTable.Air);
        Run(sim, 300);
        Assert.Equal(new Int3(9, 6, 3), a.Cell);
    }

    [Fact]
    public void IfTheFarSideIsShutTheyFallIntoTheGapAndIfTheGapIsTheyComeBack()
    {
        var sim = Gap();
        var a = sim.Agents[0];
        ushort stone = sim.World.Materials.Id("stone");
        sim.OrderMove(a, new(9, 6, 3));
        UntilInTheAir(sim, 0.2);
        sim.World.SetSolidBox(new(7, 6, 0), new(7, 8, 6), stone);
        Run(sim, 300);
        Assert.Equal(new Int3(6, 1, 3), a.Cell);
        Assert.Equal((6.5, 1.0, 3.5), (a.X, a.Y, a.Z));

        sim = Gap();
        a = sim.Agents[0];
        sim.OrderMove(a, new(9, 6, 3));
        UntilInTheAir(sim, 0.2);
        sim.World.SetSolidBox(new(6, 6, 0), new(6, 8, 6), stone);
        Run(sim, 300);
        Assert.Equal(new Int3(5, 6, 3), a.Cell);
        Assert.Equal((5.5, 6.0, 3.5), (a.X, a.Y, a.Z));
        Assert.False(a.Moving);
    }

    /// <summary>In the second half the far side and the gap are shut at once: nobody ends up in stone while there is room where they came from.</summary>
    [Theory]
    [InlineData(6, 5)]
    [InlineData(5, 7)]
    public void IfTheGapIsShutAsWellTheyAreBackWhereTheyWere(int from, int ends)
    {
        var sim = Gap();
        var a = sim.Agents[0];
        sim.OrderMove(a, new(9, 6, 3));
        UntilInTheAir(sim, 0.55);
        Assert.Equal(new Int3(7, 6, 3), a.Cell);
        sim.World.SetSolidBox(new(from, 6, 2), new(7, 8, 4), sim.World.Materials.Id("stone"));
        for (int i = 0; i < 100; i++)
        {
            sim.Step();
            Assert.Equal(new Int3(ends, 6, 3), a.Cell);
            byte[] file = LoadFixTests.Saved(sim.World);
            var world = NewWorld();
            _ = new Simulation(world);
            LoadFixTests.Load(world, file);
            Assert.Equal(file, LoadFixTests.Saved(world));
        }
        Assert.Equal((ends + 0.5, 3.5), (a.X, a.Z));
        Assert.Null(a.InLeap);
        Assert.False(a.Moving);
        if (ends == 5) Assert.True(sim.OrderMove(a, new(2, 6, 3)));
    }

    [Fact]
    public void AnOrderInTheAirCountsFromWhereTheyLandAndOneBeforeItAtOnce()
    {
        var sim = Gap();
        var a = sim.Agents[0];
        sim.OrderMove(a, new(9, 6, 3));
        UntilInTheAir(sim, 0.3);
        Assert.True(sim.OrderMove(a, new(2, 6, 3)).Accepted);
        Assert.NotNull(a.InLeap);
        int leaps = 0;
        sim.Leapt += (_, _, _) => leaps++;
        Run(sim, 400);
        Assert.Equal(new Int3(2, 6, 3), a.Cell);
        Assert.Equal(2, leaps); // there and back
        // Told to, and told otherwise before anything has happened.
        sim.Teleport(a, new(5, 6, 3));
        Assert.True(sim.OrderMove(a, new(7, 6, 3)).Accepted);
        sim.Stop(a);
        Run(sim, 60);
        Assert.Equal(new Int3(5, 6, 3), a.Cell);
        sim.OrderMove(a, new(7, 6, 3));
        sim.OrderMove(a, new(3, 6, 3));
        Run(sim, 200);
        Assert.Equal(new Int3(3, 6, 3), a.Cell);
        Assert.Equal(2, leaps);
    }

    [Fact]
    public void TheyAreHeardWhenTheyLand()
    {
        var sim = Gap();
        var a = sim.Agents[0];
        a.FootstepLoudness = 3;
        a.Leap = new LeapRules { Loudness = 4 };
        var npcs = sim.EnableNpcs(1);
        var guard = sim.Spawn("g", new(13, 6, 6));
        guard.Team = 1;
        var brain = npcs.Add(guard, new NpcArchetype { Name = "guard", Behaviours = new Behaviour[] { new Idle() } });
        var heard = new List<(double Loudness, bool InAir, int X)>();
        sim.NoiseEmitted += n => { if (n.Source == a) heard.Add((n.Loudness, a.InLeap != null, a.Cell.X)); };
        sim.OrderMove(a, new(9, 6, 3));
        Run(sim, 300);
        Assert.Equal(new[] { (3.0, false, 3), (3.0, false, 4), (3.0, false, 5), (12.0, false, 7), (3.0, false, 8), (3.0, false, 9) }, heard);
        Assert.NotNull(brain);
    }

    /// <summary>Somebody lands after a leap, somebody falls, a thrown stone lands: a guard hears the same of it if the game was saved and loaded the tick before.</summary>
    [Theory]
    [InlineData("leap", false), InlineData("leap", true), InlineData("fall", false), InlineData("stone", false)]
    public void WhatIsHeardOfALandingIsTheSameAfterALoadInAnyTick(string what, bool turns)
    {
        static World Empty()
        {
            var defs = Defs();
            defs.Add(new EntityDef("pebble") { Carriable = true, Weight = 0.5, Flies = new FlightRules { Noise = 14 } });
            return new(MaterialTable.CreateDefault(), defs);
        }
        static void Guards(Simulation s) => s.EnableNpcs(1).Register(new NpcArchetype { Name = "guard", Behaviours = new Behaviour[] { new Investigate(), new Idle() } });
        var w = Empty();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(13, 0, 6), stone);
        w.SetSolidBox(new(0, 5, 0), new(5, 5, 6), stone);
        w.SetSolidBox(new(7, 5, 0), new(13, 5, 6), stone);
        var sim = new Simulation(w);
        sim.Falls.Enabled = true;
        Guards(sim);
        var a = sim.Spawn("a", new(4, 6, 3));
        a.Leap = new LeapRules { Loudness = 20 };
        a.MaxActionPoints = 40;
        var guard = sim.Spawn("g", new(13, 6, 6));
        guard.Team = 1;
        sim.Factions.Set(1, 0, Relation.Hostile);
        guard.Facing = Math.PI / 2;
        sim.Npcs!.Add(guard, sim.Npcs.ArchetypeNamed("guard")!);
        if (turns) sim.EnterTurnMode();
        if (what == "stone")
        {
            var pebble = sim.Entities.Create("pebble");
            Assert.True(sim.Entities.GiveTo(a, pebble));
            Assert.True(sim.OrderThrow(a, pebble, new Int3(9, 6, 3)));
        }
        else Assert.True(sim.OrderMove(a, new(what == "leap" ? 7 : 5, 6, 3)));
        int told = 0;
        sim.NoiseEmitted += _ => told++;
        for (int tick = 0; tick < 140; tick++)
        {
            if (what == "fall" && tick == 40) w.SetSolidBox(new(0, 5, 0), new(5, 5, 6), MaterialTable.Air);
            var other = MoverTestWorld.Load(MoverTestWorld.Save(sim), Empty);
            Guards(other);
            int before = told, there = 0;
            other.NoiseEmitted += _ => there++;
            sim.Step();
            other.Step();
            Assert.Equal((tick, told - before), (tick, there));
            Assert.Equal(MoverTestWorld.Save(sim), MoverTestWorld.Save(other));
        }
        Assert.True(told > 0);
    }

    /// <summary>Somebody stands before the gap, held up by a friend on the far side or with the order just given, and the far side becomes a place they never go.</summary>
    [Theory]
    [InlineData(false, true), InlineData(false, false), InlineData(true, false)]
    public void TheyDoNotLeapIntoWhatHasBecomeForbiddenMeanwhile(bool turns, bool friend)
    {
        var sim = Gap();
        var a = sim.Agents[0];
        a.MaxActionPoints = 30;
        bool burns = false;
        sim.WayCost = (_, c) => burns && c.X is 7 or 8 ? float.PositiveInfinity : 0;
        Assert.True(sim.OrderMove(a, new(5, 6, 3)));
        Run(sim, 200);
        if (turns) sim.EnterTurnMode();
        if (friend) sim.Spawn("b", new(7, 6, 3));
        int before = a.ActionPoints;
        Assert.True(sim.OrderMove(a, new(10, 6, 3)));
        if (friend) Run(sim, 5);
        Assert.Equal(friend, a.Waiting);
        burns = true;
        for (int i = 0; i < 300; i++)
        {
            sim.Step();
            Assert.Null(a.InLeap);
        }
        Assert.Equal((new Int3(5, 6, 3), before, false), (a.Cell, a.ActionPoints, a.Moving));
    }

    [Theory]
    [InlineData("wall"), InlineData("floor"), InlineData("ability")]
    public void ALeapThatNeverBeginsCostsNoPoints(string what)
    {
        var sim = Gap();
        var a = sim.Agents[0];
        a.MaxActionPoints = 30;
        sim.EnterTurnMode();
        Assert.True(sim.OrderMove(a, new(5, 6, 3)));
        Run(sim, 200);
        int before = a.ActionPoints;
        Assert.True(sim.OrderMove(a, new(9, 6, 3)));
        Assert.Equal(before - a.Leap!.Points, a.ActionPoints);
        if (what == "wall") sim.World.SetSolidBox(new(6, 6, 0), new(6, 7, 6), sim.World.Materials.Id("stone"));
        else if (what == "floor") sim.World.SetSolidBox(new(7, 5, 0), new(8, 5, 6), MaterialTable.Air);
        else a.Leap = null;
        Run(sim, 200);
        Assert.Equal((new Int3(5, 6, 3), before, false), (a.Cell, a.ActionPoints, a.Moving));
    }

    [Fact]
    public void SomethingBetterNotSteppedOnIsLeaptOver()
    {
        var sim = Gap();
        var a = sim.Agents[0];
        sim.World.SetSolidBox(new(6, 5, 0), new(6, 5, 6), sim.World.Materials.Id("stone"));
        sim.WayCost = (_, c) => c.X == 6 ? float.PositiveInfinity : 0;
        Assert.True(sim.OrderMove(a, new(9, 6, 3)).Accepted);
        for (int i = 0; i < 300; i++)
        {
            sim.Step();
            Assert.NotEqual(6, a.Cell.X);
        }
        Assert.Equal(9, a.Cell.X);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SavedInAnyTickItGoesOnTheSame(bool turns)
    {
        var sim = Gap();
        var a = sim.Agents[0];
        a.MaxActionPoints = 40;
        if (turns) sim.EnterTurnMode();
        a.Leap = new LeapRules { Seconds = 0.7, Height = 0.5, Points = 9, Cost = 5.5f, Loudness = 1.5 };
        Assert.True(sim.OrderMove(a, new(9, 6, 3)).Accepted);
        int inAir = 0;
        for (int tick = 0; tick < 200; tick++)
        {
            if (tick is 0 || a.InLeap != null)
            {
                inAir += a.InLeap != null ? 1 : 0;
                byte[] file = MoverTestWorld.Save(sim);
                var other = MoverTestWorld.Load(file, NewWorld);
                Assert.Equal(file, MoverTestWorld.Save(other));
                Assert.Equal((a.Leap, a.InLeap), (other.Agents[0].Leap, other.Agents[0].InLeap));
                var twin = MoverTestWorld.Load(file, NewWorld);
                Run(other, 150);
                Run(twin, 150);
                Assert.Equal(new Int3(9, 6, 3), other.Agents[0].Cell);
                Assert.Equal(MoverTestWorld.Save(twin), MoverTestWorld.Save(other));
            }
            sim.Step();
        }
        Assert.InRange(inAir, 40, 43);
        Assert.Equal(new Int3(9, 6, 3), a.Cell);
    }

    [Fact]
    public void LoadedIntoARunningGameNothingOfTheOldLeapIsLeft()
    {
        var sim = Gap();
        var a = sim.Agents[0];
        byte[] before = MoverTestWorld.Save(sim);
        sim.OrderMove(a, new(9, 6, 3));
        UntilInTheAir(sim, 0.4);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(before));
        Assert.Null(sim.Agents[0].InLeap);
        Assert.Equal(new LeapRules(), sim.Agents[0].Leap);
        Assert.Equal(before, MoverTestWorld.Save(sim));
        a.Leap = null;
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == "simulation.leaps");
    }

    [Fact]
    public void RandomLeapsNeverLeaveAnybodyHangingAndSavesAreExact()
    {
        for (int seed = 0; seed < 40; seed++)
        {
            var random = new Random(seed);
            var w = NewWorld();
            ushort stone = w.Materials.Id("stone");
            w.SetSolidBox(new(0, 0, 0), new(11, 0, 11), stone);
            for (int x = 0; x < 12; x++) for (int z = 0; z < 12; z++) if (random.Next(4) > 0) w.SetSolid(new(x, 5, z), stone);
            var sim = new Simulation(w);
            sim.Falls.Enabled = true;
            for (int i = 0; i < 4; i++)
            {
                Int3 c;
                do c = new(random.Next(12), 6, random.Next(12)); while (!Nav.IsStandable(w, c));
                sim.Spawn("a" + i, c).Leap = new LeapRules();
            }
            for (int round = 0; round < 60; round++)
            {
                var who = sim.Agents[random.Next(4)];
                Int3 at = new(random.Next(12), 6, random.Next(12));
                switch (random.Next(5))
                {
                    case 0: w.SetSolid(at with { Y = 5 }, MaterialTable.Air); break;
                    case 1: if (!sim.Agents.Any(x => x.Cell == at with { Y = 5 })) w.SetSolid(at with { Y = 5 }, stone); break;
                    case 2: sim.Stop(who); break;
                    default: sim.OrderMove(who, at); break;
                }
                if (random.Next(6) == 0)
                {
                    var copy = MoverTestWorld.Load(MoverTestWorld.Save(sim), NewWorld);
                    int ticks = random.Next(20);
                    Run(sim, ticks);
                    Run(copy, ticks);
                    Assert.Equal(MoverTestWorld.Save(sim), MoverTestWorld.Save(copy));
                }
                Run(sim, random.Next(30));
            }
            Run(sim, 900);
            foreach (var a in sim.Agents)
            {
                Assert.Null(a.InLeap);
                Assert.True(Nav.IsStandable(w, a.Cell, ignoreFill: true) || w.IsFullSolid(a.Cell + Int3.Up), $"seed {seed}: {a.Cell}");
                Assert.Equal((a.Cell.X + 0.5, a.Cell.Z + 0.5), (a.X, a.Z));
            }
        }
    }

    [Fact]
    public void ADamagedBlockChangesNothingOrLoadsWhole()
    {
        var donor = Gap();
        donor.OrderMove(donor.Agents[0], new(9, 6, 3));
        UntilInTheAir(donor, 0.4);
        var blocks = donor.World.CollectState();
        byte[] good = blocks.Single(b => b.Key == "simulation.leaps").Bytes;
        var sim = Gap();
        byte[] before = MoverTestWorld.Save(sim);
        int refused = 0, taken = 0;

        void Try(byte[] bytes, bool mustFail)
        {
            byte[] file = OldFormats.Write(donor.World, 5, blocks.Select(b => b.Key == "simulation.leaps" ? (b.Key, b.Version, bytes) : b).ToArray());
            var ex = Record.Exception(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(file)));
            if (ex != null)
            {
                Assert.IsType<InvalidDataException>(ex);
                Assert.Equal(before, MoverTestWorld.Save(sim));
                refused++;
                return;
            }
            Assert.False(mustFail);
            MoverTestWorld.Load(MoverTestWorld.Save(sim), NewWorld); // what was taken can be saved again
            Run(sim, 700);
            Assert.Null(sim.Agents[0].InLeap);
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
        Assert.True(refused > good.Length + 50 && taken > 20, $"{refused} refused, {taken} taken");
    }

    private sealed class Watch : Behaviour
    {
        public static int Moved;
        public override double Score(NpcBrain brain) => 1;
        public override void Update(NpcBrain brain, double dt) => brain.MoveTo(new(9, 6, 3));
        public override void Relocated(NpcBrain brain) => Moved++;
    }

    [Fact]
    public void ForAnNpcALeapIsAStepAndNotATeleport()
    {
        var sim = Gap();
        var a = sim.Agents[0];
        a.Team = 1;
        sim.EnableNpcs(1).Add(a, new NpcArchetype { Name = "guard", Behaviours = new Behaviour[] { new Watch() } });
        Watch.Moved = 0;
        for (int i = 0; i < 600 && a.Cell.X < 9; i++) sim.Step();
        Assert.Equal(new Int3(9, 6, 3), a.Cell);
        Assert.Equal(0, Watch.Moved);
        sim.Teleport(a, new(2, 6, 3));
        Run(sim, 2);
        Assert.Equal(1, Watch.Moved);
    }

    [Fact]
    public void WhoCanNoLongerLeapStopsBeforeTheGap()
    {
        var sim = Gap();
        var a = sim.Agents[0];
        sim.OrderMove(a, new(9, 6, 3));
        Run(sim, 10);
        a.Leap = null;
        Run(sim, 300);
        Assert.Equal(new Int3(5, 6, 3), a.Cell);
        // In the air it makes no difference any more.
        a.Leap = new LeapRules();
        sim.OrderMove(a, new(9, 6, 3));
        UntilInTheAir(sim, 0.1);
        a.Leap = null;
        Run(sim, 300);
        Assert.Equal(new Int3(9, 6, 3), a.Cell);
    }

    [Fact]
    public void OnTheWayToALiftToo()
    {
        var (sim, _) = MoverTestWorld.Lift();
        var a = sim.Spawn("a", new(1, 1, 5));
        for (int z = 0; z < 30; z++) if (sim.World.IsFullSolid(new(3, 0, z))) sim.World.SetSolid(new(3, 0, z), MaterialTable.Air);
        Assert.False(sim.OrderMove(a, new(12, 6, 5)).Accepted);
        a.Leap = new LeapRules();
        Assert.True(sim.PreviewMove(a, new(12, 6, 5), out var route).Accepted);
        Assert.NotNull(route!.Ride);
        Assert.Contains(Enumerable.Range(1, route.Cells.Count - 1), i => Nav.IsLeap(route.Cells[i - 1], route.Cells[i]));
        Assert.True(sim.OrderMove(a, new(12, 6, 5)).Accepted);
        MoverTestWorld.Until(sim, () => a.Cell == new Int3(12, 6, 5));
    }

    [Fact]
    public void InTheAirNothingMoreIsAllocated()
    {
        var sim = Gap();
        sim.Agents[0].Leap = new LeapRules { Seconds = 10 };
        sim.OrderMove(sim.Agents[0], new(9, 6, 3));
        UntilInTheAir(sim, 0.1);
        long inTheAir = Allocations.Of(() => Run(sim, 18));
        Assert.NotNull(sim.Agents[0].InLeap);
        Run(sim, 900);
        Assert.False(sim.Agents[0].Moving);
        Assert.Equal(Allocations.Of(() => Run(sim, 18)), inTheAir); // what looking after falls takes anyway, with everybody standing
    }

    [Fact]
    public void WhatCannotBeIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LeapRules { Seconds = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new LeapRules { Seconds = double.NaN });
        Assert.Throws<ArgumentOutOfRangeException>(() => new LeapRules { Cost = 1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new LeapRules { Points = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new LeapRules { Height = 1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new LeapRules { Loudness = -1 });
    }
}
