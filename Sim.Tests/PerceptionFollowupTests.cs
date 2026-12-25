using Sim;
using Sim.Ai;

namespace Sim.Tests;

/// <summary>What the review of shared knowledge and of light that is expected brought up: who misses news, files saved while a noise is heard, handlers that switch a guard off, levels of light.</summary>
public class PerceptionFollowupTests
{
    private static readonly Int3 Door = new(10, 1, 10);

    private static NpcArchetype Kind(string name, Telling? tells) => new()
    {
        Name = name, Tells = tells, Behaviours = new Behaviour[] { new Idle() }, Senses = new SenseConfig { FovRadians = 7, ViewRange = 12 },
    };

    /// <summary>An open floor of 40 × 40, with guards who stand and look all round.</summary>
    private sealed class Post
    {
        public readonly Simulation Sim;
        public readonly NpcDirector Npcs;
        public readonly List<string> Log = new();
        public readonly HashSet<string> Broken = new();
        public readonly NpcArchetype Guard;

        public Post(Telling? tells, bool floor = true)
        {
            var w = new World(MaterialTable.CreateDefault());
            if (floor) w.SetSolidBox(new(0, 0, 0), new(39, 0, 39), w.Materials.Id("stone"));
            Sim = new Simulation(w);
            Npcs = Sim.EnableNpcs(5);
            Guard = Npcs.Register(Kind("g", tells));
            Sim.Factions.Define("guards");
            Sim.Factions.Define("others");
            Npcs.ExpectationBroken += (a, e) => Log.Add($"{a.Name} finds {e.Name}");
            Npcs.NewsTold += (a, from, name, broken) => Log.Add($"{from.Name} tells {a.Name} {name} {(broken ? "broken" : "right")}");
        }

        public NpcBrain Add(string name, Int3 cell, NpcArchetype? kind = null, int team = 1)
        {
            var a = Sim.Spawn(name, cell);
            a.Team = team;
            return Npcs.Add(a, kind ?? Guard);
        }

        public void Expect(NpcBrain b, string name = "door", Int3? at = null) => b.Expect(name, at ?? Door, () => !Broken.Contains(name));
        public void Steps(int n) { for (int i = 0; i < n; i++) Sim.Step(); }
        public byte[] Saved() => LoadFixTests.Saved(Sim.World);
        public NpcBrain Brain(string name) => Npcs.Brains.Single(b => b.Agent.Name == name);
    }

    // ---- who misses news ----

    [Theory]
    [InlineData(Factions.Player)] [InlineData(2)]
    public void WhoWasOnAnotherSideForAWhileCatchesUpOverTheRadio(int side)
    {
        var p = new Post(Telling.ByRadio);
        p.Expect(p.Add("a", new(8, 1, 10)));
        var b = p.Add("b", new(35, 1, 35));
        p.Steps(30);
        b.Agent.Team = side;
        p.Steps(3); // shorter than it takes to look again
        p.Broken.Add("door");
        p.Steps(12);
        b.Agent.Team = 1;
        p.Steps(12);
        Assert.Equal(new[] { "a finds door", "a tells b door broken" }, p.Log);
        p.Steps(300);
        Assert.Equal(2, p.Log.Count);
    }

    [Fact]
    public void NewsSomebodyBringsAlongIsMissedAndCaughtUpWithToo()
    {
        var p = new Post(Telling.ByRadio);
        var quiet = p.Add("quiet", new(8, 1, 10), p.Npcs.Register(Kind("q", new Telling())));
        p.Expect(quiet);
        var b = p.Add("b", new(35, 1, 35));
        var away = p.Add("away", new(35, 1, 5));
        p.Steps(30);
        away.Agent.Team = Factions.Player;
        b.Control = BrainControl.Passes;
        p.Broken.Add("door");
        p.Steps(12);
        b.Control = BrainControl.Ai;
        p.Steps(12); // b is up to date again, and knows nothing: the finder has no radio
        b.Control = BrainControl.Passes;
        p.Npcs.Tell(quiet.Agent, b.Agent);
        b.Control = BrainControl.Ai;
        p.Steps(12);
        away.Agent.Team = 1;
        p.Steps(12);
        Assert.True(away.KnowsBroken("door"));
    }

