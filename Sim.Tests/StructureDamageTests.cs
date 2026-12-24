using Sim;

namespace Sim.Tests;

/// <summary>Damage, breaking, debris, protection and explosions, and what the rest of the engine sees of them.</summary>
public class StructureDamageTests
{
    private static (World W, StructureSim S) Bare()
    {
        var w = new World(MaterialTable.CreateDefault());
        return (w, new StructureSim(w));
    }

    private static ushort Id(World w, string name) => w.Materials.Id(name);

    private static long TotalFill(World w, ushort mat)
    {
        long total = 0;
        foreach (var chunk in w.Chunks.Values)
            for (int i = 0; i < Chunk.Volume; i++)
                if (chunk.FillMat[i] == mat) total += chunk.FillAmt[i];
        return total;
    }

    private static void Run(Simulation sim, int worldSteps)
    {
        for (int i = 0; i < worldSteps * Simulation.MaterialInterval; i++) sim.Step();
    }

    [Fact]
    public void DamageAddsUpByTheMaterialsVulnerabilityUntilThePieceBreaksIntoItsDebris()
    {
        var (w, s) = Bare();
        var cell = new Int3(2, 1, 2);
        w.SetSolidBox(new(0, 0, 0), new(4, 0, 4), Id(w, "stone"));
        w.SetSolid(cell, Id(w, "stone"));
        var damaged = new List<DamagedEvent>();
        var broken = new List<BrokenEvent>();
        s.Damaged += damaged.Add;
        s.Broken += broken.Add;

        // Stone: 200 hit points, takes half of blunt damage and all of digging.
        var first = s.DamageCell(cell, 100, DamageKind.Blunt);
        Assert.Equal(new DamageResult(DamageOutcome.Damaged, 50, 150), first);
        Assert.Equal(50, s.DamageAt(Piece.Block(cell)));
        Assert.Equal(150, s.HitPointsLeft(Piece.Block(cell)));
        Assert.Equal(DamageOutcome.Resisted, s.DamageCell(cell, 500, DamageKind.Heat).Outcome);
        Assert.Equal(DamageOutcome.Resisted, s.DamageCell(cell, 1, DamageKind.Blunt).Outcome); // half of 1 rounds down to nothing
        Assert.Equal(new DamageResult(DamageOutcome.Damaged, 149, 1), s.DamageCell(cell, 149, DamageKind.Dig));
        Assert.Equal(2, damaged.Count);
        Assert.Equal(new DamagedEvent(Piece.Block(cell), Id(w, "stone"), CellShape.Full, DamageKind.Dig, 149, 1, 200), damaged[1]);
        Assert.Empty(broken);

        Assert.True(s.DamageCell(cell, 1, DamageKind.Dig).Broke);
        Assert.Equal(MaterialTable.Air, w.GetSolid(cell));
        Assert.Equal((Id(w, "rubble"), (byte)255), w.GetFill(cell));
        Assert.Equal(new BrokenEvent(Piece.Block(cell), Id(w, "stone"), CellShape.Full, BreakCause.Damage, DamageKind.Dig, Id(w, "rubble"), 255, 0), Assert.Single(broken));
        Assert.Equal(0, s.DamagedCount);
        Assert.Equal(255, s.DebrisPlaced);
        Assert.Equal(DamageOutcome.Nothing, s.DamageCell(cell, 10, DamageKind.Dig).Outcome);
    }

    [Fact]
    public void HalfBlocksAndThinWallsHaveAHalfAndAQuarterOfTheHitPointsAndOfTheDebris()
    {
        var (w, s) = Bare();
        ushort stone = Id(w, "stone"), rubble = Id(w, "rubble");
        w.SetSolidBox(new(0, 0, 0), new(6, 0, 6), stone);
        w.SetSolid(new(1, 1, 1), stone, CellShape.Slab);
        w.SetFace(new(3, 1, 3), Axis.X, stone);
        w.SetFace(new(5, 1, 5), Axis.Y, stone);

        Assert.Equal(100, s.HitPointsLeft(Piece.Block(new(1, 1, 1))));
        Assert.Equal(50, s.HitPointsLeft(Piece.Face(new(3, 1, 3), Axis.X)));
        Assert.Equal(DamageOutcome.Damaged, s.DamageCell(new(1, 1, 1), 99, DamageKind.Dig).Outcome);
        Assert.True(s.DamageCell(new(1, 1, 1), 1, DamageKind.Dig).Broke);
        Assert.True(s.DamageFace(new(3, 1, 3), Axis.X, 50, DamageKind.Dig).Broke);
        Assert.True(s.DamageFace(new(5, 1, 5), Axis.Y, 50, DamageKind.Dig).Broke);

        Assert.Equal((rubble, (byte)127), w.GetFill(new(1, 1, 1)));
        Assert.Equal((rubble, (byte)63), w.GetFill(new(3, 1, 3)));
        Assert.Equal((rubble, (byte)63), w.GetFill(new(5, 1, 5)));
        Assert.Equal(MaterialTable.Air, w.GetFace(new(3, 1, 3), Axis.X));
        Assert.Equal(127 + 63 + 63, s.DebrisPlaced);
        Assert.Equal(0, s.DebrisLost);
    }

