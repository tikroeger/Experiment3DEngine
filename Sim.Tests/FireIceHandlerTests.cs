using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>What handlers of fire and ice may do: save, load, throw, set each other off, ask for extremes.</summary>
public class FireIceHandlerTests(ITestOutputHelper output)
{
    private static MaterialTable Table() => IceTests.Table();
    private static byte[] Save(Simulation sim) => FireScenes.Save(sim.World);
    private static void Load(Simulation sim, byte[] file) => WorldSerializer.LoadInto(sim.World, new MemoryStream(file));

    /// <summary>A field in the frost with a row of wooden posts and coal, a pond with a lid, and somebody on it.</summary>
    private static Simulation Yard(int ambient = -5)
    {
        var sim = FireScenes.Field(16, Table());
        var w = sim.World;
        w.AmbientTemperature = ambient;
        w.SetSolidBox(new(0, -1, 0), new(15, -1, 15), w.Materials.Id("stone"));
        for (int x = 2; x <= 12; x += 2) w.SetSolid(new(x, 1, 2), w.Materials.Id("wood"));
        for (int x = 2; x <= 12; x += 2) w.SetFill(new(x, 1, 5), w.Materials.Id("coal"), 30);
        for (int z = 9; z <= 12; z++)
        for (int x = 4; x <= 9; x++)
        {
            w.SetSolid(new(x, 0, z), 0);
            w.SetFill(new(x, 0, z), w.Materials.Id("water"), 200);
        }
        return sim;
    }

    private static List<FireTarget> LightPosts(Simulation sim)
    {
        var posts = new List<FireTarget>();
        for (int x = 2; x <= 12; x += 2) posts.Add(FireTarget.Block(new(x, 1, 2)));
        foreach (var t in posts) Assert.True(sim.Fire.Ignite(t));
        return posts;
    }

    public static TheoryData<string> Events => new() { "ignited", "burnt out", "extinguished", "cracking", "broke", "changed", "temperature", "gas" };

    /// <summary>A handler loads a file in the middle of the step of fire or ice; when that system is done, the state is the file.</summary>
    [Theory]
    [MemberData(nameof(Events))]
    public void AfterALoadInAHandlerTheStateIsTheFile(string which)
    {
        byte[] file;
        {
            var other = Yard(-9);
            FireScenes.Steps(other, 130);
            LightPosts(other);
            FireScenes.Steps(other, 30);
            file = Save(other);
        }
        int loads = 0;
        // At the n-th occasion, for several n: at the start, in the middle and at the end of what a step does.
        foreach (int nth in which is "cracking" or "broke" ? new[] { 1 } : new[] { 1, 2, 5 })
        {
            var sim = Yard(-9);
            FireScenes.Steps(sim, 135);
            LightPosts(sim);
            for (int x = 2; x <= 12; x += 2) sim.Fire.Ignite(FireTarget.Fill(new(x, 1, 5)));
            for (int x = 2; x <= 12; x += 2) // burns out first
            {
                sim.World.SetFace(new(x, 1, 7), Axis.Z, sim.World.Materials.Id("cloth"));
                sim.Fire.Ignite(FireTarget.Face(new(x, 1, 7), Axis.Z));
            }
            sim.Spawn("a", new(6, 1, 10));
            bool inside = false, loaded = false;
            int seen = 0;
            void Handle()
            {
                if (!inside || loaded || ++seen < nth) return;
                loaded = true;
                Load(sim, file);
                Assert.True(file.AsSpan().SequenceEqual(Save(sim)));
            }
            switch (which)
            {
                case "ignited": sim.Fire.Ignited += _ => Handle(); break;
                case "burnt out": sim.Fire.BurntOut += _ => Handle(); break;
                case "extinguished": sim.Fire.Extinguished += (_, _) => Handle(); break;
                case "cracking": sim.Ice.Cracking += (_, _) => Handle(); break;
                case "broke": sim.Ice.Broke += (_, _) => Handle(); break;
                case "changed": sim.World.Changed += _ => Handle(); break;
                case "temperature": sim.World.TemperatureChanged += _ => Handle(); break;
                case "gas": sim.World.GasChanged += _ => Handle(); break;
            }
            foreach (int order in new[] { Simulation.FireOrder, Simulation.IceOrder })
            {
                sim.AddSystem($"before {order}", StepPhase.AfterWorld, order - 1, _ => inside = true);
                sim.AddSystem($"after {order}", StepPhase.AfterWorld, order + 1, _ =>
                {
                    inside = false;
                    if (!loaded) return;
                    Assert.True(file.AsSpan().SequenceEqual(Save(sim)), $"{which} {nth}: something went on after the load");
                    throw new DoneException();
                });
            }
            try
            {
                for (int i = 0; i < 400; i++)
                {
                    if (i == 30) // rain on the posts
                        for (int x = 2; x <= 6; x += 2) sim.World.SetFill(new(x, 2, 2), sim.World.Materials.Id("water"), 100);
                    if (i == 60) sim.Fire.Ignite(new Int3(12, 2, 2));
                    if (i == 100) sim.World.AmbientTemperature = 8;
                    for (int k = 0; k < Simulation.MaterialInterval; k++)
                    {
                        sim.Step();
                        // A file loaded in a handler ends the step: no later system runs in it, so it is checked here.
                        if (!loaded) continue;
                        Assert.True(file.AsSpan().SequenceEqual(Save(sim)), $"{which} {nth}: something went on after the load");
                        throw new DoneException();
                    }
                }
            }
            catch (DoneException) { loads++; }
        }
        output.WriteLine($"{which}: {loads} loads");
        Assert.True(loads > 0);
    }

