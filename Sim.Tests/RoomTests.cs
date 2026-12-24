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
}
