using Sim;

namespace Sim.Tests;

/// <summary>Doors, windows, lamps and furniture never float when what held them breaks.</summary>
public class StructureEntityTests
{
    private static (World W, StructureSim S, List<EntityUnseatedEvent> Events) Scene()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(11, 0, 11), w.Materials.Id("stone"));
        var s = new StructureSim(w);
        var events = new List<EntityUnseatedEvent>();
        s.EntityUnseated += events.Add;
        return (w, s, events);
    }

    private static ushort Id(World w, string name) => w.Materials.Id(name);

    [Fact]
    public void ALampGoesWithTheWallItHangsOn()
    {
        var (w, s, events) = Scene();
        ushort brick = Id(w, "brick");
        w.SetFace(new(5, 2, 5), Axis.X, brick);
        w.SetFace(new(5, 1, 5), Axis.X, brick);
        var lamp = w.Entities.SpawnOnFace("lamp", new(5, 2, 5), Axis.X, FaceSide.Positive)!;
        var other = w.Entities.SpawnOnFace("lamp", new(5, 2, 5), Axis.X, FaceSide.Negative)!;
        var removed = new List<Entity>();
        w.Entities.Removed += removed.Add;

        s.Break(Piece.Face(new(5, 1, 5), Axis.X)); // the piece below: nothing to them
        Assert.True(lamp.Alive && other.Alive);
        Assert.Empty(events);

        s.DamageFace(new(5, 2, 5), Axis.X, 1000, DamageKind.Blunt);
        Assert.False(lamp.Alive);
        Assert.False(other.Alive);
        Assert.Equal(new[] { lamp, other }, removed); // through the entity store, in order of id
        Assert.Equal(new[] { UnseatOutcome.Removed, UnseatOutcome.Removed }, events.Select(e => e.Outcome));
        Assert.Equal(0, w.Entities.Count);
        Assert.Equal(2, s.EntitiesUnseated);
    }

    [Fact]
    public void ALampOnTheSideOfABlockGoesWithTheBlockAndAThinWallInFrontOfABlockMayBreak()
    {
        var (w, s, events) = Scene();
        ushort brick = Id(w, "brick");
        // The block is at x = 4; the lamp is in the cell at x = 5, on the face between them.
        w.SetSolid(new(4, 1, 5), brick);
        w.SetFace(new(5, 1, 5), Axis.X, brick);
        var lamp = w.Entities.SpawnOnFace("lamp", new(5, 1, 5), Axis.X, FaceSide.Positive)!;

        s.Remove(Piece.Face(new(5, 1, 5), Axis.X));
        Assert.True(lamp.Alive); // the block behind still holds it
        s.Remove(Piece.Block(new(4, 1, 5)));
        Assert.False(lamp.Alive);
        Assert.Equal(UnseatOutcome.Removed, Assert.Single(events).Outcome);
    }

    [Fact]
    public void ADoorStaysWhileAnyOfItsFrameStandsAndDoesNotStayOnItsSill()
    {
        var (w, s, events) = Scene();
        ushort brick = Id(w, "brick");
        // A wall along x = 5 with a doorway two high at z = 5, a lintel piece above it.
        for (int z = 3; z <= 7; z++)
        for (int y = 1; y <= 3; y++)
            if (!(z == 5 && y <= 2)) w.SetFace(new(5, y, z), Axis.X, brick);
        var door = w.Entities.SpawnOnFace("door", new(5, 1, 5), Axis.X)!;
        var window = w.Entities.SpawnOnFace("window", new(8, 2, 5), Axis.X)!; // in mid air beside nothing: a level designer's slip

        for (int y = 1; y <= 3; y++) s.Break(Piece.Face(new(5, y, 4), Axis.X)); // one jamb
        Assert.True(door.Alive);
        s.Break(Piece.Face(new(5, 3, 5), Axis.X));                              // the lintel
        Assert.True(door.Alive);
        s.Break(Piece.Face(new(5, 1, 6), Axis.X));
        s.Break(Piece.Face(new(5, 3, 6), Axis.X));
        Assert.True(door.Alive);                                                // one piece of the other jamb is left
        Assert.True(w.Entities.FaceBlocksMovement(new FaceRef(new(5, 1, 5), Axis.X)));
        s.Break(Piece.Face(new(5, 2, 6), Axis.X));
        Assert.False(door.Alive);                                               // the ground under it is no frame
        Assert.False(w.Entities.FaceBlocksMovement(new FaceRef(new(5, 1, 5), Axis.X)));
        Assert.NotNull(Nav.FindPath(w, new(4, 1, 5), new(5, 1, 5)));
        Assert.Equal(door, Assert.Single(events).Entity);

        // Only what an edit touches is looked at; a call sweeps up the rest.
        Assert.True(window.Alive);
        s.SettleEntities(new(8, 2, 5));
        Assert.False(window.Alive);
    }

    [Fact]
    public void FurnitureComesDownWithTheFloorAndWhatLayOnItFollows()
    {
        var (w, s, events) = Scene();
        ushort wood = Id(w, "wood");
        for (int x = 2; x <= 6; x++)
        for (int z = 2; z <= 6; z++)
            w.SetFace(new(x, 4, z), Axis.Y, wood);
        var chest = w.Entities.Spawn("chest", new(4, 4, 4))!;
        var key = w.Entities.Spawn("key", new(4, 5, 4))!;      // lying on the chest
        var spare = w.Entities.Spawn("key", new(5, 4, 4))!;    // lying on the floor beside it
        var inside = w.Entities.Create("key");
        Assert.True(w.Entities.PutInto(chest, inside));

        s.Break(Piece.Face(new(5, 4, 4), Axis.Y));
        Assert.Equal(new Int3(5, 1, 4), spare.Cell);
        Assert.Equal(new Int3(4, 4, 4), chest.Cell);

        s.Break(Piece.Face(new(4, 4, 4), Axis.Y));
        Assert.Equal(new Int3(4, 1, 4), chest.Cell);
        Assert.Equal(new Int3(4, 2, 4), key.Cell);
        Assert.True(inside.Alive);
        Assert.Equal(EntityPlacement.Contained, inside.Placement);
        Assert.Equal(new[]
        {
            new EntityUnseatedEvent(spare, UnseatOutcome.Fell, new(5, 4, 4), new(5, 1, 4)),
            new EntityUnseatedEvent(chest, UnseatOutcome.Fell, new(4, 4, 4), new(4, 1, 4)),
            new EntityUnseatedEvent(key, UnseatOutcome.Fell, new(4, 5, 4), new(4, 2, 4)),
        }, events);
        Assert.Contains(chest, w.Entities.At(new(4, 1, 4)));
        Assert.Empty(w.Entities.At(new(4, 4, 4)));
    }

    [Fact]
    public void WhatFallsOutOfTheWorldIsRemoved()
    {
        var w = new World(MaterialTable.CreateDefault());
        var s = new StructureSim(w);
        var events = new List<EntityUnseatedEvent>();
        s.EntityUnseated += events.Add;
        w.SetSolid(new(0, 5, 0), Id(w, "brick"));
        var chest = w.Entities.Spawn("chest", new(0, 6, 0))!;
        s.Break(Piece.Block(new(0, 5, 0)));
        Assert.False(chest.Alive);
        Assert.Equal(UnseatOutcome.Lost, Assert.Single(events).Outcome);
    }

    [Fact]
    public void ACollapseTakesTheLampsAndTheFurnitureWithIt()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = Id(w, "stone"), wood = Id(w, "wood");
        w.SetSolidBox(new(0, 0, 0), new(11, 0, 11), stone);
        var sim = new Simulation(w);
        var s = sim.Structure;
        s.Enabled = true;
        // A wooden deck on one stone post, a lamp under it, a chest on it.
        for (int y = 1; y <= 3; y++) w.SetSolid(new(5, y, 5), stone);
        for (int x = 4; x <= 6; x++)
        for (int z = 4; z <= 6; z++)
            w.SetFace(new(x, 4, z), Axis.Y, wood);
        var lamp = w.Entities.SpawnOnFace("lamp", new(4, 4, 4), Axis.Y, FaceSide.Negative)!;
        var chest = w.Entities.Spawn("chest", new(6, 4, 6))!;
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.True(lamp.Alive);
        Assert.Equal(1, sim.Lights.Count);

        Assert.True(s.Break(Piece.Block(new(5, 3, 5))));
        for (int i = 0; i < 120; i++) sim.Step();
        Assert.Equal(1 + 9, s.BrokenCount);
        Assert.False(lamp.Alive);
        Assert.Equal(0, sim.Lights.Count);
        Assert.True(chest.Alive);
        Assert.Equal(new Int3(6, 1, 6), chest.Cell);
    }

    [Fact]
    public void NothingIsBuiltThroughAnEntity()
    {
        var (w, s, _) = Scene();
        ushort wood = Id(w, "wood");
        w.SetFace(new(5, 1, 4), Axis.X, wood);
        var chest = w.Entities.Spawn("chest", new(3, 1, 3))!;
        var door = w.Entities.SpawnOnFace("door", new(5, 1, 5), Axis.X)!;
        var lamp = w.Entities.SpawnOnFace("lamp", new(7, 1, 5), Axis.X, FaceSide.Positive)!;

        Assert.Equal(BuildResult.EntityInTheWay, s.Place(Piece.Block(new(3, 1, 3)), wood));
        Assert.Equal(BuildResult.EntityInTheWay, s.Place(Piece.Block(new(3, 1, 3)), wood, CellShape.Slab, BuildFlags.Force));
        Assert.Equal(BuildResult.EntityInTheWay, s.Place(Piece.Face(new(5, 2, 5), Axis.X), wood, flags: BuildFlags.Force)); // the door's upper half
        Assert.Equal(BuildResult.Ok, s.Place(Piece.Face(new(7, 1, 5), Axis.X), wood)); // a wall behind a lamp is welcome
        Assert.True(chest.Alive && door.Alive && lamp.Alive);

        // A blueprint may be planned there and waits for the thing to be moved away.
        Assert.Equal(BuildResult.Ok, s.Plan(Piece.Block(new(3, 1, 3)), wood, out var bp));
        s.Contribute(bp!.Id, 255);
        Assert.Equal(BuildResult.EntityInTheWay, bp.Blocked);
        Assert.True(w.Entities.PlaceInCells(chest, new(8, 1, 8)));
        s.Step();
        Assert.Equal(wood, w.GetSolid(new(3, 1, 3)));
    }
}
