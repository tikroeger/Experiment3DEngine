using Sim;
using Sim.Ai;

namespace Sim.Tests;

/// <summary>NPCs of a team tell each other what is out of order, by the means the game gives them.</summary>
public class TellingTests
{
    private const int Size = 40;

    /// <summary>A hall of 40 × 40, a wall across it at x = 20 without a door, and guards who stand and look.</summary>
    private sealed class Post
    {
        public readonly Simulation Sim;
        public readonly NpcDirector Npcs;
        public readonly List<string> Log = new();
        public readonly HashSet<string> Broken = new();
        public readonly int Guards;

        public Post(params NpcArchetype[] known)
        {
            var w = new World(MaterialTable.CreateDefault());
            w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), w.Materials.Id("stone"));
            for (int y = 1; y <= 4; y++)
            for (int z = 0; z < Size; z++) w.SetFace(new(20, y, z), Axis.X, w.Materials.Id("brick"));
            Sim = new Simulation(w);
            Npcs = Sim.EnableNpcs(5);
            Guards = Sim.Factions.Define("guards");
            foreach (var a in known) Npcs.Register(a);
            Npcs.ExpectationBroken += (a, e) => Log.Add($"{a.Name} finds {e.Name}");
            Npcs.NewsTold += (a, from, name, broken) => Log.Add($"{from.Name} tells {a.Name} {name} {(broken ? "broken" : "right")}");
        }

        public NpcBrain Add(string name, Int3 cell, NpcArchetype archetype, bool expects = true, double facing = 0)
        {
            var a = Sim.Spawn(name, cell);
            a.Team = Guards;
            a.Facing = facing;
            var b = Npcs.Add(a, archetype);
            if (expects) Expect(b);
            return b;
        }

        public void Expect(NpcBrain b) => b.Expect("door", Door, () => !Broken.Contains("door"));
        public void Steps(int n) { for (int i = 0; i < n; i++) Sim.Step(); }
        public string Take() { string s = string.Join(", ", Log); Log.Clear(); return s; }
    }

    private static readonly Int3 Door = new(10, 1, 10);

    private static NpcArchetype Kind(string name, Telling? tells) => new()
    {
        Name = name, Tells = tells, Behaviours = new Behaviour[] { new Idle() }, Senses = new SenseConfig { FovRadians = 7, ViewRange = 12 },
    };

    [Fact]
    public void WithoutTellingEachFindsItForItself()
    {
        var p = new Post();
        var kind = Kind("g", null);
        p.Add("a", new(8, 1, 10), kind);
        p.Add("b", new(12, 1, 10), kind);
        p.Broken.Add("door");
        p.Steps(30);
        Assert.Equal(new[] { "a finds door", "b finds door" }, p.Log.Order());
        Assert.Equal(0, p.Npcs.Tell(p.Sim.Agents[0], p.Sim.Agents[1]));
    }

    [Fact]
    public void ByRadioItIsFoundOnceAndKnownToAll()
    {
        var p = new Post();
        var kind = Kind("g", Telling.ByRadio);
        var a = p.Add("a", new(8, 1, 10), kind);
        var b = p.Add("b", new(12, 1, 10), kind);
        var far = p.Add("far", new(35, 1, 35), kind, expects: false);
        var player = p.Sim.Spawn("p", new(1, 1, 1));
        p.Steps(20);
        Assert.Equal("", p.Take());
        p.Broken.Add("door");
        p.Steps(60);
        var log = p.Take();
        Assert.True(log is "a finds door, a tells b door broken, a tells far door broken" or "b finds door, b tells a door broken, b tells far door broken", log);
        Assert.True(a.Expectations[0].Noticed && b.Expectations[0].Noticed && far.KnowsBroken("door"));
        Assert.Single(new[] { a, b, far }, g => g.Interest != null); // only the finder goes and looks
        // One who is given the expectation later knows already.
        p.Expect(far);
        Assert.True(far.Expectations[0].Noticed);

        // Put right: that is news too, and so the next time is found again.
        p.Broken.Clear();
        p.Steps(30);
        Assert.Equal(2, p.Log.Count(l => l.EndsWith("door right")));
        Assert.False(far.KnowsBroken("door"));
        p.Take();
        p.Broken.Add("door");
        p.Steps(30);
        Assert.Single(p.Log, l => l.Contains("finds"));
    }

    [Fact]
    public void AShoutIsKnownToWhoeverOfTheTeamHearsIt()
    {
        var p = new Post();
        var kind = Kind("g", Telling.ByShout(14));
        p.Add("a", new(8, 1, 10), kind);
        var near = p.Add("near", new(10, 1, 21), kind, expects: false);
        var far = p.Add("far", new(10, 1, 38), kind, expects: false);
        var deaf = p.Add("quiet", new(12, 1, 18), Kind("h", null), expects: false);
        var other = p.Sim.Spawn("thief", new(9, 1, 14));
        other.Team = p.Sim.Factions.Define("thieves");
        var thief = p.Npcs.Add(other, kind);
        var noises = new List<NoiseKind>();
        p.Sim.NoiseEmitted += n => noises.Add(n.Kind);
        var heard = new List<string>();
        p.Npcs.NoiseHeard += (a, n, _) => heard.Add($"{a.Name} {n.Kind}");
        p.Broken.Add("door");
        p.Steps(30);
        Assert.Equal("a finds door, a tells near door broken", p.Take());
        Assert.Equal(new[] { NoiseKind.Report }, noises);
        Assert.Equal(new[] { "near Report" }, heard);
        Assert.Null(near.Interest);
        Assert.False(far.KnowsBroken("door") || deaf.KnowsBroken("door") || thief.KnowsBroken("door"));
    }

    [Fact]
    public void OnMeetingBothTellWhatTheyKnowButNotThroughAWall()
    {
        var p = new Post();
        var kind = Kind("g", Telling.OnMeeting(3));
        var a = p.Add("a", new(8, 1, 10), kind);
        var b = p.Add("b", new(8, 1, 30), kind, expects: false);
        p.Broken.Add("door");
        p.Steps(30);
        Assert.Equal("a finds door", p.Take());
        p.Sim.Teleport(a.Agent, new(21, 1, 30)); // beyond the wall
        p.Sim.Teleport(b.Agent, new(19, 1, 30));
        p.Steps(30);
        Assert.Equal("", p.Take());
        p.Sim.Teleport(a.Agent, new(18, 1, 28));
        p.Steps(30);
        Assert.Equal("a tells b door broken", p.Take());
        // Who looked last is right: b sees it put right, and a hears of it when they meet again.
        p.Broken.Clear();
        p.Sim.Teleport(b.Agent, new(12, 1, 10));
        p.Expect(b);
        p.Steps(30);
        Assert.False(b.KnowsBroken("door"));
        Assert.True(a.KnowsBroken("door"));
        p.Sim.Teleport(b.Agent, new(16, 1, 28));
        p.Steps(30);
        Assert.Equal("b tells a door right", p.Take());
    }

    [Fact]
    public void WhoWasNotItselfCatchesUpOverTheRadio()
    {
        var p = new Post();
        var kind = Kind("g", Telling.ByRadio);
        p.Add("a", new(8, 1, 10), kind);
        var held = p.Add("held", new(30, 1, 10), kind);
        var gone = p.Add("gone", new(30, 1, 20), kind);
        p.Steps(20);
        held.Control = BrainControl.Passes;
        p.Sim.TakeOut(gone.Agent);
        p.Broken.Add("door");
        p.Steps(20);
        Assert.Equal("a finds door", p.Take());
        held.Control = BrainControl.Ai;
        p.Sim.BringBack(gone.Agent);
        p.Add("new", new(30, 1, 30), kind);
        p.Steps(20);
        Assert.Equal(3, p.Log.Count);
        foreach (string who in new[] { "held", "gone", "new" }) Assert.Single(p.Log, l => l.EndsWith($"tells {who} door broken"));
    }

    [Fact]
    public void TheGameCanTellForThem()
    {
        var p = new Post();
        var kind = Kind("g", new Telling());
        var a = p.Add("a", new(8, 1, 10), kind);
        var b = p.Add("b", new(30, 1, 10), kind, expects: false);
        p.Broken.Add("door");
        p.Steps(60);
        Assert.Equal("a finds door", p.Take());
        Assert.Equal(1, p.Npcs.Tell(a.Agent, b.Agent));
        Assert.Equal(0, p.Npcs.Tell(a.Agent, b.Agent));
        Assert.Equal(0, p.Npcs.Tell(a.Agent, a.Agent));
        Assert.Equal("a tells b door broken", p.Take());
        b.StopExpecting("door");
        Assert.False(b.KnowsBroken("door"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Telling { ShoutLoudness = double.NaN });
        Assert.Throws<ArgumentOutOfRangeException>(() => new Telling { MeetingRange = double.NaN });
    }

    [Theory]
    [InlineData("remove finder")] [InlineData("remove told")] [InlineData("despawn finder")] [InlineData("reset")] [InlineData("load")] [InlineData("throw")]
    public void AHandlerMayDoAnything(string what)
    {
        foreach (string where in new[] { "found", "noise", "told" })
        {
            var kind = Kind("g", new Telling { AtOnce = true, ShoutLoudness = 14, MeetingRange = 5 });
            var p = new Post(kind);
            var a = p.Add("a", new(8, 1, 10), kind);
            var b = p.Add("b", new(12, 1, 13), kind);
            p.Add("c", new(12, 1, 7), kind);
            p.Steps(3);
            byte[] file = LoadFixTests.Saved(p.Sim.World);
            bool done = false;
            void Act(string at)
            {
                if (at != where || done) return;
                done = true;
                switch (what)
                {
                    case "remove finder": p.Npcs.Remove(a.Agent); break;
                    case "remove told": p.Npcs.Remove(b.Agent); break;
                    case "despawn finder": p.Sim.Despawn(a.Agent); break;
                    case "reset": a.Reset(); b.Reset(); break;
                    case "load":
                        LoadFixTests.Load(p.Sim.World, file);
                        foreach (var brain in p.Npcs.Brains) p.Expect(brain);
                        break;
                    case "throw": throw new InvalidOperationException("the game's");
                }
            }
            p.Npcs.ExpectationBroken += (_, _) => Act("found");
            p.Sim.NoiseEmitted += _ => Act("noise");
            p.Npcs.NewsTold += (_, _, _, _) => Act("told");
            p.Broken.Add("door");
            for (int i = 0; i < 60; i++)
                try { p.Sim.Step(); }
                catch (InvalidOperationException e) when (e.Message == "the game's") { }
            Assert.True(done, where);
            Assert.All(p.Npcs.Brains, brain => Assert.True(brain.KnowsBroken("door"), $"{where}: {brain.Agent.Name}"));
        }
    }

    [Fact]
    public void AnOlderFileKeepsWhatWasNoticed()
    {
        var kind = Kind("g", Telling.ByShout(14));
        var p = new Post(kind);
        var a = p.Add("a", new(8, 1, 10), kind);
        p.Add("b", new(30, 1, 10), kind);
        p.Broken.Add("door");
        p.Steps(30);
        for (int layout = 4; layout >= 1; layout--)
        {
            var (version, block) = p.Npcs.BlockInLayout(layout);
            var blocks = p.Sim.World.CollectState().Select(s => s.Key == NpcDirector.StateKey ? (s.Key, version, block) : s).ToArray();
            var q = new Post(kind);
            q.Broken.Add("door");
            LoadFixTests.Load(q.Sim.World, OldFormats.Write(p.Sim.World, 5, blocks));
            foreach (var b in q.Npcs.Brains) q.Expect(b);
            bool saved = layout >= 4; // (those before did not know what was noticed)
            if (saved) Assert.True(q.Npcs.BrainOf(q.Sim.Agents[0])!.Expectations[0].Noticed, $"layout {layout}");
            q.Steps(30);
            if (saved) Assert.Equal("", q.Take());
        }
    }

    [Theory]
    [InlineData(null, null)] [InlineData(2, null)] [InlineData(null, long.MaxValue)] [InlineData(null, -2L)] [InlineData(0, -1L)]
    public void ABadBlockIsRefusedAndAGoodOneIsNot(int? broken, long? seen)
    {
        var kind = Kind("g", Telling.ByRadio);
        var p = new Post(kind);
        p.Add("a", new(8, 1, 10), kind);
        p.Broken.Add("door");
        p.Steps(30);
        var blocks = p.Sim.World.CollectState();
        int at = blocks.FindIndex(b => b.Key == NpcDirector.StateKey);
        byte[] bytes = (byte[])blocks[at].Bytes.Clone();
        int name = bytes.AsSpan().IndexOf(new byte[] { 4, (byte)'d', (byte)'o', (byte)'o', (byte)'r' }) + 5; // then the flag and the time
        Assert.True(name > 5 && bytes[name] == 1);
        if (broken is { } flag) bytes[name] = (byte)flag;
        if (seen is { } time) BitConverter.GetBytes(time).CopyTo(bytes, name + 1);
        blocks[at] = (blocks[at].Key, blocks[at].Version, bytes);
        var refused = Record.Exception(() => p.Sim.World.PrepareState(blocks));
        if (broken == null && seen == null) Assert.Null(refused);
        else Assert.IsType<InvalidDataException>(refused);
    }

    /// <summary>
    /// Random play: guards of every kind walk about, things go out of order and are put right,
    /// guards are taken over, out, removed and added. A game loaded in between plays on as the first one does.
    /// </summary>
    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public void RandomPlayWithSavesInBetween(int seed)
    {
        var kinds = new[]
        {
            Kind("radio", Telling.ByRadio), Kind("shout", Telling.ByShout(12)), Kind("meet", Telling.OnMeeting(4)),
            Kind("all", new Telling { AtOnce = true, ShoutLoudness = 9, MeetingRange = 3 }), Kind("none", null), Kind("listens", new Telling()),
        };
        var cells = Enumerable.Range(0, 6).Select(i => new Int3(4 + i * 6, 1, 6 + i * 11 % 30)).ToArray();
        void ExpectAll(Post g)
        {
            foreach (var b in g.Npcs.Brains)
                for (int i = 0; i < cells.Length; i++)
                {
                    string name = "t" + i;
                    if ((b.Agent.Id + i) % 4 != 0) b.Expect(name, cells[i], () => !g.Broken.Contains(name));
                }
        }
        void Act(Post g, Random random)
        {
            var guards = g.Sim.Agents;
            var agent = guards[random.Next(guards.Count)];
            var spot = new Int3(random.Next(Size), 1, random.Next(Size));
            string thing = "t" + random.Next(cells.Length);
            var kind = kinds[random.Next(kinds.Length)];
            switch (random.Next(9))
            {
                case 0: case 1: case 2: if (!g.Broken.Add(thing)) g.Broken.Remove(thing); break;
                case 3: g.Sim.Teleport(agent, spot); break;
                case 4: if (g.Npcs.BrainOf(agent) is { } b) b.Control = b.Control == BrainControl.Ai ? BrainControl.Passes : BrainControl.Ai; break;
                case 5: if (agent.TakenOut) g.Sim.BringBack(agent); else g.Sim.TakeOut(agent); break;
                case 6: if (guards.Count > 4) g.Sim.Despawn(agent); else g.Add("n", spot, kind, expects: false); break;
                case 7: g.Npcs.BrainOf(agent)?.Reset(); break;
                case 8: g.Npcs.Tell(agent, guards[random.Next(guards.Count)]); break;
            }
            ExpectAll(g);
        }

        var one = new Post(kinds);
        for (int i = 0; i < 7; i++) one.Add("g" + i, new(3 + i * 5, 1, 5 + i * 9 % 30), kinds[i % kinds.Length], expects: false);
        ExpectAll(one);
        int told = 0, found = 0;
        for (int round = 0; round < 40; round++)
        {
            var two = new Post(kinds);
            byte[] file = LoadFixTests.Saved(one.Sim.World);
            LoadFixTests.Load(two.Sim.World, file);
            Assert.Equal(file, LoadFixTests.Saved(two.Sim.World));
            foreach (string t in one.Broken) two.Broken.Add(t);
            ExpectAll(two);
            one.Log.Clear();
            int turn = seed * 1000 + round;
            foreach (var g in new[] { one, two })
            {
                var random = new Random(turn);
                for (int k = 0; k < 3; k++)
                {
                    Act(g, random);
                    g.Steps(random.Next(1, 20));
                }
            }
            Assert.Equal(one.Log, two.Log);
            Assert.Equal(LoadFixTests.Saved(one.Sim.World), LoadFixTests.Saved(two.Sim.World));
            told += two.Log.Count(l => l.Contains("tells"));
            found += two.Log.Count(l => l.Contains("finds"));
            if (round % 2 == 0) one = two; // play on in the loaded one
        }
        Assert.True(told > 10 && found > 4, $"{told} {found}");
    }

    /// <summary>Whatever event a file is written in, what was told and is about to be heard is in it.</summary>
    [Fact]
    public void AFileWrittenInAnyOfTheEventsMissesNothing()
    {
        var kind = Kind("g", new Telling { AtOnce = true, ShoutLoudness = 14 });
        var hears = Kind("h", new Telling());
        var p = new Post(kind, hears);
        p.Add("a", new(8, 1, 10), kind);
        p.Add("b", new(35, 1, 35), kind);
        p.Add("c", new(10, 1, 16), hears, expects: false);
        p.Steps(20);
        var files = new List<byte[]>();
        void Save() => files.Add(LoadFixTests.Saved(p.Sim.World));
        p.Npcs.ExpectationBroken += (_, _) => Save();
        p.Sim.NoiseEmitted += _ => Save();
        p.Npcs.NewsTold += (_, _, _, _) => Save();
        p.Broken.Add("door");
        p.Steps(20);
        Assert.Equal(4, files.Count); // found, the call, b told, c told
        foreach (var file in files)
        {
            var q = new Post(kind, hears);
            q.Broken.Add("door");
            LoadFixTests.Load(q.Sim.World, file);
            q.Expect(q.Npcs.Brains[0]);
            q.Expect(q.Npcs.Brains[1]);
            Assert.True(q.Npcs.BrainOf(q.Sim.Agents[1])!.KnowsBroken("door"));
            q.Steps(20);
            Assert.DoesNotContain(q.Log, l => l.Contains("finds"));
            Assert.All(q.Npcs.Brains, b => Assert.True(b.KnowsBroken("door")));
        }
    }

    [Fact]
    public void NothingIsAllocatedWhileThereIsNoNews()
    {
        var p = new Post();
        var kind = Kind("g", new Telling { AtOnce = true, ShoutLoudness = 14, MeetingRange = 6 });
        for (int i = 0; i < 6; i++) p.Add("g" + i, new(6 + i * 2, 1, 12), kind);
        p.Broken.Add("door");
        p.Steps(120);
        Assert.Equal(0, Allocations.Of(() => p.Steps(120)));
    }
}
