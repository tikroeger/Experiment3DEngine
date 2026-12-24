using Sim;

namespace Sim.Tests;

/// <summary>
/// The step of the world (weather, networks, fill, heat, gas), building, breaking and shovelling
/// tell of the cells they change once all of it is done: whoever saves, fails or loads a file
/// in such an event finds a whole world.
/// </summary>
public class QuietStepTests
{
    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    private static World Loaded(byte[] file)
    {
        var w = new World(MaterialTable.CreateDefault());
        WorldSerializer.LoadInto(w, new MemoryStream(file));
        return w;
    }

    private static MaterialTable Materials()
    {
        var t = MaterialTable.CreateDefault();
        t.Add(new("bog", MaterialKind.Solid, 0.3f, 0.3f, 0.2f) { Drain = 20 });
        return t;
    }

    private static readonly NetworkNodeDef Well = new("well", 90, NetworkPortDef.Out("water", 1));
    private static readonly NetworkNodeDef Teller = new("teller", 1, NetworkPortDef.Intake("rumour", 3), NetworkPortDef.Outlet("rumour", 2));

    private static void Catalog(NetworkSim net, Action<string>? told)
    {
        var c = net.Catalog;
        c.AddMedium(new NetworkMediumDef("rumour"));
        c.AddMedium(new NetworkMediumDef("water") { Material = "water" });
        c.AddKind(new NetworkKindDef("pipe", "water") { VolumePerCell = 100, Capacity = 200, LeakRate = 9 });
        c.AddNode(Well);
        c.AddNode(Teller);
        var env = (WorldNetworkEnvironment)net.Environment;
        env.TakeOther = (_, _, max) => { told?.Invoke("Take"); return max; };
        env.EmitOther = (_, _, amount) => { told?.Invoke("Emit"); return amount; };
    }

