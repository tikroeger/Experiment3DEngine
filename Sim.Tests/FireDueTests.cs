using Sim;

namespace Sim.Tests;

/// <summary>A walled stone floor with things that burn and freeze on it, for tests of both.</summary>
internal static class FireIceYard
{
    internal sealed class Boom : Exception;

    /// <summary>One or several of them: the world tells of all its cells even if handlers fail, and then says so.</summary>
    public static bool IsBoom(Exception e) => e is Boom || e is AggregateException all && all.InnerExceptions.All(IsBoom);

    public static World Empty() => new(IceTests.Table(), FireScenes.Defs());

    /// <summary>Stone up to y = 0 with a rim one high around it, under the open sky.</summary>
    public static Simulation Ground(int ambient, int size = 16)
    {
        var w = Empty();
        w.AmbientTemperature = ambient;
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, -3, 0), new(size - 1, 0, size - 1), stone);
        for (int i = 0; i < size; i++)
            foreach (var c in new Int3[] { new(i, 1, 0), new(i, 1, size - 1), new(0, 1, i), new(size - 1, 1, i) })
                w.SetSolid(c, stone);
        var sim = new Simulation(w) { WeatherArea = (0, 0, size - 1, size - 1, 14) };
        sim.Materials.Bounds = (0, 0, size - 1, size - 1);
        return sim;
    }

    public static long Of(Simulation sim, string material) => ThawTests.Total(sim.World, sim.World.Materials.Id(material));
    public static byte[] Saved(Simulation sim) => LoadFixTests.Saved(sim.World);
    public static void Load(Simulation sim, byte[] file) => LoadFixTests.Load(sim.World, file);

    public static Simulation Loaded(byte[] file)
    {
        var sim = new Simulation(Empty());
        Load(sim, file);
        return sim;
    }
}

/// <summary>
/// What a fire still owes when an event handler saves or throws in the middle: the fall of
/// what stood on a burnt post, ash, smoke, the event itself. Nothing is lost, nothing comes twice.
/// </summary>
public class FireDueTests
{
    private static readonly Int3 Foot = new(6, 1, 6);

    /// <summary>A burning post with two bricks on it.</summary>
    private static Simulation Post()
    {
        var sim = FireIceYard.Ground(10);
        var w = sim.World;
        sim.Structure.Enabled = true;
        w.SetSolid(Foot, w.Materials.Id("wood"));
        w.SetSolid(new(6, 2, 6), w.Materials.Id("brick"));
        w.SetSolid(new(6, 3, 6), w.Materials.Id("brick"));
        FireScenes.Steps(sim, 5);
        Assert.True(sim.Fire.Ignite(FireTarget.Block(Foot)));
        return sim;
    }

    private static int Floating(Simulation sim) =>
        Enumerable.Range(2, 3).Count(y => sim.World.GetSolid(new(6, y, 6)) == sim.World.Materials.Id("brick"));

    /// <summary>Runs step by step, past the exceptions of a handler, until it has done its work.</summary>
    private static void RunUntil(Simulation sim, Func<bool> done)
    {
        for (int i = 0; i < 12000 && !done(); i++)
            try { sim.Step(); }
            catch (Exception e) when (FireIceYard.IsBoom(e)) { }
        Assert.True(done());
    }

    [Fact]
    public void WhatABurntPostCarriedFallsAfterASaveInChanged()
    {
        var sim = Post();
        byte[]? file = null;
        int outs = 0, loadedOuts = 0;
        sim.Fire.BurntOut += _ => outs++;
        sim.World.Changed += p =>
        {
            if (file == null && p == Foot && sim.World.GetSolid(p) == 0) file = FireIceYard.Saved(sim);
        };
        RunUntil(sim, () => file != null);
        FireScenes.Steps(sim, 300);

        var loaded = new Simulation(FireIceYard.Empty());
        loaded.Fire.BurntOut += _ => loadedOuts++;
        FireIceYard.Load(loaded, file!);
        FireScenes.Steps(loaded, 300);

        Assert.Equal((0, 0), (Floating(sim), Floating(loaded)));
        Assert.Equal((1, 1), (outs, loadedOuts));
        Assert.Equal(FireIceYard.Of(sim, "ash"), FireIceYard.Of(loaded, "ash"));
        Assert.Equal(sim.Fire.AshMade, loaded.Fire.AshMade);
    }