    [Fact]
    public void WhoIsToldOnThePlayersSidePassesItOnWhenBack()
    {
        var p = new Post(Telling.ByRadio);
        var quiet = p.Add("quiet", new(8, 1, 10), p.Npcs.Register(Kind("q", new Telling())));
        p.Expect(quiet);
        var spy = p.Add("spy", new(35, 1, 35));
        var b = p.Add("b", new(35, 1, 5));
        p.Broken.Add("door");
        p.Steps(30);
        spy.Agent.Team = Factions.Player;
        Assert.Equal(1, p.Npcs.Tell(quiet.Agent, spy.Agent));
        p.Steps(12);
        spy.Agent.Team = 1;
        p.Steps(12);
        Assert.True(b.KnowsBroken("door"));
    }

    [Theory]
    [InlineData(-1)] [InlineData(int.MinValue)] [InlineData(77)]
    public void ATeamMayHaveAnyNumber(int team)
    {
        var p = new Post(Telling.ByRadio);
        p.Expect(p.Add("a", new(8, 1, 10), team: team));
        p.Broken.Add("door");
        p.Steps(30);
        p.Add("late", new(35, 1, 35), team: team);
        p.Steps(12);
        Assert.True(p.Brain("late").KnowsBroken("door"));

        // And that it is up to date is in the file: nothing is told again, nor anything else done differently.
        var q = new Post(Telling.ByRadio, floor: false);
        q.Broken.Add("door");
        byte[] file = p.Saved();
        LoadFixTests.Load(q.Sim.World, file);
        Assert.Equal(file, q.Saved());
        q.Expect(q.Brain("a"));
        p.Steps(60);
        q.Steps(60);
        Assert.Empty(q.Log);
        Assert.Equal(p.Saved(), q.Saved());
    }

    [Fact]
    public void AShoutAlsoSaysThatItWasPutRight()
    {
        var p = new Post(Telling.ByShout(25));
        p.Expect(p.Add("a", new(8, 1, 10)));
        var b = p.Add("b", new(12, 1, 24));
        p.Broken.Add("door");
        p.Steps(30);
        Assert.True(b.KnowsBroken("door"));
        p.Broken.Clear();
        p.Steps(30);
        Assert.False(b.KnowsBroken("door"));
        Assert.Equal(new[] { "a finds door", "a tells b door broken", "a tells b door right" }, p.Log);
    }

    // ---- a file saved while a noise is being heard ----

    /// <summary>
    /// Four hear a noise. In a file saved as the first, second … is told of it, that one takes
    /// its interest after loading without being told again, and those after it hear it.
    /// </summary>
    [Theory]
    [InlineData(false, NoiseKind.Other)] [InlineData(true, NoiseKind.Other)] [InlineData(false, NoiseKind.Alarm)] [InlineData(true, NoiseKind.Alarm)]
    public void ANoiseIsNotLostToThoseStillToHearIt(bool turns, NoiseKind kind)
    {
        Post Make(bool full)
        {
            var g = new Post(null, full);
            if (!full) return g;
            g.Sim.Factions.Set(1, 0, Relation.Hostile);
            g.Sim.Spawn("thief", new(38, 1, 38));
            for (int i = 0; i < 4; i++) g.Add("n" + i, new(4 + 3 * i, 1, 4));
            var caller = g.Sim.Spawn("caller", new(10, 1, 12));
            caller.Team = kind == NoiseKind.Alarm ? 1 : 2;
            if (turns) g.Sim.EnterTurnMode();
            return g;
        }
        static void Go(Post g, int n)
        {
            for (int i = 0; i < n; i++)
            {
                if (g.Sim.Mode == TimeMode.TurnBased && g.Sim.ActiveAgent is { } a && g.Npcs.BrainOf(a) == null) g.Sim.EndTurn();
                g.Sim.Step();
            }
        }
        static string Minds(Post g) => string.Join(" ", g.Npcs.Brains.Select(b => $"{b.Interest?.Cell} {b.Threat?.Target.Name}"));

        var p = Make(true);
        if (!turns) p.Steps(7);
        var files = new List<byte[]>();
        p.Npcs.NoiseHeard += (_, _, _) => files.Add(p.Saved());
        var from = p.Sim.Agents.Single(a => a.Name == "caller");
        p.Sim.EmitNoise(new Noise(new Vec3d(10.5, 1.5, 12.5), 30, kind, from, kind == NoiseKind.Alarm ? p.Sim.Agents[0] : null, new Int3(20, 1, 12)));
        Go(p, 1);
        for (int i = 0; i < 20 && files.Count == 0; i++) Go(p, 1);
        Assert.Equal(4, files.Count);
        string expected = Minds(p);
        for (int i = 0; i < files.Count; i++)
        {
            var q = Make(false);
            LoadFixTests.Load(q.Sim.World, files[i]);
            Assert.Equal(files[i], q.Saved()); // before the brains are back
            _ = q.Npcs.Brains;
            Assert.Equal(files[i], q.Saved()); // and after
            var heard = new List<string>();
            q.Npcs.NoiseHeard += (a, _, _) => heard.Add(a.Name);
            Go(q, 1);
            Assert.Equal(p.Npcs.Brains.Skip(i + 1).Select(b => b.Agent.Name), heard);
            Assert.Equal(expected, Minds(q));
            Go(q, 20);
            Assert.Equal(3 - i, heard.Count);
        }
    }