    /// <summary>Everything a materials step can do, at once.</summary>
    private static Simulation Busy(Action<string>? told, bool early)
    {
        var w = new World(Materials()) { AmbientTemperature = 9 };
        ushort Id(string name) => w.Materials.Id(name);
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), Id("stone"));
        w.SetSolidBox(new(0, 0, 0), new(4, 0, 15), Id("bog"));
        for (int x = 5; x < 15; x++)
            for (int z = 1; z < 15; z++) w.SetFill(new(x, 1, z), Id("snow"), 200);
        for (int x = 1; x < 5; x++) w.SetFill(new(x, 1, 8), Id("water"), 200);
        for (int x = 6; x < 9; x++)
        {
            w.SetFill(new(x, 1, 3), Id("water"), 90);
            w.SetFill(new(x, 2, 3), Id("sand"), 220);
            w.SetFill(new(x, 3, 6), Id("water"), 60);
            w.SetFill(new(x, 5, 9), Id("sand"), 120);
        }
        void Subscribe()
        {
            w.Changed += _ => told?.Invoke("Changed");
            w.GasChanged += _ => told?.Invoke("GasChanged");
            w.TemperatureChanged += _ => told?.Invoke("TemperatureChanged");
        }
        if (early) Subscribe(); // before the engine's own listeners
        var sim = new Simulation(w) { ThawColumns = 20 };
        sim.Falling("snow").Rate = 4;
        sim.Falling("snow").PerHit = 40;
        sim.Falling("water").Rate = 4;
        sim.Falling("water").PerHit = 30;
        for (int x = 11; x < 14; x++)
        {
            w.SetFill(new(x, 1, 12), Id("water"), 200);
            sim.Air.Thermal.SetSource(new(x, 1, 12), 400);
        }
        w.SetTemperature(new(3, 2, 3), -30);
        w.AddGas(new(3, 2, 3), Id("steam"), 250);
        sim.Air.Gas.SetEmitter(new(8, 3, 12), Id("steam"), 20);
        Catalog(sim.Networks, told);
        var net = sim.Networks;
        for (int x = 9; x < 13; x++) net.AddSegment(new(x, 4, 4), net.Catalog.KindId("pipe"));
        net.AddNode(Well, new(9, 4, 4));
        net.DestroySegment(new(12, 4, 4), net.Catalog.KindId("pipe"));
        net.AddNode(Teller, new(2, 3, 2));
        if (!early) Subscribe();
        return sim;
    }

    [Theory]
    [InlineData("Changed", false)]
    [InlineData("Changed", true)]
    [InlineData("GasChanged", false)]
    [InlineData("GasChanged", true)]
    public void AFileLoadedInACellEventIsLeftAsItIs(string name, bool early)
    {
        var other = Busy(null, early);
        for (int i = 0; i < 90; i++) other.Step();
        byte[] file = Saved(other.World);

        const int Steps = 25 * Simulation.MaterialInterval;
        int total = 0;
        bool counting = false;
        var all = Busy(e => { if (counting && e == name) total++; }, early);
        counting = true;
        for (int i = 0; i < Steps; i++) all.Step();
        Assert.True(total > 20, $"{name} was raised {total} times only");

        for (int k = 0; k < 40 && k < total; k++)
        {
            int time = total <= 40 ? k : (int)((long)k * total / 40), n = 0;
            bool running = false, loaded = false;
            Simulation sim = null!;
            sim = Busy(e =>
            {
                if (!running || loaded || e != name || n++ != time) return;
                loaded = true;
                WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
            }, early);
            running = true;
            for (int i = 0; i < Steps && !loaded; i++) sim.Step();
            Assert.True(loaded);
            Assert.True(file.AsSpan().SequenceEqual(Saved(sim.World)), $"{name} {time} of {total}: the step went on in the loaded world");
        }
    }

    [Fact]
    public void AHandlerThatLoadsMayGoOnItself()
    {
        var other = Busy(null, false);
        for (int i = 0; i < 30; i++) other.Step();
        byte[] file = Saved(other.World);
        bool running = false, after = false;
        Simulation sim = null!;
        sim = Busy(e =>
        {
            if (!running || after || e != "Changed") return;
            running = false;
            WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
            sim.World.SetSolid(new(3, 9, 3), sim.World.Materials.Id("stone"));
            sim.World.SetSolid(new(4, 9, 3), sim.World.Materials.Id("stone"));
            after = true;
        }, false);
        running = true;
        for (int i = 0; i < 30 && !after; i++) sim.Step();
        Assert.True(after);
        Assert.Equal(sim.World.Materials.Id("stone"), sim.World.GetSolid(new(4, 9, 3)));
        for (int i = 0; i < 60; i++) sim.Step(); // and steps are whole again
        for (int i = 0; i < 60; i++) other.Step();
        Assert.Equal(other.Tick, sim.Tick);
    }

    /// <summary>The cells and gas of a world, as text that shows a difference.</summary>
    private static string Cells(World w)
    {
        var text = new System.Text.StringBuilder();
        for (int y = 0; y < 12; y++)
        for (int z = -1; z < 17; z++)
        for (int x = -1; x < 17; x++)
        {
            var p = new Int3(x, y, z);
            var (mat, amt) = w.GetFill(p);
            if (amt != 0) text.Append($"{x} {y} {z} {w.Materials[mat].Name} {amt}\n");
            int steam = w.GetGasFine(p, w.Materials.Id("steam"));
            if (steam != 0) text.Append($"{x} {y} {z} steam {steam}\n");
        }
        return text.ToString();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryEventOfAStepFindsTheSameFinishedWorldAndNamesACellOnce(bool early)
    {
        string? first = null;
        bool running = false;
        int events = 0;
        Simulation sim = null!;
        sim = Busy(e =>
        {
            if (!running || e is "Take" or "Emit") return;
            if (events++ % 9 != 0 && first != null) return;
            string now = Cells(sim.World);
            if (first == null) first = now;
            else Assert.Equal(first, now);
        }, early);
        var named = new HashSet<(string, Int3)>();
        sim.World.Changed += p => Assert.True(!running || named.Add(("cell", p)));
        sim.World.GasChanged += p => Assert.True(!running || named.Add(("gas", p)));
        running = true;
        string before = Cells(sim.World);
        for (int i = 0; i < 25; i++)
        {
            first = null;
            named.Clear();
            for (int n = 0; n < Simulation.MaterialInterval; n++) sim.Step();
            string after = Cells(sim.World);
            if (first != null) Assert.Equal(after, first);
            // Every cell whose fill is another one now has been named.
            foreach (string line in Fill(after).Except(Fill(before)))
            {
                var part = line.Split(' ');
                Assert.Contains(("cell", new Int3(int.Parse(part[0]), int.Parse(part[1]), int.Parse(part[2]))), named);
            }
            before = after;
        }
        Assert.True(events > 500, $"{events} events");
        static IEnumerable<string> Fill(string cells) => cells.Split('\n').Where(l => l != "" && !l.Contains("steam"));
    }

    [Fact]
    public void AHandlerThatFailsCostsNeitherMatterNorTheOtherEvents()
    {
        const int Steps = 30 * Simulation.MaterialInterval;
        var heard = new List<int> { 0, 0 };
        byte[] Play(bool failing)
        {
            int count = 0, failures = 0;
            bool running = false;
            var sim = Busy(e =>
            {
                if (!running || e is "Take" or "Emit") return;
                count++;
                if (failing && count % 17 == 0) throw new InvalidOperationException("game bug");
            }, false);
            running = true;
            for (int i = 0; i < Steps; i++)
            {
                try { sim.Step(); }
                catch (Exception e) when (e.Message == "game bug" || e is AggregateException) { failures++; }
            }
            Assert.Equal(failing, failures > 20);
            heard[failing ? 1 : 0] = count;
            return Saved(sim.World);
        }
        Assert.Equal(Play(false), Play(true));
        Assert.True(heard[0] > 500);
        Assert.Equal(heard[0], heard[1]); // the others of the step are told all the same
    }

    [Theory]
    [InlineData("Take", true)]
    [InlineData("Take", false)]
    [InlineData("Emit", true)]
    [InlineData("Emit", false)]
    public void SavingAndLoadingAreRefusedInTheMiddleOfAStep(string name, bool save)
    {
        byte[] file = Saved(Busy(null, false).World);
        int refused = 0;
        Simulation sim = null!;
        bool running = false;
        sim = Busy(e =>
        {
            if (!running || e != name) return;
            if (save) Assert.Throws<InvalidOperationException>(() => Saved(sim.World));
            else Assert.Throws<InvalidOperationException>(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(file)));
            refused++;
        }, false);
        running = true;
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.True(refused > 5);
        var same = Busy(null, false);
        for (int i = 0; i < 60; i++) same.Step();
        Assert.Equal(Saved(same.World), Saved(sim.World));
    }

    // ---- changes outside the step ----

    /// <summary>Saves in the first event that tells of a change, then returns the saved world.</summary>
    private static World SavedInTheFirstEvent(World w, Action change)
    {
        byte[]? file = null;
        void Save(Int3 _) => file ??= Saved(w);
        w.Changed += Save;
        change();
        w.Changed -= Save;
        Assert.NotNull(file);
        return Loaded(file);
    }

    private static (Simulation Sim, Piece Post) BrickOnAPost()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        w.SetSolidBox(new(4, 1, 4), new(4, 3, 4), w.Materials.Id("brick"));
        var sim = new Simulation(w);
        sim.Structure.Enabled = true;
        return (sim, Piece.Block(new(4, 1, 4)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatAPieceCarriedFallsAlsoAfterASaveAsItGoes(bool broken)
    {
        var (sim, post) = BrickOnAPost();
        var loaded = SavedInTheFirstEvent(sim.World, () =>
        {
            if (broken) sim.Structure.Break(post);
            else sim.Structure.Remove(post);
        });
        var other = new Simulation(loaded);
        Assert.Equal(Cells(sim.World), Cells(loaded)); // the debris is there
        for (int i = 0; i < 300; i++) { sim.Step(); other.Step(); }
        Assert.Equal(0, other.World.GetSolid(new(4, 3, 4)));
        Assert.Equal(Cells(sim.World), Cells(other.World));
    }

    [Fact]
    public void AShovelfulIsNeverInTwoPlaces()
    {
        var w = new World(MaterialTable.CreateDefault()) { AmbientTemperature = -5 };
        ushort snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(11, 0, 11), w.Materials.Id("stone"));
        w.SetFill(new(5, 1, 5), snow, 240);
        w.SetFill(new(6, 1, 5), snow, 250); // so that a throw may need two cells
        w.SetFill(new(4, 1, 5), snow, 250);
        var sim = new Simulation(w);
        var agent = sim.Spawn("digger", new(5, 1, 4));
        int Total(World of) => Enumerable.Range(0, 12 * 12 * 6).Sum(i => of.GetFill(new(i % 12, i / 144, i / 12 % 12)).Amt);
        int total = Total(w), told = 0;
        w.Changed += _ =>
        {
            told++;
            Assert.Equal(total, Total(w));
            Assert.Equal(total, Total(Loaded(Saved(w))));
        };
        sim.OrderShovel(agent, new(5, 1, 5));
        for (int i = 0; i < 2000 && w.GetFill(new(5, 1, 5)).Amt > 0; i++) sim.Step();
        Assert.True(told > 5, $"{told}");
        Assert.Equal(total, Total(w));
    }

    [Fact]
    public void ChangesAHandlerMakesAreToldAfterwardsAndDoNotPileUp()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort sand = w.Materials.Id("sand");
        w.SetSolidBox(new(0, 0, 0), new(1200, 0, 0), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        int told = 0;
        w.Changed += p =>
        {
            told++;
            // Each heap makes the next one, two cells high, a thousand times.
            if (p.Y == 1 && p.X < 1000) sim.Materials.Deposit(p.X + 1, 0, 9, sand, 300);
        };
        sim.Materials.Deposit(0, 0, 9, sand, 300);
        Assert.Equal(2 * 1001, told);
        Assert.Equal(45, w.GetFill(new(1000, 2, 0)).Amt);
    }

    /// <summary>A box that is filled and a fragment that is stamped into a running world.</summary>
    [Theory]
    [InlineData("box")]
    [InlineData("stamp")]
    public void ABoxOrAStampIsWholeBeforeAnybodyHearsOfIt(string what)
    {
        const string hut = """
            level 1
            size 3 1 2
            legend
            # = solid stone
            - | = wall brick
            end
            plan 0
            +-+
             # .
            end
            zone room 0,0,0..1,0,0
            zone yard 0,0,1..1,0,1
            marker post 2,0,1
            marker gate 0,0,1
            route rounds @post 0,0,1
            route walk @gate 0,0,0

            """;
        const string field = """
            level 1
            size 12 6 12

            """;
        static Sim.Levels.Level Read(string text) => Sim.Levels.LevelReader.Read(text.Replace("\r\n", "\n"));
        byte[] file = Saved(new World(MaterialTable.CreateDefault()) { AmbientTemperature = 3 });

        void Change(Sim.Levels.Level level)
        {
            if (what == "box") level.World.SetSolidBox(new(2, 1, 2), new(4, 2, 4), level.World.Materials.Id("stone"));
            else level.Stamp(Read(hut), new(5, 1, 5));
        }
        Sim.Levels.Level Start(Action<World, bool> heard)
        {
            var level = Read(field);
            var w = level.World;
            w.Changed += _ => heard(w, true);
            w.Zones.Changed += _ => heard(w, false);
            w.Markers.Changed += _ => heard(w, false);
            w.Routes.Changed += _ => heard(w, false);
            return level;
        }
        static string Cells(World w)
        {
            var text = new System.Text.StringBuilder();
            for (int y = 0; y < 6; y++)
            for (int z = 0; z < 12; z++)
            for (int x = 0; x < 12; x++)
            {
                var p = new Int3(x, y, z);
                text.Append($"{w.GetSolid(p)} {w.GetFace(p, Axis.X)} {w.GetFace(p, Axis.Y)} {w.GetFace(p, Axis.Z)},");
            }
            return text.ToString();
        }

        int events = 0;
        var plain = Start((_, _) => events++);
        Change(plain);
        string done = Cells(plain.World);
        Assert.True(events > 5, $"{events}");

        // A save in every event has all the cells.
        var saving = Start((w, _) => Assert.Equal(done, Cells(Loaded(Saved(w)))));
        Change(saving);
        Assert.Equal(done, Cells(saving.World));

        for (int k = 0; k < events; k++)
        {
            // A file loaded in any of them is left as it is.
            int heard = 0;
            var loading = Start((w, _) => { if (heard++ == k) WorldSerializer.LoadInto(w, new MemoryStream(file)); });
            Change(loading);
            Assert.True(file.AsSpan().SequenceEqual(Saved(loading.World)), $"loaded in event {k} of {events}");

            // One that fails costs none of the cells.
            heard = 0;
            var failing = Start((_, _) => { if (heard++ == k) throw new FormatException("game bug"); });
            Assert.Throws<FormatException>(() => Change(failing));
            Assert.Equal(done, Cells(failing.World));
        }
    }

    /// <summary>The last turn of a round ends because of a cell the world step changed: the world then settles in steps of its own.</summary>
    [Theory]
    [InlineData("end turn")]
    [InlineData("take out")]
    [InlineData("despawn")]
    [InlineData("leave turns")]
    public void ARoundThatEndsInACellEventDoesNotStepTheWorldInsideAStep(string how)
    {
        var w = EntityTestWorld.Floor();
        var sim = EntityTestWorld.NewSim(w);
        sim.Spawn("a", new(3, 1, 3));
        var b = sim.Spawn("b", new(20, 1, 20));
        for (int x = 8; x < 16; x++)
            for (int z = 8; z < 16; z++) w.SetFill(new(x, 9, z), w.Materials.Id("snow"), 200);
        sim.EnterTurnMode();
        sim.EndTurn();
        Assert.Same(b, sim.ActiveAgent);
        Assert.True(sim.OrderMove(b, new(20, 1, 14)));
        bool done = false;
        w.Changed += p =>
        {
            if (done || p.Y > 3) return;
            done = true;
            if (how == "end turn") sim.EndTurn();
            else if (how == "take out") sim.TakeOut(b);
            else if (how == "despawn") sim.Despawn(b);
            else sim.LeaveTurns(b);
        };
        for (int i = 0; i < 400; i++) sim.Step();
        Assert.True(done);
        Assert.True(sim.Round > 1, $"round {sim.Round}");
    }
}