    [Fact]
    public void AMaterialCannotBeDamagedUnlessItSaysSo()
    {
        var table = MaterialTable.CreateDefault();
        ushort plain = table.Add(new MaterialDef("plain", MaterialKind.Solid, 1, 1, 1));
        ushort locked = table.Add(new MaterialDef("locked", MaterialKind.Solid, 1, 1, 1, Destructible: false) { HitPoints = 10 });
        var w = new World(table);
        var s = new StructureSim(w);
        w.SetSolid(new(0, 0, 0), plain);
        w.SetSolid(new(1, 0, 0), locked);
        w.SetFace(new(3, 0, 0), Axis.X, plain);

        Assert.Equal(DamageOutcome.Indestructible, s.DamageCell(new(0, 0, 0), 1_000_000, DamageKind.Blast).Outcome);
        Assert.Equal(DamageOutcome.Indestructible, s.DamageCell(new(1, 0, 0), 1_000_000, DamageKind.Blast).Outcome);
        Assert.Equal(DamageOutcome.Indestructible, s.DamageFace(new(3, 0, 0), Axis.X, 1_000_000, DamageKind.Blast).Outcome);
        Assert.Equal(0, s.Explode(new(2, 0, 0), 4, 1_000_000));
        Assert.Equal(plain, w.GetSolid(new(0, 0, 0)));
        Assert.Equal(locked, w.GetSolid(new(1, 0, 0)));
        Assert.Equal(plain, w.GetFace(new(3, 0, 0), Axis.X));
        Assert.Equal(0, s.BrokenCount);
    }

    [Fact]
    public void ProtectedCellsTakeNoDamageAndNeitherDoTheWallsAroundThem()
    {
        var (w, s) = Bare();
        ushort brick = Id(w, "brick");
        var vault = new Int3(4, 1, 4);
        w.SetSolid(vault, brick);
        w.SetFace(vault, Axis.X, brick);                 // its own low wall
        w.SetFace(new(5, 1, 4), Axis.X, brick);          // the wall on its far side, owned by the next cell
        w.SetFace(new(6, 1, 4), Axis.X, brick);          // one cell further: free
        s.Protect(vault);

        Assert.Equal(DamageOutcome.Protected, s.DamageCell(vault, 10_000, DamageKind.Blast).Outcome);
        Assert.Equal(DamageOutcome.Protected, s.DamageFace(vault, Axis.X, 10_000, DamageKind.Blast).Outcome);
        Assert.Equal(DamageOutcome.Protected, s.DamageFace(new(5, 1, 4), Axis.X, 10_000, DamageKind.Blast).Outcome);
        Assert.False(s.Break(Piece.Block(vault)));
        Assert.Equal(1, s.Explode(new(5, 1, 4), 3, 100_000));
        Assert.Equal(brick, w.GetSolid(vault));
        Assert.Equal(brick, w.GetFace(vault, Axis.X));
        Assert.Equal(brick, w.GetFace(new(5, 1, 4), Axis.X));
        Assert.Equal(MaterialTable.Air, w.GetFace(new(6, 1, 4), Axis.X));

        s.Protect(vault, false);
        Assert.Equal(0, s.ProtectedCount);
        Assert.True(s.DamageCell(vault, 10_000, DamageKind.Blast).Broke);

        // A script can still break what is protected, if it says so.
        s.Protect(new(5, 1, 4));
        Assert.True(s.Break(Piece.Face(new(5, 1, 4), Axis.X), evenIfProtected: true));
    }

