using Sim;

namespace Sim.Tests;

/// <summary>
/// A step of the fire and one of the ice are each one change of the world: whoever hears of a
/// cell, a fire or breaking ice finds all of it done, with nothing in two places or in none.
/// </summary>
public class QuietFireIceTests
{
    /// <summary>Fires on one side; on the other ponds with floes, films, people and a burst pipe. Between them stands a wall.</summary>
    private static Simulation Winter(int ambient, Action<string, Int3>? told, bool early)
    {
        var w = FireIceYard.Empty();
        w.AmbientTemperature = ambient;
        ushort Id(string name) => w.Materials.Id(name);
        w.SetSolidBox(new(0, -2, 0), new(19, 0, 11), Id("stone"));
        w.SetSolidBox(new(9, 1, 0), new(9, 8, 11), Id("stone"));
        w.SetSolidBox(new(10, 1, 0), new(19, 1, 1), Id("stone")); // a rim, so that nothing runs off
        w.SetSolidBox(new(10, 1, 11), new(19, 1, 11), Id("stone"));
        w.SetSolidBox(new(19, 1, 0), new(19, 1, 11), Id("stone"));

        for (int x = 1; x < 8; x += 2) w.SetSolidBox(new(x, 1, 2), new(x, 2, 2), Id("wood"));
        for (int x = 1; x < 8; x++) w.SetFace(new(x, 1, 5), Axis.Z, Id("cloth"));
        for (int x = 1; x < 8; x += 2) w.SetFill(new(x, 1, 8), Id("coal"), 40);
        w.SetSolid(new(4, 0, 10), 0);
        w.SetFill(new(4, 0, 10), Id("oil"), 150);
        w.Entities.Spawn("chair", new(6, 1, 6));

        for (int x = 11; x < 18; x++)
        for (int z = 2; z < 9; z++)
        {
            w.SetSolid(new(x, 0, z), 0);
            w.SetSolid(new(x, -1, z), 0);
            w.SetFill(new(x, -1, z), Id("water"), 255);
            w.SetFill(new(x, 0, z), Id("water"), 190);
        }
        for (int x = 11; x < 18; x += 3) w.SetFill(new(x, 3, 5), Id("ice"), 120); // floes to be
        for (int x = 11; x < 18; x += 2) w.SetFill(new(x, 1, 10), Id("water"), 25); // films

        void Subscribe()
        {
            w.Changed += p => told?.Invoke("Changed", p);
            w.TemperatureChanged += p => told?.Invoke("TemperatureChanged", p);
            w.GasChanged += p => told?.Invoke("GasChanged", p);
        }
        if (early) Subscribe(); // before the engine's own listeners
        var sim = new Simulation(w) { WeatherArea = (0, 0, 19, 11, 14) };
        if (!early) Subscribe();
        sim.Materials.Bounds = (0, 0, 19, 11);
        sim.Fire.Ignited += f => told?.Invoke("Ignited", f.Cell);
        sim.Fire.BurntOut += f => told?.Invoke("BurntOut", f.Cell);
        sim.Fire.Extinguished += (f, _) => told?.Invoke("Extinguished", f.Cell);
        sim.Ice.Broke += (c, _) => told?.Invoke("Broke", c);
        sim.Ice.Cracking += (c, _) => told?.Invoke("Cracking", c);
        for (int x = 1; x < 8; x++) sim.Fire.Ignite(new Int3(x, 1, 5));
        for (int x = 1; x < 8; x += 2)
        {
            sim.Fire.Ignite(FireTarget.Fill(new(x, 1, 8)));
            sim.Fire.Ignite(FireTarget.Block(new(x, 1, 2)));
        }
        sim.Fire.Ignite(FireTarget.Fill(new(4, 0, 10)));
        sim.Fire.Ignite(new Int3(6, 1, 6));
        return sim;
    }

    /// <summary>Two people step onto the ice as soon as it holds snow, and is too thin for them.</summary>
    private static void GoOnTheIce(Simulation sim)
    {
        if (sim.Agents.Count > 0 || sim.Ice.LidIn(new(12, 0, 4)) < 20 || sim.Ice.LidIn(new(16, 0, 7)) < 20) return;
        sim.Spawn("a", new(12, 1, 4));
        sim.Spawn("b", new(16, 1, 7));
    }

