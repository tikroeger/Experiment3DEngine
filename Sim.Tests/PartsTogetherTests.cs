using Sim;
using Sim.Levels;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>Where the parts of the foundation meet: things no part could try by itself.</summary>
public class PartsTogetherTests(ITestOutputHelper output)
{
    private static void Run(Simulation sim, int ticks, Action<Simulation>? each = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            each?.Invoke(sim);
            sim.Step();
        }
    }

    // ---- traps and movers: a trap waits for nobody, and a mover gets away from a crowd ----

    [Theory]
    [InlineData("slide wall 7,1,2..7,2,5 by=4,0,0 speed=1", false)]
    [InlineData("slide hatch 6,1,2..8,1,5 by=0,-3,0 side=down speed=6 drops=true", true)]
    public void WhatATrapSlidesLeavesACrowdThatKeepsComing(string line, bool pit)
    {
        for (int seed = 0; seed < 3; seed++)
        {
            var random = new Random(seed);
            var w = TrapTests.Room(20);
            ushort stone = w.Materials.Id("stone");
            if (pit)
            {
                w.SetSolidBox(new(6, -4, 2), new(8, -4, 5), stone);
                for (int x = 6; x <= 8; x++)
                for (int z = 2; z <= 5; z++)
                {
                    w.SetSolid(new(x, 0, z), MaterialTable.Air);
                    w.SetFace(new(x, 1, z), Axis.Y, w.Materials.Id("wood"));
                }
            }
            else
            {
                w.SetSolidBox(new(7, 1, 2), new(7, 2, 5), stone);
            }
            var sim = new Simulation(w) { AllySpacing = false };
            var trap = sim.Traps.Add(TrapText.ReadTrap($"trap t once=true\n{line}\nend", default));
            // The wall closes on where they walk up and down; the trapdoor is on their way across.
            var ends = new List<(Int3 A, Int3 B)>();
            for (int i = 0; i < 14; i++)
            {
                ends.Add(pit ? (new(3, 1, 2 + i % 4), new(10, 1, 2 + random.Next(4))) : (new(8 + i % 3, 1, 1), new(8 + random.Next(3), 1, 7)));
                sim.Spawn($"p{i}", ends[i].A).Speed = 2 + random.Next(30) / 10f;
            }
            var back = new bool[14];
            void Walk(Simulation s)
            {
                for (int i = 0; i < 14; i++)
                {
                    if (s.Agents[i].Moving || s.Falls.IsFalling(s.Agents[i])) continue;
                    s.OrderMove(s.Agents[i], back[i] ? ends[i].A : ends[i].B);
                    back[i] = !back[i];
                }
            }
            Run(sim, 60, Walk);
            sim.Traps.SetOff(trap);
            int left = 0;
            while (left < 120 && sim.Movers.All.FirstOrDefault() is not { InGrid: false }) { Walk(sim); sim.Step(); left++; }
            Assert.InRange(left, 0, 60); // within a second
            Run(sim, 60 * 12, Walk);
            var m = Assert.Single(sim.Movers.All);
            Assert.True(m.CurrentStop == "out", $"seed {seed}: at {m.Position}, blocked by {m.BlockedBy}; {string.Join(" ", sim.Agents.Select(a => a.Cell))}");
            Assert.DoesNotContain(sim.Agents, a => a.Waiting && a.Held > 300);
        }
    }

    // ---- a place with something of everything ----

    private static World Works(bool empty = false)
    {
        var materials = MaterialTables.CreateFlammable();
        MaterialTables.AddFuelGases(materials);
        var defs = TrapTests.Defs();
        VerbDef[] verbs = { new(VerbNames.Load, 0.5, 1), new(VerbNames.Unload, 0.5, 1) };
        defs.Add(new EntityDef("ore") { Carriable = true, Weight = 1, Stack = 20, Verbs = new VerbDef[] { new(VerbNames.Take, 0.2, 1) } });
        defs.Add(new EntityDef("box") { BlocksMovement = true, Weight = 400, Verbs = verbs });
        defs.Add(new EntityDef("arm") { BlocksMovement = true, Weight = 400 });
        defs.Add(new EntityDef("hearth") { BlocksMovement = true, Weight = 5000 });
        var w = new World(materials, defs) { AmbientTemperature = 15 };
        if (!empty) w.SetSolidBox(new(0, 0, 0), new(23, 0, 23), w.Materials.Id("stone"));
        return w;
    }

    private static Simulation Start(World w)
    {
        var sim = new Simulation(w);
        PlantKit.AddTo(sim.Networks.Catalog);
        sim.Machines.Add(new MachineDef("box") { Slots = 4 });
        sim.Machines.Add(new MachineDef("arm") { Arm = new ArmDef(new(0, 0, 1), new(0, 0, -1)) { Count = 2, Seconds = 0.6 } });
        sim.Machines.Add(new MachineDef("hearth") { Node = PlantKit.Firebox(), HitPoints = 60 });
        sim.Belts.AddKind(new BeltDef("belt"));
        return sim;
    }

    internal static byte[] Save(Simulation sim)
    {
        using var file = new MemoryStream();
        WorldSerializer.Save(sim.World, file);
        return file.ToArray();
    }

    internal static Simulation Load(byte[] file)
    {
        var sim = Start(Works(empty: true));
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        return sim;
    }

    private static Entity Put(Simulation sim, string type, Int3 cell) => sim.Entities.Spawn(type, cell) ?? throw new InvalidOperationException($"no room for {type}");

    private static ushort Pipe(Simulation sim, string kind, params Int3[] cells)
    {
        ushort id = sim.Networks.Catalog.KindId(kind);
        foreach (var c in cells) Assert.True(sim.Networks.AddSegment(c, id));
        return id;
    }

    // ---- what rolls, and pipes and machines ----

    /// <summary>A pipe is in nobody's way and a machine is; what a blow does to either is the game's word, given in the middle of the news.</summary>
    [Fact]
    public void ABoulderRollsThroughAPipeAndIntoAMachineAndTheGameSaysWhatThatDoes()
    {
        var sim = Start(Works());
        ushort pipe = Pipe(sim, "steam_pipe", Enumerable.Range(2, 7).Select(z => new Int3(7, 1, z)).ToArray());
        Pipe(sim, "boiler", new(11, 2, 5), new(12, 2, 5), new(13, 2, 5));
        sim.Networks.Put(new(7, 1, 5), pipe, "water", 300, 150);
        var hearth = Put(sim, "hearth", new(11, 1, 5));
        sim.Step();
        var machine = sim.Machines.Of(hearth)!;
        Assert.NotNull(machine.Node);
        var told = new List<string>();
        sim.Networks.Alarm += a => told.Add($"{a.What} {a.Cell}");
        sim.Machines.StatusChanged += m => told.Add($"{m.Status}");
        void Rules(Simulation s) => s.Rolling.Happened += n =>
        {
            if (n.Struck is not { } struck || s.Machines.Of(struck) is null) return;
            s.Machines.Hit(struck, 60);
            s.Networks.Damage(new(7, 1, 5), s.Networks.Catalog.KindId("steam_pipe"), 1000);
        };
        Rules(sim);
        var boulder = Put(sim, "boulder", new(3, 1, 5));
        Assert.True(sim.Rolling.Push(boulder, new(1, 0, 0), 5000));
        var other = Load(Save(sim));
        Rules(other);
        for (int i = 0; i < 40; i++)
        {
            Assert.True(machine.Broken || sim.Networks.NetworkAt(new(7, 1, 5), pipe) >= 0); // rolling over it does nothing by itself
            sim.Step();
        }
        Run(sim, 200);
        Run(other, 240);
        Assert.Equal(new Int3(10, 1, 5), boulder.Cell);
        Assert.True(machine.Broken);
        Assert.Equal(-1, sim.Networks.NetworkAt(new(7, 1, 5), pipe));
        Assert.Contains("Broken", told);
        Assert.Contains($"Burst {new Int3(7, 1, 5)}", told);
        Assert.True(sim.Networks.Ledger("water").Leaked > 0);
        Assert.Equal(Save(sim), Save(other));
    }

    // ---- burning gas and a boiler ----

    /// <summary>A dense cloud goes up beside a boiler: its pipes break, each is told once.</summary>
    [Fact]
    public void AGasExplosionBesideABoilerBreaksItsPipesAndASaveInItsNewsGoesOnTheSame()
    {
        var sim = Start(Works());
        var w = sim.World;
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(2, 1, 2), new(12, 4, 8), stone);
        w.SetSolidBox(new(3, 1, 3), new(11, 3, 7), 0);
        ushort boiler = Pipe(sim, "boiler", new(4, 1, 5), new(5, 1, 5));
        ushort pipe = Pipe(sim, "steam_pipe", new(5, 2, 5), new(6, 2, 5), new(7, 2, 5), new(8, 2, 5));
        sim.Networks.Put(new(4, 1, 5), boiler, "water", 300, 90);
        sim.Networks.Put(new(6, 2, 5), pipe, "water", 40, 150);
        for (int x = 3; x <= 11; x++)
        for (int z = 3; z <= 7; z++)
        for (int y = 1; y <= 3; y++) w.SetGas(new(x, y, z), w.Materials.Id("fuelgas"), 220);
        int explosions = 0;
        sim.GasFire.Exploded += _ => explosions++;
        var bursts = new List<Int3>();
        sim.Networks.Alarm += a => { if (a.What == NetworkAlarmKind.Burst) bursts.Add(a.Cell); };
        Assert.True(sim.GasFire.Ignite(new(9, 1, 5)));
        byte[]? middle = null;
        sim.GasFire.Exploded += _ => middle ??= Save(sim);
        int ticks = 0;
        long at = 0;
        for (; ticks < 600; ticks++)
        {
            sim.Step();
            if (middle != null && at == 0) at = sim.Tick;
        }
        Assert.True(explosions > 0);
        Assert.NotEmpty(bursts);
        Assert.Equal(bursts.Distinct().Count(), bursts.Count); // each told once
        var other = Load(middle!);
        while (other.Tick < sim.Tick) other.Step();
        Assert.Equal(Save(sim), Save(other));
    }

    [Fact]
    public void GasThatBurnsWarmsABoilerInTheSameRoom()
    {
        int Celsius(bool lit)
        {
            var sim = Start(Works());
            var w = sim.World;
            w.SetSolidBox(new(2, 1, 2), new(10, 4, 8), w.Materials.Id("stone"));
            w.SetSolidBox(new(3, 1, 3), new(9, 3, 7), 0);
            ushort boiler = Pipe(sim, "boiler", new Int3(5, 1, 5));
            sim.Networks.Put(new(5, 1, 5), boiler, "water", 50, 15);
            for (int x = 3; x <= 9; x++)
            for (int z = 3; z <= 7; z++)
            for (int y = 1; y <= 3; y++)
                w.SetGas(new(x, y, z), w.Materials.Id("fuelgas"), 120);
            Run(sim, 12);
            if (lit) Assert.True(sim.GasFire.Ignite(new(4, 1, 5)));
            Run(sim, 60 * 30);
            return (int)sim.Networks.StateAt(new(5, 1, 5), boiler).Celsius;
        }
        int hot = Celsius(true), cold = Celsius(false);
        Assert.True(hot > cold, $"{hot} and {cold} °C");
    }

    // ---- a ghost, traps and movers ----

    /// <summary>It is in the way of nothing: no plate feels it, no wall that closes stops at it or keeps it waiting.</summary>
    [Fact]
    public void AGhostWalksThroughWhatATrapClosesAndSetsNothingOff()
    {
        var ghost = new AgentBody { Walls = true, Floors = true, Things = true, Floats = true, Traceless = true };
        var w = Works();
        w.SetSolidBox(new(7, 1, 2), new(7, 2, 5), w.Materials.Id("stone"));
        var sim = Start(w);
        var plate = Put(sim, "plate", new(3, 1, 8));
        plate.Set("name", "p");
        var trap = sim.Traps.Add(TrapText.ReadTrap("trap t when=p once=true\nslide wall 7,1,2..7,2,5 by=4,0,0 speed=1\nend", default));
        var g = sim.Spawn("g", new(1, 1, 8));
        sim.Spirits.SetBody(g, ghost);
        Assert.True(sim.OrderMove(g, new(4, 1, 8)).Accepted);
        Run(sim, 180);
        Assert.Equal((new Int3(4, 1, 8), TrapState.Ready), (g.Cell, trap.State));
        var b = sim.Spawn("b", new(1, 1, 8));
        Assert.True(sim.OrderMove(b, new(3, 1, 8)).Accepted);
        for (int i = 0; i < 300 && trap.State == TrapState.Ready; i++) sim.Step();
        Assert.NotEqual(TrapState.Ready, trap.State);
        // It walks to and fro through the wall all the time, and neither is held up.
        bool back = false;
        int crossed = 0, ticks = 0;
        for (; ticks < 60 * 8 && sim.Movers.All.FirstOrDefault() is not { CurrentStop: "out" }; ticks++)
        {
            Assert.False(g.Waiting);
            if (!g.Moving) { sim.OrderMove(g, back ? new(5, 1, 3) : new(12, 1, 3)); back = !back; crossed++; }
            sim.Step();
        }
        Assert.InRange(ticks, 60 * 3, 60 * 6);
        Assert.True(crossed >= 2);
    }

    // ---- goods, machines and haulers on lifts ----

    private static Mover AddLift(Simulation sim)
    {
        ushort stone = sim.World.Materials.Id("stone");
        sim.World.SetSolidBox(new(8, 5, 0), new(16, 5, 16), stone);
        return sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(2, 2, sim.World.Materials.Id("wood")),
            new MoverPoint[] { new(new(6, 1, 5), "down"), new(new(6, 6, 5), "up") })) ?? throw new InvalidOperationException("no room");
    }

    private static void Ride(Simulation sim, Mover lift, string stop)
    {
        Assert.True(sim.Movers.GoTo(lift, stop));
        for (int i = 0; i < 1500 && !(lift.InGrid && lift.CurrentStop == stop); i++) sim.Step();
        Assert.Equal(stop, lift.CurrentStop);
    }

    /// <summary>A box of ore and a firebox ride up: they keep all they are and hold, the node is where the machine is all the way, and nobody hears of machines that come and go.</summary>
    [Fact]
    public void MachinesRideALiftAndKeepWhatTheyAre()
    {
        var sim = Start(Works());
        var lift = AddLift(sim);
        MoverTestWorld.Until(sim, () => lift.InGrid);
        int deck = lift.Deck0().Y;
        var box = Put(sim, "box", new(6, deck, 5));
        var hearth = Put(sim, "hearth", new(7, deck, 6));
        Assert.Equal(17, sim.Machines.Put(box, sim.World.EntityDefs["ore"], 17));
        sim.Step();
        var m = sim.Machines.Of(hearth)!;
        m.Node!.Name = "fire";
        m.Node.Opening = 300;
        var statuses = new List<string>();
        sim.Machines.StatusChanged += x => statuses.Add($"{x.Entity?.Def.Name} {x.Status}");
        Assert.True(sim.Movers.GoTo(lift, "up"));
        MoverTestWorld.Until(sim, () => !lift.InGrid);
        for (int i = 0; i < 60; i++)
        {
            sim.Step();
            Assert.Equal((hearth.Cell, "fire", 300), (m.Node!.Cell, m.Node.Name, m.Node.Opening));
        }
        Assert.InRange(hearth.Cell.Y, deck + 1, deck + 4);
        Assert.Equal(17, sim.Machines.CountOf(box, sim.World.EntityDefs["ore"]));
        var other = Load(Save(sim));
        foreach (var s in new[] { sim, other })
        {
            var l = s.Movers.All.Single();
            for (int i = 0; i < 1500 && !(l.InGrid && l.CurrentStop == "up"); i++) s.Step();
            var (b, h) = (s.Entities.All.Single(e => e.Id == box.Id), s.Entities.All.Single(e => e.Id == hearth.Id));
            Assert.Equal((5, 5), (b.Cell.Y - deck, h.Cell.Y - deck));
            Assert.Equal(17, s.Machines.CountOf(b, s.World.EntityDefs["ore"]));
            var node = s.Machines.Of(h)!.Node!;
            Assert.Equal(("fire", 300, h.Cell), (node.Name, node.Opening, node.Cell));
        }
        Assert.Equal(Save(sim), Save(other));
        output.WriteLine(string.Join(", ", statuses));
        Assert.DoesNotContain(statuses, s => s.EndsWith("Away"));
    }

    /// <summary>Steam out of an open pipe, and all of a pipe that bursts, stays under a platform on its way up, also in a game loaded there.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SteamStaysUnderAPlatformOnItsWay(bool bursts)
    {
        var w = Works();
        w.SetSolidBox(new(0, 0, 0), new(6, 21, 6), w.Materials.Id("stone"));
        w.SetSolidBox(new(2, 1, 2), new(3, 20, 3), 0);
        var sim = Start(w);
        var lift = sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(2, 2, w.Materials.Id("wood")),
            new MoverPoint[] { new(new(2, 3, 2), "down"), new(new(2, 16, 2), "up") }) { Speed = 300 })!;
        MoverTestWorld.Until(sim, () => lift.InGrid);
        ushort pipe = Pipe(sim, "steam_pipe", new(2, 1, 2), new(3, 1, 2), new(3, 2, 2));
        ushort steam = w.Materials.Id("steam");
        Assert.True(sim.Movers.GoTo(lift, "up"));
        MoverTestWorld.Until(sim, () => !lift.InGrid);
        Assert.True(sim.Networks.Put(new(2, 1, 2), pipe, "steam", bursts ? 1000 : 200, 160, beyond: bursts) > 50);
        if (!bursts) Assert.True(sim.Networks.DestroySegment(new(3, 2, 2), pipe));
        var other = Load(Save(sim));
        int most = 0, between = 0;
        foreach (var s in new[] { sim, other })
        {
            var l = s.Movers.All.Single();
            for (int i = 0; i < 1200 && l.Origin.Y < 12; i++)
            {
                s.Step();
                if (l.InGrid) continue;
                between++;
                int below = 0;
                foreach (var (c, gas, amount) in s.World.GasCells())
                {
                    if (gas != steam) continue;
                    Assert.True(c.Y < l.Origin.Y, $"{amount} of steam at {c}, the platform at {l.Position}");
                    below += amount;
                }
                most = Math.Max(most, below);
            }
        }
        output.WriteLine($"{most} of steam, {between} ticks, {sim.Networks.SegmentCount} segments");
        Assert.True(most > 20 && between > 600);
        Assert.Equal(Save(sim), Save(other));
    }

    /// <summary>A belt runs up to a lift; an arm on its deck fills a box beside it. While the lift is away the belt fills up, and nothing is lost.</summary>
    [Fact]
    public void ABeltBesideALiftFeedsWhatStandsOnItWhileItIsThere()
    {
        var sim = Start(Works());
        var lift = AddLift(sim);
        MoverTestWorld.Until(sim, () => lift.InGrid);
        int deck = lift.Deck0().Y;
        var ore = sim.World.EntityDefs["ore"];
        for (int x = 1; x <= 5; x++) Assert.True(sim.Belts.Add(new(x, deck, 5), "belt", 1));
        var arm = sim.Entities.Create("arm")!;
        Assert.True(sim.Entities.PlaceInCells(arm, new(6, deck, 5), 1));
        var box = Put(sim, "box", new(7, deck, 5));
        long put = 0;
        void Feed(Simulation s) { if (s.Belts.Put(new(1, deck, 5), ore) && s == sim) put++; }
        Run(sim, 900, Feed);
        int before = sim.Machines.CountOf(box, ore);
        Assert.True(before > 3, $"{before} of {put}");
        Ride(sim, lift, "up");
        Assert.Equal(deck + 5, box.Cell.Y);
        Run(sim, 600, Feed);
        Assert.Equal(put, sim.Machines.Held(ore) + sim.Belts.Held(ore));
        int there = sim.Machines.CountOf(box, ore);
        Assert.InRange(there, before, before + 2); // (what the arm had in its hand)
        Ride(sim, lift, "down");
        Run(sim, 600, Feed);
        Assert.True(sim.Machines.CountOf(box, ore) > there + 3);
        Assert.Equal(put, sim.Machines.Held(ore) + sim.Belts.Held(ore));
    }

    /// <summary>A belt across the shaft holds the lift up and stays whole; also one that is laid while the lift is on its way.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABeltAcrossTheShaftHoldsTheLiftUp(bool onItsWay)
    {
        var sim = Start(Works());
        var lift = AddLift(sim);
        MoverTestWorld.Until(sim, () => lift.InGrid);
        Int3 across = new(6, 4, 5);
        if (!onItsWay) Assert.True(sim.Belts.Add(across, "belt", 1));
        Assert.True(sim.Movers.GoTo(lift, "up"));
        if (onItsWay)
        {
            MoverTestWorld.Until(sim, () => sim.Movers.MoverIn(across + Int3.Down) == lift || sim.Movers.MoverIn(across) == lift);
            Assert.True(sim.Belts.Add(across, "belt", 1));
        }
        Run(sim, 600);
        Assert.Equal((MoverObstacle.Solid, across), (lift.BlockedBy!.Value.Kind, lift.BlockedBy.Value.Cell));
        Assert.False(lift.InGrid && lift.CurrentStop == "up");
        Assert.True(sim.Belts.TryGet(across, out _));
        var twin = Load(Save(sim));
        foreach (var s in new[] { sim, twin })
        {
            Assert.True(s.Belts.Remove(across));
            Run(s, 900);
            Assert.Equal("up", s.Movers.Find("lift")!.CurrentStop);
        }
        Assert.Equal(Save(sim), Save(twin));
    }

    /// <summary>No mover is put on top of a belt, which it would break.</summary>
    [Fact]
    public void NoMoverIsAddedWhereABeltLies()
    {
        var sim = Start(Works());
        ushort wood = sim.World.Materials.Id("wood");
        Assert.True(sim.Belts.Add(new(5, 1, 5), "belt", 1));
        MoverSpec Block(int x) => new("block", new MoverBody(new MoverCell[] { new(Int3.Zero, wood) }), new MoverPoint[] { new(new(x, 1, 5), "here"), new(new(x, 3, 5), "there") });
        Assert.Null(sim.Movers.Add(Block(5)));
        Assert.True(sim.Belts.TryGet(new(5, 1, 5), out _));
        Assert.NotNull(sim.Movers.Add(Block(4)));
    }

    /// <summary>Who hauls takes the lift where only a lift leads, as with any other order; and does it as well where there is a stair.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHaulToWhereALiftLeads(bool stairs)
    {
        var sim = Start(Works());
        var lift = AddLift(sim);
        MoverTestWorld.Until(sim, () => lift.InGrid);
        var ore = sim.World.EntityDefs["ore"];
        if (stairs) sim.World.SetSolidBox(new(17, 0, 10), new(28, 0, 14), sim.World.Materials.Id("stone"));
        if (stairs)
            for (int i = 0; i < 9; i++) // half blocks down from the floor above
                for (int y = 1; y <= 5; y++)
                {
                    int half = 9 - i; // height in halves
                    if (2 * y <= half) sim.World.SetSolid(new(17 + i, y, 10), sim.World.Materials.Id("stone"));
                    else if (2 * y - 1 == half) sim.World.SetSolid(new(17 + i, y, 10), sim.World.Materials.Id("stone"), CellShape.Slab);
                }
        var from = Put(sim, "box", new(3, 1, 12));
        var to = Put(sim, "box", new(12, 6, 8));
        sim.Machines.Put(from, ore, 9);
        var hand = sim.Spawn("hand", new(3, 1, 9));
        sim.Crew.Enlist(hand);
        var haul = sim.Crew.Add(ore, 9, from, to);
        int turns = 0;
        for (; turns < 60 * 120 && sim.Crew.Hauls.Count > 0; turns++) sim.Step();
        output.WriteLine($"stairs {stairs}: {haul} after {turns / 60} s, hand at {hand.Cell}, holds {sim.Entities.HeldBy(hand).Count()}, upstairs {sim.Machines.CountOf(to, ore)}, below {sim.Machines.CountOf(from, ore)}");
        Assert.Equal(9, sim.Machines.Held(ore) + sim.Entities.All.Where(e => e.Def == ore).Sum(e => sim.Entities.CountOf(e)));
        Assert.Equal(9, sim.Machines.CountOf(to, ore));
    }

    /// <summary>A hand that carries rides like anybody, and goes on working where the lift puts it down.</summary>
    [Fact]
    public void AHaulerOnALiftGoesOnWhereItGetsOff()
    {
        var sim = Start(Works());
        var lift = AddLift(sim);
        MoverTestWorld.Until(sim, () => lift.InGrid);
        var ore = sim.World.EntityDefs["ore"];
        int deck = lift.Deck0().Y;
        var from = Put(sim, "box", new(10, 6, 8));
        var to = Put(sim, "box", new(14, 6, 8));
        sim.Machines.Put(from, ore, 9);
        var hand = sim.Spawn("hand", new(6, deck, 5));
        sim.Crew.Enlist(hand);
        sim.Crew.Add(ore, 9, from, to);
        Run(sim, 60);
        Ride(sim, lift, "up");
        for (int i = 0; i < 60 * 60 && sim.Crew.Hauls.Count > 0; i++) sim.Step();
        Assert.Empty(sim.Crew.Hauls);
        Assert.Equal(9, sim.Machines.CountOf(to, ore));
    }

    // ---- forces and rooms, with machines and boulders ----

    /// <summary>A poltergeist carries a firebox across the room and stops a boulder: the node goes along with its machine, and nothing is moved by two at once.</summary>
    [Fact]
    public void AForceCarriesAMachineAndTakesARollingBoulder()
    {
        static void Rules(Simulation s) => s.Forces.Register(new Force("unrest") { Lifts = 10_000, Reach = 30 });
        var sim = Start(Works());
        sim.Falls.Enabled = true;
        Rules(sim);
        var hearth = Put(sim, "hearth", new(4, 1, 4));
        var boulder = Put(sim, "boulder", new(4, 1, 10));
        sim.Step();
        var m = sim.Machines.Of(hearth)!;
        (m.Node!.Name, m.Node.Opening) = ("fire", 400);
        Assert.Equal(Reason.None, sim.Forces.Carry("unrest", new Int3(8, 1, 8), hearth, new(9, 2, 6)));
        Assert.True(sim.Rolling.Push(boulder, new(1, 0, 0), 4000));
        Run(sim, 40);
        Assert.NotNull(sim.Rolling.Of(boulder));
        var taken = sim.Forces.Lift("unrest", new Int3(8, 1, 8), boulder, 2);
        Assert.Equal(Reason.None, taken);
        Run(sim, 5);
        Assert.Equal((false, true), (sim.Rolling.Of(boulder) != null, sim.Forces.Of(boulder) != null));
        Assert.False(sim.Rolling.Push(boulder, new(1, 0, 0), 4000));
        var other = Start(Works(empty: true));
        Rules(other);
        WorldSerializer.LoadInto(other.World, new MemoryStream(Save(sim)));
        foreach (var s in new[] { sim, other })
        {
            Run(s, 600);
            var h = s.Entities.Get(hearth.Id)!;
            var node = s.Machines.Of(h)!.Node!;
            Assert.Equal((new Int3(9, 2, 6), h.Cell, "fire", 400), (h.Cell, node.Cell, node.Name, node.Opening));
            Assert.True(s.Forces.Drop(h));
            Assert.Null(s.Rolling.Of(s.Entities.Get(boulder.Id)!)); // it hangs where it was taken to
            Run(s, 240);
            // Dropped it flies, and what flies is torn off its pipes: a new node, with nothing set.
            Assert.Equal((new Int3(9, 1, 6), h.Cell), (h.Cell, Assert.Single(s.Networks.Nodes).Cell));
        }
        Assert.Equal(Save(sim), Save(other));
    }

    /// <summary>A box of ore and a firebox stand in a room that is exchanged: away with it, and back with all they held.</summary>
    [Fact]
    public void MachinesGoAwayWithTheirRoomAndComeBack()
    {
        const string bare = "level 1\nsize 4 3 4\nlegend\n# = solid stone\nend\nbox # 0,0,0..3,0,3\n";
        static void Rules(Simulation s) => s.Rooms.Define("den", new(4, 0, 4), "one",
            [new RoomVariant("one", LevelReader.Read(bare)), new RoomVariant("two", LevelReader.Read(bare + "wall brick 2,1,0..2,2,3 w\n"))]);
        var sim = Start(Works());
        Rules(sim);
        var ore = sim.World.EntityDefs["ore"];
        var (box, hearth) = (Put(sim, "box", new(5, 1, 5)), Put(sim, "hearth", new(6, 1, 6)));
        sim.Machines.Put(box, ore, 17);
        sim.Step();
        Assert.Equal(Reason.None, sim.Rooms.Exchange("den", "two"));
        Run(sim, 12);
        Assert.Equal((MachineStatus.Away, MachineStatus.Away), (sim.Machines.Of(box)!.Status, sim.Machines.Of(hearth)!.Status));
        Assert.Empty(sim.Networks.Nodes);
        var other = Start(Works(empty: true));
        Rules(other);
        WorldSerializer.LoadInto(other.World, new MemoryStream(Save(sim)));
        foreach (var s in new[] { sim, other })
        {
            Run(s, 12);
            Assert.Equal(17, s.Machines.Held(s.World.EntityDefs["ore"]));
            Assert.Equal(Reason.None, s.Rooms.Exchange("den", "one"));
            Run(s, 12);
            Assert.Equal(17, s.Machines.CountOf(s.Entities.Get(box.Id)!, s.World.EntityDefs["ore"]));
            Assert.Equal(s.Machines.Of(s.Entities.Get(hearth.Id)!)!.Node, Assert.Single(s.Networks.Nodes));
        }
        Assert.Equal(Save(sim), Save(other));
    }

    // ---- all of it at once ----

    /// <summary>What a game does at every start, and what it lets people do.</summary>
    internal sealed class Everything
    {
        public readonly Simulation Sim;
        private readonly int _deck;
        public Action<string>? Told;

        public Everything(Simulation sim, int deck)
        {
            (Sim, _deck) = (sim, deck);
            sim.Rolling.Happened += n =>
            {
                if (n.Struck is { } struck && sim.Machines.Of(struck) != null) sim.Machines.Hit(struck, n.Strength);
                Told?.Invoke("roll");
            };
            sim.Networks.Alarm += a => Told?.Invoke($"net {a.What}");
            sim.GasFire.Ignited += _ => Told?.Invoke("gas");
            sim.GasFire.Exploded += _ => Told?.Invoke("blast");
            sim.Traps.Happened += _ => Told?.Invoke("trap");
            sim.Machines.StatusChanged += _ => Told?.Invoke("machine");
        }

        public void Step()
        {
            var sim = Sim;
            long t = sim.Tick;
            sim.Belts.Put(new(1, _deck, 5), sim.World.EntityDefs["ore"]);
            if (t % 700 == 100 && sim.Movers.Find("lift") is { } lift) sim.Movers.GoTo(lift, t % 1400 < 700 ? "up" : "down");
            if (t == 400) sim.GasFire.Ignite(new(20, 1, 20));
            if (t == 200) sim.Rolling.Push(sim.Entities.All.First(e => e.Def.Name == "boulder"), new(0, 0, 1), 4000);
            for (int i = 0; i < sim.Agents.Count; i++)
            {
                var a = sim.Agents[i];
                if (a.Name == "hand" || a.Moving || (t + 13 * i) % 90 != 0) continue;
                var goal = a.Name == "g" ? new Int3(5 + (int)(t / 90 % 9), 1, 11) : new Int3(9 + (int)((t / 90 + i) % 5), 1 + 5 * (int)((t / 360 + i) % 2), 2 + 3 * i % 11);
                sim.OrderMove(a, goal);
            }
            sim.Step();
        }
    }

    internal static Everything Scene()
    {
        var w = Works();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(12, 1, 13), new(12, 2, 16), stone); // slides away west at the trap's word
        w.SetSolidBox(new(17, 1, 17), new(23, 4, 23), stone);
        w.SetSolidBox(new(18, 1, 18), new(22, 3, 22), 0);
        for (int x = 18; x <= 22; x++)
        for (int z = 18; z <= 22; z++)
        for (int y = 1; y <= 3; y++) w.SetGas(new(x, y, z), w.Materials.Id("fuelgas"), 240);
        var sim = Start(w);
        sim.Falls.Enabled = true;
        var lift = AddLift(sim);
        MoverTestWorld.Until(sim, () => lift.InGrid);
        int deck = lift.Deck0().Y;
        for (int x = 1; x <= 5; x++) Assert.True(sim.Belts.Add(new(x, deck, 5), "belt", 1));
        var arm = sim.Entities.Create("arm")!;
        Assert.True(sim.Entities.PlaceInCells(arm, new(6, deck, 5), 1));
        Put(sim, "box", new(7, deck, 5));
        // A fire under a boiler whose pipe runs through the room with the gas, and a boulder that comes at it.
        var hearth = Put(sim, "hearth", new(3, 1, 20));
        w.SetFill(new(3, 1, 20), w.Materials.Id("coal"), 200);
        Pipe(sim, "boiler", new(3, 2, 20), new(4, 2, 20));
        sim.Networks.Put(new(3, 2, 20), sim.Networks.Catalog.KindId("boiler"), "water", 300, 95);
        Pipe(sim, "steam_pipe", Enumerable.Range(18, 5).Select(x => new Int3(x, 1, 19)).ToArray());
        sim.Networks.Put(new(18, 1, 19), sim.Networks.Catalog.KindId("steam_pipe"), "water", 60, 150);
        Put(sim, "boulder", new(3, 1, 9));
        Put(sim, "plate", new(9, 1, 11)).Set("name", "p");
        sim.Traps.Add(TrapText.ReadTrap("trap t when=p once=true\nslide wall 12,1,13..12,2,16 by=-3,0,0 speed=1\nend", default));
        var from = Put(sim, "box", new(20, 1, 3));
        var to = Put(sim, "box", new(20, 1, 12));
        sim.Machines.Put(from, w.EntityDefs["ore"], 15);
        sim.Crew.Enlist(sim.Spawn("hand", new(18, 1, 8)));
        sim.Crew.Add(w.EntityDefs["ore"], 15, from, to);
        for (int i = 0; i < 5; i++) sim.Spawn($"p{i}", new(9 + i, 1, 11));
        sim.Spirits.SetBody(sim.Spawn("g", new(5, 1, 11)), new AgentBody { Walls = true, Floors = true, Things = true, Floats = true, Traceless = true });
        return new Everything(sim, deck);
    }

    /// <summary>Traps, a lift with an arm and a box on it, belts, steam, a gas explosion, a boulder, a haul, a crowd and a ghost, and a save now and then, also in the middle of their news.</summary>
    [Fact]
    public void ASaveInTheMiddleOfAllOfItGoesOnTheSame()
    {
        const int End = 2000;
        var scene = Scene();
        var files = new List<(string When, byte[] File)>();
        var kinds = new Dictionary<string, int>();
        scene.Told = what =>
        {
            kinds[what] = kinds.GetValueOrDefault(what) + 1;
            if (what != "machine" && kinds[what] == 1) files.Add(($"the first {what}", Save(scene.Sim)));
        };
        int deck = 0;
        foreach (var m in scene.Sim.Movers.All) if (m.Name == "lift") deck = m.Deck0().Y;
        while (scene.Sim.Tick < End)
        {
            if (scene.Sim.Tick is 150 or 233 or 402 or 409 or 777 or 1203) files.Add(($"tick {scene.Sim.Tick}", Save(scene.Sim)));
            scene.Step();
        }
        output.WriteLine(string.Join(", ", kinds.Select(k => $"{k.Key} {k.Value}")));
        foreach (var what in new[] { "roll", "trap", "blast", "machine", "net Burst" }) Assert.True(kinds.ContainsKey(what), what);
        var end = Save(scene.Sim);
        foreach (var (when, file) in files)
        {
            var other = new Everything(Load(file), deck);
            while (other.Sim.Tick < End) other.Step();
            if (!end.AsSpan().SequenceEqual(Save(other.Sim))) Assert.Fail($"{when}: {Difference(scene.Sim, other.Sim)}");
        }
    }

    internal static string Difference(Simulation a, Simulation b)
    {
        var other = b.World.CollectState().ToDictionary(x => x.Key, x => x.Bytes);
        var differ = new List<string>();
        foreach (var block in a.World.CollectState())
            if (!other.TryGetValue(block.Key, out var bytes) || !bytes.AsSpan().SequenceEqual(block.Bytes)) differ.Add(block.Key);
        return differ.Count == 0 ? "the world itself" : string.Join(", ", differ);
    }
}
