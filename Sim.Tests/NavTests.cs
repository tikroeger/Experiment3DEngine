using Sim;

namespace Sim.Tests;

public class NavTests
{
    private static World Floor(int size = 12)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        return w;
    }

    private static void AssertWalkable(World w, List<Int3> path)
    {
        for (int i = 1; i < path.Count; i++)
            Assert.True(Nav.CanStep(w, path[i - 1], path[i]), $"step {path[i - 1]} -> {path[i]}");
    }

    [Fact]
    public void StandingNeedsSupportAndHeadroom()
    {
        var w = Floor();
        ushort stone = w.Materials.Id("stone");
        Assert.True(Nav.IsStandable(w, new(3, 1, 3)));
        Assert.False(Nav.IsStandable(w, new(3, 2, 3))); // mid-air
        Assert.False(Nav.IsStandable(w, new(3, 0, 3))); // inside the ground

        w.SetSolid(new(3, 2, 3), stone); // low ceiling
        Assert.False(Nav.IsStandable(w, new(3, 1, 3)));

        w.SetFace(new(5, 4, 5), Axis.Y, stone); // thin floor in mid-air
        Assert.True(Nav.IsStandable(w, new(5, 4, 5)));
        Assert.True(Nav.IsStandable(w, new(5, 1, 5))); // ceiling at 4 leaves room
        w.SetFace(new(6, 2, 6), Axis.Y, stone); // thin floor through the body
        Assert.False(Nav.IsStandable(w, new(6, 1, 6)));
    }

    [Fact]
    public void DeepSnowAndWaterBlockButShallowIsSlow()
    {
        var w = Floor();
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        w.SetFill(new(2, 1, 2), snow, 100);
        w.SetFill(new(3, 1, 2), snow, 230);
        w.SetFill(new(4, 1, 2), water, 100);
        w.SetFill(new(5, 1, 2), water, 180);

        Assert.True(Nav.IsStandable(w, new(2, 1, 2)));
        Assert.False(Nav.IsStandable(w, new(3, 1, 2)));
        Assert.True(Nav.IsStandable(w, new(4, 1, 2)));
        Assert.False(Nav.IsStandable(w, new(5, 1, 2)));
        Assert.True(Nav.MoveCost(w, new(2, 1, 2)) > Nav.MoveCost(w, new(1, 1, 2)));

        // Packed snow can be walked on.
        w.SetFill(new(8, 1, 8), snow, 255);
        Assert.True(Nav.IsStandable(w, new(8, 2, 8)));
    }

    [Fact]
    public void PathOnOpenFloorIsDirect()
    {
        var w = Floor();
        var path = Nav.FindPath(w, new(1, 1, 1), new(6, 1, 6))!;
        Assert.Equal(6, path.Count); // pure diagonal
        AssertWalkable(w, path);
    }

    [Fact]
    public void ThinWallBlocksAndDoorwayLetsThrough()
    {
        var w = Floor();
        ushort brick = w.Materials.Id("brick");
        for (int z = 0; z < 12; z++)
        for (int y = 1; y <= 3; y++)
            w.SetFace(new(6, y, z), Axis.X, brick);

        Assert.False(Nav.CanStep(w, new(5, 1, 4), new(6, 1, 4)));
        Assert.Null(Nav.FindPath(w, new(2, 1, 4), new(9, 1, 4)));

        // A window (wall at feet level only) still blocks; a full-height gap does not.
        w.SetFace(new(6, 2, 4), Axis.X, 0);
        Assert.Null(Nav.FindPath(w, new(2, 1, 4), new(9, 1, 4)));
        w.SetFace(new(6, 1, 9), Axis.X, 0);
        w.SetFace(new(6, 2, 9), Axis.X, 0);

        var path = Nav.FindPath(w, new(2, 1, 4), new(9, 1, 4))!;
        Assert.Contains(new Int3(5, 1, 9), path);
        Assert.Contains(new Int3(6, 1, 9), path);
        AssertWalkable(w, path);
    }

    [Fact]
    public void DiagonalsDoNotCutWallEndsOrBlockCorners()
    {
        var w = Floor();
        w.SetFace(new(5, 1, 5), Axis.X, w.Materials.Id("brick")); // between (4,1,5) and (5,1,5)
        Assert.False(Nav.CanStep(w, new(4, 1, 5), new(5, 1, 6)));
        Assert.True(Nav.CanStep(w, new(4, 1, 7), new(5, 1, 8)));

        w.SetSolid(new(8, 1, 8), w.Materials.Id("stone"));
        Assert.False(Nav.CanStep(w, new(7, 1, 8), new(8, 1, 9)));
    }

    [Fact]
    public void StepsOfHalfAMetreAreClimbedButFullMetresAreNot()
    {
        var w = Floor();
        ushort stone = w.Materials.Id("stone");
        w.SetSolid(new(4, 1, 4), stone, CellShape.Slab);
        w.SetSolid(new(5, 1, 4), stone);
        w.SetSolid(new(8, 1, 4), stone);

        Assert.True(Nav.CanStep(w, new(3, 1, 4), new(4, 1, 4)));  // ground -> slab
        Assert.True(Nav.CanStep(w, new(4, 1, 4), new(5, 2, 4)));  // slab -> block top
        Assert.False(Nav.CanStep(w, new(7, 1, 4), new(8, 2, 4))); // ground -> block top
        Assert.Equal(1.5f, Nav.FeetHeight(w, new(4, 1, 4)));
    }

    [Fact]
    public void DemoHouseCanBeEnteredAndClimbed()
    {
        var w = DemoWorld.Create();
        foreach (var start in DemoWorld.PartyStart) Assert.True(Nav.IsStandable(w, start), start.ToString());

        var upstairs = new Int3(18, DemoWorld.UpperY, 12);
        var path = Nav.FindPath(w, DemoWorld.PartyStart[0], upstairs)!;
        Assert.NotNull(path);
        AssertWalkable(w, path);
        Assert.Contains(new Int3(14, 1, DemoWorld.HouseZ0), path);              // through the front door
        Assert.Contains(path, c => c.Z == DemoWorld.HouseZ1 && c.Y is 2 or 3);  // up the stairs

        // The room behind the interior wall is reachable through its doorway only.
        var room = Nav.FindPath(w, DemoWorld.PartyStart[0], new Int3(18, 1, 11))!;
        Assert.Contains(new Int3(16, 1, 12), room);

        // The roof is not reachable.
        Assert.Null(Nav.FindPath(w, DemoWorld.PartyStart[0], new Int3(15, DemoWorld.RoofY, 12)));
    }

    [Fact]
    public void NearbyStandableGivesDistinctSpotsStartingAtTheTarget()
    {
        var w = Floor();
        var spots = Nav.NearbyStandable(w, new(5, 1, 5), 5);
        Assert.Equal(5, spots.Count);
        Assert.Equal(new Int3(5, 1, 5), spots[0]);
        Assert.Equal(5, spots.Distinct().Count());
    }

    [Fact]
    public void SnapFindsTheStandableCellNearAClick()
    {
        var w = Floor();
        Assert.Equal(new Int3(3, 1, 3), Nav.SnapToStandable(w, new(3, 2, 3)));
        Assert.Equal(new Int3(3, 1, 3), Nav.SnapToStandable(w, new(3, 0, 3)));
        Assert.Null(Nav.SnapToStandable(w, new(50, 20, 50)));
    }

    [Fact]
    public void AgentsWalkToDistinctSpotsAndStop()
    {
        var w = DemoWorld.Create();
        var sim = new Simulation(w);
        var party = DemoWorld.PartyStart.Select((c, i) => sim.Spawn($"P{i}", c)).ToList();

        var goal = new Int3(18, DemoWorld.UpperY, 12);
        Assert.Equal(3, sim.OrderGroupMove(party, goal));
        Assert.All(party, a => Assert.True(a.Moving));

        for (int i = 0; i < 60 * 60 && party.Any(a => a.Moving); i++) sim.Step();

        Assert.All(party, a => Assert.False(a.Moving));
        Assert.Equal(3, party.Select(a => a.Cell).Distinct().Count());
        Assert.Contains(party, a => a.Cell == goal);
        Assert.All(party, a =>
        {
            Assert.Equal(DemoWorld.UpperY, a.Cell.Y);
            Assert.Equal(a.Cell.X + 0.5, a.X, 6);
            Assert.Equal((double)DemoWorld.UpperY, a.Y, 6);
        });
    }

    [Fact]
    public void AgentWalksAtItsSpeedAndSlowsInSnow()
    {
        var w = Floor(30);
        var sim = new Simulation(w);
        var a = sim.Spawn("A", new(1, 1, 1));
        sim.OrderMove(a, new(11, 1, 1));
        int ticks = 0;
        while (a.Moving && ticks < 10000) { sim.Step(); ticks++; }
        Assert.InRange(ticks * Simulation.TickSeconds, 10 / 3.2 - 0.05, 10 / 3.2 + 0.05);

        // Snow across the whole width, so there is no way around it.
        for (int z = 0; z < 30; z++)
        for (int x = 12; x <= 21; x++)
            w.SetFill(new(x, 1, z), w.Materials.Id("snow"), 100);
        sim.OrderMove(a, new(21, 1, 1));
        int snowTicks = 0;
        while (a.Moving && snowTicks < 10000) { sim.Step(); snowTicks++; }
        Assert.Equal(new Int3(21, 1, 1), a.Cell);
        Assert.True(snowTicks > ticks * 1.8);
    }

    [Fact]
    public void AgentReplansWhenTheWayIsBlockedAndStopsIfThereIsNone()
    {
        var w = Floor();
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick");
        var sim = new Simulation(w);
        var a = sim.Spawn("A", new(1, 1, 5));
        Assert.True(sim.OrderMove(a, new(10, 1, 5)));
        for (int i = 0; i < 30; i++) sim.Step();

        w.SetSolid(new(6, 1, 5), stone); // obstacle on the straight line: walk around
        while (a.Moving) sim.Step();
        Assert.Equal(new Int3(10, 1, 5), a.Cell);

        Assert.True(sim.OrderMove(a, new(1, 1, 5)));
        for (int i = 0; i < 30; i++) sim.Step();
        for (int z = 0; z < 12; z++)
        for (int y = 1; y <= 2; y++)
            w.SetFace(new(4, y, z), Axis.X, brick); // full wall across the room
        for (int i = 0; i < 2000 && a.Moving; i++) sim.Step();
        Assert.False(a.Moving);
        Assert.True(a.Cell.X >= 4);
    }

    [Fact]
    public void OrderToUnreachableCellIsRefused()
    {
        var w = Floor();
        var sim = new Simulation(w);
        var a = sim.Spawn("A", new(1, 1, 1));
        Assert.False(sim.OrderMove(a, new(5, 5, 5)));
        Assert.False(a.Moving);
    }

    private static long Total(World w, ushort mat)
    {
        long sum = 0;
        foreach (var chunk in w.Chunks.Values)
            for (int i = 0; i < Chunk.Volume; i++)
                if (chunk.FillMat[i] == mat) sum += chunk.FillAmt[i];
        return sum;
    }

    [Fact]
    public void ShovellingClearsACellAndThrowsTheSnowAside()
    {
        var w = Floor(16);
        ushort snow = w.Materials.Id("snow");
        var target = new Int3(8, 1, 5);
        w.SetFill(target, snow, 240);
        var sim = new Simulation(w);
        var a = sim.Spawn("A", new(3, 1, 5));
        long before = Total(w, snow);

        Assert.False(Nav.IsStandable(w, target)); // too deep to walk into
        Assert.True(sim.OrderShovel(a, target));
        for (int i = 0; i < 60 * 30 && (a.Moving || a.ShovelTarget != null); i++) sim.Step();
        for (int i = 0; i < 600; i++) sim.Step(); // let the thrown snow settle

        Assert.Null(a.ShovelTarget);
        Assert.Equal(new Int3(7, 1, 5), a.Cell);            // walked to the near side
        Assert.Equal((byte)0, w.GetFill(target).Amt);        // cleared
        Assert.Equal(before, Total(w, snow));                // nothing lost
        // Most of it landed two cells to the sides, split between them, rather than ahead
        // on the way the digger is going. (A little had slumped off the pile beforehand.)
        int left = w.GetFill(new Int3(8, 1, 3)).Amt, right = w.GetFill(new Int3(8, 1, 7)).Amt;
        Assert.True(left + right > 150, $"only {left} + {right} landed at the sides");
        Assert.True(left > 0 && right > 0);
        Assert.True(Nav.IsStandable(w, target));
    }

    [Fact]
    public void ShovelRefusesEmptyCellsAndDoesNotThrowThroughWalls()
    {
        var w = Floor(16);
        ushort snow = w.Materials.Id("snow"), brick = w.Materials.Id("brick");
        var sim = new Simulation(w);
        var a = sim.Spawn("A", new(3, 1, 5));
        Assert.False(sim.OrderShovel(a, new Int3(8, 1, 5)));

        // A wall directly behind the snow: it must land on this side of it.
        var target = new Int3(8, 1, 5);
        w.SetFill(target, snow, 90);
        for (int z = 0; z < 16; z++)
        for (int y = 1; y <= 3; y++)
            w.SetFace(new(9, y, z), Axis.X, brick);
        Assert.True(sim.OrderShovel(a, target));
        for (int i = 0; i < 60 * 30 && (a.Moving || a.ShovelTarget != null); i++) sim.Step();
        for (int i = 0; i < 600; i++) sim.Step();

        Assert.Equal((byte)0, w.GetFill(target).Amt);
        long beyondWall = 0;
        for (int z = 0; z < 16; z++)
        for (int x = 9; x < 16; x++)
            beyondWall += w.GetFill(new Int3(x, 1, z)).Amt;
        Assert.Equal(0, beyondWall);
        Assert.Equal(90, Total(w, snow));
    }

    [Fact]
    public void MoveOrderCancelsShovelling()
    {
        var w = Floor(16);
        w.SetFill(new(8, 1, 5), w.Materials.Id("snow"), 240);
        var sim = new Simulation(w);
        var a = sim.Spawn("A", new(3, 1, 5));
        sim.OrderShovel(a, new Int3(8, 1, 5));
        Assert.True(sim.OrderMove(a, new Int3(2, 1, 2)));
        Assert.Null(a.ShovelTarget);
    }

    /// <summary>Scoops needed to make a cell walkable in a field of snow well over one cell deep.</summary>
    private static (int Scoops, long Lost) ScoopsToClearInDeepSnow(int reach, int upper = 60, int size = 90)
    {
        var w = Floor(24);
        ushort snow = w.Materials.Id("snow");
        for (int x = 0; x < 24; x++)
            for (int z = 0; z < 24; z++)
            {
                if (x <= 11 && z == 12) continue;             // a trench the digger stands in
                w.SetFill(new Int3(x, 1, z), snow, 255);
                w.SetFill(new Int3(x, 2, z), snow, (byte)upper);
            }
        var sim = new Simulation(w);
        sim.Materials.Bounds = (0, 0, 23, 23);
        for (int i = 0; i < 1200; i++) sim.Step();            // let the trench walls slump
        var a = sim.Spawn("A", Nav.SnapToStandable(w, new Int3(5, 1, 12), 6)!.Value);
        a.ThrowReach = reach;
        a.ShovelSize = size;
        long before = Total(w, snow);

        int scoops = 0;
        sim.Scooped += (_, _) => scoops++;
        // Dig on along the trench line, three cells into the untouched field.
        for (int x = 8; x <= 14; x++)
        {
            var cell = new Int3(x, 1, 12);
            for (int guard = 0; guard < 200 && !Nav.IsStandable(w, cell); guard++)
            {
                var top = cell;
                while (w.GetFill(top + Int3.Up).Amt > 0) top += Int3.Up;
                if (!sim.OrderShovel(a, top)) break;
                for (int i = 0; i < 60 * 20 && (a.Moving || a.ShovelTarget != null); i++) sim.Step();
            }
            if (!Nav.IsStandable(w, cell)) return (9999, 0);
        }
        return (scoops, before - Total(w, snow));
    }

    [Fact]
    public void ALongerThrowClearsDeepSnowInFewerScoops()
    {
        // 1.2 m of snow and a small shovel: thrown two cells out, the snow raises the bank
        // beside the trench and pours back in; thrown four cells out, it stays there.
        var (near, lostNear) = ScoopsToClearInDeepSnow(2, size: 70);
        var (far, lostFar) = ScoopsToClearInDeepSnow(4, size: 70);
        Assert.Equal(0, lostNear);
        Assert.Equal(0, lostFar);
        Assert.True(far * 2 < near, $"reach 4 took {far} scoops, reach 2 took {near}");
        Assert.True(far <= 40, $"reach 4 took {far} scoops for seven cells");
    }

    [Fact]
    public void AScoopIsThrownAsFarAsReachAllowsUnlessThePileThereIsMuchHigher()
    {
        var w = Floor(16);
        ushort snow = w.Materials.Id("snow");
        var target = new Int3(8, 1, 8);
        w.SetFill(target, snow, 60);
        // Banks on both sides, one and two cells out; open ground three cells out on one side.
        foreach (int z in new[] { 5, 6, 7, 9, 10 }) w.SetFill(new Int3(8, 1, z), snow, 60);
        var sim = new Simulation(w);
        var a = sim.Spawn("A", new(7, 1, 8));
        a.ThrowReach = 3;
        a.ShovelSize = 60;

        Assert.True(sim.OrderShovel(a, target));
        for (int i = 0; i < 60 && a.ShovelTarget != null; i++) sim.Step();
        Assert.Equal((byte)0, w.GetFill(target).Amt);
        Assert.Equal((byte)60, w.GetFill(new Int3(8, 1, 11)).Amt);   // the bare spot at reach 3
    }
}
