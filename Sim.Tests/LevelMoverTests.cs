using Sim;
using Sim.Levels;

namespace Sim.Tests;

/// <summary>Movers and hoists written in level files.</summary>
public class LevelMoverTests
{
    private const string Head = """
        level 1
        size 40 20 40
        legend
        # = solid stone
        end
        box # 0,0,0..39,0,39


        """;

    private static EntityDefTable Defs()
    {
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef("lever") { Verbs = new VerbDef[] { new(HoistSim.BrakeVerb, 0.2, 1) } });
        defs.Add(new EntityDef("crank") { BlocksMovement = true, Verbs = new VerbDef[] { new(HoistSim.CrankVerb, 0.5, 1) } });
        defs.Add(defs["crank"] with { Name = "windlass", Verbs = new VerbDef[] { new(HoistSim.CrankVerb, 0.5, 1), new(HoistSim.BrakeVerb, 0.2, 1) } });
        defs.Add(defs["crank"] with { Name = "crank of m", Properties = new Dictionary<string, EntityValue> { ["hoist"] = "m" } });
        defs.Add(new EntityDef("button") { Verbs = new VerbDef[] { new(MoverSim.CallVerb, 0.2, 1) } });
        return defs;
    }

    private static Simulation Sim(World world)
    {
        var sim = new Simulation(world);
        PlantKit.AddHoistsTo(sim.Networks.Catalog);
        if (!sim.Networks.Catalog.TryNode("motor", out _)) sim.Networks.Catalog.AddNode(HoistTestWorld.Motor);
        return sim;
    }

    private static Level Read(string text) =>
        LevelReader.Read(Head + text, new LevelReadOptions { SourceName = "test.level", NewWorld = materials => new World(materials, Defs()) });

    private static Simulation Build(Level level)
    {
        var sim = Sim(level.World);
        Assert.Empty(LevelPlant.Spawn(sim, level, others: LevelMovers.Register(LevelNetworks.Register(new(), sim), sim)));
        return sim;
    }

    private static Simulation Build(string text) => Build(Read(text));

    private static Mover One(string text) => Assert.Single(Build(text).Movers.All);

    private static string Path(Mover m) => string.Join(" ", m.Points.Select(p => $"{CellText.Of(p.Cell)}:{p.Stop ?? "-"}"));

    // ---- movers ----

    [Fact]
    public void TheShortFormIsALiftOfOneCell()
    {
        var m = One("object mover 6,1,2 name=lift up=5");
        Assert.Equal(("lift", "down", "6,1,2:down 6,6,2:up"), (m.Name, m.CurrentStop, Path(m)));
        var usual = new MoverSpec("lift", m.Spec.Body, m.Spec.Points);
        Assert.Equal(usual with { Points = m.Spec.Points }, m.Spec);
        Assert.Equal(new[] { new MoverFace(Int3.Zero, Axis.Y, m.Spec.Body.Faces[0].Material) }, m.Spec.Body.Faces);
        Assert.Empty(m.Spec.Body.Cells);
        Assert.All(m.Points, p => Assert.Equal(60, p.WaitTicks));
    }

    [Theory]
    [InlineData("up=4,8", "6,5,2:1 6,9,2:2 6,13,2:3")]
    [InlineData("up=4,8 stops=cellar,hall,loft", "6,5,2:cellar 6,9,2:hall 6,13,2:loft")]
    [InlineData("up=4,8 stops=cellar,-,loft", "6,5,2:cellar 6,9,2:- 6,13,2:loft")]
    [InlineData("down=3", "6,5,2:up 6,2,2:down")]
    [InlineData("run=u3", "6,5,2:down 6,8,2:up")]
    [InlineData("run=b6,u3", "6,5,2:first 6,5,8:- 6,8,8:last")]
    [InlineData("run=b6,r2,d1,l1,f3 stops=a,b,c,d,e,f", "6,5,2:a 6,5,8:b 8,5,8:c 8,4,8:d 7,4,8:e 7,4,5:f")]
    [InlineData("facing=e run=f4,r2", "6,5,2:first 10,5,2:- 10,5,4:last")]
    public void WhereItGoes(string way, string path) => Assert.Equal(path, Path(One($"object mover 6,5,2 name=m {way}")));

    [Fact]
    public void HowItGoes()
    {
        var s = One("object mover 6,5,2 name=m up=4,8 start=2 speed=0.75 acceleration=1.5 schedule=shuttle wait=2s,0.5s,3 running=false carries=false rideable=false " +
                    "agents=push things=push_or_crush fill=0 shove=3 hold=4s").Spec;
        Assert.Equal((1, 750, 1500, MoverSchedule.BackAndForth), (s.Start, s.Speed, s.Acceleration, s.Schedule));
        Assert.Equal(new[] { 120, 30, 180 }, s.Points.Select(p => p.WaitTicks));
        Assert.Equal((false, false, false), (s.Running, s.Carries, s.Rideable));
        Assert.Equal((MoverRule.Push, MoverRule.PushOrCrush, 0, 3, 240), (s.OnAgent, s.OnEntity, s.FillLimit, s.ShoveReach, s.MaxHoldTicks));
        var t = One("object mover 6,5,2 name=m run=b4,r4,f4 schedule=loop wait=0.5s agents=crush things=stop running=true").Spec;
        Assert.Equal((MoverSchedule.Loop, MoverRule.Crush, MoverRule.Stop, true), (t.Schedule, t.OnAgent, t.OnEntity, t.Running));
        Assert.All(t.Points, p => Assert.Equal(30, p.WaitTicks));
        Assert.Equal(MoverSchedule.OnDemand, One("object mover 6,5,2 name=m up=4 schedule=called").Spec.Schedule);
    }

    [Fact]
    public void WhatItIsMadeOf()
    {
        var level = Read("");
        ushort Id(string name) => level.World.Materials.Id(name);
        Same(MoverBody.Platform(2, 3, Id("wood")), "size=2x3");
        Same(MoverBody.Platform(3, 2, Id("brick")), "size=2x3 facing=e of=brick");
        Same(MoverBody.Block(new(2, 1, 3), Id("stone")), "size=2x3 body=block of=stone");
        Same(MoverBody.Block(new(1, 4, 1), Id("stone")), "body=block height=4 of=stone");
        Same(MoverBody.Cabin(new(1, 2, 1), Id("wood"), Id("wood"), Door(0, 0, Axis.Z)), "body=cabin");
        Same(MoverBody.Cabin(new(1, 2, 1), Id("wood"), Id("brick"), Door(1, 0, Axis.X)), "body=cabin facing=e walls=brick");
        Same(MoverBody.Cabin(new(1, 3, 1), Id("wood"), Id("wood"), Door(0, 0, Axis.X).Concat(Door(0, 1, Axis.Z)), roof: false), "body=cabin height=3 open=b,l roof=false");
        Same(MoverBody.Cabin(new(1, 1, 1), Id("wood"), Id("wood")), "body=cabin height=1 open=none roof=true");
        Same(MoverBody.Cabin(new(2, 2, 1), Id("wood"), Id("wood"), Door(0, 0, Axis.Z).Concat(Door(1, 0, Axis.Z))), "body=cabin size=2x1");

        static IEnumerable<FaceRef> Door(int x, int z, Axis axis) => new[] { new FaceRef(new(x, 0, z), axis), new FaceRef(new(x, 1, z), axis) };

        static void Same(MoverBody expected, string text)
        {
            var body = One($"object mover 6,5,6 name=m up=4 {text}").Spec.Body;
            Assert.Equal(expected.Cells.OrderBy(c => c.ToString()), body.Cells.OrderBy(c => c.ToString()));
            Assert.Equal(expected.Faces.OrderBy(c => c.ToString()), body.Faces.OrderBy(c => c.ToString()));
        }
    }

    [Theory]
    [InlineData("up=5", "a mover needs name=")]
    [InlineData("name=m", "it needs up=, down= or run=")]
    [InlineData("name=m up=5 run=u5", "up= and run= do not go together")]
    [InlineData("name=m up=5 colour=red", "a mover has no colour=; it knows name, up")]
    [InlineData("name=m up=5 weight=5", "a mover has no weight=")]
    [InlineData("name=m up=5 face=n", "not mounted on a face")]
    [InlineData("name=m up=x", "'x' in up= should be a number of cells")]
    [InlineData("name=m up=4,3", "'3' in up= should be")]
    [InlineData("name=m up=0", "'0' in up= should be")]
    [InlineData("name=m down=-3", "'-3' in down= should be")]
    [InlineData("name=m up=\"\"", "up= says no way")]
    [InlineData("name=m run=q4", "'q4' in run= should be f, b, l, r, u or d")]
    [InlineData("name=m run=f", "'f' in run= should be")]
    [InlineData("name=m facing=45 run=f4", "by quarter turns only")]
    [InlineData("name=m up=5 stops=a", "stops= has 1 names, and its way has 2 points")]
    [InlineData("name=m up=5 stops=a,", "needs a name, or -")]
    [InlineData("name=m up=5 stops=a,a", "stops need names, each its own")]
    [InlineData("name=m up=5 stops=-,-", "it needs a stop")]
    [InlineData("name=m up=5 stops=-,a", "it needs start=")]
    [InlineData("name=m up=5 start=top", "start=top is no stop; there is down, up")]
    [InlineData("name=m up=5 size=2", "size=2 should be so wide by so deep")]
    [InlineData("name=m up=5 size=0x2", "size=0x2 should be")]
    [InlineData("name=m up=5 size=65x2", "each from 1 to 64")]
    [InlineData("name=m up=5 of=air", "there is no solid material 'air'")]
    [InlineData("name=m up=5 of=snow", "there is no solid material 'snow'")]
    [InlineData("name=m up=5 body=ball", "body=ball should be platform, cabin or block")]
    [InlineData("name=m up=5 height=2", "a platform has no height=")]
    [InlineData("name=m up=5 body=block roof=false", "a block has no roof=")]
    [InlineData("name=m up=5 body=cabin walls=glas", "there is no solid material 'glas'")]
    [InlineData("name=m up=5 body=cabin open=x", "'x' in open= should be f, b, l or r")]
    [InlineData("name=m up=5 body=cabin height=0", "height=0 should be a whole number from 1 to 64")]
    [InlineData("name=m up=5 body=cabin roof=maybe", "roof=maybe should be true or false")]
    [InlineData("name=m up=5 body=block size=64x64 height=64 of=stone", "at most 4096")]
    [InlineData("name=m up=5 speed=0", "speed=0 should be a number from 0.001 to 20")]
    [InlineData("name=m up=5 speed=21", "speed=21 should be")]
    [InlineData("name=m up=5 speed=1.2345", "up to three places behind the point")]
    [InlineData("name=m up=5 acceleration=fast", "acceleration=fast should be a number from 0 to 100")]
    [InlineData("name=m up=5 schedule=daily", "schedule=daily should be called, shuttle or loop")]
    [InlineData("name=m up=5 wait=soon", "'soon' in wait= should be a time in seconds")]
    [InlineData("name=m up=5 wait=1s,2s,3s", "wait= has 3 times; it should be one, or one for each of the 2 points")]
    [InlineData("name=m up=5 running=1", "running=1 should be true or false")]
    [InlineData("name=m up=5 agents=kill", "agents=kill should be stop, push, crush or push_or_crush")]
    [InlineData("name=m up=5 things=eat", "things=eat should be")]
    [InlineData("name=m up=5 fill=256", "fill=256 should be a whole number from 0 to 255")]
    [InlineData("name=m up=5 shove=9", "shove=9 should be a whole number from 1 to 8")]
    [InlineData("name=m up=5 hold=-1", "'-1' in hold= should be a time")]
    [InlineData("name=m run=f1,r1 schedule=loop", "the path runs straight along one axis")]
    public void AMistakeSaysWhereItIs(string data, string what) => Wrong($"object mover 6,1,2 {data}", "object mover at 6,1,2 (line 8): ", what);

    [Fact]
    public void WhatDoesNotGoTogetherWithOthers()
    {
        Wrong("object mover 6,1,2 name=m up=5\nobject mover 9,1,2 name=m up=5", "object mover at 9,1,2 (line 9): ", "there is already a mover 'm'");
        Wrong("object mover 6,0,2 name=m up=5 body=block of=stone", "object mover at 6,0,2 (line 8): ", "there is no room for it at 6,0,2, where it starts");
        Wrong("object button 3,1,2 mover=@m stop=attic\nobject mover 6,1,2 name=m up=5", "object button at 3,1,2 (line 8): ", "stop=attic is no stop; there is down, up");
        Wrong("object crank 3,1,2 hoist=@m stop=attic\nobject hoist 6,1,2 name=m up=5 crank=true", "object crank at 3,1,2 (line 8): ", "stop=attic is no stop; there is down, up");
        // A crank for one that has none, whether it is listed before it or after it, and whatever else moves that.
        Wrong("object crank 3,1,2 hoist=@m\nobject hoist 6,1,2 name=m up=5", "object crank at 3,1,2 (line 8): ", "the hoist 'm' has no crank= that it could turn");
        Wrong("object hoist 6,1,2 name=m up=5 crank=false node=w\nobject crank 3,1,2 hoist=@m stop=up", "object crank at 3,1,2 (line 9): ", "the hoist 'm' has no crank= that it could turn");
        Wrong("object hoist 6,1,2 name=m up=5 crank=0\nobject crank 3,1,2 hoist=@m", "object crank at 3,1,2 (line 9): ", "the hoist 'm' has no crank= that it could turn");
        // One that names a mover, or nothing.
        Wrong("object crank 3,1,2 hoist=@m\nobject mover 6,1,2 name=m up=5", "object crank at 3,1,2 (line 8): ", "hoist=m names a mover, not a hoist");
        Wrong("object mover 6,1,2 name=m up=5\nobject hoist 6,1,2 name=h mover=@m crank=true\nobject crank 3,1,2 hoist=@m", "object crank at 3,1,2 (line 10): ", "hoist=m names a mover, not a hoist");
        Wrong("object hoist 6,1,2 name=m up=5 crank=true\nobject crank 3,1,2", "object crank at 3,1,2 (line 9): ", "a crank needs hoist=");
        // What a reference points at is seen when the file is read, by line and column.
        var e = Assert.Throws<LevelFormatException>(() => Read("object button 3,1,2 mover=@lift"));
        Assert.Equal(("test.level", 8), (e.File, e.Line));
        Assert.Contains("'@lift' refers to nothing", e.Message);
    }

    /// <summary>What is a lever as well may stand at a hoist that has no crank; a type may say itself which hoist it is for; and what a game means by "crank" is its own affair.</summary>
    [Fact]
    public void CranksThatAreNoMistake()
    {
        Assert.Single(Build("object hoist 6,1,2 name=m up=5 braked=true\nobject windlass 3,1,2 hoist=@m").Hoists.All);
        Assert.Single(Build("object hoist 6,1,2 name=m up=5 crank=true\nobject \"crank of m\" 3,1,2").Hoists.All);
        Assert.Single(Build("object mover 6,1,2 name=x up=5\nobject hoist 9,1,2 name=m mover=@x crank=true\nobject crank 3,1,2 hoist=@m").Hoists.All);
        var level = Read("object hoist 6,1,2 name=m up=5\nobject crank 3,1,2");
        var sim = Sim(level.World);
        sim.Verbs.Register(HoistSim.CrankVerb, (_, _, _, _) => true);
        Assert.Empty(LevelPlant.Spawn(sim, level, others: LevelMovers.Register(LevelNetworks.Register(new(), sim), sim)));
        Assert.Single(sim.Hoists.All);
    }

    private static void Wrong(string text, string where, string what)
    {
        var level = Read(text);
        var sim = Sim(level.World);
        var e = Assert.Throws<InvalidOperationException>(() => LevelPlant.Spawn(sim, level, others: LevelMovers.Register(LevelNetworks.Register(new(), sim), sim)));
        Assert.StartsWith(where, e.Message);
        Assert.Contains(what, e.Message);
        Assert.Equal(0, sim.Hoists.Count);
    }

    // ---- hoists ----

    [Fact]
    public void ThreeKindsOfHoist()
    {
        var sim = Build("""
            object hoist 6,1,2 name=hand up=5 crank=true
            object crank 4,1,2 hoist=@hand
            object hoist 6,1,8 name=coal up=5 size=2x2 weight=200 counterweight=1200 node=@winch
            object machine 12,1,8 type=winch name=winch
            object hoist 6,1,14 name=left up=5 other=@right braked=true
            object mover 6,1,18 name=right up=5 start=up
            object lever 4,1,14 hoist=@left
            """);
        Assert.Equal(new HoistSpec("hand", "hand") { Weight = 50_000, Crank = 15_000 }, sim.Hoists.Find("hand")!.Spec);
        Assert.Equal(new HoistSpec("coal", "coal") { Weight = 200_000, Counterweight = 1_200_000, Node = "winch" }, sim.Hoists.Find("coal")!.Spec);
        Assert.Equal(new HoistSpec("left", "left") { Other = "right", Weight = 50_000, Counterweight = 50_000, Braked = true }, sim.Hoists.Find("left")!.Spec);
        Assert.Equal(4, sim.Movers.Count);

        // They work: the lever, and the crank.
        var a = sim.Spawn("a", new(3, 1, 14));
        Assert.True(sim.OrderInteract(a, sim.Entities.All.Single(e => e.Def.Name == "lever"), HoistSim.BrakeVerb));
        MoverTestWorld.Until(sim, () => !sim.Hoists.Find("left")!.Braked);
        Assert.True(sim.OrderInteract(a, sim.Entities.All.Single(e => e.Def.Name == "crank"), HoistSim.CrankVerb));
        MoverTestWorld.Until(sim, () => sim.Movers.Find("hand")!.CurrentStop == "up");
    }

    [Fact]
    public void EveryNumberOfAHoist()
    {
        var h = Assert.Single(Build("""
            object mover 6,1,2 name="left one" up=5 size=2x3
            object hoist 0,0,0 name=pair mover="@left one" other=@right friction=2.5 speed_per_kg=12 crank=7.5 node=shaft
            object mover 6,1,8 name=right up=5 start=up size=1x4
            """).Hoists.All);
        Assert.Equal(new HoistSpec("pair", "left one")
            { Other = "right", Weight = 300_000, Counterweight = 200_000, Friction = 2_500, SpeedPerKg = 12, Crank = 7_500, Node = "shaft" }, h.Spec);
        Assert.True(Assert.Single(Build("object hoist 6,1,2 name=h up=5 crank=false weight=0.5").Hoists.All) is { ByWeight: true, Spec.Weight: 500 });
    }

    [Theory]
    [InlineData("up=5", "a hoist needs name=")]
    [InlineData("name=h", "it needs up=, down= or run=")]
    [InlineData("name=h up=5 colour=red", "a hoist has no colour=; it knows name, up")]
    [InlineData("name=h mover=@m colour=red", "a hoist has no colour=; it knows name, mover")]
    [InlineData("name=h mover=@m up=5", "up= belongs to the mover that mover= names")]
    [InlineData("name=h run=f5", "does not go straight up or down")]
    [InlineData("name=h run=f2,u5", "does not go straight up or down")]
    [InlineData("name=h up=5 schedule=shuttle", "so it has no schedule=")]
    [InlineData("name=h mover=nobody", "mover= names no mover: there is no 'nobody'")]
    [InlineData("name=h up=5 other=nobody", "other= names no mover: there is no 'nobody'")]
    [InlineData("name=h up=5 other=@m", "'m' is not as far below the top as 'h' is above the bottom")]
    [InlineData("name=h up=4 other=@m", "are not equally long")]
    [InlineData("name=h up=5 other=\"\"", "other= needs a name")]
    [InlineData("name=h mover=@m other=@m", "has to be another one")]
    [InlineData("name=h mover=@m,@m", "should be one name")]
    [InlineData("name=h up=5 weight=heavy", "weight=heavy should be a number of kg from 0 to 1000000")]
    [InlineData("name=h up=5 weight=-1", "weight=-1 should be")]
    [InlineData("name=h up=5 counterweight=1000001", "counterweight=1000001 should be")]
    [InlineData("name=h up=5 friction=x", "friction=x should be")]
    [InlineData("name=h up=5 speed_per_kg=0", "speed_per_kg=0 should be a whole number from 1 to 100000")]
    [InlineData("name=h up=5 crank=yes", "crank=yes should be a number of kg from 0 to 1000000, or true")]
    [InlineData("name=h up=5 node=", "node= needs a name")]
    [InlineData("name=h up=5 braked=on", "braked=on should be true or false")]
    public void AMistakeOfAHoistSaysWhereItIs(string data, string what)
    {
        string text = $"object hoist 6,1,2 {data}\nobject mover 6,1,8 name=m up=5";
        if (data.EndsWith("node=")) text = text.Replace("node=", "node=\"\"");
        Wrong(text, "object hoist at 6,1,2 (line 8): ", what);
    }

    [Fact]
    public void AHoistThatCannotBeLeavesNothingBehind()
    {
        var level = Read("object hoist 6,1,2 name=h up=5 other=@m\nobject mover 6,1,8 name=m up=5");
        var sim = Sim(level.World);
        var factories = LevelMovers.Register(new(), sim);
        Assert.Throws<InvalidOperationException>(() => level.Build(factories));
        Assert.Equal((0, 0), (sim.Movers.Count, sim.Hoists.Count));
        Wrong("object hoist 6,1,2 name=h up=5\nobject hoist 9,1,2 name=h up=5", "object hoist at 9,1,2 (line 9): ", "there is already a hoist 'h'", hoists: 1);
        Wrong("object hoist 6,1,2 name=h up=5 node=@w\nobject hoist 9,1,2 name=i up=5 node=@w\nobject machine 12,1,8 type=winch name=w",
            "object hoist at 9,1,2 (line 9): ", "the node 'w' turns another one", hoists: 1);
        Wrong("object hoist 6,1,2 name=h up=5\nobject hoist 9,1,2 name=i mover=@h", "object hoist at 9,1,2 (line 9): ", "hangs on 'h' already", hoists: 1);

        static void Wrong(string text, string where, string what, int hoists)
        {
            var level = Read(text);
            var sim = Sim(level.World);
            var e = Assert.Throws<InvalidOperationException>(() => LevelPlant.Spawn(sim, level, others: LevelMovers.Register(LevelNetworks.Register(new(), sim), sim)));
            Assert.StartsWith(where, e.Message);
            Assert.Contains(what, e.Message);
            Assert.Equal((hoists, hoists), (sim.Hoists.Count, sim.Movers.Count));
        }
    }

    // ---- prefabs ----

    private const string Works = """
        prefab works
        size 12 12 10
        object mover 1,0,1 name=lift size=2x3 run=u4,r5 body=cabin open=l stops=down,-,far
        object button 0,0,0 mover=@lift stop=far
        object hoist 8,0,1 name=coal up=5 size=1x2 node=@winch other=@back crank=true
        object mover 10,0,1 name=back up=5 size=1x2 facing=n start=up
        object machine 5,0,8 type=winch name=winch
        object crank 11,0,9 hoist=@coal
        marker corner 1,0,1
        zone deck 1,0,1..2,0,3
        zone there 6,4,1..7,4,3
        zone cage 8,0,1..8,0,2
        end prefab

        """;

    public static TheoryData<int, string> Ways()
    {
        var all = new TheoryData<int, string>();
        foreach (int rot in new[] { 0, 90, 180, 270 })
            foreach (string mirror in new[] { "", " mirror=x", " mirror=z" }) all.Add(rot, mirror);
        return all;
    }

    /// <summary>The zones of the prefab, which the reader turns by itself, say where the decks have to be.</summary>
    [Theory]
    [MemberData(nameof(Ways))]
    public void APrefabMayBeTurnedMirroredAndRepeated(int rot, string mirror)
    {
        var level = Read(Works + $"stamp works 2,1,2 rot={rot}{mirror} as=west\nstamp works 20,1,20 rot={rot}{mirror} as=east\nstamp works 20,1,2 as=plain");
        var sim = Build(level);
        Assert.Equal(9, sim.Movers.Count);
        Assert.Equal(3, sim.Hoists.Count);
        foreach (string p in new[] { "west", "east", "plain" })
        {
            var lift = sim.Movers.Find($"{p}.lift")!;
            Assert.Equal(Cells($"{p}.deck"), Deck(lift, 0));
            Assert.Equal(Cells($"{p}.there"), Deck(lift, 2));
            var hoist = sim.Hoists.Find($"{p}.coal")!;
            Assert.Equal(($"{p}.back", $"{p}.winch"), (hoist.Spec.Other, hoist.Spec.Node));
            Assert.Equal(Cells($"{p}.cage"), Deck(hoist.Mover, 0));
            Assert.NotNull(sim.Networks.FindNode($"{p}.winch"));

            // The open side of the cabin is the one that was on the left, away from where it goes.
            var way = lift.Points[2].Cell - lift.Points[1].Cell;
            var (axis, along) = way.X != 0 ? (Axis.X, Math.Sign(way.X)) : (Axis.Z, Math.Sign(way.Z));
            int Along(Int3 c) => axis == Axis.X ? c.X : c.Z;
            var sides = lift.Spec.Body.Faces.Where(f => f.Axis == axis).Select(f => Along(f.Offset)).Distinct().ToList();
            Assert.Equal(new[] { along > 0 ? 2 : 0 }, sides);

            // And what belongs to them finds them.
            var button = sim.Entities.All.Single(e => e.Get("mover").AsText == $"@{p}.lift");
            Assert.Equal(Reason.None, sim.ActionOn(sim.Agents.FirstOrDefault() ?? sim.Spawn("a", new(0, 1, 0)), button, MoverSim.CallVerb).Refusal);
        }

        IEnumerable<Int3> Cells(string zone) => level.Zones[zone].Cells().OrderBy(c => (c.X, c.Y, c.Z)).ToList();
        static IEnumerable<Int3> Deck(Mover m, int point) =>
            m.Spec.Body.Faces.Where(f => f.Axis == Axis.Y && f.Offset.Y == 0).Select(f => m.Points[point].Cell + f.Offset).OrderBy(c => (c.X, c.Y, c.Z)).ToList();
    }

    [Fact]
    public void APipeInAMirroredPrefabGoesTheOtherWayToo()
    {
        var sim = Build("prefab p\nsize 6 2 6\nobject pipe 1,0,4 kind=shaft facing=n run=f2,r3\nzone end 4,0,2\nend prefab\nstamp p 2,1,2 mirror=x as=a\nstamp p 12,1,2 rot=90 mirror=x as=b\nstamp p 22,1,2 as=c");
        ushort kind = sim.Networks.Catalog.KindId(PlantKit.Shaft.Name);
        foreach (string p in new[] { "a", "b", "c" })
            Assert.True(sim.Networks.NetworkAt(sim.World.Zones[$"{p}.end"].Boxes[0].Min, kind) >= 0, p);
    }

    [Fact]
    public void TwiceTheSameNameIsAMistake()
    {
        var level = Read("prefab p\nsize 3 8 3\nobject hoist 1,0,1 name=h up=5\nend prefab\nstamp p 2,1,2\nstamp p 12,1,2");
        var sim = Sim(level.World);
        var e = Assert.Throws<InvalidOperationException>(() => level.Build(LevelMovers.Register(new(), sim)));
        Assert.Contains("there is already a hoist 'h'", e.Message);
    }

    [Fact]
    public void ADeckThatReachesOutOfTheLevelWhenTurnedIsAMistake()
    {
        var e = Assert.Throws<LevelFormatException>(() => Read("prefab p\nsize 2 2 2\nobject mover 0,0,0 name=m up=5 size=4x1\nend prefab\nstamp p 0,1,0 rot=180"));
        Assert.Contains("mover would come to lie", e.Message);
    }

    // ---- writing, saving ----

    [Fact]
    public void WrittenAndReadAgainItIsTheSame()
    {
        var level = Read(Works + "stamp works 2,1,2 rot=90 mirror=x as=west\nobject hoist 30,1,30 name=\"by hand\" up=5 crank=true braked=true\nobject crank 28,1,30 hoist=\"@by hand\" stop=up");
        string text = LevelWriter.Write(level);
        var again = LevelReader.Read(text, new LevelReadOptions { NewWorld = materials => new World(materials, Defs()) });
        Assert.Equal(text, LevelWriter.Write(again));
        Assert.Equal(MoverTestWorld.Save(Build(level)), MoverTestWorld.Save(Build(again)));
    }

    [Fact]
    public void ASaveAfterTheStartGoesOnTheSame()
    {
        var sim = Build("""
            object hoist 6,1,2 name=hand up=5 crank=true
            object crank 4,1,2 hoist=@hand
            object hoist 6,1,8 name=coal up=5 size=2x2 weight=200 counterweight=300 node=@winch
            object shaft 12,1,2 facing=s length=8
            object machine 12,1,2 type=motor name=motor
            object machine 12,1,8 type=winch name=winch
            object hoist 6,1,14 name=left up=5 other=@right
            object mover 6,1,18 name=right up=5 start=up
            object mover 20,1,20 name=tram run=r8 size=2x2 schedule=shuttle
            """);
        sim.OrderInteract(sim.Spawn("a", new(3, 1, 3)), sim.Entities.All.Single(e => e.Def.Name == "crank"), HoistSim.CrankVerb);
        sim.Spawn("b", new(6, 1, 18));
        sim.Movers.GoTo(sim.Movers.Find("coal")!, "up");
        for (int n = 0; n < 5; n++)
        {
            byte[] file = MoverTestWorld.Save(sim);
            var again = Sim(new World(MaterialTable.CreateDefault(), Defs()));
            WorldSerializer.LoadInto(again.World, new MemoryStream(file));
            Assert.Equal(file, MoverTestWorld.Save(again));
            MoverTestWorld.Run(sim, 150 + n);
            MoverTestWorld.Run(again, 150 + n);
            Assert.Equal(MoverTestWorld.Save(sim), MoverTestWorld.Save(again));
        }
        Assert.Equal("up", sim.Movers.Find("coal")!.CurrentStop);
    }

    [Fact]
    public void ALevelWithoutAnySavesNothingOfThem()
    {
        var level = Read("object button 3,1,2");
        var sim = new Simulation(level.World);
        Assert.Empty(LevelPlant.Spawn(sim, level, others: LevelMovers.Register(new(), sim)));
        Assert.Null(sim.HoistsIfAny);
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key is HoistSim.StateKey || b.Key.Contains("mover"));
    }

    // ---- the yard ----

    [Fact]
    public void TheYardIsWhatItWasInCode()
    {
        var site = HoistsSite.New(File.ReadAllText(System.IO.Path.Combine(LevelSupport.LevelsFolder(), HoistsSite.LevelName)));
        var sim = site.Sim;
        Assert.Equal(new HoistSpec("baskets", "left basket") { Other = "right basket", Weight = 40_000, Counterweight = 40_000, SpeedPerKg = 12, Braked = true }, site.Baskets.Spec);
        Assert.Equal(new HoistSpec("plain", "plain") { Weight = 200_000, Node = "plain winch" }, site.Coal(false).Spec);
        Assert.Equal(new HoistSpec("balanced", "balanced") { Weight = 200_000, Counterweight = 1_200_000, Node = "balanced winch" }, site.Coal(true).Spec);
        ushort wood = sim.World.Materials.Id("wood");
        foreach (var (name, z, up) in new[] { ("left basket", 2, true), ("right basket", 6, false), ("plain", 11, false), ("balanced", 15, false) })
        {
            var s = sim.Movers.Find(name)!.Spec;
            Assert.Equal(new MoverPoint[] { new(new(6, 1, z), "down"), new(new(6, HoistsSite.Top, z), "up") }, s.Points);
            Assert.Equal((up ? 1 : 0, 1000, 1500), (s.Start, s.Speed, s.Acceleration));
            Assert.Equal(MoverBody.Platform(2, 2, wood).Faces, s.Body.Faces);
        }
        var lever = sim.Entities.All.Single(e => e.Def.Name == HoistsSite.Lever);
        Assert.Equal((new Int3(10, HoistsSite.Top, 5), Axis.X, FaceSide.Negative), (lever.Cell, lever.Axis, lever.Side));
        MoverTestWorld.Run(sim, 400);
        Assert.True(site.SendCoal());
        MoverTestWorld.Until(sim, () => site.Coal(false).Mover.CurrentStop == "up" && site.Coal(true).Mover.CurrentStop == "up", 3000);
        Assert.InRange(site.Used(false), 2 * site.Used(true), 3 * site.Used(true));
        var file = new MemoryStream();
        site.Save(file);
        file.Position = 0;
        Assert.Equal(sim.Tick, HoistsSite.Load(file).Sim.Tick);
    }
}
