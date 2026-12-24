using Sim;

namespace Sim.Tests;

/// <summary>What stays up, what falls, when and in which order.</summary>
public class StructureSupportTests
{
    private const BuildFlags NoSupport = BuildFlags.IgnoreSupport;

    /// <summary>Stone ground at y = 0 over x 0–24, z 0–8; support on.</summary>
    private static (World W, StructureSim S) Ground(bool enabled = true, MaterialTable? table = null)
    {
        var w = new World(table ?? MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(24, 0, 8), w.Materials.Id("stone"));
        return (w, new StructureSim(w) { Enabled = enabled });
    }

    private static ushort Id(World w, string name) => w.Materials.Id(name);

    private static void Steps(StructureSim s, int n)
    {
        for (int i = 0; i < n; i++) s.Step();
    }

    private static long TotalFill(World w, ushort mat)
    {
        long total = 0;
        foreach (var chunk in w.Chunks.Values)
            for (int i = 0; i < Chunk.Volume; i++)
                if (chunk.FillMat[i] == mat) total += chunk.FillAmt[i];
        return total;
    }

    private static void Column(World w, int x, int z, int top, ushort mat)
    {
        for (int y = 1; y <= top; y++) w.SetSolid(new(x, y, z), mat);
    }

    [Fact]
    public void DistancesFollowTheRule()
    {
        var (w, s) = Ground();
        ushort brick = Id(w, "brick"), wood = Id(w, "wood"), stone = Id(w, "stone");
        // Two brick walls three high, five cells apart, a wooden floor across their tops, a crate on it.
        for (int y = 1; y <= 3; y++)
        {
            w.SetFace(new(2, y, 4), Axis.X, brick);
            w.SetFace(new(7, y, 4), Axis.X, brick);
        }
        for (int x = 2; x <= 6; x++) w.SetFace(new(x, 4, 4), Axis.Y, wood);
        w.SetSolid(new(4, 4, 4), wood);
        w.SetSolid(new(4, 5, 4), wood, CellShape.Slab);

        Assert.Equal(0, s.SupportDistance(Piece.Block(new(3, 0, 3))));             // stone is firm
        for (int y = 1; y <= 3; y++) Assert.Equal(0, s.SupportDistance(Piece.Face(new(2, y, 4), Axis.X))); // a wall stands on the ground, however high
        Assert.Equal(0, s.SupportDistance(Piece.Face(new(2, 4, 4), Axis.Y)));      // the floor lies on the wall
        Assert.Equal(1, s.SupportDistance(Piece.Face(new(3, 4, 4), Axis.Y)));
        Assert.Equal(2, s.SupportDistance(Piece.Face(new(4, 4, 4), Axis.Y)));
        Assert.Equal(1, s.SupportDistance(Piece.Face(new(5, 4, 4), Axis.Y)));
        Assert.Equal(0, s.SupportDistance(Piece.Face(new(6, 4, 4), Axis.Y)));
        Assert.Equal(2, s.SupportDistance(Piece.Block(new(4, 4, 4))));             // the crate stands on the floor
        Assert.Equal(2, s.SupportDistance(Piece.Block(new(4, 5, 4))));             // and the half block on the crate
        Assert.Equal(-1, s.SupportDistance(Piece.Block(new(9, 4, 4))));            // nothing there

        // A half block reaches only half way up: what is above it does not touch it.
        w.SetSolid(new(12, 1, 4), stone, CellShape.Slab);
        w.SetSolid(new(12, 2, 4), wood);
        Assert.False(s.IsSupported(Piece.Block(new(12, 2, 4))));
        Assert.True(s.WouldBeSupported(Piece.Block(new(13, 1, 4)), wood));         // beside it, on the ground
        Assert.False(s.WouldBeSupported(Piece.Block(new(20, 5, 4)), wood));        // in mid air
        Assert.True(s.WouldBeSupported(Piece.Block(new(20, 5, 4)), stone));        // stone is rigid: it never falls
    }