    [Fact]
    public void DamageIsForgottenWhenThePieceIsSwappedBehindItsBackAndCanBeRepaired()
    {
        var (w, s) = Bare();
        var cell = new Int3(1, 1, 1);
        w.SetSolid(cell, Id(w, "brick"));
        s.DamageCell(cell, 100, DamageKind.Dig);
        Assert.Equal(40, s.Repair(Piece.Block(cell), 40));
        Assert.Equal(60, s.DamageAt(Piece.Block(cell)));
        Assert.Equal(60, s.Repair(Piece.Block(cell), 500));
        Assert.Equal(0, s.DamagedCount);

        s.DamageCell(cell, 100, DamageKind.Dig);
        w.SetSolid(cell, Id(w, "wood"));
        Assert.Equal(0, s.DamageAt(Piece.Block(cell)));
        Assert.Equal(60, s.HitPointsLeft(Piece.Block(cell)));
    }

    [Fact]
    public void DebrisThatDoesNotFitPilesUpAboveAndWhatFindsNoRoomIsCounted()
    {
        var table = MaterialTable.CreateDefault();
        ushort heavy = table.Add(new MaterialDef("heavy", MaterialKind.Solid, 1, 1, 1) { HitPoints = 10, Debris = new("rubble", 600) });
        var w = new World(table);
        var s = new StructureSim(w);
        ushort stone = table.Id("stone"), rubble = table.Id("rubble");
        w.SetSolidBox(new(0, 0, 0), new(8, 0, 2), stone);
        // In the open: 600 units stack up through three cells.
        w.SetSolid(new(1, 1, 1), heavy);
        s.DamageCell(new(1, 1, 1), 10, DamageKind.Dig);
        Assert.Equal((byte)255, w.GetFill(new(1, 1, 1)).Amt);
        Assert.Equal((byte)255, w.GetFill(new(1, 2, 1)).Amt);
        Assert.Equal((byte)90, w.GetFill(new(1, 3, 1)).Amt);
        Assert.Equal(0, s.DebrisLost);

        // Under a ceiling: one cell of room, the rest is lost, and the books still balance.
        w.SetSolid(new(6, 1, 1), heavy);
        w.SetSolid(new(6, 2, 1), stone);
        BrokenEvent last = default;
        s.Broken += e => last = e;
        s.DamageCell(new(6, 1, 1), 10, DamageKind.Dig);
        Assert.Equal(255, last.DebrisPlaced);
        Assert.Equal(345, last.DebrisLost);
        Assert.Equal(345, s.DebrisLost);
        Assert.Equal(TotalFill(w, rubble), s.DebrisPlaced);
        Assert.Equal(1200, s.DebrisPlaced + s.DebrisLost);
    }

    [Fact]
    public void BreakingAWallLetsTheWaterBehindItFlowThrough()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = Id(w, "stone"), glass = Id(w, "glass"), water = Id(w, "water");
        // A stone trough two cells long, divided by a pane of glass, water on one side.
        w.SetSolidBox(new(0, 0, 0), new(3, 2, 2), stone);
        w.SetSolid(new(1, 1, 1), MaterialTable.Air);
        w.SetSolid(new(2, 1, 1), MaterialTable.Air);
        w.SetSolid(new(1, 2, 1), MaterialTable.Air);
        w.SetSolid(new(2, 2, 1), MaterialTable.Air);
        w.SetFace(new(2, 1, 1), Axis.X, glass);
        w.SetFill(new(1, 1, 1), water, 240);
        var sim = new Simulation(w);
        Run(sim, 30);
        Assert.Equal((byte)240, w.GetFill(new(1, 1, 1)).Amt);
        Assert.Equal(0, sim.Materials.AwakeCount);

