using Sim;

namespace Sim.Tests;

/// <summary>Torches and lanterns: things that go on burning in somebody's hands.</summary>
public class CarriedFireTests
{
    private static EntityDefTable Defs()
    {
        var defs = FireScenes.Defs();
        defs.Add(new EntityDef("torch") { Carriable = true, Weight = 1, Burn = Flammability.Torch, BurnsInHand = true });
        defs.Add(new EntityDef("lantern") { Carriable = true, Weight = 1, Burn = Flammability.Lantern, BurnsInHand = true });
        defs.Add(new EntityDef("match") { Carriable = true, Burn = Flammability.Torch with { BurnRate = 16 }, FuelUnits = 10, BurnsInHand = true });
        defs.Add(new EntityDef("stick") { Carriable = true, Weight = 1, Burn = Flammability.Wood });
        return defs;
    }

    private static Simulation Field(string ground = "stone")
    {
        var table = MaterialTables.CreateFlammable();
        MaterialTables.AddFuelGases(table);
        var w = new World(table, Defs()) { AmbientTemperature = -5 };
        w.SetSolidBox(new(0, 0, 0), new(23, 0, 15), w.Materials.Id(ground));
        return new Simulation(w);
    }

    private static Entity Hand(Simulation sim, Agent to, string what, bool lit = true)
    {
        var thing = sim.World.Entities.Spawn(what, new Int3(20, 1, 12))!;
        Assert.True(sim.World.Entities.GiveTo(to, thing));
        if (lit) Assert.True(sim.Fire.Ignite(thing));
        return thing;
    }

    [Fact]
    public void ATorchBurnsOnWhenPickedUpCarriedAndPutDownAStickGoesOut()
    {
        var sim = Field();
        var agent = sim.Spawn("a", new(2, 1, 2));
        var ends = new List<(Entity?, FireEnd)>();
        sim.Fire.Extinguished += (f, why) => ends.Add((sim.World.Entities.Get(f.Target.EntityId), why));
        var torch = sim.World.Entities.Spawn("torch", new Int3(3, 1, 2))!;
        var stick = sim.World.Entities.Spawn("stick", new Int3(4, 1, 6))!;
        Assert.True(sim.Fire.Ignite(torch) && sim.Fire.Ignite(stick));
        var map = sim.Lights;
        map.Ambient = 0;
        FireScenes.Steps(sim, 10);
        Assert.True(sim.World.Entities.GiveTo(agent, torch) && sim.World.Entities.GiveTo(agent, stick));
        FireScenes.Steps(sim, 1);
        Assert.Equal((stick, FireEnd.Removed), Assert.Single(ends));
        Assert.Equal(agent.Cell, sim.Fire.FireAt(FireTarget.Of(torch))!.Value.Cell);
        Assert.Equal(0, sim.Fire.ExposureOf(agent).Flames);

        sim.OrderMove(agent, new(18, 1, 2));
        for (int i = 0; i < 2000 && agent.Cell.X < 18; i++) sim.Step();
        FireScenes.Steps(sim, 1);
        Assert.Empty(sim.Fire.Lights); // it is a lamp of its own, not counted twice
        Assert.True(sim.Shines(torch));
        Assert.False(sim.Shines(stick));
        Assert.True(map.LightAt(new(19, 1, 3)) > map.LightAt(new(3, 1, 3)) + 50);
        int burnt = sim.Fire.BurntOf(FireTarget.Of(torch));
        Assert.True(burnt > 0);

        Assert.True(sim.World.Entities.PlaceInCells(torch, new(17, 1, 5)));
        FireScenes.Steps(sim, 40);
        Assert.True(sim.Fire.IsBurning(torch));
        Assert.True(sim.Fire.BurntOf(FireTarget.Of(torch)) > burnt);
        Assert.True(sim.World.GetTemperature(new(17, 1, 5)) > 20);
        Assert.True(sim.Shines(torch) && map.LightAt(new(16, 1, 5)) > 100);
        Assert.True(sim.Fire.Extinguish(torch));
        Assert.False(sim.Shines(torch));
        Assert.Equal(0, map.LightAt(new(16, 1, 5)));
        ends.RemoveAt(1);
        Assert.Single(ends);
    }

    [Fact]
    public void ItLightsThingsWhenAskedAndNothingByItself()
    {
        var sim = Field("wood");
        var agent = sim.Spawn("a", new(5, 1, 5));
        var torch = Hand(sim, agent, "torch");
        var second = Hand(sim, agent, "torch", lit: false);
        var chair = sim.World.Entities.Spawn("chair", new Int3(6, 1, 5))!;
        FireScenes.Steps(sim, 150);
        Assert.Equal(1, sim.Fire.BurningCount);
        Assert.False(sim.Fire.IgniteWith(second, FireTarget.Of(chair)));
        Assert.True(sim.Fire.IgniteWith(torch, FireTarget.Of(second)));
        Assert.True(sim.Fire.IgniteWith(second, new Int3(6, 1, 5)) > 0);
        Assert.True(sim.Fire.IsBurning(chair));
    }