    /// <summary>Everything in the cells, ice included, as text that shows a difference.</summary>
    private static string Cells(Simulation sim)
    {
        var w = sim.World;
        var text = new System.Text.StringBuilder();
        for (int y = -2; y < 14; y++)
        for (int z = 0; z < 12; z++)
        for (int x = 0; x < 20; x++)
        {
            var p = new Int3(x, y, z);
            var (mat, amt) = w.GetFill(p);
            if (amt != 0) text.Append($"{x} {y} {z} {w.Materials[mat].Name} {amt}\n");
            if (w.GetSolid(p) is var solid and not 0) text.Append($"{x} {y} {z} solid {solid}\n");
            if (w.GetFace(p, Axis.Z) is var face and not 0) text.Append($"{x} {y} {z} face {face}\n");
            if (sim.Ice.LidIn(p) is var lid and not 0) text.Append($"{x} {y} {z} lid {lid}\n");
            if (sim.Ice.SheetIn(p) is var sheet and not 0) text.Append($"{x} {y} {z} sheet {sheet}\n");
            int smoke = w.GetGasFine(p, w.Materials.Id("smoke")), steam = w.GetGasFine(p, w.Materials.Id("steam"));
            if ((smoke | steam) != 0) text.Append($"{x} {y} {z} gas {smoke} {steam}\n");
            text.Append(w.GetTemperatureUnits(p)).Append(' ');
        }
        return text.ToString();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryEventOfAStepFindsTheSameFinishedWorldAndNamesACellOnce(bool early)
    {
        string? first = null, last = null;
        bool running = false;
        var kinds = new SortedDictionary<string, int>();
        var named = new HashSet<(string, Int3)>();
        int looked = 0;
        long water = 0;
        Simulation sim = null!;
        sim = Winter(-12, (what, cell) =>
        {
            if (!running) return;
            Assert.True(sim.World.IsWhole, $"{what} in the middle of a change");
            Assert.Equal(water, IceTests.AllWater(sim));
            kinds[what] = kinds.GetValueOrDefault(what) + 1;
            if (what.EndsWith("Changed", StringComparison.Ordinal)) Assert.True(named.Add((what, cell)), $"{what} named {cell} twice");
            if (first != null && looked++ % 11 != 0) return;
            string now = Cells(sim);
            if (first == null) first = now;
            else Assert.Equal(first, now);
        }, early);
        // The step of the fire and that of the ice, each looked at from its beginning to its end.
        foreach (int order in new[] { Simulation.FireOrder, Simulation.IceOrder })
        {
            sim.AddSystem($"before {order}", StepPhase.AfterWorld, order - 1, _ =>
            {
                first = null;
                named.Clear();
                last = Cells(sim);
                running = true;
            });
            sim.AddSystem($"after {order}", StepPhase.AfterWorld, order + 1, _ =>
            {
                running = false;
                string after = Cells(sim);
                if (first != null) Assert.Equal(first, after);
                foreach (string line in Fill(after).Except(Fill(last!)))
                {
                    var part = line.Split(' ');
                    Assert.Contains(("Changed", new Int3(int.Parse(part[^5]), int.Parse(part[^4]), int.Parse(part[^3]))), named);
                }
            });
        }
        water = IceTests.AllWater(sim);
        for (int i = 0; i < 260; i++)
        {
            if (i == 200) sim.World.AmbientTemperature = 12;
            GoOnTheIce(sim);
            FireScenes.Steps(sim, 1);
            Assert.Equal(water, IceTests.AllWater(sim));
        }
        foreach (string kind in new[] { "Changed", "TemperatureChanged", "GasChanged", "Ignited", "BurntOut", "Cracking", "Broke" })
            Assert.True(kinds.GetValueOrDefault(kind) > 0, $"no {kind} in {string.Join(", ", kinds)}");
        Assert.True(sim.Ice.UnitsFrozen > 500 && sim.Ice.UnitsThawed > 0);

        // A line starts after the temperatures of the cells before it. What is a lid or a sheet now need not have been told.
        static IEnumerable<string> Fill(string cells) => cells.Split('\n')
            .Where(l => l.Split(' ') is { Length: >= 5 } p && p[^2] is "water" or "ice" or "oil" or "coal" or "ash")
            .Select(l => string.Join(' ', l.Split(' ')[^5..]));
    }

    [Fact]
    public void AFileSavedInAnyEventHoldsEveryUnitOnce()
    {
        long water = 0;
        bool running = false;
        int events = 0, files = 0;
        Simulation sim = null!;
        sim = Winter(-12, (_, _) =>
        {
            if (!running || events++ % 61 != 0) return;
            files++;
            var copy = FireIceYard.Loaded(FireIceYard.Saved(sim));
            Assert.Equal(water, IceTests.AllWater(copy));
            Assert.Equal(sim.Fire.UnitsBurnt, copy.Fire.UnitsBurnt);
            foreach (string fuel in new[] { "oil", "coal" }) Assert.Equal(FireIceYard.Of(sim, fuel), FireIceYard.Of(copy, fuel));
            Assert.Equal(copy.Fire.AshMade - copy.Fire.AshLost, FireIceYard.Of(copy, "ash"));
        }, early: false);
        water = IceTests.AllWater(sim);
        running = true;
        for (int i = 0; i < 200; i++)
        {
            GoOnTheIce(sim);
            FireScenes.Steps(sim, 1);
        }
        Assert.True(files > 30, $"{files} files");
    }

    [Fact]
    public void AFileSavedWhileOilSpreadsHoldsItOnce()
    {
        var sim = FireIceYard.Ground(10);
        var w = sim.World;
        w.SetFill(new(6, 1, 6), w.Materials.Id("oil"), 40);
        int files = 0;
        w.Changed += _ =>
        {
            files++;
            Assert.Equal(40, FireIceYard.Of(FireIceYard.Loaded(FireIceYard.Saved(sim)), "oil"));
        };
        FireScenes.Steps(sim, 20);
        Assert.True(files > 3);
        Assert.Equal(40, FireIceYard.Of(sim, "oil"));
    }

    /// <summary>The functions of a game that networks take from and give to are called in the middle of the step of the world.</summary>
    [Fact]
    public void WhatIsLitPutOutAndBrokenInTheMiddleOfAStepIsToldAfterwards()
    {
        var told = new List<string>();
        Simulation sim = null!;
        sim = Winter(-12, (what, _) =>
        {
            Assert.True(sim == null || sim.World.IsWhole);
            if (what is "Ignited" or "Extinguished" or "Broke") told.Add(what);
        }, early: false);
        FireScenes.Steps(sim, 60);
        var net = sim.Networks;
        net.Catalog.AddMedium(new NetworkMediumDef("rumour"));
        int calls = 0, broken = 0;
        var post = FireTarget.Block(new(7, 1, 2));
        ((WorldNetworkEnvironment)net.Environment).TakeOther = (_, _, _) =>
        {
            Assert.False(sim.World.IsWhole);
            if (calls++ > 0) return 0;
            told.Clear();
            Assert.True(sim.Fire.Extinguish(post));
            sim.World.SetSolid(new(8, 1, 10), sim.World.Materials.Id("wood"));
            Assert.True(sim.Fire.Ignite(FireTarget.Block(new(8, 1, 10))));
            broken = sim.Ice.Break(new(14, 0, 3));
            Assert.True(broken > 0);
            Assert.Empty(told);
            return 0;
        };
        net.AddNode(new NetworkNodeDef("listener", 1, NetworkPortDef.Intake("rumour", 1)), new(2, 5, 2));
        FireScenes.Steps(sim, 1);
        Assert.True(calls > 0);
        Assert.Equal("Extinguished", told[0]);
        Assert.Equal("Ignited", told[1]);
        Assert.Contains("Broke", told);
    }

    /// <summary>Thin ice under two people; the first crack saves.</summary>
    [Fact]
    public void ACrackStillToBeToldIsInTheSaveAndNobodyTakenOutCracksIce()
    {
        var sim = FireIceYard.Ground(-12);
        var w = sim.World;
        foreach (int x in new[] { 4, 8, 12 })
        {
            w.SetSolid(new(x, 0, 6), 0);
            w.SetFill(new(x, 0, 6), w.Materials.Id("water"), 255);
        }
        while (sim.Ice.LidIn(new(4, 0, 6)) < 20 || sim.Ice.LidIn(new(8, 0, 6)) < 20 || sim.Ice.LidIn(new(12, 0, 6)) < 20) FireScenes.Steps(sim, 1);
        var cracks = new List<int>();
        byte[]? file = null;
        sim.Ice.Cracking += (c, _) =>
        {
            cracks.Add(c.X);
            file ??= FireIceYard.Saved(sim);
        };
        sim.Spawn("a", new(4, 1, 6));
        sim.Spawn("b", new(8, 1, 6));
        Assert.True(sim.TakeOut(sim.Spawn("c", new(12, 1, 6))));
        FireScenes.Steps(sim, 2);
        Assert.Equal(new[] { 4, 8 }, cracks);

        var loaded = new Simulation(FireIceYard.Empty());
        var after = new List<(int, string)>();
        loaded.Ice.Cracking += (c, agent) => after.Add((c.X, agent.Name));
        FireIceYard.Load(loaded, file!);
        FireScenes.Steps(loaded, 2);
        Assert.Equal(new[] { (8, "b") }, after);
    }
}
