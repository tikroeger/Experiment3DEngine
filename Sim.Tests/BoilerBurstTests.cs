using Sim;
using Steam;
using static Sim.Tests.PlantBuildTests;
using static Sim.Tests.PlantWorld;

namespace Sim.Tests;

/// <summary>A boiler that has run dry does not feed the works all day, and it bursts as a whole: once, with all that belongs to it, and with nothing that does not.</summary>
public class BoilerBurstTests
{
    private static Simulation Fresh()
    {
        var w = new World(PlantTests.Materials(), Goods());
        w.SetSolidBox(new(0, -1, 0), new(23, 0, 23), w.Materials.Id("stone"));
        return Define(new Simulation(w) { WeatherArea = (0, 0, 23, 23, 8) }, false);
    }

    private static Simulation Reload(byte[] file)
    {
        var twin = Fresh();
        WorldSerializer.LoadInto(twin.World, new MemoryStream(file));
        return twin;
    }

    private static ushort Kind(Simulation sim, string name) => sim.Networks.Catalog.KindId(name);
    private static int Pieces(Simulation sim, string kind = "boiler") => sim.Networks.Segments.Count(s => s.Kind == Kind(sim, kind));

    /// <summary>All that is told of it.</summary>
    private sealed class Log
    {
        public readonly List<NetworkAlarm> Bursts = new();
        public readonly List<Int3> Gone = new();
        public readonly List<int> Blasts = new();

        public Log(Simulation sim)
        {
            sim.Networks.Alarm += a => { if (a.What == NetworkAlarmKind.Burst) Bursts.Add(a); };
            sim.Networks.SegmentDestroyed += s => Gone.Add(s.Cell);
            var goesOff = sim.Networks.Explosion!;
            sim.Networks.Explosion = (cell, radius, power) => { Blasts.Add(power); goesOff(cell, radius, power); };
        }
    }

    private static void Pipe(Simulation sim, string kind, params Int3[] cells)
    {
        foreach (var cell in cells) Assert.True(sim.Networks.AddSegment(cell, Kind(sim, kind)));
    }

    private static readonly Int3 At = new(5, 1, 5);

    /// <summary>One boiler of four cells with a little steam in it.</summary>
    private static (Simulation Sim, Machine Boiler) One()
    {
        var sim = Fresh();
        var e = Put(sim, "boiler", At);
        sim.Steps(1);
        Fill(sim, false);
        return (sim, sim.Machines.Of(e)!);
    }

    /// <summary>A little steam, or far more than it stands.</summary>
    private static void Fill(Simulation sim, bool high) => Assert.True(sim.Networks.Put(At, Kind(sim, "boiler"), "water", high ? 1200 : 300, high ? 600 : 400, beyond: true) > 0);

    [Fact]
    public void ABoilerBurstsAsAWholeOnceAndIsMendedAsAWhole()
    {
        var (sim, boiler) = One();
        var log = new Log(sim);
        Assert.True(sim.Networks.StateAt(At, Kind(sim, "boiler")).Pressure > 20);
        Assert.True(sim.Networks.Damage(new(6, 1, 5), Kind(sim, "boiler"), 1000));
        Assert.Equal(new Int3(6, 1, 5), Assert.Single(log.Bursts).Cell);
        Assert.Equal(new Int3[] { new(6, 1, 5), new(5, 1, 5), new(5, 1, 6), new(6, 1, 6) }, log.Gone);
        Assert.Equal(0, Pieces(sim));
        Assert.Single(log.Blasts);
        sim.Steps(20);
        Assert.True(boiler.Broken);
        Assert.Single(log.Bursts);
        Assert.Single(log.Blasts);
        Assert.Equal((4, 1), (log.Gone.Count, log.Gone.GroupBy(c => c).Max(g => g.Count())));
        sim.Machines.Mend(boiler.Entity!, 100);
        Assert.False(boiler.Broken);
        Assert.Equal(4, Pieces(sim));
        Assert.Equal((0, 0), (sim.Networks.StateAt(At, Kind(sim, "boiler")).Level, sim.Networks.WearOf(new(6, 1, 5), Kind(sim, "boiler"))));
    }

    /// <summary>The blast is as strong as that of its first cell was, and all that was in the boiler is let out by it.</summary>
    [Fact]
    public void AllThatWasInItComesOutOnceAndWithOneBlast()
    {
        var (sim, _) = One();
        // The same boiler, laid by hand and part of no machine: there only the one cell goes.
        var bare = Fresh();
        Pipe(bare, "boiler", new(5, 1, 5), new(6, 1, 5), new(5, 1, 6), new(6, 1, 6));
        Fill(bare, false);
        var (log, other) = (new Log(sim), new Log(bare));
        foreach (var s in new[] { sim, bare }) s.Networks.Damage(At, Kind(s, "boiler"), 1000);
        Assert.Equal(Assert.Single(other.Blasts), Assert.Single(log.Blasts));
        var (water, steam) = (sim.Networks.Ledger("water"), sim.Networks.Ledger("steam"));
        Assert.Equal((bare.Networks.Ledger("water").Leaked, bare.Networks.Ledger("steam").Leaked), (water.Leaked, steam.Leaked));
        Assert.Equal(300 * 8, 8 * (water.Leaked + water.Spilled) + steam.Leaked + steam.Spilled); // a unit of water makes eight of steam
        Assert.Equal((0, 3), (Pieces(sim), Pieces(bare)));
        Assert.Single(other.Gone);
    }

