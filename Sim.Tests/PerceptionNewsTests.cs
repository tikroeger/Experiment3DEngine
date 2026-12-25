using Sim;
using Sim.Ai;

namespace Sim.Tests;

/// <summary>Old news against new, and one spreading of a sound for everybody who hears it.</summary>
public class PerceptionNewsTests
{
    private static readonly Int3 Door = new(10, 1, 10);

    private static NpcArchetype Kind(Telling tells) => new()
    {
        Name = "g", Tells = tells, Behaviours = new Behaviour[] { new Idle() }, Senses = new SenseConfig { FovRadians = 7, ViewRange = 12 },
    };

    private static (Simulation Sim, NpcArchetype Kind) Floor(Telling tells, bool floor = true)
    {
        var w = new World(MaterialTable.CreateDefault());
        if (floor) w.SetSolidBox(new(0, 0, 0), new(39, 0, 39), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var kind = sim.EnableNpcs(5).Register(Kind(tells));
        sim.Factions.Define("guards");
        sim.Factions.Define("others");
        return (sim, kind);
    }

    private static NpcBrain Add(Simulation sim, NpcArchetype kind, string name, Int3 cell, int team = 1)
    {
        var a = sim.Spawn(name, cell);
        a.Team = team;
        return sim.Npcs!.Add(a, kind);
    }

    private static void Steps(Simulation sim, int n) { for (int i = 0; i < n; i++) sim.Step(); }

    // ---- old news ----

    /// <summary>Whoever comes back with old news leaves nobody with it, wherever the one who knows better stands in the list.</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void OldNewsDoesNotWinOverWhatOneOfThemSees(int sentry)
    {
        var (sim, kind) = Floor(Telling.ByRadio);
        bool broken = false;
        var far = new Int3[] { new(35, 1, 35), new(35, 1, 5), new(30, 1, 30), new(5, 1, 35) };
        var g = far.Select((c, i) => Add(sim, kind, "g" + i, c)).ToArray();
        int comes = (sentry + 1) % 4;
        foreach (int i in new[] { sentry, comes }) g[i].Expect("door", Door, () => !broken);

        void Go(int who, Int3 to) => sim.Teleport(g[who].Agent, to);
        Go(sentry, new(8, 1, 10));
        broken = true;
        Steps(sim, 30); // found, and told to all
        g[comes].Agent.Team = 2;
        Go(sentry, far[sentry]);
        Steps(sim, 12);
        broken = false;
        Go(comes, new(12, 1, 10));
        Steps(sim, 30); // it sees that the door is right again
        Go(comes, far[comes]);
        Steps(sim, 12);
        broken = true;
        Go(sentry, new(8, 1, 10));
        Steps(sim, 30); // and later than that the sentry sees it broken
        Assert.False(g[comes].KnowsBroken("door"));

        var told = new List<string>();
        sim.Npcs!.NewsTold += (to, _, _, b) => told.Add($"{to.Name} {b}");
        g[comes].Agent.Team = 1;
        Steps(sim, 60);
        Assert.All(g, b => Assert.True(b.KnowsBroken("door")));
        Assert.Equal(new[] { $"g{comes} True" }, told); // it alone had anything to learn
    }

    [Fact]
    public void WhoMeetsSeveralAtOnceHearsAllBeforeItTells()
    {
        var (sim, kind) = Floor(Telling.OnMeeting(3));
        bool broken = true;
        // Three out of each other's reach, each with what it saw itself; in the middle there is room for a fourth.
        var stale = Add(sim, kind, "stale", new(20, 1, 20));
        var fresh = Add(sim, kind, "fresh", new(30, 1, 20));
        var comes = Add(sim, kind, "comes", new(35, 1, 35));
        foreach (var b in new[] { stale, fresh, comes }) b.Expect("door", Door, () => !broken);
        void See(NpcBrain b, bool state) { var home = b.Agent.Cell; broken = state; sim.Teleport(b.Agent, new(8, 1, 10)); Steps(sim, 12); sim.Teleport(b.Agent, home); Steps(sim, 12); }
        See(stale, true);
        See(comes, false);
        See(fresh, true);
        Assert.True(stale.KnowsBroken("door") && fresh.KnowsBroken("door") && !comes.KnowsBroken("door"));

        var told = new List<string>();
        sim.Npcs!.NewsTold += (to, _, _, b) => told.Add($"{to.Name} {b}");
        sim.Teleport(stale.Agent, new(24, 1, 30));
        sim.Teleport(fresh.Agent, new(28, 1, 30));
        sim.Teleport(comes.Agent, new(26, 1, 30));
        Steps(sim, 30);
        Assert.DoesNotContain("stale False", told);
        Assert.True(comes.KnowsBroken("door"));
    }

    // ---- one sound for all ----

    private static World Maze(int seed)
    {
        var w = new World(MaterialTable.CreateDefault(), EntityTestWorld.Defs());
        var r = new Random(seed);
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick");
        w.SetSolidBox(new(0, 0, 0), new(19, 0, 19), stone);
        if (seed % 4 == 0) return w; // under open sky
        for (int i = 0; i < 900; i++) w.SetFace(Any(r), (Axis)r.Next(3), brick);
        for (int i = 0; i < 300 * (seed % 3); i++) w.SetSolid(Any(r), stone, r.Next(4) == 0 ? CellShape.Slab : CellShape.Full);
        return w;
    }

    private static Int3 Any(Random r) => new(r.Next(20), r.Next(1, 8), r.Next(20));

    /// <summary>However the listeners are spread, and whatever changes between two of them, each hears what a sound spread everywhere says.</summary>
    [Fact]
    public void OneSearchForManyListenersHearsWhatTheWholeFieldSays()
    {
        int heard = 0, silent = 0;
        var search = new SoundSearch(); // kept from world to world, as the director keeps it from noise to noise
        for (int seed = 0; seed < 24; seed++)
        {
            var r = new Random(seed);
            var w = Maze(seed);
            var settings = seed % 5 == 1 ? new SoundSettings { WallLoss = 0, FloorLoss = 2.5, MaxRadius = 9 } : SoundSettings.Default;
            for (int noise = 0; noise < 3; noise++)
            {
                var source = Any(r);
                double loudness = r.Next(3) == 0 ? r.Next(20) : r.NextDouble() * 26;
                var field = Sound.EmitSound(w, source, loudness, settings);
                for (int i = 0; i < 40; i++)
                {
                    if (noise > 0 && i % 10 == 9)
                    {
                        switch (r.Next(4))
                        {
                            case 0: w.SetFace(Any(r), (Axis)r.Next(3), r.Next(2) == 0 ? MaterialTable.Air : w.Materials.Id("brick")); break;
                            case 1: w.SetSolid(Any(r), r.Next(2) == 0 ? MaterialTable.Air : w.Materials.Id("stone")); break;
                            case 2: w.Entities.Spawn("machine", Any(r)); break;
                            default: if (w.Entities.All.FirstOrDefault() is { } e) w.Entities.Remove(e); break;
                        }
                        field = Sound.EmitSound(w, source, loudness, settings);
                    }
                    var ear = i == 5 ? source : i % 8 == 7 ? Any(r) + new Int3(0, 40, 0) : Any(r);
                    double loud = search.At(w, source, loudness, ear, settings);
                    Assert.Equal(field.At(ear), loud);
                    Assert.Equal(loud, Sound.HearingAt(w, source, loudness, ear, settings));
                    if (loud > 0) heard++; else silent++;
                }
            }
        }
        Assert.True(heard > 500 && silent > 500, $"{heard} heard, {silent} not");
    }

    /// <summary>A search kept while a cabin travels, a door opens and shuts and walls come and go never says anything out of date.</summary>
    [Fact]
    public void TheSearchNoticesWhateverComesInTheWay()
    {
        var w = new World(MaterialTable.CreateDefault(), EntityTestWorld.Defs());
        w.SetSolidBox(new(0, 0, 0), new(27, 0, 27), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var cabin = sim.Movers.Add(new MoverSpec("cabin", MoverBody.Cabin(new(2, 2, 2), w.Materials.Id("wood"), w.Materials.Id("wood")),
            new MoverPoint[] { new(new(10, 1, 10), "a"), new(new(10, 4, 10)), new(new(18, 4, 10), "b") }) { Speed = 1500 })!;
        sim.Movers.GoTo(cabin, "b");
        Int3 source = new(6, 1, 10);
        var ears = new Int3[] { new(10, 2, 10), new(14, 1, 10), new(11, 5, 11), new(19, 5, 10), new(22, 1, 10) };
        var search = new SoundSearch();
        var answers = new HashSet<string>();
        for (int t = 0; t < 400; t++)
        {
            sim.Step();
            if (t == 390) sim.Movers.Remove(cabin);
            var field = Sound.EmitSound(w, source, 24);
            foreach (var ear in ears) Assert.Equal(field.At(ear), search.At(w, source, 24, ear, SoundSettings.Default));
            answers.Add(string.Join(" ", ears.Select(e => field.At(e))));
        }
        Assert.True(answers.Count > 3, $"only {answers.Count} different answers");
    }

    /// <summary>The work, not the time: one bang under open sky with nine who hear it, and the same with all of them walled in.</summary>
    [Fact]
    public void ManyListenersCostNoMoreThanOneSpreading()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(63, 0, 63), w.Materials.Id("stone"));
        var ears = Enumerable.Range(0, 9).Select(i => new Int3(12 + i * 5, 2, 10 + i * 17 % 41)).ToArray();
        var source = new Int3(32, 1, 32);
        var search = new SoundSearch();
        foreach (var ear in ears) Assert.True(search.At(w, source, 40, ear, SoundSettings.Default) > 0);
        long open = search.Followed;
        Assert.True(open < 5_000, $"{open} cells for nine listeners under open sky");

        foreach (var ear in ears)
        {
            w.SetSolidBox(ear - new Int3(1, 1, 1), ear + new Int3(1, 1, 1), w.Materials.Id("stone"));
            w.SetSolid(ear, MaterialTable.Air);
        }
        foreach (var ear in ears) Assert.Equal(0, search.At(w, source, 40, ear, SoundSettings.Default));
        int all = Sound.EmitSound(w, source, 40).Cells().Count();
        Assert.True(search.Followed - open <= all, $"{search.Followed - open} cells for nine who hear nothing, {all} in reach");

        // And its memory is kept for the next noise.
        Assert.True(Allocations.Of(() => { search.Forget(); foreach (var ear in ears) search.At(w, source, 40, ear, SoundSettings.Default); }) < 10_000);
    }