    [Fact]
    public void ABeamReachesItsSpanFromTheColumnAndNoFurther()
    {
        var (w, s) = Ground();
        ushort wood = Id(w, "wood");
        Column(w, 2, 4, 3, Id(w, "stone"));
        for (int x = 3; x <= 8; x++) Assert.Equal(BuildResult.Ok, s.Place(Piece.Block(new(x, 3, 4)), wood)); // wood spans 6
        var seventh = Piece.Block(new(9, 3, 4));
        Assert.Equal(BuildResult.Unsupported, s.Place(seventh, wood));
        Assert.Equal(MaterialTable.Air, w.GetSolid(seventh.Cell));

        // Built anyway, it holds for the delay and then falls; the rest of the beam stays.
        var warned = new List<(Piece, long)>();
        var fell = new List<BrokenEvent>();
        s.Unstable += (p, due) => warned.Add((p, due));
        s.Broken += fell.Add;
        Assert.Equal(BuildResult.Ok, s.Place(seventh, wood, flags: NoSupport));
        s.Step();
        Assert.Equal((seventh, s.StepCount + s.CollapseDelay), Assert.Single(warned));
        Assert.True(s.IsUnstable(seventh));
        Steps(s, s.CollapseDelay - 1);
        Assert.Equal(wood, w.GetSolid(seventh.Cell));
        s.Step();
        Assert.Equal(MaterialTable.Air, w.GetSolid(seventh.Cell));
        Assert.Equal(BreakCause.Collapse, Assert.Single(fell).Cause);
        Steps(s, 20);
        for (int x = 3; x <= 8; x++) Assert.Equal(wood, w.GetSolid(new(x, 3, 4)));
        Assert.True(s.Idle);
    }

    [Fact]
    public void ABridgeLosingOneColumnDropsWhatIsBeyondItsSpanAndEveryUnitOfDebrisIsAccountedFor()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = Id(w, "stone"), brick = Id(w, "brick"), rubble = Id(w, "rubble");
        w.SetSolidBox(new(0, 0, 0), new(24, 0, 8), stone);
        var sim = new Simulation(w);
        var s = sim.Structure;
        s.Enabled = true;
        Column(w, 2, 4, 3, stone);
        Column(w, 11, 4, 3, stone);
        // Brick spans 4: 8 between two columns, built from both ends towards the middle.
        foreach (int x in new[] { 3, 10, 4, 9, 5, 8, 6, 7 }) Assert.Equal(BuildResult.Ok, s.Place(Piece.Block(new(x, 3, 4)), brick));
        for (int i = 0; i < 120; i++) sim.Step();
        Assert.Equal(0, s.BrokenCount);

        var fell = new List<Piece>();
        s.Broken += e => { if (e.Cause == BreakCause.Collapse) fell.Add(e.Piece); };
        Assert.True(s.Break(Piece.Block(new(11, 3, 4)))); // the top of one column: 255 rubble
        for (int i = 0; i < 60 * 20; i++) sim.Step();