    [Theory]
    [InlineData(false)] // hardly any pressure: the one beside it stands it
    [InlineData(true)]  // more than either stands: the blast of the first breaks the second
    public void OneThatTouchesItIsABodyOfItsOwn(bool high)
    {
        var (sim, first) = One();
        var second = sim.Machines.Of(Put(sim, "boiler", new(7, 1, 5)))!;
        sim.Steps(1);
        ushort kind = Kind(sim, "boiler");
        Assert.Equal(sim.Networks.NetworkAt(At, kind), sim.Networks.NetworkAt(new(7, 1, 5), kind));
        Fill(sim, high);
        var log = new Log(sim);
        sim.Networks.Damage(At, kind, 1000);
        Assert.Equal(4, Pieces(sim));
        // It was one vessel: only what found no way out so fast is left in the other half.
        Assert.Equal(0, sim.Networks.StateAt(new(7, 1, 5), kind).Pressure);
        if (!high) Assert.InRange(sim.Networks.StateAt(new(7, 1, 5), kind).Level, 0, 60);
        sim.Steps(20);
        Assert.Equal((true, high), (first.Broken, second.Broken));
        Assert.Equal(high ? 0 : 4, Pieces(sim));
        Assert.Equal(high ? 2 : 1, log.Bursts.Count);
        Assert.Single(log.Blasts);
        Assert.Equal(high ? 8 : 4, log.Gone.Count);
        // Only the wreck wants mending. After that they are one again.
        foreach (var m in new[] { first, second }) sim.Machines.Mend(m.Entity!, 100);
        Assert.Equal(8, Pieces(sim));
        Assert.Equal(sim.Networks.NetworkAt(At, kind), sim.Networks.NetworkAt(new(8, 1, 6), kind));
    }