    /// <summary>A handler that builds a wall while a crowd hears a noise: who comes after hears it through the wall, and a file saved there says the same.</summary>
    [Fact]
    public void AWallPutUpWhileANoiseIsHeardMufflesItForTheRestAlsoAfterLoading()
    {
        var (sim, kind) = Floor(Telling.ByRadio);
        for (int i = 0; i < 9; i++) Add(sim, kind, "g" + i, new(12 + i, 1, 20));
        var log = new List<string>();
        byte[]? file = null;
        int saved = 0;
        sim.Npcs!.NoiseHeard += (a, _, loud) =>
        {
            log.Add($"{a.Name} {loud}");
            if (log.Count != 3) return;
            for (int z = 0; z < 40; z++) for (int y = 1; y < 30; y++) sim.World.SetFace(new(9, y, z), Axis.X, sim.World.Materials.Id("brick"));
            file = LoadFixTests.Saved(sim.World);
            saved = log.Count;
        };
        sim.EmitNoise(new Vec3d(5.5, 1.5, 20.5), 25);
        Steps(sim, 2);
        Assert.Equal(9, log.Count);
        double Loud(int i) => double.Parse(log[i].Split(' ')[1]);
        Assert.Equal(1, Loud(1) - Loud(2), 6);
        Assert.Equal(1 + SoundSettings.Default.WallLoss, Loud(2) - Loud(3), 6);

        var (after, _) = Floor(Telling.ByRadio, floor: false);
        LoadFixTests.Load(after.World, file!);
        var rest = new List<string>();
        after.Npcs!.NoiseHeard += (a, _, loud) => rest.Add($"{a.Name} {loud}");
        Steps(after, 2);
        Assert.Equal(log.Skip(saved), rest);
    }
}