    private sealed class DoneException : Exception;

    [Fact]
    public void AfterALoadInAHandlerOfACallTheStateIsTheFileToo()
    {
        var other = Yard(-9);
        FireScenes.Steps(other, 100);
        LightPosts(other);
        FireScenes.Steps(other, 30);
        byte[] file = Save(other);

        void Check(Action<Simulation, Action> hook, Action<Simulation> call)
        {
            var sim = Yard(-9);
            FireScenes.Steps(sim, 100);
            LightPosts(sim);
            FireScenes.Steps(sim, 20);
            bool loaded = false;
            hook(sim, () =>
            {
                if (loaded) return;
                loaded = true;
                Load(sim, file);
            });
            call(sim);
            Assert.True(loaded);
            Assert.True(file.AsSpan().SequenceEqual(Save(sim)));
        }
        Check((s, h) => s.Fire.Ignited += _ => h(), s => s.Fire.Ignite(new Int3(2, 1, 5)));
        Check((s, h) => s.Fire.Extinguished += (_, _) => h(), s => s.Fire.ExtinguishAll());
        Check((s, h) => s.Fire.Extinguished += (_, _) => h(), s => s.Fire.Extinguish(new Int3(3, 1, 2)));
        Check((s, h) => s.World.TemperatureChanged += _ => h(), s => s.Fire.Extinguish(new Int3(3, 1, 2)));
        Check((s, h) => s.Ice.Broke += (_, _) => h(), s => s.Ice.Break(new(6, 0, 10)));
    }

    [Fact]
    public void ASaveInAHandlerHoldsAllThatIsStillToGoOutAndAThrowLosesNone()
    {
        Simulation Doused(out List<FireTarget> posts)
        {
            var sim = Yard();
            posts = LightPosts(sim);
            FireScenes.Steps(sim, 8);
            foreach (var t in posts) sim.World.SetFill(t.Cell + Int3.Up, sim.World.Materials.Id("snow"), 200);
            return sim;
        }
        var sim = Doused(out var posts);
        var files = new List<(byte[] File, int Out)>();
        int gone = 0;
        sim.Fire.Extinguished += (_, _) => files.Add((Save(sim), ++gone));
        FireScenes.Steps(sim, 1);
        Assert.Equal(posts.Count, gone); // all in one step
        foreach (var (file, already) in files)
        {
            var copy = FireSaveTests.Loaded(file, Table());
            int more = 0;
            copy.Fire.Extinguished += (_, why) => { Assert.Equal(FireEnd.Doused, why); more++; };
            FireScenes.Steps(copy, 1);
            Assert.Equal(posts.Count, already + more);
        }

        sim = Doused(out posts);
        gone = 0;
        sim.Fire.Extinguished += (_, _) => { if (++gone <= 3) throw new DoneException(); };
        int thrown = 0;
        for (int i = 0; i < 40; i++)
            try { sim.Step(); }
            catch (DoneException) { thrown++; }
        Assert.Equal(3, thrown);
        Assert.Equal(posts.Count, gone);
        Assert.Equal(0, sim.Fire.BurningCount);
    }