    [Theory]
    [InlineData("reset")] [InlineData("switch off")] [InlineData("remove")] [InlineData("caller leaves")] [InlineData("throw")]
    public void WhatAHandlerDidBeforeSavingCounts(string what)
    {
        Post Make(bool full)
        {
            var g = new Post(null, full);
            for (int i = 0; full && i < 3; i++) g.Add("n" + i, new(4 + 3 * i, 1, 4));
            return g;
        }
        var p = Make(true);
        var caller = p.Sim.Spawn("caller", new(10, 1, 12));
        caller.Team = 2;
        p.Steps(5);
        byte[]? file = null;
        p.Npcs.NoiseHeard += (a, _, _) =>
        {
            if (file != null) return;
            var b = p.Npcs.BrainOf(a)!;
            switch (what)
            {
                case "reset": b.Reset(); break;
                case "switch off": b.Control = BrainControl.Passes; break;
                case "remove": p.Npcs.Remove(a); break;
                case "caller leaves": p.Sim.Despawn(caller); break;
            }
            file = p.Saved();
            if (what == "throw") throw new InvalidOperationException("the game's");
        };
        p.Sim.EmitNoise(new Vec3d(10.5, 1.5, 12.5), 30, caller);
        for (int i = 0; i < 3; i++)
            try { p.Sim.Step(); }
            catch (InvalidOperationException) { }
        // After the event the noise is nobody's any more: nothing of it stays behind in the director.
        var again = Make(false);
        LoadFixTests.Load(again.Sim.World, p.Saved());
        int later = 0;
        again.Npcs.NoiseHeard += (_, _, _) => later++;
        again.Steps(5);
        Assert.Equal(0, later);

        var q = Make(false);
        LoadFixTests.Load(q.Sim.World, file!);
        q.Steps(3);
        if (what == "throw") Assert.All(q.Npcs.Brains, b => Assert.NotNull(b.Interest)); // the file is from before it threw
        else Assert.Equal(p.Npcs.Brains.Select(b => b.Interest?.Cell), q.Npcs.Brains.Select(b => b.Interest?.Cell));
    }

    [Theory]
    [InlineData("found")] [InlineData("heard")] [InlineData("told")]
    public void AShoutSavedWhileItIsHeardReachesEverybody(string where)
    {
        var p = new Post(Telling.ByShout(25));
        p.Expect(p.Add("a", new(8, 1, 10)));
        foreach (var (name, cell) in new[] { ("b", new Int3(12, 1, 24)), ("c", new(9, 1, 25)), ("d", new(7, 1, 25)) }) p.Add(name, cell);
        p.Steps(20);
        byte[]? file = null;
        void Save(string at) { if (at == where) file ??= p.Saved(); }
        p.Npcs.ExpectationBroken += (_, _) => Save("found");
        p.Npcs.NoiseHeard += (_, _, _) => Save("heard");
        p.Npcs.NewsTold += (_, _, _, _) => Save("told");
        p.Broken.Add("door");
        p.Steps(30);
        var q = new Post(Telling.ByShout(25), floor: false);
        LoadFixTests.Load(q.Sim.World, file!);
        q.Steps(3);
        Assert.All(q.Npcs.Brains, b => Assert.True(b.KnowsBroken("door"), b.Agent.Name));
    }