    [Fact]
    public void WhatABurntPostCarriedFallsAfterAThrowInChanged()
    {
        var sim = Post();
        bool done = false;
        int outs = 0;
        sim.Fire.BurntOut += _ => outs++;
        sim.World.Changed += p =>
        {
            if (done || p != Foot || sim.World.GetSolid(p) != 0) return;
            done = true;
            throw new FireIceYard.Boom();
        };
        RunUntil(sim, () => done);
        FireScenes.Steps(sim, 300);

        Assert.Equal(0, Floating(sim));
        Assert.Equal(1, outs);
        Assert.True(sim.Fire.AshMade > 0);
        Assert.Equal(sim.Fire.AshMade - sim.Fire.AshLost, FireIceYard.Of(sim, "ash"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AshIsNotLostWhileTheBurntThingIsTakenAway(bool throws)
    {
        var sim = FireIceYard.Ground(10);
        var chair = sim.World.Entities.Spawn("chair", new(5, 1, 5))!;
        byte[]? file = null;
        int outs = 0, loadedOuts = 0;
        sim.World.Entities.Removed += _ =>
        {
            file = FireIceYard.Saved(sim);
            if (throws) throw new FireIceYard.Boom();
        };
        sim.Fire.BurntOut += _ => outs++;
        sim.Fire.Ignite(chair);
        RunUntil(sim, () => file != null);
        FireScenes.Steps(sim, 60);

        var loaded = new Simulation(FireIceYard.Empty());
        loaded.Fire.BurntOut += _ => loadedOuts++;
        FireIceYard.Load(loaded, file!);
        FireScenes.Steps(loaded, 60);

        Assert.True(FireIceYard.Of(sim, "ash") > 0);
        Assert.Equal(FireIceYard.Of(sim, "ash"), FireIceYard.Of(loaded, "ash"));
        Assert.Equal((1, 1), (outs, loadedOuts));
        Assert.Empty(loaded.World.Entities.All);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AshOfHalfBurntCoalIsNotLostWhileItIsCooled(bool throws)
    {
        var sim = FireIceYard.Ground(10);
        var w = sim.World;
        var coal = FireTarget.Fill(Foot);
        w.SetFill(Foot, w.Materials.Id("coal"), 250);
        Assert.True(sim.Fire.Ignite(coal));
        FireScenes.Steps(sim, 1200);
        byte[]? file = null;
        int outs = 0, loadedOuts = 0;
        sim.Fire.Extinguished += (_, _) => outs++;
        w.TemperatureChanged += _ =>
        {
            if (file != null) return;
            file = FireIceYard.Saved(sim);
            if (throws) throw new FireIceYard.Boom();
        };
        try { sim.Fire.Extinguish(coal); }
        catch (FireIceYard.Boom) { }
        Assert.NotNull(file);
        FireScenes.Steps(sim, 5);

        var loaded = new Simulation(FireIceYard.Empty());
        loaded.Fire.Extinguished += (_, _) => loadedOuts++;
        FireIceYard.Load(loaded, file);
        FireScenes.Steps(loaded, 5);

        Assert.True(sim.Fire.AshMade > 0);
        Assert.Equal((sim.Fire.AshMade, sim.Fire.AshLost), (loaded.Fire.AshMade, loaded.Fire.AshLost));
        Assert.Equal(FireIceYard.Of(sim, "ash"), FireIceYard.Of(loaded, "ash"));
        Assert.Equal((1, 1), (outs, loadedOuts));
    }

    /// <summary>Oil in a pit under a roof, burning, and a piece of cloth that it lights.</summary>
    private static Simulation OilAndCloth()
    {
        var sim = FireIceYard.Ground(10);
        var w = sim.World;
        w.SetSolidBox(new(4, 6, 4), new(8, 6, 8), w.Materials.Id("stone"));
        var pit = Foot + Int3.Down;
        w.SetSolid(pit, 0);
        w.SetFill(pit, w.Materials.Id("oil"), 120);
        w.SetFace(new(7, 1, 6), Axis.X, w.Materials.Id("cloth"));
        Assert.True(sim.Fire.Ignite(FireTarget.Fill(pit)));
        return sim;
    }

    private static void OnEveryEvent(Simulation sim, Action act)
    {
        sim.World.Changed += _ => act();
        sim.World.TemperatureChanged += _ => act();
        sim.World.GasChanged += _ => act();
    }

    /// <summary>Saves in many events of a fire and lets the files play on: always the same end.</summary>
    [Fact]
    public void EverySaveInsideTheEventsOfAFireComesToTheSameEnd()
    {
        var sim = OilAndCloth();
        var files = new List<byte[]>();
        int events = 0;
        bool on = true;
        OnEveryEvent(sim, () => { if (on && events++ % 97 == 0) files.Add(FireIceYard.Saved(sim)); });
        BurnOut(sim);
        on = false;

        Assert.True(sim.Fire.UnitsBurnt > 120); // the cloth too
        Assert.InRange(files.Count, 5, 100000);
        for (int i = 0; i < files.Count; i += Math.Max(1, files.Count / 12))
        {
            var loaded = FireIceYard.Loaded(files[i]);
            BurnOut(loaded);
            Assert.Equal(loaded.Fire.AshMade - loaded.Fire.AshLost, FireIceYard.Of(loaded, "ash"));
            Assert.Equal((sim.Fire.UnitsBurnt, sim.Fire.GasMade, sim.Fire.AshMade), (loaded.Fire.UnitsBurnt, loaded.Fire.GasMade, loaded.Fire.AshMade));
        }
    }

    [Theory]
    [InlineData(5)]
    [InlineData(23)]
    [InlineData(97)]
    public void AHandlerThatKeepsThrowingLosesNothing(int every)
    {
        var calm = OilAndCloth();
        BurnOut(calm);

        var sim = OilAndCloth();
        int events = 0, outs = 0;
        sim.Fire.BurntOut += _ => outs++;
        OnEveryEvent(sim, () => { if (++events % every == 0) throw new FireIceYard.Boom(); });
        for (int i = 0; i < 60000 && sim.Fire.AwakeCount > 0; i++)
            try { sim.Step(); }
            catch (Exception e) when (FireIceYard.IsBoom(e)) { }
        Assert.Equal(0, sim.Fire.AwakeCount);
        Assert.Equal(2, outs);
        Assert.Equal((calm.Fire.UnitsBurnt, calm.Fire.GasMade, calm.Fire.AshMade), (sim.Fire.UnitsBurnt, sim.Fire.GasMade, sim.Fire.AshMade));
        Assert.Equal(sim.Fire.AshMade - sim.Fire.AshLost, FireIceYard.Of(sim, "ash"));
    }

    private static void BurnOut(Simulation sim)
    {
        for (int i = 0; i < 5000 && sim.Fire.BurningCount > 0; i++) FireScenes.Steps(sim, 1);
        FireScenes.Steps(sim, 5);
        Assert.Equal(0, sim.Fire.BurningCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PickingUpAThingKeepsWhatHasBurnt(bool putOutFirst)
    {
        var sim = FireIceYard.Ground(10);
        var store = sim.World.Entities;
        var chair = store.Spawn("chair", new(6, 1, 6))!;
        var target = FireTarget.Of(chair);
        sim.Fire.Ignite(chair);
        FireScenes.Steps(sim, 60);
        int burnt = sim.Fire.BurntOf(target);
        Assert.True(burnt > 0);
        if (putOutFirst) sim.Fire.Extinguish(chair);
        store.Unplace(chair);
        FireScenes.Steps(sim, 3);
        Assert.False(sim.Fire.IsBurning(target));
        sim = FireIceYard.Loaded(FireIceYard.Saved(sim));
        store = sim.World.Entities;
        store.PlaceInCells(store.Get(chair.Id)!, new(9, 1, 9));
        Assert.Equal(burnt, sim.Fire.BurntOf(target));
    }

    [Fact]
    public void ASaveWhileAshIsPutDownSavesTheSameAgain()
    {
        var sim = FireIceYard.Ground(10, 10);
        var w = sim.World;
        ushort ash = w.Materials.Id("ash");
        w.SetSolid(Foot, w.Materials.Id("wood"));
        Assert.True(sim.Fire.Ignite(FireTarget.Block(Foot)));
        byte[]? file = null;
        w.Changed += p =>
        {
            if (file == null && w.GetFill(p).Mat == ash) file = FireIceYard.Saved(sim);
        };
        RunUntil(sim, () => file != null);
        Assert.Equal(file, FireIceYard.Saved(FireIceYard.Loaded(file!)));
    }

    [Fact]
    public void SandPutsAFireOutOnceTheWallBetweenThemIsGone()
    {
        var sim = FireIceYard.Ground(10);
        var w = sim.World;
        var post = FireTarget.Block(Foot);
        w.SetFill(new(5, 1, 6), w.Materials.Id("sand"), 100);
        w.SetFace(Foot, Axis.X, w.Materials.Id("brick"));
        w.SetSolid(Foot, w.Materials.Id("wood"));
        Assert.True(sim.Fire.Ignite(post));
        FireScenes.Steps(sim, 30);
        Assert.True(sim.Fire.IsBurning(post));

        w.SetFace(Foot, Axis.X, 0);
        FireScenes.Steps(sim, 10);
        bool burning = sim.Fire.IsBurning(post);
        sim.Fire.Extinguish(post);
        FireScenes.Steps(sim, 120);

        Assert.Equal(sim.Fire.Ignite(post), burning); // whether it burns does not depend on the order
        Assert.False(burning);
    }

    [Fact]
    public void FiresDoNotEndUpInTheSavedLights()
    {
        var sim = FireIceYard.Ground(10);
        int own = sim.Lights.AddLight(new(2, 3, 2), 4, 90);
        sim.World.SetSolid(Foot, sim.World.Materials.Id("wood"));
        Assert.True(sim.Fire.Ignite(FireTarget.Block(Foot)));
        Assert.True(sim.Lights.Count > 1);

        var loaded = new Simulation(FireIceYard.Empty());
        _ = loaded.Lights;
        FireIceYard.Load(loaded, FireIceYard.Saved(sim));
        Assert.Equal(sim.Lights.Count, loaded.Lights.Count);
        loaded.Fire.ExtinguishAll();
        Assert.Equal(1, loaded.Lights.Count);
        Assert.True(loaded.Lights.RemoveLight(own));
    }

    // ---- fire and gas in closed rooms ----

    /// <summary>A sealed stone room, 6 × 3 × 6 cells inside.</summary>
    private static Simulation Sealed()
    {
        var w = FireIceYard.Empty();
        w.AmbientTemperature = 10;
        w.SetSolidBox(new(0, 0, 0), new(7, 4, 7), w.Materials.Id("stone"));
        w.SetSolidBox(new(1, 1, 1), new(6, 3, 6), 0);
        return new Simulation(w);
    }

    private static long Gas(World w)
    {
        long sum = 0;
        for (ushort id = 1; id < w.Materials.Count; id++)
            if (w.Materials[id].Kind == MaterialKind.Gas)
                for (int y = 1; y <= 3; y++)
                for (int z = 1; z <= 6; z++)
                for (int x = 1; x <= 6; x++)
                    sum += w.GetGasFine(new(x, y, z), id);
        return sum;
    }

    [Fact]
    public void AFireInASealedRoomSmothersAndAllItsSmokeIsStillThere()
    {
        var sim = Sealed();
        var w = sim.World;
        for (int x = 1; x <= 6; x++) w.SetSolid(new(x, 1, 6), w.Materials.Id("wood"));
        var ends = new List<FireEnd>();
        sim.Fire.Extinguished += (_, why) => ends.Add(why);
        Assert.True(sim.Fire.Ignite(FireTarget.Block(new(3, 1, 6))));
        for (int i = 0; i < 20000 && sim.Fire.BurningCount > 0; i++)
        {
            FireScenes.Steps(sim, 1);
            if (i % 50 == 0) Assert.Equal((sim.Fire.GasMade - sim.Fire.GasLost) * World.GasScale, Gas(w));
        }
        Assert.Equal(0, sim.Fire.BurningCount);
        Assert.Contains(FireEnd.NoAir, ends);
        Assert.Equal((sim.Fire.GasMade - sim.Fire.GasLost) * World.GasScale, Gas(w));
        FireScenes.Settle(sim, 40000);
        Assert.Equal(0, sim.Fire.BurningCount); // smouldering heat does not light it again in the smoke
    }

    [Fact]
    public void AFireUnderAPotFillsASealedRoomWithItsSteam()
    {
        var sim = Sealed();
        var w = sim.World;
        ushort water = w.Materials.Id("water");
        w.SetSolid(new(3, 1, 3), w.Materials.Id("wood"));
        w.SetFill(new(4, 1, 3), w.Materials.Id("oil"), 60);
        foreach (var c in new Int3[] { new(5, 1, 3), new(6, 1, 3) }) w.SetFill(c, water, 20);
        w.SetFace(new(5, 1, 3), Axis.X, w.Materials.Id("brick"));
        Assert.True(sim.Fire.Ignite(FireTarget.Fill(new(4, 1, 3))));
        byte[]? middle = null;
        for (int i = 0; i < 400; i++)
        {
            FireScenes.Steps(sim, 1);
            if (i == 40) middle = FireIceYard.Saved(sim);
        }
        var loaded = FireIceYard.Loaded(middle!);
        FireScenes.Steps(loaded, 359);
        Assert.Equal(FireIceYard.Saved(sim), FireIceYard.Saved(loaded));
        FireScenes.Settle(sim, 40000);
    }
}