    [Fact]
    public void ASaveInAHandlerHoldsAllThatIsStillToCatchFire()
    {
        // Everything stands in the same heat; the first to be lit saves.
        var sim = FireScenes.Field();
        var w = sim.World;
        for (int x = 2; x <= 12; x += 2) w.SetSolid(new(x, 1, 2), w.Materials.Id("wood"));
        for (int x = 2; x <= 12; x += 2) sim.Air.Thermal.SetSource(new(x, 2, 2), 900);
        var files = new List<(byte[] File, int Lit)>();
        int lit = 0;
        sim.Fire.Ignited += _ => files.Add((Save(sim), ++lit));
        FireScenes.Steps(sim, 4);
        Assert.Equal(6, lit);
        foreach (var (file, already) in files)
        {
            var copy = FireSaveTests.Loaded(file);
            int more = 0;
            copy.Fire.Ignited += _ => more++;
            FireScenes.Steps(copy, 4);
            Assert.Equal(6, already + more);
        }
    }

    [Fact]
    public void HandlersThatSetEachOtherOffComeToAnEnd()
    {
        // Lit, put out, lit again.
        var sim = Yard();
        int events = 0;
        sim.Fire.Ignited += f => { events++; sim.Fire.Extinguish(f.Target); };
        sim.Fire.Extinguished += (f, _) => { events++; sim.Fire.Ignite(f.Target); };
        sim.Fire.Ignite(FireTarget.Block(new(2, 1, 2)));
        Assert.InRange(events, 2, 100);

        // Always something new to light: each fire that goes out puts a new chair there and lights it.
        sim = Yard();
        events = 0;
        sim.Fire.Ignited += f =>
        {
            events++;
            if (sim.World.Entities.Get(f.Target.EntityId) is { } chair) sim.World.Entities.Remove(chair);
            sim.Fire.Extinguish(f.Target);
            if (sim.World.Entities.Spawn("chair", new(8, 1, 8)) is { } next) sim.Fire.Ignite(next);
        };
        sim.Fire.Ignite(sim.World.Entities.Spawn("chair", new(8, 1, 8))!);
        output.WriteLine($"{events} chairs");
        Assert.InRange(events, 2, 100);
        FireScenes.Steps(sim, 10);

        // Ice that is there again as soon as it is broken.
        sim = Yard();
        sim.World.SetSolid(new(6, -2, 10), sim.World.Materials.Id("stone"));
        sim.World.SetSolid(new(6, -1, 10), 0);
        sim.World.SetFill(new(6, -1, 10), sim.World.Materials.Id("water"), 255);
        FireScenes.Steps(sim, 60);
        events = 0;
        sim.Ice.Broke += (c, _) =>
        {
            events++;
            sim.World.SetFill(c, sim.World.Materials.Id("ice"), 200);
            sim.Ice.Break(c);
        };
        Assert.True(sim.Ice.Break(new(6, 0, 10)) > 0);
        Assert.InRange(events, 2, 100);
        FireScenes.Steps(sim, 10);
        FireSaveTests.Loaded(Save(sim), Table());
    }

