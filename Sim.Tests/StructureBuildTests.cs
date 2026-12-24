using Sim;

namespace Sim.Tests;

/// <summary>Placing and removing through one checked path, and blueprints.</summary>
public class StructureBuildTests
{
    private static Simulation Scene()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(11, 0, 11), w.Materials.Id("stone"));
        return new Simulation(w);
    }

    private static ushort Id(World w, string name) => w.Materials.Id(name);

    private static void WorldSteps(Simulation sim, int n)
    {
        for (int i = 0; i < n * Simulation.MaterialInterval; i++) sim.Step();
    }

    [Fact]
    public void PlacingIsRefusedForEachReasonInTurn()
    {
        var sim = Scene();
        var w = sim.World;
        var s = sim.Structure;
        ushort wood = Id(w, "wood"), snow = Id(w, "snow");
        var free = Piece.Block(new(5, 1, 5));
        var placed = new List<BuiltEvent>();
        s.Placed += placed.Add;

        Assert.Equal(BuildResult.InvalidMaterial, s.CanPlace(free, MaterialTable.Air));
        Assert.Equal(BuildResult.InvalidMaterial, s.CanPlace(free, snow));
        Assert.Equal(BuildResult.InvalidMaterial, s.CanPlace(free, 9999));
        Assert.Equal(BuildResult.InvalidShape, s.CanPlace(Piece.Face(free.Cell, Axis.X), wood, CellShape.Slab));
        Assert.Equal(BuildResult.Occupied, s.CanPlace(Piece.Block(new(5, 0, 5)), wood));

        s.Bounds = (new(0, 0, 0), new(11, 8, 11));
        Assert.Equal(BuildResult.OutOfBounds, s.CanPlace(Piece.Block(new(12, 1, 5)), wood));
        Assert.Equal(BuildResult.OutOfBounds, s.CanPlace(Piece.Block(new(5, 9, 5)), wood));

        s.Protect(new(7, 1, 7));
        Assert.Equal(BuildResult.Protected, s.CanPlace(Piece.Block(new(7, 1, 7)), wood));
        Assert.Equal(BuildResult.Protected, s.CanPlace(Piece.Face(new(8, 1, 7), Axis.X), wood)); // the wall on the protected cell's far side
        Assert.Equal(BuildResult.Ok, s.CanPlace(Piece.Block(new(7, 1, 7)), wood, flags: BuildFlags.IgnoreProtection));

        w.SetFill(new(2, 1, 2), snow, 120);
        Assert.Equal(BuildResult.FillInTheWay, s.CanPlace(Piece.Block(new(2, 1, 2)), wood));
        Assert.Equal(BuildResult.FillInTheWay, s.CanPlace(Piece.Block(new(2, 1, 2)), wood, CellShape.Slab));
        Assert.Equal(BuildResult.Ok, s.CanPlace(Piece.Face(new(2, 1, 2), Axis.Z), wood)); // a thin wall does not mind the snow

        var agent = sim.Spawn("in the way", new(3, 1, 3));
        Assert.Equal(BuildResult.AgentInTheWay, s.CanPlace(Piece.Block(new(3, 1, 3)), wood));               // at the feet
        Assert.Equal(BuildResult.AgentInTheWay, s.CanPlace(Piece.Block(new(3, 2, 3)), wood, CellShape.Slab)); // at the head
        Assert.Equal(BuildResult.AgentInTheWay, s.CanPlace(Piece.Face(new(3, 2, 3), Axis.Y), wood));        // a floor through the middle
        Assert.Equal(BuildResult.Ok, s.CanPlace(Piece.Face(new(3, 1, 3), Axis.Y), wood));                   // a floor under the feet
        Assert.Equal(BuildResult.Ok, s.CanPlace(Piece.Face(new(3, 1, 3), Axis.X), wood));                   // a wall beside
        Assert.Equal(BuildResult.Ok, s.CanPlace(Piece.Block(new(3, 3, 3)), wood));                          // above the head
        Assert.Equal(BuildResult.Ok, s.CanPlace(Piece.Block(new(3, 1, 3)), wood, flags: BuildFlags.IgnoreAgents));
        Assert.NotNull(agent);

        Assert.Empty(placed); // asking changes nothing
        Assert.Equal(BuildResult.Ok, s.Place(free, wood, CellShape.Slab));
        Assert.Equal(new BuiltEvent(free, wood, CellShape.Slab), Assert.Single(placed));
        Assert.Equal((wood, CellShape.Slab), (w.GetSolid(free.Cell), w.GetShape(free.Cell)));
        Assert.Equal(BuildResult.Occupied, s.Place(free, wood));
    }

    [Fact]
    public void ABlockPlacedOverFillBySayingSoWipesItOutAndCountsItAndAHalfBlockKeepsIt()
    {
        var sim = Scene();
        var w = sim.World;
        var s = sim.Structure;
        ushort wood = Id(w, "wood"), snow = Id(w, "snow");
        w.SetFill(new(2, 1, 2), snow, 120);
        w.SetFill(new(4, 1, 4), snow, 70);
        Assert.Equal(BuildResult.Ok, s.Place(Piece.Block(new(2, 1, 2)), wood, flags: BuildFlags.IgnoreFill));
        Assert.Equal(BuildResult.Ok, s.Place(Piece.Block(new(4, 1, 4)), wood, CellShape.Slab, BuildFlags.IgnoreFill));
        Assert.Equal(120, s.FillDestroyed);
        Assert.Equal((byte)0, w.GetFill(new(2, 1, 2)).Amt);
        Assert.Equal((snow, (byte)70), w.GetFill(new(4, 1, 4)));
    }

    [Fact]
    public void RemovingTakesThePieceWholeAndIsRefusedWhenSomebodyStandsOnIt()
    {
        var sim = Scene();
        var w = sim.World;
        var s = sim.Structure;
        ushort wood = Id(w, "wood"), stone = Id(w, "stone");
        var removed = new List<BuiltEvent>();
        s.Removed += removed.Add;
        var block = Piece.Block(new(6, 1, 6));
        s.Place(block, wood);
        s.DamageCell(block.Cell, 10, DamageKind.Dig);

        Assert.Equal(BuildResult.NothingThere, s.Remove(Piece.Block(new(9, 5, 9))));
        s.Protect(block.Cell);
        Assert.Equal(BuildResult.Protected, s.Remove(block));
        s.Protect(block.Cell, false);
        Assert.Equal(BuildResult.Ok, s.Remove(block));
        Assert.Equal(new BuiltEvent(block, wood, CellShape.Full), Assert.Single(removed));
        Assert.Equal(MaterialTable.Air, w.GetSolid(block.Cell));
        Assert.Equal(0, w.GetFill(block.Cell).Amt); // no debris
        Assert.Equal(0, s.DamagedCount);
        Assert.Equal(0, s.BrokenCount);

        sim.Spawn("on it", new(3, 1, 3));
        s.Place(Piece.Face(new(3, 1, 3), Axis.Y), wood);
        Assert.Equal(BuildResult.AgentInTheWay, s.Remove(Piece.Block(new(3, 0, 3))));
        Assert.Equal(BuildResult.AgentInTheWay, s.Remove(Piece.Face(new(3, 1, 3), Axis.Y)));
        Assert.Equal(BuildResult.Ok, s.Remove(Piece.Block(new(4, 0, 3))));
        Assert.Equal(stone, removed[^1].Material);
    }

    [Fact]
    public void NavigationSeesWhatIsBuiltAndRemovedAtOnce()
    {
        var sim = Scene();
        var w = sim.World;
        var s = sim.Structure;
        ushort brick = Id(w, "brick");
        Int3 a = new(2, 1, 5), b = new(9, 1, 5);
        int direct = Nav.FindPath(w, a, b)!.Count;
        for (int z = 0; z <= 11; z++)
        for (int y = 1; y <= 2; y++)
            Assert.Equal(BuildResult.Ok, s.Place(Piece.Face(new(6, y, z), Axis.X), brick));
        Assert.Null(Nav.FindPath(w, a, b));
        Assert.Equal(BuildResult.Ok, s.Remove(Piece.Face(new(6, 1, 5), Axis.X)));
        Assert.Equal(BuildResult.Ok, s.Remove(Piece.Face(new(6, 2, 5), Axis.X)));
        Assert.Equal(direct, Nav.FindPath(w, a, b)!.Count);
    }

    [Fact]
    public void ABlueprintIsBuiltWhenItsMaterialHasBeenBrought()
    {
        var sim = Scene();
        var w = sim.World;
        var s = sim.Structure;
        ushort wood = Id(w, "wood");
        var wall = Piece.Face(new(5, 1, 5), Axis.X);
        var changes = new List<int>();
        var completed = new List<Blueprint>();
        s.BlueprintChanged += bp => changes.Add(bp.Progress);
        s.BlueprintCompleted += completed.Add;

        Assert.Equal(BuildResult.InvalidMaterial, s.Plan(wall, Id(w, "water"), out var none));
        Assert.Null(none);
        Assert.Equal(BuildResult.Occupied, s.Plan(Piece.Block(new(5, 0, 5)), wood, out _));
        Assert.Equal(BuildResult.Ok, s.Plan(wall, wood, out var bp));
        Assert.Equal(BuildResult.AlreadyPlanned, s.Plan(wall, wood, out _));
        Assert.Equal(63, bp!.Required);
        Assert.Same(bp, s.BlueprintAt(wall));
        Assert.Same(bp, s.GetBlueprint(bp.Id));
        Assert.Equal(MaterialTable.Air, w.GetFace(wall.Cell, Axis.X)); // planned is not built

        Assert.Equal(40, s.Contribute(bp.Id, 40));
        Assert.Equal(23, bp.Missing);
        Assert.Equal(0, s.Contribute(bp.Id, -5));
        Assert.Equal(23, s.Contribute(bp.Id, 100)); // only what is missing is taken
        Assert.Equal(wood, w.GetFace(wall.Cell, Axis.X));
        Assert.Same(bp, Assert.Single(completed));
        Assert.Empty(s.Blueprints);
        Assert.Null(s.BlueprintAt(wall));
        Assert.Equal(0, s.Contribute(bp.Id, 10));
        Assert.Equal(new[] { 0, 40 }, changes);

        // Defaults for the other shapes, and a price of one's own.
        s.Plan(Piece.Block(new(8, 1, 8)), wood, out var block);
        s.Plan(Piece.Block(new(9, 1, 8)), wood, out var slab, CellShape.Slab);
        s.Plan(Piece.Block(new(10, 1, 8)), wood, out var dear, required: 1000);
        Assert.Equal((255, 127, 1000), (block!.Required, slab!.Required, dear!.Required));
        Assert.Equal(new[] { block.Id, slab.Id, dear.Id }, s.Blueprints.Select(x => x.Id));

        Assert.Equal(600, s.Contribute(dear.Id, 600));
        Assert.Equal(600, s.Cancel(dear.Id));
        Assert.Equal(0, s.Cancel(dear.Id));
        Assert.Equal(2, s.Blueprints.Count);
    }

    [Fact]
    public void AFinishedBlueprintWaitsUntilItsPlaceIsFree()
    {
        var sim = Scene();
        var w = sim.World;
        var s = sim.Structure;
        ushort wood = Id(w, "wood");
        var spot = Piece.Block(new(4, 1, 4));
        var agent = sim.Spawn("loiterer", spot.Cell);
        Assert.Equal(BuildResult.Ok, s.Plan(spot, wood, out var bp)); // planning does not mind who stands there
        Assert.Equal(255, s.Contribute(bp!.Id, 255));
        Assert.Equal(BuildResult.AgentInTheWay, bp.Blocked);
        Assert.Equal(MaterialTable.Air, w.GetSolid(spot.Cell));
        WorldSteps(sim, 5);
        Assert.Equal(MaterialTable.Air, w.GetSolid(spot.Cell));
        Assert.False(s.Idle);

        Assert.True(sim.OrderMove(agent, new(8, 1, 4)));
        WorldSteps(sim, 40);
        Assert.Equal(wood, w.GetSolid(spot.Cell));
        Assert.Empty(s.Blueprints);
        Assert.True(s.Idle);
    }
}