        Assert.Equal(new[] { 7, 8, 9, 10 }, fell.Select(p => p.Cell.X));
        for (int x = 3; x <= 6; x++) Assert.Equal(brick, w.GetSolid(new(x, 3, 4)));
        Assert.Equal(5, s.BrokenCount);
        Assert.Equal(5 * 255, s.DebrisPlaced + s.DebrisLost);
        Assert.Equal(0, s.DebrisLost);
        Assert.Equal(5 * 255, TotalFill(w, rubble)); // fallen and settled, nothing lost on the way
        Assert.Equal(0, sim.Materials.AwakeCount);
        Assert.True(s.Idle);
        for (int x = 7; x <= 10; x++) Assert.True(w.GetFill(new(x, 1, 4)).Amt > 0); // it lies under where it hung
    }

    [Fact]
    public void ARoofFallsWhenItsLastWallGoesAndOnlySoManyPiecesAStepFromTheBottomUp()
    {
        var (w, s) = Ground();
        ushort brick = Id(w, "brick"), wood = Id(w, "wood");
        // A room of 5 × 5 with brick walls two high and a wooden roof.
        void Wall(Action<Piece> each)
        {
            for (int i = 2; i <= 6; i++)
            for (int y = 1; y <= 2; y++)
            {
                each(Piece.Face(new(2, y, i), Axis.X));
                each(Piece.Face(new(7, y, i), Axis.X));
                each(Piece.Face(new(i, y, 2), Axis.Z));
                each(Piece.Face(new(i, y, 7), Axis.Z));
            }
        }
        Wall(p => Assert.Equal(BuildResult.Ok, s.Place(p, brick)));
        for (int x = 2; x <= 6; x++)
        for (int z = 2; z <= 6; z++)
            Assert.Equal(BuildResult.Ok, s.Place(Piece.Face(new(x, 3, z), Axis.Y), wood));
        Steps(s, 20);
        Assert.Equal(0, s.UnstableCount);

        // Three walls gone: the roof hangs on the fourth, five cells out. Wood spans six.
        Wall(p => { if (!(p.Part == PiecePart.FaceX && p.Cell.X == 7)) Assert.Equal(BuildResult.Ok, s.Remove(p)); });
        Steps(s, 20);
        Assert.Equal(0, s.BrokenCount);

        // The last wall taken away: 25 pieces of roof with nothing under them.
        var order = new List<Piece>();
        s.Broken += e => order.Add(e.Piece);
        s.MaxCollapsesPerStep = 10;
        Wall(p => { if (p.Part == PiecePart.FaceX && p.Cell.X == 7) Assert.Equal(BuildResult.Ok, s.Remove(p)); });
        s.Step();
        Assert.Equal(25, s.UnstableCount);
        Steps(s, s.CollapseDelay - 1);
        Assert.Empty(order);
        s.Step();
        Assert.Equal(10, order.Count);
        s.Step();
        Assert.Equal(20, order.Count);
        s.Step();
        Assert.Equal(25, order.Count);
        Assert.Equal(order.OrderBy(p => p).ToList(), order); // by Y, then Z, then X
        Steps(s, 3);
        Assert.True(s.Idle);
        Assert.Equal(0, s.UnstableCount);
    }

    [Fact]
    public void ShoringUpInTimeSavesAPiece()
    {
        var (w, s) = Ground();
        ushort wood = Id(w, "wood"), stone = Id(w, "stone");
        var floating = Piece.Block(new(10, 3, 4));
        var steadied = new List<Piece>();
        s.Steadied += steadied.Add;
        Assert.Equal(BuildResult.Ok, s.Place(floating, wood, flags: NoSupport));
        Steps(s, 3);
        Assert.True(s.IsUnstable(floating));

        Assert.Equal(BuildResult.Ok, s.Place(Piece.Block(new(10, 1, 4)), stone));
        Assert.Equal(BuildResult.Ok, s.Place(Piece.Block(new(10, 2, 4)), stone));
        s.Step();
        Assert.Equal(floating, Assert.Single(steadied));
        Steps(s, 30);
        Assert.Equal(wood, w.GetSolid(floating.Cell));
        Assert.Equal(0, s.BrokenCount);
    }

    [Fact]
    public void ProtectedCellsNeverFallAndHoldUpTheirNeighbours()
    {
        var (w, s) = Ground();
        ushort wood = Id(w, "wood");
        var hook = new Int3(10, 5, 4);
        s.Protect(hook);
        Assert.Equal(BuildResult.Protected, s.Place(Piece.Block(hook), wood));
        Assert.Equal(BuildResult.Ok, s.Place(Piece.Block(hook), wood, flags: BuildFlags.IgnoreProtection));
        Assert.Equal(BuildResult.Ok, s.Place(Piece.Block(new(11, 5, 4)), wood)); // held by the hook
        Assert.Equal(BuildResult.Ok, s.Place(Piece.Block(new(10, 4, 4)), wood)); // hanging from it
        Steps(s, 30);
        Assert.Equal(0, s.BrokenCount);

        s.Protect(hook, false);
        Steps(s, 30);
        Assert.Equal(3, s.BrokenCount);
    }

    [Fact]
    public void GroundLevelMakesAnyMaterialFirm()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort brick = Id(w, "brick");
        w.SetSolidBox(new(0, 0, 0), new(6, 0, 6), brick);
        Column(w, 3, 3, 4, brick);
        var s = new StructureSim(w) { Enabled = true, GroundY = 0 };
        s.RecheckBox(new(0, 0, 0), new(6, 5, 6));
        Steps(s, 30);
        Assert.Equal(0, s.BrokenCount);

        // Without it a world of brick alone has nothing firm in it: everything checked comes down.
        s.GroundY = null;
        s.RecheckBox(new(0, 0, 0), new(6, 5, 6));
        Steps(s, 30);
        Assert.Equal(49 + 4, s.BrokenCount);
    }

    [Fact]
    public void PiecesFarFromTheEditAreFoundWhenTheyDependedOnIt()
    {
        var table = MaterialTable.CreateDefault();
        ushort weak = table.Add(new MaterialDef("weak", MaterialKind.Solid, 1, 1, 1) { Span = 4 });
        ushort strong = table.Add(new MaterialDef("strong", MaterialKind.Solid, 1, 1, 1) { Span = 12 });
        var (w, s) = Ground(table: table);
        Column(w, 0, 4, 2, table.Id("stone"));
        Column(w, 8, 4, 2, table.Id("stone"));
        Assert.Equal(BuildResult.Ok, s.Place(Piece.Block(new(7, 2, 4)), strong));
        foreach (int x in new[] { 1, 2, 3, 4, 6, 5 }) Assert.Equal(BuildResult.Ok, s.Place(Piece.Block(new(x, 2, 4)), weak));
        Steps(s, 20);
        Assert.Equal(0, s.BrokenCount);

        // The piece next to the lost column is strong enough to hang on; the weak ones behind it are not.
        Assert.True(s.Break(Piece.Block(new(8, 2, 4))));
        s.Step();
        Assert.False(s.IsUnstable(Piece.Block(new(7, 2, 4))));
        Assert.True(s.IsUnstable(Piece.Block(new(6, 2, 4))));
        Assert.True(s.IsUnstable(Piece.Block(new(5, 2, 4))));
        Assert.False(s.IsUnstable(Piece.Block(new(4, 2, 4))));
        Steps(s, 40);
        for (int x = 1; x <= 4; x++) Assert.Equal(weak, w.GetSolid(new(x, 2, 4)));
        for (int x = 5; x <= 7; x++) Assert.Equal(MaterialTable.Air, w.GetSolid(new(x, 2, 4))); // the strong one went once it was cut off
    }

    [Fact]
    public void ATowerFallsAsOneWhenItsFootIsKnockedOut()
    {
        var (w, s) = Ground();
        ushort wood = Id(w, "wood");
        for (int y = 1; y <= 10; y++) Assert.Equal(BuildResult.Ok, s.Place(Piece.Block(new(5, y, 4)), wood));
        Assert.Equal(0, s.SupportDistance(Piece.Block(new(5, 10, 4))));
        Assert.True(s.DamageCell(new(5, 1, 4), 60, DamageKind.Blunt).Broke);
        s.Step();
        Assert.Equal(9, s.UnstableCount);
        Steps(s, s.CollapseDelay);
        Assert.Equal(10, s.BrokenCount);
        s.Step();
        Assert.True(s.Idle);
    }

    [Fact]
    public void WithSupportOffNothingFallsAndNothingIsRemembered()
    {
        var (w, s) = Ground(enabled: false);
        ushort wood = Id(w, "wood");
        Assert.Equal(BuildResult.Ok, s.Place(Piece.Block(new(5, 6, 4)), wood)); // mid air, and nobody minds
        for (int y = 1; y <= 4; y++) w.SetSolid(new(8, y, 4), wood);
        Assert.True(s.Break(Piece.Block(new(8, 1, 4))));
        s.Recheck(new(8, 2, 4));
        Assert.Equal(0, s.PendingChecks);
        Assert.True(s.Idle);
        Steps(s, 50);
        Assert.Equal(1, s.BrokenCount);
        Assert.Equal(wood, w.GetSolid(new(5, 6, 4)));
        Assert.Equal(0, s.LastPassPieces);

        // Turned on, only what is handed over is looked at.
        s.Enabled = true;
        Steps(s, 20);
        Assert.Equal(1, s.BrokenCount);
        s.Recheck(new(8, 2, 4));
        Steps(s, 20);
        Assert.Equal(4, s.BrokenCount);
        Assert.Equal(wood, w.GetSolid(new(5, 6, 4)));
    }

    [Fact]
    public void TheSameCollapseHappensTheSameWayEveryTime()
    {
        (byte[] Save, List<string> Log) Once()
        {
            var w = new World(MaterialTable.CreateDefault());
            ushort stone = Id(w, "stone"), brick = Id(w, "brick"), wood = Id(w, "wood");
            w.SetSolidBox(new(0, 0, 0), new(20, 0, 20), stone);
            var sim = new Simulation(w);
            var s = sim.Structure;
            s.Enabled = true;
            var log = new List<string>();
            s.Unstable += (p, due) => log.Add($"{sim.Tick} unstable {p} {due}");
            s.Broken += e => log.Add($"{sim.Tick} broken {e.Piece} {e.Cause} {e.DebrisPlaced}");
            for (int i = 4; i <= 12; i++)
            for (int y = 1; y <= 3; y++)
            {
                w.SetFace(new(4, y, i), Axis.X, brick);
                w.SetFace(new(13, y, i), Axis.X, brick);
                w.SetFace(new(i, y, 4), Axis.Z, brick);
                w.SetFace(new(i, y, 13), Axis.Z, brick);
            }
            for (int x = 4; x <= 12; x++)
            for (int z = 4; z <= 12; z++)
                w.SetFace(new(x, 4, z), Axis.Y, wood);
            for (int y = 4; y <= 6; y++) w.SetSolid(new(8, y, 8), brick);
            for (int y = 1; y <= 5; y++) w.SetSolid(new(16, y, 16), wood);
            for (int i = 0; i < 30; i++) sim.Step();
            s.DamageCell(new(16, 1, 16), 60, DamageKind.Dig);
            s.Explode(new(5, 2, 8), 5, 600);
            s.Explode(new(12, 2, 8), 5, 600);
            for (int i = 0; i < 600; i++) sim.Step();
            using var ms = new MemoryStream();
            WorldSerializer.Save(w, ms);
            return (ms.ToArray(), log);
        }

        var a = Once();
        var b = Once();
        Assert.Contains(a.Log, line => line.Contains("Collapse"));
        Assert.Equal(a.Log, b.Log);
        Assert.Equal(a.Save, b.Save);
    }
}
