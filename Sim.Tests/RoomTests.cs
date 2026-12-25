using Sim;
using Sim.Levels;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

public class RoomTests
{
    // A corridor 6 long and 3 wide with a floor of its own; in one variant a door in the far wall and a chest, in the other a wall across it.
    private const string Legend = "legend\n# = solid stone\nend\nbox # 0,0,0..5,0,2\n";
    private const string Plain = "level 1\nsize 6 4 3\n" + Legend
        + "wall brick 5,1,0..5,2,2 e\nzone end 4,1,0..5,2,2 tags=far\nmarker spot 5,1,1\nobject door 5,1,1 face=e cut=true\nobject chest 2,1,0 holds=key\nobject stove 1,1,0\n";
    private const string Walled = "level 1\nsize 6 4 3\n" + Legend + "wall brick 3,1,0..3,2,2 w\nzone middle 1,1,0..2,2,2\n";

    private static RoomVariant Variant(string name, string text) => new(name, LevelReader.Read(text));

    private static (Simulation Sim, Level Level) Make()
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), w.Materials.Id("stone"));
        var sim = NewSim(w);
        var level = new Level(w, new Box3(new(0, 0, 0), new(Size - 1, 8, Size - 1)));
        level.Stamp(LevelReader.Read(Plain), At, default, StampMode.Replace, "hall");
        LevelEntities.Spawn(level);
        Define(sim);
        return (sim, level);
    }

    private static readonly Int3 At = new(4, 0, 8);

    private static void Define(Simulation sim) => sim.Rooms.Define("hall", At, "plain", [Variant("plain", Plain), Variant("walled", Walled)]);

    private static Entity Find(Simulation sim, string type) => sim.World.Entities.All.Single(e => e.Def.Name == type);

    [Fact]
    public void ARoomBecomesAnother_AndComesBackAsItWas()
    {
        var (sim, _) = Make();
        var w = sim.World;
        var (door, chest) = (Find(sim, "door"), Find(sim, "chest"));
        door.Set(StateKeys.Open, true);
        var coin = w.Entities.Spawn("coin", new(7, 1, 9))!; // left by somebody
        w.SetSolid(new(8, 0, 9), MaterialTable.Air); // a hole somebody dug
        w.SetFill(new(5, 1, 10), w.Materials.Id("snow"), 90);
        var told = new List<string>();
        sim.Rooms.Exchanged += (room, variant) => told.Add(room + " " + variant);
        bool half = false;
        w.Zones.Changed += _ => half |= w.GetFace(new(7, 1, 9), Axis.X) == MaterialTable.Air && sim.Rooms.Current("hall") == "walled";

        Assert.Equal("plain", sim.Rooms.Current("hall"));
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "walled"));
        Assert.False(half);
        Assert.NotEqual(MaterialTable.Air, w.GetFace(new(7, 1, 9), Axis.X));
        Assert.Equal(MaterialTable.Air, w.GetFace(new(10, 1, 9), Axis.X));
        Assert.NotEqual(MaterialTable.Air, w.GetSolid(new(8, 0, 9)));
        Assert.All([door, chest, coin], e => { Assert.True(e.Alive); Assert.Equal(EntityPlacement.None, e.Placement); });
        Assert.True(w.Zones.Has("hall.middle"));
        Assert.False(w.Zones.Has("hall.end"));
        Assert.False(w.Markers.Has("hall.spot"));
        Assert.Equal(0, w.GetFill(new(5, 1, 10)).Amt);
        Assert.Equal(Reason.AlreadyDone, sim.Rooms.Exchange("hall", "walled"));

        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "plain"));
        Assert.Equal(["hall walled", "hall plain"], told);
        Assert.Equal(MaterialTable.Air, w.GetSolid(new(8, 0, 9)));
        Assert.Equal(90, w.GetFill(new(5, 1, 10)).Amt);
        Assert.Equal(EntityPlacement.Face, door.Placement);
        Assert.True(door.IsOpen);
        Assert.Equal(MaterialTable.Air, w.GetFace(new(10, 1, 9), Axis.X)); // the doorway is one again
        Assert.Equal(new Int3(7, 1, 9), coin.Cell);
        Assert.Equal(new Int3(6, 1, 8), chest.Cell);
        Assert.Single(w.Entities.ContentsOf(chest));
        Assert.True(w.Zones.Has("hall.end") && w.Markers.Has("hall.spot"));
    }

    [Fact]
    public void PeopleAreInTheWay_OrStayWhereTheyCanStand()
    {
        var (sim, _) = Make();
        var ann = sim.Spawn("Ann", new(5, 1, 9));
        Assert.Equal(Reason.Occupied, sim.Rooms.Exchange("hall", "walled"));
        Assert.Equal("plain", sim.Rooms.Current("hall"));
        Assert.Equal(Reason.None, sim.Rooms.WhyNot("hall", "walled", withPeople: true));
        // In the middle of a step through where the wall will be.
        sim.OrderMove(ann, new(9, 1, 9));
        for (int i = 0; i < 600 && !(ann.Cell.X == 6 && ann.X > 6.6); i++) sim.Step();
        Assert.Equal(Reason.Occupied, sim.Rooms.Exchange("hall", "walled", withPeople: true));
        for (int i = 0; i < 600 && ann.Moving; i++) sim.Step();
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "walled", withPeople: true));
        Assert.Equal(new Int3(9, 1, 9), ann.Cell);
        Assert.False(Nav.CanStep(sim.World, new(7, 1, 9), new(6, 1, 9)));

        // A stove would stand where somebody stands now.
        sim.Teleport(ann, new(5, 1, 8));
        Assert.Equal(Reason.Occupied, sim.Rooms.Exchange("hall", "plain", withPeople: true));
        sim.Teleport(ann, new(20, 1, 20));
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "plain"));
    }

    [Fact]
    public void NobodySeesIt_AndWhatReachesInIsInTheWay()
    {
        var (sim, _) = Make();
        var ann = sim.Spawn("Ann", new(7, 1, 14));
        ann.Facing = Math.PI;
        Assert.Equal(Reason.InView, sim.Rooms.Exchange("hall", "walled", unseenBy: Viewers.Team(0)));
        ann.Facing = 0;
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "walled", unseenBy: Viewers.Team(0)));
        var table = sim.World.Entities.Defs.All.First(d => !d.FaceMounted && d.Size.X == 2);
        Assert.NotNull(sim.World.Entities.Spawn(table.Name, new(3, 1, 10)));
        Assert.Equal(Reason.NoRoom, sim.Rooms.Exchange("hall", "plain"));
    }

    [Fact]
    public void WhatIsAwayIsInTheSave()
    {
        var (sim, _) = Make();
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == "rooms");
        sim.World.SetSolid(new(8, 0, 9), MaterialTable.Air);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "walled"));
        byte[] saved = ScenarioKit.Saved(sim.World);
        var into = NewSim(new World(MaterialTable.CreateDefault(), sim.World.Entities.Defs));
        WorldSerializer.LoadInto(into.World, new MemoryStream(saved));
        Assert.Equal(saved, ScenarioKit.Saved(into.World));
        Define(into);
        Assert.Equal("walled", into.Rooms.Current("hall"));
        foreach (var s in new[] { sim, into })
        {
            for (int i = 0; i < 20; i++) s.Step();
            Assert.Equal(Reason.None, s.Rooms.Exchange("hall", "plain"));
            for (int i = 0; i < 20; i++) s.Step();
        }
        Assert.Equal(EntityPlacement.Face, Find(into, "door").Placement);
        Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(into.World));
        Assert.InRange(BlockDamage.Try(sim.World, "rooms"), 50, 100000);
    }

    [Fact]
    public void WhatCannotBeIsRefusedWhenItIsDefined()
    {
        var (sim, _) = Make();
        var plain = Variant("plain", Plain);
        Assert.Throws<ArgumentException>(() => sim.Rooms.Define("a", new(0, 0, 0), "other", [plain]));
        Assert.Throws<ArgumentException>(() => sim.Rooms.Define("a", new(0, 0, 0), "plain", [plain, Variant("b", "level 1\nsize 5 4 3\n")]));
        Assert.Throws<ArgumentException>(() => sim.Rooms.Define("a", new(6, 0, 9), "plain", [plain])); // over the other
        Assert.Throws<ArgumentException>(() => sim.Rooms.Define("a", new(14, 0, 14), "plain", [Variant("plain", "level 1\nsize 2 2 2\nbox # 0,0,0\nobject coin 0,0,0\n".Replace("size 2 2 2\n", "size 2 2 2\nlegend\n# = solid stone\nend\n"))]));
        // A door two cells high whose upper half would be above the room.
        Assert.Throws<ArgumentException>(() => sim.Rooms.Define("a", new(14, 0, 14), "a", [Variant("a", "level 1\nsize 3 2 3\n" + "legend\n# = solid stone\nend\nbox # 0,0,0..2,0,2\nobject door 1,1,1 face=e\n")]));
        Assert.Throws<ArgumentException>(() => sim.Rooms.Exchange("unknown", "plain"));
        Assert.Throws<ArgumentException>(() => sim.Rooms.Exchange("hall", "unknown"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void RandomPlayWithSavesGoesOnAlike(int seed)
    {
        var random = new Random(seed);
        var (sim, _) = Make();
        for (int i = 0; i < 3; i++) sim.Spawn("a" + i, new(5 + 2 * i, 1, 12));
        var copy = sim;
        int done = 0;
        for (int turn = 0; turn < 60; turn++)
        {
            int kind = random.Next(6), x = random.Next(3, 12), z = random.Next(7, 13), who = random.Next(3), ticks = random.Next(1, 60);
            foreach (var s in ReferenceEquals(copy, sim) ? new[] { sim } : [sim, copy])
            {
                switch (kind)
                {
                    case 0: case 1:
                        if (s.Rooms.Exchange("hall", s.Rooms.Current("hall") == "plain" ? "walled" : "plain", withPeople: true).IsNone) done++;
                        break;
                    case 2: s.World.Entities.Spawn("coin", new(x, 1, z)); break;
                    case 3: if (x != s.Agents[who].Cell.X) s.World.SetSolid(new(x, 0, z), x % 2 == 0 ? MaterialTable.Air : s.World.Materials.Id("stone")); break;
                    default: s.OrderMove(s.Agents[who], new(x, 1, z)); break;
                }
                for (int i = 0; i < ticks; i++) s.Step();
            }
            if (!ReferenceEquals(copy, sim)) Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(copy.World));
            if (turn % 6 != 5) continue;
            copy = NewSim(new World(MaterialTable.CreateDefault(), sim.World.Entities.Defs));
            WorldSerializer.LoadInto(copy.World, new MemoryStream(ScenarioKit.Saved(sim.World)));
            Define(copy);
        }
        Assert.True(done > 5);
    }

    private static byte[] Saved(Simulation sim) => ScenarioKit.Saved(sim.World);

    private static Simulation Again(Simulation sim)
    {
        var into = NewSim(new World(MaterialTable.CreateDefault(), sim.World.Entities.Defs));
        WorldSerializer.LoadInto(into.World, new MemoryStream(Saved(sim)));
        Define(into);
        return into;
    }

    [Theory]
    [InlineData(7, true)] // half beside the room, which is z 8 to 10
    [InlineData(8, false)]
    [InlineData(9, false)]
    [InlineData(10, true)]
    public void AWideGateHalfBesideTheRoomIsInTheWay(int z, bool half)
    {
        var (sim, _) = Make();
        var w = sim.World;
        w.Entities.Remove(Find(sim, "door"));
        w.Entities.Defs.Add(new EntityDef("gate") { FaceMounted = true, BlocksMovement = true, Openable = true, Size = new(2, 2, 1) });
        var gate = w.Entities.SpawnOnFace("gate", new(10, 1, z), Axis.X)!;
        byte[] before = Saved(sim);
        Assert.Equal(half ? Reason.NoRoom : Reason.None, sim.Rooms.Exchange("hall", "walled"));
        if (half) Assert.Equal(before, Saved(sim));
        else
        {
            var into = Again(sim);
            Assert.Equal(Saved(sim), Saved(into));
            Assert.Equal(Reason.None, into.Rooms.Exchange("hall", "plain"));
            Assert.Equal(new Int3(10, 1, z), Find(into, "gate").Cell);
        }
        Assert.Equal(half ? EntityPlacement.Face : EntityPlacement.None, gate.Placement);
    }

    [Fact]
    public void ADoorHalfBelowARoomUpstairsIsInTheWay()
    {
        var (sim, _) = Make();
        const string text = "level 1\nsize 4 3 3\n" + "legend\nw = solid wood\nend\nbox w 0,0,0..3,0,2\n";
        sim.World.SetSolidBox(new(14, 2, 14), new(17, 2, 16), sim.World.Materials.Id("wood"));
        sim.Rooms.Define("up", new(14, 2, 14), "a", [Variant("a", text), Variant("b", text)]);
        sim.World.Entities.SpawnOnFace("door", new(18, 1, 15), Axis.X);
        Assert.Equal(Reason.NoRoom, sim.Rooms.Exchange("up", "b"));
        Assert.Equal(Saved(sim), Saved(Again(sim)));
    }

    [Theory]
    [InlineData("save")]
    [InlineData("throw")]
    public void WhoHearsOfAZoneFindsTheWholeRoom_AndMaySaveOrFail(string way)
    {
        var (sim, _) = Make();
        var (door, chest) = (Find(sim, "door"), Find(sim, "chest"));
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "walled"));
        var heard = new List<string>();
        byte[]? file = null;
        void Hear(string name)
        {
            Assert.True(sim.World.IsWhole);
            Assert.Equal((EntityPlacement.Cells, EntityPlacement.Face, "plain"), (chest.Placement, door.Placement, sim.Rooms.Current("hall")));
            Assert.True(sim.World.Zones.Has("hall.end") && sim.World.Markers.Has("hall.spot") && !sim.World.Zones.Has("hall.middle"));
            heard.Add(name);
            if (way == "throw") throw new InvalidOperationException("boom");
            file ??= Saved(sim);
        }
        sim.World.Zones.Changed += Hear;
        sim.World.Markers.Changed += Hear;
        sim.Rooms.Exchanged += (_, variant) => heard.Add(variant);
        if (way == "throw") Assert.Contains("boom", Assert.ThrowsAny<Exception>(() => sim.Rooms.Exchange("hall", "plain")).ToString());
        else Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "plain"));
        Assert.Equal(["hall.end", "hall.middle", "hall.spot", "plain"], heard.Order());
        Assert.Equal((EntityPlacement.Cells, EntityPlacement.Face), (chest.Placement, door.Placement));
        if (file != null) Assert.Equal(file, Saved(sim));
        Assert.Equal(Saved(sim), Saved(Again(sim)));
    }

    [Theory]
    [InlineData("zone")]
    [InlineData("marker")]
    [InlineData("route")]
    public void ANameTheGameHasTakenIsInTheWay(string kind)
    {
        var (sim, _) = Make();
        var named = Variant("named", "level 1\nsize 6 4 3\n" + Legend + "zone z 1,1,0..2,2,2\nmarker m 1,1,1\nroute r 1,1,1 2,1,1\n");
        sim.Rooms.Define("hall", At, "plain", [Variant("plain", Plain), named]);
        var w = sim.World;
        if (kind == "zone") w.Zones.Set(new Zone("hall.z", [Box3.Of(new(1, 1, 1), new(2, 1, 2))]));
        else if (kind == "marker") w.Markers.Set(new Marker("hall.m", new(1, 1, 1)));
        else w.Routes.Set(new Route("hall.r", [new RoutePoint(new(1, 1, 1)), new RoutePoint(new(2, 1, 1))]));
        byte[] before = Saved(sim);
        Assert.Equal(Reason.NameTaken, sim.Rooms.WhyNot("hall", "named"));
        Assert.Equal(Reason.NameTaken, sim.Rooms.Exchange("hall", "named"));
        Assert.Equal(before, Saved(sim));
        w.Zones.Remove("hall.z"); w.Markers.Remove("hall.m"); w.Routes.Remove("hall.r");
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "named"));
        // The names of the one that goes are no hindrance.
        sim.Rooms.Define("hall", At, "plain", [Variant("plain", Plain), named, named with { Name = "other" }]);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "other"));
    }

    [Fact]
    public void AnExchangeThatFailsHalfwayLeavesTheRoomAsItWas()
    {
        int failed = 0;
        for (int at = 1; at < 40; at++)
        {
            var (sim, _) = Make();
            var w = sim.World;
            if (at % 2 == 0) Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "walled"));
            if (at % 4 == 0) Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "plain"));
            w.SetSolid(new(8, 0, 9), MaterialTable.Air);
            w.Entities.Spawn("coin", new(6, 1, 10));
            string from = sim.Rooms.Current("hall"), to = from == "plain" ? "walled" : "plain";
            string before = Look(sim);
            // Something breaks at some point after the old room was taken away: no handler of a game can do that, only the engine itself.
            int count = 0;
            bool away = false;
            Action<Int3> fail = _ => { if ((away |= w.Entities.All.All(e => e.Placement is EntityPlacement.None or EntityPlacement.Contained)) && ++count == 1 + at / 4) throw new InvalidOperationException("boom"); };
            w.ChangedNow += fail;
            bool threw = false;
            try { sim.Rooms.Exchange("hall", to); }
            catch (InvalidOperationException) { threw = true; }
            w.ChangedNow -= fail;
            if (!threw) continue;
            failed++;
            Assert.Equal(from, sim.Rooms.Current("hall"));
            Assert.Equal(before, Look(sim));
            Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", to));
            Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", from));
            Assert.Equal(before, Look(sim));
        }
        Assert.True(failed > 10, $"{failed}");

        static string Look(Simulation sim)
        {
            var text = new System.Text.StringBuilder();
            var w = sim.World;
            foreach (var c in Box3.Of(new(2, -1, 6), new(12, 6, 13)).Cells())
                text.Append($"{w.GetSolid(c)}{w.GetFill(c)}{w.GetFace(c, Axis.X)},{w.GetFace(c, Axis.Y)},{w.GetFace(c, Axis.Z)};");
            foreach (var e in w.Entities.All) text.Append($"\n{e.Id} {e.Def.Name} {e.Placement} {e.Cell} {e.Rotation} {e.Side} {e.HolderId}");
            foreach (var z in w.Zones.All) text.Append("\n" + z.Name);
            foreach (var m in w.Markers.All) text.Append("\n" + m.Name);
            return text.ToString();
        }
    }

    [Fact]
    public void ADoorWhosePlaceIsTakenKeepsItsRoomAway()
    {
        var (sim, _) = Make();
        var door = Find(sim, "door");
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "walled"));
        var picture = sim.World.Entities.SpawnOnFace("painting", new(10, 1, 9), Axis.X, FaceSide.Positive)!; // from outside, where the door was
        byte[] before = Saved(sim);
        Assert.Equal(Reason.NoRoom, sim.Rooms.WhyNot("hall", "plain"));
        Assert.Equal(Reason.NoRoom, sim.Rooms.Exchange("hall", "plain"));
        Assert.Equal(before, Saved(sim));
        sim.World.Entities.Remove(picture);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "plain"));
        Assert.Equal(new Int3(10, 1, 9), door.Cell);
        Assert.Equal(EntityPlacement.Face, door.Placement);
    }

    [Fact]
    public void SomebodyTakenOutIsNotInTheWay()
    {
        var (sim, _) = Make();
        var ann = sim.Spawn("Ann", new(6, 1, 9));
        Assert.Equal(Reason.Occupied, sim.Rooms.WhyNot("hall", "walled"));
        sim.TakeOut(ann);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "walled"));
        Assert.True(sim.BringBack(ann, new(4, 1, 12)));
    }

    [Fact]
    public void PipesInTheWayAreNamed_AndNotTorn()
    {
        var (sim, _) = Make();
        var third = Variant("third", "level 1\nsize 6 4 3\nlegend\n# = solid stone\nend\nbox # 0,0,0..5,0,2\nbox # 0,1,0..0,1,2\n");
        sim.Rooms.Define("hall", At, "plain", [Variant("plain", Plain), Variant("walled", Walled), third]);
        var net = sim.Networks;
        net.Catalog.AddMedium(new NetworkMediumDef("steam") { Material = "steam" });
        ushort pipe = net.Catalog.AddKind(new NetworkKindDef("pipe", "steam") { Capacity = 50 });
        for (int x = 2; x < 13; x++) Assert.True(net.AddSegment(new(x, 1, 10), pipe));
        int torn = 0;
        net.SegmentDestroyed += _ => torn++;
        Assert.Equal(Reason.PipeInTheWay, sim.Rooms.WhyNot("hall", "third"));
        Assert.Equal(Reason.PipeInTheWay, sim.Rooms.Exchange("hall", "third"));
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "walled")); // through thin walls it may run
        // One laid where somebody has dug, in both rooms, stays when the other comes back, although the prefab is solid there.
        sim.World.SetSolid(new(5, 0, 9), MaterialTable.Air);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "plain"));
        sim.World.SetSolid(new(5, 0, 9), MaterialTable.Air);
        Assert.True(net.AddSegment(new(5, 0, 9), pipe));
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "walled"));
        Assert.Equal((12, 0), (net.SegmentCount, torn));
    }

    /// <summary>What listens in the engine must not fail, but if it does while things are put away, nothing of the room is lost.</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public void AFailureWhileThingsArePutAwayLeavesTheRoomAsItWas(int after)
    {
        var (sim, _) = Make();
        var w = sim.World;
        var there = w.Entities.All.Where(e => e.Placement is EntityPlacement.Cells or EntityPlacement.Face).Select(e => (e.Id, e.Cell, e.Placement)).ToList();
        Assert.True(there.Count >= 3);
        int count = 0;
        Action<World.Event, Entity, string?> fails = (what, _, _) => { if (what == World.Event.Moved && count++ == after) throw new FormatException(); };
        w.Entities.Now += fails;
        Assert.ThrowsAny<Exception>(() => sim.Rooms.Exchange("hall", "walled"));
        w.Entities.Now -= fails;
        Assert.Equal(there, w.Entities.All.Where(e => e.Placement is EntityPlacement.Cells or EntityPlacement.Face).Select(e => (e.Id, e.Cell, e.Placement)));
        Assert.Equal("plain", sim.Rooms.Current("hall"));
        Assert.True(w.Zones.Has("hall.end") && w.Markers.Has("hall.spot") && !w.Zones.Has("hall.middle"));
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "walled"));
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "plain"));
        Assert.Equal(there, w.Entities.All.Where(e => e.Placement is EntityPlacement.Cells or EntityPlacement.Face).Select(e => (e.Id, e.Cell, e.Placement)));
    }

    /// <summary>As with a stamp: the things of a variant are the room's, or answer to one name in all of them.</summary>
    [Theory]
    [InlineData(false, "hall.light")]
    [InlineData(true, "light")]
    public void TheThingsOfAVariantAreCalledAsInAStamp(bool shared, string name)
    {
        var (sim, _) = Make();
        sim.Rooms.Define("hall", At, "plain", [Variant("plain", Plain), Variant("walled", Walled + "object stove 1,1,0 name=light\n")], sharedNames: shared);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("hall", "walled"));
        Assert.Equal(name, sim.World.Entities.All.Single(e => e.Def.Name == "stove" && e.Placement == EntityPlacement.Cells).Get("name").AsText);
    }
}