    [Fact]
    public void WhateverTheApiTakesLoadsAgain()
    {
        var table = MaterialTables.With(Table(), d => d.Name == "wood"
            ? d with { Burn = Flammability.Wood with { BurnRate = 1_000_000, Gives = new[] { new GasYield("smoke", int.MaxValue) }, IgniteC = int.MinValue, FlameC = int.MaxValue, HeatStepC = 10_000, ChokeAt = 256 } }
            : d);
        var defs = FireScenes.Defs();
        defs.Add(new EntityDef("pyre") { Burn = Flammability.Coal with { BurnRate = 1_000_000, Gives = new[] { new GasYield("smoke", int.MaxValue), new GasYield("steam", int.MaxValue) } }, FuelUnits = int.MaxValue });
        var w = new World(table, defs) { AmbientTemperature = 10 };
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        const int far = 1 << 20;
        var all = Box3.Of(new(int.MinValue, int.MinValue, int.MinValue), new(int.MaxValue, int.MaxValue, int.MaxValue));
        Assert.True(sim.Fire.SetFireproof(all));
        Again();
        Assert.True(sim.Fire.ClearFireproof(all));
        sim.Fire.MaxLights = int.MaxValue;
        foreach (int most in new[] { 0, int.MaxValue })
        {
            sim.Fire.MaxBurning = most;
            Again();
        }
        // The edge of what can be addressed, and beyond it.
        foreach (int x in new[] { int.MinValue, -far - 1, -far, -far + 1, far - 1, far, far + 1, int.MaxValue })
        {
            var c = new Int3(x, 1, 3);
            sim.Fire.Ignite(c);
            sim.Fire.Ignite(FireTarget.Block(c));
            sim.Fire.Extinguish(c);
            sim.Ice.Break(c);
            Assert.False(sim.Fire.IsBurning(FireTarget.Block(c)));
        }
        foreach (int axis in new[] { 3, 4, 5, 200 }) sim.Fire.Ignite(FireTarget.Face(new(1, 1, 1), (Axis)axis));
        Again();
        w.SetSolid(new(3, 1, 3), w.Materials.Id("wood"));
        w.Entities.Spawn("pyre", new(6, 1, 6));
        sim.Fire.Ignite(new Int3(3, 2, 3));
        sim.Fire.Ignite(new Int3(6, 1, 6));
        for (int i = 0; i < 60; i++)
        {
            FireScenes.Steps(sim, 1);
            Again();
        }
        Assert.True(sim.Fire.GasMade > 0 && sim.Fire.GasLost <= sim.Fire.GasMade);

        void Again()
        {
            byte[] file = Save(sim);
            var copy = new Simulation(new World(table, defs));
            Load(copy, file);
            Assert.True(file.AsSpan().SequenceEqual(Save(copy)));
        }
    }

    /// <summary>Random play in which handlers also load older files and throw.</summary>
    [Theory]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    public void RandomPlayWithHandlersThatLoadAndThrow(int seed)
    {
        var sim = FireSaveTests.Hut(table: Table());
        sim.World.AmbientTemperature = -6;
        sim.Spawn("a", new(5, 1, 5));
        var random = new Random(seed);
        var files = new List<byte[]> { Save(sim) };
        int loads = 0, throws = 0, depth = 0;
        var play = new RandomPlay(sim, seed);
        void Handle()
        {
            if (depth > 0) return;
            depth++;
            try
            {
                int what = random.Next(40);
                if (what == 0)
                {
                    loads++;
                    byte[] file = files[random.Next(files.Count)];
                    Load(sim, file);
                    Assert.True(file.AsSpan().SequenceEqual(Save(sim)));
                }
                else if (what == 1)
                {
                    throws++;
                    throw new DoneException();
                }
            }
            finally { depth--; }
        }
        sim.Fire.Ignited += _ => Handle();
        sim.Fire.BurntOut += _ => Handle();
        sim.Fire.Extinguished += (_, _) => Handle();
        sim.Ice.Cracking += (_, _) => Handle();
        sim.Ice.Broke += (_, _) => Handle();
        for (int i = 0; i < 300; i++)
        {
            try { play.Run(1, _ => { }); }
            catch (DoneException) { }
            if (i % 10 != 0) continue;
            byte[] file = Save(sim);
            Assert.Equal(file, Save(FireSaveTests.Loaded(file, Table())));
            if (files.Count < 12) files.Add(file);
        }
        output.WriteLine($"{loads} loads, {throws} throws, {play.Events} events");
        Assert.True(loads + throws > 0);
        play.Detach();
    }
}