        Assert.True(sim.Structure.DamageFace(new(2, 1, 1), Axis.X, 1, DamageKind.Blunt).Broke); // glass: a tap is enough
        Assert.True(sim.Materials.AwakeCount > 0);
        Run(sim, 60);
        var (leftMat, left) = w.GetFill(new(1, 1, 1));
        var (rightMat, right) = w.GetFill(new(2, 1, 1));
        Assert.Equal(water, rightMat);
        Assert.Equal(240, left + right);
        Assert.InRange(right, 110, 130);
        Assert.Equal(water, leftMat);
    }

    [Fact]
    public void RubbleIsAGranularFillThatCanBeDugAwayLikeSnow()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = Id(w, "stone"), rubble = Id(w, "rubble");
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), stone);
        var rock = new Int3(5, 1, 5);
        w.SetSolid(rock, stone);
        var sim = new Simulation(w);
        var digger = sim.Spawn("digger", new(2, 1, 5));
        Assert.Null(Nav.FindPath(w, new(2, 1, 5), rock));

        Assert.True(sim.Structure.DamageCell(rock, 200, DamageKind.Dig).Broke);
        Assert.Equal((rubble, (byte)255), w.GetFill(rock));
        Run(sim, 40); // the heap slumps to its angle of repose
        Assert.Equal(255, TotalFill(w, rubble));

        Assert.True(sim.OrderShovel(digger, rock));
        int scooped = 0;
        sim.Scooped += (_, amount) => scooped += amount;
        for (int i = 0; i < 60 * 20 && (digger.Moving || digger.ShovelTarget != null); i++) sim.Step();
        Assert.True(scooped > 0);
        Assert.Equal((byte)0, w.GetFill(rock).Amt);
        Assert.Equal(255, TotalFill(w, rubble)); // thrown aside, not destroyed
    }

    [Fact]
    public void ABreakIsSeenAtOnceByMeshesNavigationSkyLightAndGas()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = Id(w, "stone"), glass = Id(w, "glass"), smoke = Id(w, "smoke");
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 4), stone);
        // A closed room of two cells, a pane between them, under a stone lid.
        w.SetSolidBox(new(2, 1, 1), new(7, 3, 3), stone);
        for (int x = 4; x <= 5; x++)
        for (int y = 1; y <= 2; y++)
            w.SetSolid(new(x, y, 2), MaterialTable.Air);
        w.SetFace(new(5, 1, 2), Axis.X, glass);
        w.SetFace(new(5, 2, 2), Axis.X, glass);
        var sim = new Simulation(w);
        using var lights = new LightMap(w);
        lights.AddLight(new(4, 1, 2), 6, 200);
        w.SetGas(new(4, 1, 2), smoke, 200);
        Run(sim, 20);
        Assert.Equal(0, w.GetGas(new(5, 1, 2), smoke));
        Assert.Null(Nav.FindPath(w, new(4, 1, 2), new(5, 1, 2)));
        Assert.False(w.IsExposedToSky(new(4, 2, 2)));
        // A stone block in the way of the light, to be broken.
        w.SetSolid(new(5, 1, 2), stone);
        lights.LightAt(new(4, 2, 2));
        int recomputes = lights.Recomputes;
        w.TakeDirtyKinds();

        var structure = sim.Structure;
        Assert.True(structure.Break(Piece.Block(new(5, 1, 2))));
        Assert.Contains(w.TakeDirtyKinds(), d => d.Chunk == new Int3(0, 0, 0) && (d.Kind & DirtyKind.Structure) != 0);
        lights.LightAt(new(4, 2, 2));
        Assert.Equal(recomputes + 1, lights.Recomputes); // the light noticed
        w.SetFill(new(5, 1, 2), MaterialTable.Air, 0); // sweep the rubble away for the walk

        Assert.True(structure.DamageFace(new(5, 1, 2), Axis.X, 1, DamageKind.Blunt).Broke);
        Assert.True(structure.DamageFace(new(5, 2, 2), Axis.X, 1, DamageKind.Blunt).Broke);
        Assert.Contains(w.TakeDirtyKinds(), d => d.Chunk == new Int3(0, 0, 0) && (d.Kind & DirtyKind.Structure) != 0);
        Assert.NotNull(Nav.FindPath(w, new(4, 1, 2), new(5, 1, 2)));
        Run(sim, 20);
        Assert.True(w.GetGas(new(5, 1, 2), smoke) > 0);

        // And the sky: breaking the lid opens the room.
        Assert.True(structure.Break(Piece.Block(new(4, 3, 2))));
        Assert.True(w.IsExposedToSky(new(4, 2, 2)));
    }

    [Fact]
    public void ABlastFallsOffWithDistanceAndIsStoppedByWhatItHits()
    {
        var table = MaterialTable.CreateDefault();
        ushort plate = table.Add(new MaterialDef("plate", MaterialKind.Solid, 1, 1, 1) { HitPoints = 100_000 });
        var w = new World(table);
        var s = new StructureSim(w);
        var centre = new Int3(10, 5, 10);
        // Blocks at 2, 4 and 6 cells along +X would shadow each other, so one per direction.
        w.SetSolid(new(12, 5, 10), plate);
        w.SetSolid(new(10, 5, 14), plate);
        w.SetSolid(new(4, 5, 10), plate);
        w.SetSolid(new(10, 5, 2), plate);   // 8 away: at the edge, nothing
        w.SetSolid(new(13, 5, 10), plate);  // right behind the first: shielded
        w.SetFace(new(10, 8, 10), Axis.Y, plate); // a floor 2.5 cells up

        var reached = new List<(Int3 Cell, int Strength)>();
        ExplodedEvent seen = default;
        s.Exploded += e => seen = e;
        Assert.Equal(0, s.Explode(centre, 8, 1000, reached));

        Assert.Equal(750, s.DamageAt(Piece.Block(new(12, 5, 10))));
        Assert.Equal(500, s.DamageAt(Piece.Block(new(10, 5, 14))));
        Assert.Equal(250, s.DamageAt(Piece.Block(new(4, 5, 10))));
        Assert.Equal(0, s.DamageAt(Piece.Block(new(10, 5, 2))));
        Assert.Equal(0, s.DamageAt(Piece.Block(new(13, 5, 10))));
        Assert.Equal(1000 * (128 - 40) / 128, s.DamageAt(Piece.Face(new(10, 8, 10), Axis.Y)));
        Assert.Equal(new ExplodedEvent(centre, 8, 1000, 4, 0), seen);

        Assert.Contains((centre, 1000), reached);
        Assert.Contains((new Int3(10, 5, 12), 750), reached);
        Assert.DoesNotContain(reached, r => r.Cell == new Int3(12, 5, 10));
        Assert.DoesNotContain(reached, r => r.Cell == new Int3(10, 8, 10)); // above the floor
        Assert.All(reached, r => Assert.InRange(r.Strength, 0, 1000));

        Assert.Throws<ArgumentOutOfRangeException>(() => s.Explode(centre, StructureSim.MaxBlastRadius + 1, 10));
    }

    [Fact]
    public void AWallShieldsTheRoomBehindItUnlessThereIsADoorway()
    {
        var table = MaterialTable.CreateDefault();
        ushort plate = table.Add(new MaterialDef("plate", MaterialKind.Solid, 1, 1, 1) { HitPoints = 100_000 });
        ushort glass = table.Id("glass");

        int VaseAfterBlast(bool doorway)
        {
            var w = new World(table);
            var s = new StructureSim(w);
            // A wall across the whole blast, a vase of glass three cells behind it.
            for (int z = -8; z <= 8; z++)
            for (int y = -8; y <= 8; y++)
                if (!(doorway && z == 0 && y == 0)) w.SetFace(new(3, y, z), Axis.X, plate);
            w.SetSolid(new(5, 0, 0), glass);
            s.Explode(new(0, 0, 0), 8, 1000);
            Assert.True(s.DamageAt(Piece.Face(new(3, 1, 0), Axis.X)) > 0);
            return w.GetSolid(new(5, 0, 0));
        }

        Assert.Equal(glass, VaseAfterBlast(doorway: false));
        Assert.Equal(MaterialTable.Air, VaseAfterBlast(doorway: true));
    }

    [Fact]
    public void TheSameBlastGivesTheSameWorld()
    {
        byte[] Once()
        {
            var w = new World(MaterialTable.CreateDefault());
            ushort brick = Id(w, "brick"), wood = Id(w, "wood"), stone = Id(w, "stone");
            w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), stone);
            for (int i = 2; i <= 12; i++)
            for (int y = 1; y <= 3; y++)
            {
                w.SetFace(new(i, y, 4), Axis.Z, brick);
                w.SetFace(new(4, y, i), Axis.X, wood);
                if ((i + y) % 3 == 0) w.SetSolid(new(i, y, 9), brick, i % 2 == 0 ? CellShape.Slab : CellShape.Full);
            }
            var sim = new Simulation(w);
            var order = new List<Piece>();
            sim.Structure.Broken += e => order.Add(e.Piece);
            sim.Structure.Explode(new(6, 2, 6), 6, 400);
            sim.Structure.Explode(new(9, 1, 8), 4, 900);
            Run(sim, 50);
            Assert.True(order.Count > 5);
            using var ms = new MemoryStream();
            WorldSerializer.Save(w, ms);
            return ms.ToArray();
        }

        Assert.Equal(Once(), Once());
    }
}