    [Theory]
    [InlineData(1, -5)] [InlineData(1, 1)] [InlineData(0, 1000000)] [InlineData(4, 7)]
    public void ADamagedListOfListenersIsRefused(int at, int value)
    {
        var p = new Post(null);
        for (int i = 0; i < 4; i++) p.Add("n" + i, new(4 + 3 * i, 1, 4));
        p.Steps(5);
        List<(string Key, int Version, byte[] Bytes)>? blocks = null;
        p.Npcs.NoiseHeard += (_, _, _) => blocks ??= p.Sim.World.CollectState();
        p.Sim.EmitNoise(new Vec3d(10.5, 1.5, 12.5), 30);
        p.Steps(1);
        int npcs = blocks!.FindIndex(b => b.Key == NpcDirector.StateKey);
        var good = new List<byte>();
        foreach (int n in new[] { 4, 0, 1, 2, 3 }) good.AddRange(BitConverter.GetBytes(n));
        good.Add(1); // the first has been told
        byte[] bytes = (byte[])blocks[npcs].Bytes.Clone();
        int list = bytes.AsSpan().IndexOf(good.ToArray());
        Assert.True(list > 0);
        p.Sim.World.PrepareState(blocks); // as it is it can be read
        if (at == 4) bytes[list + 20] = (byte)value;
        else BitConverter.GetBytes(value).CopyTo(bytes, list + 4 * at);
        blocks[npcs] = (blocks[npcs].Key, blocks[npcs].Version, bytes);
        Assert.Throws<InvalidDataException>(() => p.Sim.World.PrepareState(blocks));
    }

    // ---- switched off in a handler ----

    [Theory]
    [InlineData("told")] [InlineData("found")] [InlineData("asked")]
    public void WhoIsSwitchedOffLooksNoFurther(string where)
    {
        var p = new Post(new Telling { AtOnce = true, MeetingRange = 3 });
        p.Expect(p.Add("a", new(8, 1, 10)));
        var b = p.Add("b", new(30, 1, 30));
        bool ready = false;
        void Off(string at) { if (ready && at == where) b.Control = BrainControl.Passes; }
        b.Expect("one", new(30, 1, 28), () => { Off("asked"); return !p.Broken.Contains("one"); });
        p.Expect(b, "two", new(30, 1, 27));
        p.Npcs.NewsTold += (_, _, _, _) => Off("told");
        p.Npcs.ExpectationBroken += (_, _) => Off("found");
        p.Steps(20);
        b.Control = BrainControl.Passes;
        p.Broken.Add("door");
        p.Steps(20);
        p.Broken.UnionWith(new[] { "one", "two" });
        p.Log.Clear();
        ready = true;
        b.Control = BrainControl.Ai;
        p.Steps(20);
        Assert.Equal(where == "found" ? new[] { "a tells b door broken", "b finds one", "b tells a one broken" } : new[] { "a tells b door broken" }, p.Log);
        ready = false;
        b.Control = BrainControl.Ai;
        p.Steps(20);
        Assert.True(b.KnowsBroken("one") && b.KnowsBroken("two")); // later is not never
    }

    [Theory]
    [InlineData("lost")] [InlineData("sighted")]
    public void WhoIsSwitchedOffOnSeeingOneEnemyDoesNotGoOnToTheNext(string where)
    {
        var p = new Post(null);
        p.Sim.Factions.Set(1, 0, Relation.Hostile);
        var one = p.Sim.Spawn("one", new(12, 1, 10));
        var two = p.Sim.Spawn("two", new(12, 1, 12));
        var b = p.Add("b", new(8, 1, 10));
        var seen = new List<string>();
        void On(string what, Agent who)
        {
            seen.Add($"{what} {who.Name}");
            if (what == where) b.Control = BrainControl.Passes;
        }
        p.Npcs.TargetLost += (_, t) => On("lost", t);
        p.Npcs.TargetSighted += (_, t, _) => On("sighted", t);
        if (where == "sighted")
        {
            // Told of both, it sees them for itself at one look.
            b.Reveal(one, one.Cell);
            b.Reveal(two, two.Cell);
        }
        else
        {
            p.Steps(120);
            p.Sim.Teleport(one, new(38, 1, 38));
            p.Sim.Teleport(two, new(38, 1, 36));
            seen.Clear();
        }
        p.Steps(20);
        Assert.Equal(new[] { $"{where} one" }, seen);
    }