    [Fact]
    public void ALanternMayStandOnWoodWhereATorchSetsItOnFire()
    {
        foreach (bool guarded in new[] { true, false })
        {
            var sim = Field("wood");
            var thing = sim.World.Entities.Spawn(guarded ? "lantern" : "torch", new Int3(5, 1, 5))!;
            Assert.True(sim.Fire.Ignite(thing));
            for (int i = 0; i < 500 && sim.Fire.BurningCount == 1; i++) FireScenes.Steps(sim, 1);
            Assert.Equal(guarded, sim.Fire.BurningCount == 1);
            if (guarded) Assert.Equal(0, sim.Hazards.StrengthAt(new(5, 1, 5), HazardKind.Fire));
        }
    }

    [Fact]
    public void WaterABagFireproofPlacesAndTheEndOfItsFuelPutItOut()
    {
        var sim = Field();
        var w = sim.World;
        var agent = sim.Spawn("a", new(5, 1, 5));
        var ends = new List<FireEnd>();
        int burntOut = 0;
        sim.Fire.Extinguished += (_, why) => ends.Add(why);
        sim.Fire.BurntOut += f => { burntOut++; Assert.Equal(agent.Cell, f.Cell); };

        var torch = Hand(sim, agent, "torch");
        for (int y = 1; y <= 2; y++) // a shaft full of water
        {
            foreach (var side in new Int3[] { new(4, y, 5), new(6, y, 5), new(5, y, 4), new(5, y, 6) }) w.SetSolid(side, w.Materials.Id("stone"));
            w.SetFill(new(5, y, 5), w.Materials.Id("water"), 250);
        }
        FireScenes.Steps(sim, 1);
        Assert.False(sim.Fire.Ignite(torch));
        w.Entities.Remove(torch);
        for (int z = 0; z < 16; z++) for (int x = 0; x < 24; x++) for (int y = 1; y < 3; y++) w.SetFill(new(x, y, z), 0, 0);

        torch = Hand(sim, agent, "torch");
        Assert.True(w.Entities.PutInto(w.Entities.Spawn("bag", new Int3(9, 1, 9))!, torch));
        FireScenes.Steps(sim, 1);

        torch = Hand(sim, agent, "torch");
        sim.Fire.Extinguish(torch);
        Assert.True(sim.Fire.Ignite(torch)); // in the hand it can be lit again at once
        sim.Fire.SetFireproof(new Box3(new(5, 0, 5), new(5, 3, 5)));
        FireScenes.Steps(sim, 1);
        Assert.Equal(new[] { FireEnd.Doused, FireEnd.Removed, FireEnd.Command, FireEnd.Fireproof }, ends);

        sim.Fire.ClearFireproof(new Box3(new(5, 0, 5), new(5, 3, 5)));
        var match = Hand(sim, agent, "match");
        FireScenes.Steps(sim, 11);
        Assert.Equal(1, burntOut);
        Assert.False(match.Alive);
        Assert.DoesNotContain(match, w.Entities.HeldBy(agent));
    }

    [Fact]
    public void PuttingEverythingOutPutsOutWhatWaitsToo()
    {
        var sim = Field();
        var agent = sim.Spawn("a", new(5, 1, 5));
        var torch = Hand(sim, agent, "torch");
        sim.TakeOut(agent);
        Assert.Equal(1, sim.Fire.ExtinguishAll());
        Assert.Equal(0, sim.Fire.BurningCount);
        Assert.False(sim.Fire.IsBurning(torch));
    }

