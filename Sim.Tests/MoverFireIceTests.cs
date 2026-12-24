using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Movers and falling together with fire and ice.</summary>
public class MoverFireIceTests
{
    private static World Empty() => new(MaterialTables.Freezing(MaterialTables.CreateFlammable()), Floor(1).EntityDefs);

    /// <summary>A pond two cells deep in a stone field, frozen for so many units, with falling switched on.</summary>
    private static Simulation Frozen(int lid)
    {
        var w = Empty();
        ushort stone = w.Materials.Id("stone"), water = w.Materials.Id("water");
        w.AmbientTemperature = -5;
        w.SetSolidBox(new(0, -3, 0), new(15, 0, 15), stone);
        for (int z = 4; z <= 9; z++)
        for (int x = 4; x <= 9; x++)
        for (int y = 0; y > -2; y--)
        {
            w.SetSolid(new(x, y, z), 0);
            w.SetFill(new(x, y, z), water, y == 0 ? (byte)220 : (byte)255);
        }
        var sim = new Simulation(w) { Falls = { Enabled = true } };
        sim.Materials.Bounds = (0, 0, 15, 15);
        Until(sim, () => sim.Ice.LidIn(new(6, 0, 6)) >= lid && sim.Ice.LidIn(new(8, 0, 8)) >= lid, 60000);
        return sim;
    }

    [Fact]
    public void IceHoldsWhoStandsOnItUntilItBreaks()
    {
        var sim = Frozen(80);
        var a = sim.Spawn("a", new(6, 1, 6));
        var crate = sim.World.Entities.Spawn("crate", new Int3(8, 1, 8))!;
        Run(sim, 300);
        Assert.Equal((new Int3(6, 1, 6), new Int3(8, 1, 8)), (a.Cell, crate.Cell));
        Assert.False(sim.Falls.IsFalling(a));

        Assert.True(sim.Ice.Break(new(6, 0, 6)) > 0);
        Assert.True(sim.Ice.Break(new(8, 0, 8)) > 0);
        var again = Load(Save(sim), Empty);
        foreach (var s in new[] { sim, again })
        {
            Run(s, 200);
            Assert.Equal(new Int3(6, -1, 6), s.Agents[0].Cell);
            Assert.Equal(new Int3(8, -1, 8), Assert.Single(s.World.Entities.All).Cell);
        }
        Assert.Equal(Save(sim), Save(again));
    }

    [Fact]
    public void ThinIceCracksFirstAndOnlyThenLetsGo()
    {
        var sim = Frozen(35);
        var told = new List<string>();
        sim.Ice.Cracking += (_, _) => told.Add("cracks");
        sim.Ice.Broke += (_, _) => told.Add("breaks");
        sim.Falls.Started += _ => told.Add("falls");
        sim.Spawn("a", new(6, 1, 6));
        Until(sim, () => told.Contains("falls"));
        Assert.Equal(new[] { "cracks", "breaks", "falls" }, told);
    }

    /// <summary>No cell changes when only the lid gets thinner.</summary>
    [Fact]
    public void IceThatThawsUnderACrateDropsIt()
    {
        var sim = Frozen(20);
        var crate = sim.World.Entities.Spawn("crate", new Int3(8, 1, 8))!;
        Run(sim, 60);
        Assert.Equal(new Int3(8, 1, 8), crate.Cell);
        sim.World.AmbientTemperature = 10;
        Until(sim, () => sim.Ice.LidIn(new(8, 0, 8)) == 0, 60000);
        Run(sim, 200);
        Assert.Equal(new Int3(8, -1, 8), crate.Cell);
    }

    /// <summary>A fire on a body goes out when it leaves the stop; at a long stop the part burns away and stays gone.</summary>
    [Fact]
    public void ABurningPlatformGoesOnAndSavesGoOnTheSame()
    {
        var w = Empty();
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var m = sim.Movers.Add(new MoverSpec("m", MoverBody.Platform(3, 3, w.Materials.Id("wood")), new MoverPoint[] { new(new(5, 1, 5), "a", 200), new(new(5, 9, 5), "b", 4000) })
            { Schedule = MoverSchedule.BackAndForth })!;
        sim.Spawn("a", new(6, 1, 6));
        int burnt = 0, lit = 0;
        sim.Fire.BurntOut += _ => { Assert.True(m.InGrid); burnt++; };
        sim.Fire.Ignited += _ => lit++;
        for (int round = 0; round < 60; round++)
        {
            if (m.InGrid) sim.Fire.Ignite(FireTarget.Face(m.Origin, Axis.Y));
            var again = Load(Save(sim), Empty);
            Run(sim, 151);
            Run(again, 151);
            Assert.Equal(Save(sim), Save(again));
        }
        Assert.True(burnt > 0 && lit > burnt, $"{lit} lit, {burnt} burnt");
        Assert.Contains(Enumerable.Range(0, m.Body.Faces.Count), m.FaceBroken);
    }
}
