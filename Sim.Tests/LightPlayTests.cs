using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

public class LightPlayTests
{
    private static World Corridor(int lamps = 5)
    {
        var defs = Defs();
        defs.Add(new EntityDef("lamp1") { LightRadius = 4, LightIntensity = 200, InitialState = new Dictionary<string, EntityValue> { [StateKeys.On] = true } });
        defs.Add(new EntityDef("candle1") { LightRadius = 5, LightIntensity = 180, Carriable = true, Weight = 1 });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(40, 0, 6), w.Materials.Id("stone"));
        for (int i = 0; i < lamps; i++) w.Entities.Spawn("lamp1", new(4 + 7 * i, 1, 3))!.Set("name", "corridor");
        w.Markers.Set(new Marker("stairs", new(34, 1, 3)));
        return w;
    }

    private static Simulation Dark(World w)
    {
        var sim = NewSim(w);
        sim.Lights.Ambient = 0;
        return sim;
    }

    private static void Steps(Simulation sim, int n) { for (int i = 0; i < n; i++) sim.Step(); }
    private static Entity[] Lamps(Simulation sim) => sim.World.Entities.All.ToArray();
    private static int At(Simulation sim, Entity lamp) => sim.Lights.LightAt(lamp.Cell);

    [Fact]
    public void ALampFlickers_WithoutAChangeOfTheMap_AndNoTwoAlike()
    {
        var sim = Dark(Corridor());
        var lamps = Lamps(sim);
        foreach (var l in lamps.Take(2)) l.Set(StateKeys.Play, "flicker");
        int steady = At(sim, lamps[4]);
        long version = sim.Lights.Version;
        var first = new List<int>(); var second = new List<int>();
        for (int i = 0; i < 300; i++) { sim.Step(); first.Add(At(sim, lamps[0])); second.Add(At(sim, lamps[1])); }
        Assert.Equal(version, sim.Lights.Version);
        Assert.True(first.Distinct().Count() > 10);
        Assert.All(first, l => Assert.InRange(l, steady * 140 / 256, steady));
        Assert.NotEqual(first, second);
        Assert.Equal(steady, At(sim, lamps[4]));
        Assert.Equal(steady * sim.LightPlays.ShareOf(lamps[0]) >> 8, At(sim, lamps[0]));
        lamps[0].Set(StateKeys.Play, "");
        Assert.Equal(steady, At(sim, lamps[0]));
        Assert.Null(sim.LightPlays.BeganAt(lamps[0]));
    }

    [Fact]
    public void LightsGoOutInARow_AndComeBack_ByRule()
    {
        var sim = Dark(Corridor());
        sim.Scenario.LoadJson("""
            { "triggers": [
              { "name": "out", "on": { "event": "out" }, "do": [ { "lamps": "corridor", "play": "dimming", "from": "stairs", "apart": "2s" } ] },
              { "name": "back", "on": { "event": "back" }, "do": [ { "lamps": "corridor", "play": "returning" } ] } ] }
            """);
        Assert.Contains("\"apart\": \"2s\"", sim.Scenario.ToJson());
        var lamps = Lamps(sim);
        int full = At(sim, lamps[0]);
        sim.Scenario.Raise("out");
        Steps(sim, 245);
        Assert.Equal(0, At(sim, lamps[4]));             // nearest to the stairs
        Assert.InRange(At(sim, lamps[3]), 1, full - 1);
        Assert.Equal(full, At(sim, lamps[0]));          // its turn comes after eight seconds
        Steps(sim, 480);
        Assert.All(lamps, l => Assert.Equal(0, At(sim, l)));
        sim.Scenario.Raise("back");
        Assert.Equal(0, At(sim, lamps[0]));
        Steps(sim, 100);
        Assert.All(lamps, l => Assert.Equal(full, At(sim, l)));
    }

    [Fact]
    public void ACandleInTheHandFlickersToo_AndNpcsSeeByIt()
    {
        var sim = Dark(Corridor(0));
        var ann = sim.Spawn("Ann", new(5, 1, 3));
        var candle = sim.World.Entities.Spawn("candle1", new(8, 1, 3))!;
        Assert.True(sim.World.Entities.GiveTo(ann, candle));
        int full = sim.Lights.LightAt(new(5, 1, 2));
        Assert.True(sim.LightPlays.Play(candle, "dying"));
        Assert.True(sim.Lights.LightAt(new(5, 1, 2)) <= full);
        Steps(sim, 120);
        Assert.Equal(0, sim.Lights.LightAt(new(5, 1, 2)));
        Assert.False(sim.Sight.Sees(ann, new Int3(9, 1, 3)));
        Assert.True(sim.LightPlays.Play(candle, ""));
        Assert.Equal(full, sim.Lights.LightAt(new(5, 1, 2)));
        Assert.False(sim.LightPlays.Play(sim.World.Entities.Spawn("coin", new(3, 1, 3))!, "flicker"));
    }

    [Fact]
    public void ASaveInTheMiddleGoesOnAlike_AndNamesNoLampWithoutAPlay()
    {
        var sim = Dark(Corridor());
        sim.LightPlays.Register(new("storm", new LightPhase(50, 20, 256) { Beat = 3, Low = 40, Steady = 100 }, new LightPhase(70, 256, 20)) { Loops = true });
        Steps(sim, 10);
        var without = ScenarioKit.Saved(sim.World);
        var plain = Dark(Corridor()); Steps(plain, 10);
        Assert.Equal(ScenarioKit.Saved(plain.World), without);

        sim.LightPlays.PlayRow("corridor", "storm", new Int3(0, 1, 0), 25);
        Steps(sim, 60);
        var saved = ScenarioKit.Saved(sim.World);
        var into = NewSim(new World(MaterialTable.CreateDefault(), sim.World.Entities.Defs));
        WorldSerializer.LoadInto(into.World, new MemoryStream(saved));
        Assert.Equal(256, into.LightPlays.ShareOf(Lamps(into)[0])); // nobody has registered it here yet
        into.LightPlays.Register(sim.LightPlays.Find("storm")!);
        Assert.Equal(saved, ScenarioKit.Saved(into.World));
        for (int i = 0; i < 200; i++)
        {
            sim.Step(); into.Step();
            foreach (var l in Lamps(sim)) Assert.Equal(At(sim, l), into.Lights.LightAt(l.Cell));
        }
        Assert.InRange(BlockDamage.Try(sim.World, "lights.plays"), 30, 1000);
    }

    [Fact]
    public void ALampPlacedByALevelBeforeTheSimulationWasMadeLivesAsWell()
    {
        var w = Corridor();
        foreach (var e in w.Entities.All.ToArray()) e.Set(StateKeys.Play, "breathing");
        var sim = Dark(w);
        int before = At(sim, Lamps(sim)[2]);
        Steps(sim, 100);
        Assert.True(At(sim, Lamps(sim)[2]) > before * 2);
        // Switched off and on it begins again.
        var lamp = Lamps(sim)[2];
        lamp.Set(StateKeys.On, false);
        Assert.Equal(0, At(sim, lamp));
        lamp.Set(StateKeys.On, true);
        Assert.Equal(before, At(sim, lamp));
        w.Entities.Remove(lamp);
        Assert.Equal(256, sim.LightPlays.ShareOf(lamp));
    }

    [Fact]
    public void WhatCannotBeIsRefused()
    {
        var sim = Dark(Corridor());
        Assert.Throws<ArgumentException>(() => sim.LightPlays.Register(new("x")));
        Assert.Throws<ArgumentException>(() => sim.LightPlays.Register(new("x", new LightPhase(0, 1, 1))));
        Assert.Throws<ArgumentException>(() => sim.LightPlays.Register(new("x", new LightPhase(9, 1, 300))));
        Assert.Throws<ArgumentOutOfRangeException>(() => sim.LightPlays.Play(Lamps(sim)[0], "flicker", -1));
    }

    [Fact]
    public void AskingForLivingLightAllocatesNothing()
    {
        var sim = Dark(Corridor());
        sim.LightPlays.PlayRow("corridor", "failing", null, 0);
        Steps(sim, 20);
        int sum = 0;
        Assert.Equal(0, Allocations.Of(() => { for (int x = 0; x < 40; x++) sum += sim.Lights.LightAt(new(x, 1, 3)); }));
        Assert.True(sum > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATorchBeginsItsPlayAnewWhenItIsLit_AlsoAfterALoad(bool inHand)
    {
        World Hall(bool full)
        {
            var defs = Defs();
            defs.Add(new EntityDef("torch") { Carriable = true, Weight = 1, Burn = Flammability.Torch, BurnsInHand = true });
            var w = new World(MaterialTable.CreateDefault(), defs);
            if (full) w.SetSolidBox(new(0, 0, 0), new(20, 0, 6), w.Materials.Id("stone"));
            return w;
        }
        var sim = Dark(Hall(full: true));
        var torch = sim.World.Entities.Spawn("torch", new(5, 1, 3))!;
        if (inHand) Assert.True(sim.World.Entities.GiveTo(sim.Spawn("Ann", new(5, 1, 3)), torch));
        Assert.True(sim.LightPlays.Play(torch, "dying"));
        Steps(sim, 40);
        Assert.Equal(0, sim.LightPlays.BeganAt(torch));
        Assert.True(sim.Fire.Ignite(torch));
        Assert.True(sim.Shines(torch));
        Assert.Equal(40, sim.LightPlays.BeganAt(torch));
        int fresh = At(sim, torch);
        Assert.True(fresh > 50);
        Steps(sim, 50);

        var into = NewSim(Hall(full: false));
        WorldSerializer.LoadInto(into.World, new MemoryStream(ScenarioKit.Saved(sim.World)));
        var (share, light) = (sim.LightPlays.ShareOf(torch), At(sim, torch));
        foreach (var s in new[] { sim, into })
        {
            var t = s.World.Entities.Get(torch.Id)!;
            Assert.Equal(40, s.LightPlays.BeganAt(t));
            Assert.Equal((share, light), (s.LightPlays.ShareOf(t), At(s, t)));
            Steps(s, 5000);
            Assert.True(s.Shines(t));
            Assert.Equal(0, At(s, t));
            Assert.True(s.Fire.Extinguish(FireTarget.Of(t)));
            Assert.False(s.Shines(t));
            Steps(s, 600);
            Assert.True(s.Fire.Ignite(t));
            Assert.Equal(s.Time, s.LightPlays.BeganAt(t));
            Assert.Equal(fresh, At(s, t));
            Steps(s, 30);
        }
        Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(into.World));
    }
}