    [Fact]
    public void WhileItsBearerIsTakenOutItWaits()
    {
        var sim = Field();
        var w = sim.World;
        var agent = sim.Spawn("a", new(5, 1, 5));
        var other = sim.Spawn("b", new(9, 1, 9));
        var torch = Hand(sim, agent, "torch");
        var target = FireTarget.Of(torch);
        sim.Lights.Ambient = 0;
        FireScenes.Steps(sim, 40);
        int burnt = sim.Fire.BurntOf(target);
        Assert.True(burnt > 0);

        sim.TakeOut(agent);
        for (int z = 4; z <= 6; z++)
        for (int x = 4; x <= 6; x++) w.SetGas(new(x, 1, z), w.Materials.Id("vapour"), 60);
        w.SetFill(new(5, 2, 5), w.Materials.Id("water"), 250);
        FireScenes.Steps(sim, 40);
        Assert.False(sim.Fire.IsBurning(torch) || sim.Shines(torch) || sim.Fire.Fires.Any());
        Assert.False(sim.Fire.Ignite(torch));
        Assert.Equal(0, sim.Fire.IgniteWith(torch, new Int3(5, 1, 5)));
        Assert.Equal((burnt, 0L), (sim.Fire.BurntOf(target), sim.GasFire.UnitsBurnt));

        // It is still so after a load, and goes on in both.
        var again = Field();
        var file = FireScenes.Save(w);
        WorldSerializer.LoadInto(again.World, new MemoryStream(file));
        Assert.Equal(file, FireScenes.Save(again.World));
        foreach (var s in new[] { sim, again })
        {
            Assert.True(s.BringBack(s.AgentById(agent.Id)!, new(15, 1, 12)));
            var mine = s.World.Entities.Get(torch.Id)!;
            Assert.True(s.Fire.IsBurning(mine) && s.Shines(mine));
            FireScenes.Steps(s, 40);
            Assert.True(s.Fire.BurntOf(target) > burnt);
        }
        Assert.Equal(FireScenes.Save(w), FireScenes.Save(again.World));

        // Taken from somebody away it burns on; put out while away it stays out; in the bag of somebody away it goes out.
        sim.TakeOut(agent);
        Assert.True(w.Entities.GiveTo(other, torch) && sim.Fire.IsBurning(torch) && sim.Shines(torch));
        Assert.True(w.Entities.GiveTo(agent, torch) && !sim.Shines(torch) && sim.Fire.Extinguish(torch));
        sim.BringBack(agent);
        Assert.False(sim.Fire.IsBurning(torch));
        Assert.True(sim.Fire.Ignite(torch));
        var bag = w.Entities.Spawn("bag", new Int3(9, 1, 5))!;
        Assert.True(w.Entities.GiveTo(agent, bag));
        sim.TakeOut(agent);
        Assert.True(w.Entities.PutInto(bag, torch));
        FireScenes.Steps(sim, 1);
        Assert.Equal(0, sim.Fire.BurningCount);
        sim.BringBack(agent);
        Assert.False(sim.Fire.IsBurning(torch) || sim.Shines(torch));
    }

    [Fact]
    public void CarriedIntoGasItSetsThatOnFire()
    {
        var sim = Field();
        var w = sim.World;
        sim.Air.Gas.SetEmitter(new(12, 1, 2), w.Materials.Id("vapour"), 200);
        var agent = sim.Spawn("a", new(3, 1, 2));
        Hand(sim, agent, "torch");
        Int3? lit = null;
        sim.GasFire.Ignited += f => lit ??= f.Cell;
        sim.GasFire.Exploded += e => lit ??= e.Centre;
        sim.OrderMove(agent, new(16, 1, 2));
        for (int i = 0; i < 1500 && lit == null; i++) sim.Step();
        Assert.NotNull(lit);
        FireScenes.Steps(sim, 3);
        Assert.True(sim.GasFire.UnitsBurnt > 0);
    }

    [Fact]
    public void SavedInTheMiddleOfAWalkItGoesOnExactly()
    {
        var sim = Field();
        var agent = sim.Spawn("a", new(2, 1, 2));
        Hand(sim, agent, "torch");
        sim.Lights.Ambient = 0;
        sim.OrderMove(agent, new(20, 1, 9));
        var files = new List<(byte[] File, byte[] Light)>();
        for (int i = 0; i < 60; i++)
        {
            for (int k = 0; k < 7; k++) sim.Step();
            files.Add((FireScenes.Save(sim.World), Light(sim)));
        }
        Assert.NotEqual(new Int3(2, 1, 2), agent.Cell);
        var end = FireScenes.Save(sim.World);
        for (int i = 0; i < files.Count; i += 5)
        {
            var again = Field();
            _ = again.Lights;
            WorldSerializer.LoadInto(again.World, new MemoryStream(files[i].File));
            Assert.Equal(files[i].File, FireScenes.Save(again.World));
            Assert.Equal(files[i].Light, Light(again));
            while (again.Tick < sim.Tick) again.Step();
            Assert.Equal(end, FireScenes.Save(again.World));
        }

        static byte[] Light(Simulation s)
        {
            var levels = new List<byte>();
            for (int z = 0; z < 16; z++)
            for (int x = 0; x < 24; x++) levels.Add(s.Lights.LightAt(new(x, 1, z)));
            return levels.ToArray();
        }
    }
}