    [Fact]
    public void PipesShaftsTanksAndWhatIsNoMachineBreakPieceByPiece()
    {
        var sim = Fresh();
        Pipe(sim, "boiler", new(2, 1, 2), new(3, 1, 2));
        Pipe(sim, "steam_pipe", new(2, 1, 8), new(3, 1, 8));
        Pipe(sim, "shaft", new(2, 1, 10), new(3, 1, 10));
        // A tank of two cells: it cannot go up, so what is hit of it is gone and the rest leaks.
        sim.World.EntityDefs.Add(new EntityDef("vat") { Size = new(2, 1, 1), BlocksMovement = true });
        sim.Machines.Add(new MachineDef("vat") { Vessel = "tank", HitPoints = 100 });
        sim.Building.Add(new BuildDef("vat", BuildForm.Stands, "vat"));
        var tank = Put(sim, "vat", new(10, 1, 10));
        sim.Steps(1);
        Assert.Equal(2, Pieces(sim, "tank"));
        var log = new Log(sim);
        foreach (var (kind, cell) in new[] { ("boiler", new Int3(2, 1, 2)), ("steam_pipe", new(2, 1, 8)), ("shaft", new(2, 1, 10)), ("tank", tank.Cell) })
            Assert.True(sim.Networks.Damage(cell, Kind(sim, kind), 1000));
        Assert.Equal((1, 1, 1, 1), (Pieces(sim), Pieces(sim, "steam_pipe"), Pieces(sim, "shaft"), Pieces(sim, "tank")));
        Assert.Equal((4, 4), (log.Bursts.Count, log.Gone.Count));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASaveInTheMiddleOfABurstGoesOnTheSame(bool high)
    {
        var (sim, _) = One();
        Put(sim, "boiler", new(7, 1, 5));
        sim.Steps(1);
        Fill(sim, high);
        // In the news, and between any two ticks.
        var files = new List<(long Tick, byte[] File, int Gone)>();
        var gone = new List<Int3>();
        sim.Networks.SegmentDestroyed += s => gone.Add(s.Cell);
        sim.Networks.Alarm += a => { if (a.What == NetworkAlarmKind.Burst) files.Add((sim.Tick, Bytes(sim), gone.Count)); };
        if (!high) sim.Networks.Damage(At, Kind(sim, "boiler"), 1000);
        for (int i = 0; i < 90; i++)
        {
            files.Add((sim.Tick, Bytes(sim), gone.Count));
            sim.Step();
        }
        Assert.Equal(high ? 0 : 4, Pieces(sim));
        foreach (var (_, file, before) in files)
        {
            var twin = Reload(file);
            var later = new List<Int3>();
            twin.Networks.SegmentDestroyed += s => later.Add(s.Cell);
            while (twin.Tick < sim.Tick) twin.Step();
            Same(sim, twin);
            Assert.Equal(gone.Skip(before), later);
        }
    }

    /// <summary>Files from before have boilers of which one cell has gone and the others stand.</summary>
    [Fact]
    public void OneThatHadLostACellBeforeLosesTheOthersTogetherAlsoRightAfterALoad()
    {
        var (sim, _) = One();
        ushort kind = Kind(sim, "boiler");
        sim.Networks.DestroySegment(new(6, 1, 6), kind);
        sim.Steps(1);
        sim = Reload(Bytes(sim));
        Assert.Equal(3, Pieces(sim));
        var log = new Log(sim);
        sim.Networks.Damage(At, kind, 1000);
        Assert.Equal((1, 3, 0), (log.Bursts.Count, log.Gone.Count, Pieces(sim)));
        sim.Steps(1);
        var boiler = sim.Machines.All.Single(m => m.Def?.Name == "boiler");
        Assert.True(boiler.Broken);
        sim.Machines.Mend(boiler.Entity!, 100);
        Assert.Equal(4, Pieces(sim));
    }

    [Fact]
    public void OnlyThePlainBoilerIsRuinedByLessThanSuperheatedSteam() =>
        Assert.Equal(new[] { 250, 400, 400, 400 }, new[] { PlantKit.Boiler, PlantKit.CornishShell, PlantKit.LancashireShell, PlantKit.WaterTubes }.Select(k => k.StandsHeat));

    /// <summary>As hot as its pressure makes it a boiler with water in it is not called near the end: what its pressure says is enough.</summary>
    [Fact]
    public void OneWithWaterInItCreaksNoLongerThanItsPressureMakesIt()
    {
        var net = new NetworkSim();
        PlantKit.AddTo(net.Catalog);
        ushort boiler = net.Catalog.KindId("boiler");
        net.AddSegment(default, boiler);
        net.Put(default, boiler, "water", 200, 178);
        var away = net.AddNode(new NetworkNodeDef("away", 1, NetworkPortDef.In("steam", 1)), default);
        away.Opening = 0;
        net.AddNode(new NetworkNodeDef("fire", 1, NetworkPortDef.Out("heat", 400) with { UpTo = 900 }), default).Name = "fire";
        for (int i = 0; i < 2000 && !net.StateAt(default, boiler).Creaking; i++) net.Step();
        Assert.True(net.StateAt(default, boiler).Creaking);
        Assert.InRange(net.StateAt(default, boiler).Pressure, 890, 960);
        net.FindNode("fire")!.Enabled = false;
        away.Opening = 1000;
        for (int i = 0; i < 4000 && net.StateAt(default, boiler).Pressure > 760; i++) net.Step();
        Assert.InRange(net.StateAt(default, boiler).Pressure, 700, 760);
        Assert.False(net.StateAt(default, boiler).Creaking);
    }

    // ---- the steam game ----

    /// <summary>The first level, with a fire that is always fed. Pump -1: as it is delivered, 40 % open.</summary>
    [Theory]
    [InlineData(1000, -1, true)]
    [InlineData(1000, 0, true)]
    [InlineData(500, -1, false)]
    public void AFireThatThePumpCannotKeepUpWithEndsTheBoilerWithinTheDayAndASmallerOneDoesNot(int damper, int pump, bool bursts)
    {
        var game = new SteamGame("steam-yard");
        var said = new List<(double Hour, string Text)>();
        game.News += n => { if (n.Bad && n.Text.Contains("boiler", StringComparison.Ordinal)) said.Add((game.Clock.TimeOfDay / 3600, n.Text)); };
        bool begun = false;
        var nets = game.Sim.Networks;
        float hottest = 0;
        while (game.Day == 1 && game.Phase == SteamPhase.Day)
        {
            if (game.Sim.Tick % 120 == 0)
            {
                foreach (var f in game.Of("firebox").ToList()) { game.Stoke(f.Entity!); game.SetOpening(f.Entity!, damper); }
                if (pump >= 0) game.SetOpening(game.Find("pump")!, pump);
                if (game.Pressure > 120 && !begun) { begun = true; game.SetOpening(game.Find("main")!, 1000); }
                hottest = Math.Max(hottest, nets.StateAt(game.World.Markers["boiler"].Cell, nets.Catalog.KindId("boiler")).Celsius);
            }
            game.Step();
        }
        var boiler = game.Of("boiler").Single();
        Assert.Equal(bursts, boiler.Broken);
        if (!bursts)
        {
            Assert.Empty(said);
            Assert.True(hottest < 170, $"{hottest} °C");
            return;
        }
        Assert.Equal(3, said.Count); // that it is dry, that it creaks, that it has burst: each once, and time enough between them
        Assert.Contains("running dry", said[0].Text);
        Assert.Contains("creaks", said[1].Text);
        Assert.StartsWith("The boiler has burst! It was fired without water.", said[2].Text);
        Assert.True(said[2].Hour - said[0].Hour > 1, string.Join(", ", said));
        Assert.True(said[2].Hour < 18, string.Join(", ", said));
        Assert.Equal(0, game.Pressure);
        Assert.True(game.Mend(boiler.Entity!).IsNone);
        Assert.False(boiler.Broken);
        Assert.Equal(4, nets.Segments.Count(s => s.Kind == nets.Catalog.KindId("boiler")));
    }
}
