using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>One person is harder to see or to hear than another: by the game's word, by gait and by what they carry.</summary>
public class VisibilityTests
{
    private static EntityDefTable Things()
    {
        var defs = Defs();
        defs.Add(new EntityDef("cloak") { Carriable = true, CarriedVisibility = 0.5 });
        defs.Add(new EntityDef("banner") { Carriable = true, CarriedVisibility = 4 });
        defs.Add(new EntityDef("tray") { Carriable = true, CarriedLoudness = 2 });
        return defs;
    }

    private sealed record Scene(Simulation Sim, NpcDirector Npcs, NpcBrain Guard, Agent Thief)
    {
        public Entity Give(string what)
        {
            var e = Sim.World.Entities.Create(what);
            Assert.True(Sim.World.Entities.GiveTo(Thief, e));
            return e;
        }
    }

    private static NpcArchetype Watcher => new()
    {
        Name = "watcher", Behaviours = new Behaviour[] { new Idle() },
        Senses = new SenseConfig { ViewRange = 14, FovRadians = 2 },
    };

    private static World Hall()
    {
        var w = new World(MaterialTable.CreateDefault(), Things());
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), w.Materials.Id("stone"));
        return w;
    }

    private static Scene Make(Int3? thief = null)
    {
        var sim = new Simulation(Hall());
        var npcs = sim.EnableNpcs(3);
        int guards = sim.Factions.Define("guards");
        sim.Factions.Set(guards, Factions.Player, Relation.Hostile);
        var t = sim.Spawn("thief", thief ?? new(12, 1, 12));
        var g = sim.Spawn("guard", new(12, 1, 4));
        g.Team = guards;
        return new(sim, npcs, npcs.Add(g, Watcher), t);
    }

    [Fact]
    public void WhatTheGameSaysTheGaitAndWhatIsInHandMultiply()
    {
        var s = Make();
        Assert.Equal((1.0, 1.0, 5.0), (s.Sim.VisibilityOf(s.Thief), s.Sim.LoudnessOf(s.Thief), s.Sim.FootstepsOf(s.Thief)));
        s.Thief.Visibility = 0.8;
        s.Thief.Loudness = 0.5;
        s.Npcs.SetGaitProfile(s.Thief, GaitProfile.Around(3, 6) with { SneakVisibility = 0.5 });
        Assert.Equal(0.8, s.Sim.VisibilityOf(s.Thief));
        s.Npcs.SetGait(s.Thief, Gait.Sneak);
        Assert.Equal(0.4, s.Sim.VisibilityOf(s.Thief));
        Assert.Equal(6 * 0.3 * 0.5, s.Sim.FootstepsOf(s.Thief), 12);

        s.Give("cloak");
        var tray = s.Give("tray");
        Assert.Equal(0.2, s.Sim.VisibilityOf(s.Thief), 12);
        Assert.Equal(1.0, s.Sim.LoudnessOf(s.Thief), 12);
        // In a bag it is not seen, and heard all the same.
        var bag = s.Give("bag");
        var banner = s.Give("banner");
        Assert.Equal(0.8, s.Sim.VisibilityOf(s.Thief), 12);
        Assert.True(s.Sim.World.Entities.PutInto(bag, banner));
        Assert.True(s.Sim.World.Entities.PutInto(bag, tray));
        Assert.Equal(0.2, s.Sim.VisibilityOf(s.Thief), 12);
        Assert.Equal(1.0, s.Sim.LoudnessOf(s.Thief), 12);
        s.Sim.PutDownEverything(s.Thief);
        Assert.Equal((0.4, 0.5), (s.Sim.VisibilityOf(s.Thief), s.Sim.LoudnessOf(s.Thief)));
    }

    [Fact]
    public void WhoIsHarderToSeeIsRecognisedLater()
    {
        int Ticks(double visibility)
        {
            var s = Make();
            s.Thief.Visibility = visibility;
            for (int i = 1; i < 3000; i++)
            {
                s.Sim.Step();
                if (s.Guard.PerceptOf(s.Thief) is { Detected: true }) return i;
            }
            return int.MaxValue;
        }
        int plain = Ticks(1), half = Ticks(0.5);
        Assert.InRange(half, plain * 1.6, plain * 2.4);
        Assert.True(Ticks(5) < plain);
        Assert.Equal(int.MaxValue, Ticks(0));
    }

    [Theory]
    [InlineData(1, "")] [InlineData(0.5, "")] [InlineData(3, "")] [InlineData(0, "")] [InlineData(0.7, "cloak")] [InlineData(0.6, "banner")]
    public void WhatIsShownForAPersonIsWhatTheGuardSeesOfIt(double visibility, string item)
    {
        var s = Make();
        var w = s.Sim.World;
        w.SetSolid(new(10, 1, 9), w.Materials.Id("stone"), CellShape.Slab);
        w.SetSolidBox(new(14, 1, 8), new(14, 2, 8), w.Materials.Id("stone"));
        s.Sim.Lights.Ambient = 40;
        s.Sim.Lights.AddLight(new(9, 2, 10), 7, 200);
        s.Thief.Visibility = visibility;
        s.Thief.WadeBonus = 30;
        if (item != "") s.Give(item);

        var shown = new Dictionary<Int3, double>();
        s.Guard.WatchedCells(shown, s.Thief);
        int seen = 0;
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
        for (int y = 1; y < 4; y++)
        {
            var cell = new Int3(x, y, z);
            if (!Nav.IsStandable(w, cell) || cell == s.Guard.Agent.Cell) continue;
            s.Sim.Teleport(s.Thief, cell);
            double n = s.Guard.NoticeabilityOf(s.Thief);
            Assert.InRange(n, 0, 1);
            Assert.Equal(n, s.Guard.NoticeabilityAt(cell, s.Thief));
            Assert.Equal(n > 0, s.Guard.WouldSee(cell, s.Thief));
            Assert.Equal(n, shown.GetValueOrDefault(cell));
            if (n > 0) seen++;
        }
        Assert.Equal(visibility > 0, seen > 50);

        // Asked about nobody in particular it is the answer for anybody.
        var anybody = new Dictionary<Int3, double>();
        s.Guard.WatchedCells(anybody);
        foreach (var (cell, n) in anybody) Assert.Equal(n, s.Guard.NoticeabilityAt(cell));
    }

    [Fact]
    public void SoftShoesAndAClatteringLoadCountForStepsAndForNoisesMadeInPerson()
    {
        List<double> Heard(double loudness, string item)
        {
            var s = Make(new(20, 1, 20));
            var heard = new List<double>();
            s.Sim.NoiseEmitted += n => heard.Add(n.Loudness);
            s.Thief.Loudness = loudness;
            if (item != "") s.Give(item);
            Assert.True(s.Sim.OrderMove(s.Thief, new(16, 1, 20)));
            for (int i = 0; i < 200; i++) s.Sim.Step();
            s.Sim.MakeNoise(s.Thief, 7);
            return heard;
        }
        Assert.Equal(new double[] { 5, 5, 5, 5, 7 }, Heard(1, ""));
        Assert.Equal(new[] { 2.5, 2.5, 2.5, 2.5, 3.5 }, Heard(0.5, ""));
        Assert.Equal(new double[] { 10, 10, 10, 10, 14 }, Heard(1, "tray"));
        Assert.Empty(Heard(0, "tray"));
    }

    [Fact]
    public void OnlyNumbersThatCanBeSavedAreAccepted()
    {
        var a = Make().Thief;
        foreach (double bad in new[] { -0.1, double.NaN, double.PositiveInfinity })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => a.Visibility = bad);
            Assert.Throws<ArgumentOutOfRangeException>(() => a.Loudness = bad);
            Assert.Throws<ArgumentOutOfRangeException>(() => new EntityDef("x") { CarriedVisibility = bad });
            Assert.Throws<ArgumentOutOfRangeException>(() => new EntityDef("x") { CarriedLoudness = bad });
        }
        Assert.Equal((1.0, 1.0), (a.Visibility, a.Loudness));
        // However many factors there are, it stays a number.
        var s = Make();
        s.Thief.Visibility = s.Thief.Loudness = double.MaxValue;
        s.Give("tray");
        s.Give("banner");
        Assert.Equal((double.MaxValue, double.MaxValue), (s.Sim.VisibilityOf(s.Thief), s.Sim.LoudnessOf(s.Thief)));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.Sim.MakeNoise(s.Thief, double.NaN));
    }

    [Fact]
    public void BothAreSavedAndAnOlderFileMeansAsAnybody()
    {
        var s = Make();
        s.Thief.Visibility = 0.25;
        s.Thief.Loudness = 1.5;
        s.Npcs.SetGaitProfile(s.Thief, GaitProfile.Around(3, 6) with { WalkVisibility = 0.9, RunVisibility = 1.2, SneakVisibility = 0.4 });
        s.Npcs.SetGait(s.Thief, Gait.Sneak);

        Simulation Load(byte[] file)
        {
            var sim = new Simulation(new World(MaterialTable.CreateDefault(), Things()));
            sim.EnableNpcs(9).Register(s.Guard.Archetype);
            WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
            return sim;
        }
        byte[] file = LoadFixTests.Saved(s.Sim.World);
        var same = Load(file);
        Assert.Equal(file, LoadFixTests.Saved(same.World));
        Assert.Equal(0.25 * 0.4, same.VisibilityOf(same.Agents[0]));
        Assert.Equal(1.5, same.Agents[0].Loudness);
        Assert.Equal(1.2, same.Npcs!.GaitProfileOf(same.Agents[0]).RunVisibility);

        var (npcVersion, npcs) = s.Npcs.BlockInLayout(4);
        var blocks = s.Sim.World.CollectState().Select(b =>
            b.Key == Simulation.AgentStateKey ? (b.Key, 3, s.Sim.AgentBlockInLayout(3)) :
            b.Key == NpcDirector.StateKey ? (b.Key, npcVersion, npcs) : b).ToArray();
        var old = Load(OldFormats.Write(s.Sim.World, 5, blocks));
        Assert.Equal((1.0, 1.0), (old.VisibilityOf(old.Agents[0]), old.LoudnessOf(old.Agents[0])));
        Assert.Equal(Gait.Sneak, old.Npcs!.GaitOf(old.Agents[0]));
    }
}