    // ---- light by different levels ----

    private static Post Dim(Telling tells, bool floor = true)
    {
        var p = new Post(tells, floor);
        p.Sim.Lights.Ambient = 80;
        return p;
    }

    [Fact]
    public void GuardsWithDifferentLevelsForOneNameDoNotContradictEachOther()
    {
        var p = Dim(new Telling { AtOnce = true, ShoutLoudness = 20, MeetingRange = 10 });
        p.Add("keen", new(8, 1, 10)).ExpectLight("light", Door, 100);
        p.Add("dull", new(12, 1, 10)).ExpectLight("light", Door, 64);
        p.Add("none", new(10, 1, 14));
        p.Add("keen too", new(35, 1, 35)).ExpectLight("light", Door, 100);
        p.Steps(600);
        Assert.Single(p.Log, l => l == "keen finds light");
        Assert.Contains("keen tells keen too light broken", p.Log);
        Assert.InRange(p.Log.Count, 2, 3); // the one without an opinion hears of one of them, once
        Assert.True(p.Brain("keen").KnowsBroken("light"));
        Assert.False(p.Brain("dull").KnowsBroken("light"));

        p.Log.Clear();
        p.Sim.Lights.Ambient = 50; // too dark for either
        p.Steps(60);
        Assert.Equal(new[] { "dull finds light" }, p.Log.Where(l => l.Contains("finds")));

        // Saved and loaded it is the same, for the one without an opinion too.
        var q = Dim(p.Guard.Tells!, floor: false);
        LoadFixTests.Load(q.Sim.World, p.Saved());
        foreach (var b in q.Npcs.Brains)
            if (b.Agent.Name != "none") b.ExpectLight("light", Door, b.Agent.Name == "dull" ? (byte)64 : (byte)100);
        q.Log.Clear();
        p.Steps(100);
        q.Steps(100);
        Assert.Empty(q.Log);
        Assert.Equal(p.Saved(), q.Saved());
    }

    [Fact]
    public void AnotherLevelIsAnotherQuestion()
    {
        var p = Dim(Telling.ByRadio);
        var a = p.Add("a", new(8, 1, 10));
        a.ExpectLight("light", Door, 100);
        p.Steps(12);
        Assert.True(a.KnowsBroken("light"));
        a.ExpectLight("light", Door, 100);
        Assert.True(a.KnowsBroken("light")); // the same again: it remembers
        a.ExpectLight("light", Door, 64);
        Assert.False(a.KnowsBroken("light"));
        p.Steps(12);
        Assert.Equal(new[] { "a finds light" }, p.Log);
    }

    /// <summary>A file in the layout before: what was noticed stays noticed, whatever the level stated after loading.</summary>
    [Fact]
    public void AFileOfTheLayoutBeforeGoesOnAsItWas()
    {
        var p = Dim(Telling.ByRadio);
        p.Add("a", new(8, 1, 10)).ExpectLight("light", Door, 100);
        p.Expect(p.Brain("a"));
        p.Add("b", new(35, 1, 35));
        p.Broken.Add("door");
        p.Steps(30);
        Assert.Equal(4, p.Log.Count);
        var (version, bytes) = p.Npcs.BlockInLayout(5);
        Assert.Equal(4, version);
        var blocks = p.Sim.World.CollectState().Select(b => b.Key == NpcDirector.StateKey ? (b.Key, version, bytes) : b).ToArray();
        var q = Dim(Telling.ByRadio, floor: false);
        q.Broken.Add("door");
        LoadFixTests.Load(q.Sim.World, OldFormats.Write(p.Sim.World, 5, blocks));
        q.Brain("a").ExpectLight("light", Door, 100);
        q.Expect(q.Brain("a"));
        q.Steps(60);
        Assert.Empty(q.Log);
        Assert.All(q.Npcs.Brains, b => Assert.True(b.KnowsBroken("light") && b.KnowsBroken("door")));
    }
}
