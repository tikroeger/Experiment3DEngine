using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

public class DoorTests
{
    private static readonly Int3 West = new(7, 1, DoorZ), East = new(13, 1, DoorZ);

    [Fact]
    public void AClosedDoorBlocksSightAndAnOpenOneDoesNot()
    {
        var w = Walled();
        var from = Perception.EyePosition(w, West);
        var to = Perception.EyePosition(w, East);
        Assert.True(Perception.HasLineOfSight(w, from, to)); // the bare doorway

        var door = Door(w);
        Assert.False(Perception.HasLineOfSight(w, from, to));
        Assert.False(Perception.HasLineOfSight(w, to, from));
        Assert.DoesNotContain(East, Perception.VisibleCells(w, from, 0, 2 * Math.PI, 12));

        door.Set(StateKeys.Open, true);
        Assert.True(Perception.HasLineOfSight(w, from, to));
        Assert.Contains(East, Perception.VisibleCells(w, from, 0, 2 * Math.PI, 12));
    }

    [Fact]
    public void AClosedDoorMufflesSoundByItsOwnAmountAndAnOpenOneNotAtAll()
    {
        var w = Walled();
        // Raise the wall, so that the shortest way round is not over the top of it.
        for (int y = 4; y <= 9; y++)
        for (int z = 0; z < Size; z++)
            w.SetFace(new(WallX, y, z), Axis.X, w.Materials.Id("brick"));
        Int3 source = new(8, 1, DoorZ), listener = new(12, 1, DoorZ);
        Assert.Equal(16, Sound.HearingAt(w, source, 20, listener), 6); // 4 m through the doorway

        var door = Door(w);
        Assert.Equal(10, Sound.HearingAt(w, source, 20, listener), 6); // the door type loses 6
        Assert.Equal(10, Sound.EmitSound(w, source, 20).At(listener), 6);
        Assert.Equal(0, Sound.HearingAt(w, source, 9, listener));

        door.Set(StateKeys.Open, true);
        Assert.Equal(16, Sound.HearingAt(w, source, 20, listener), 6);
    }

    [Fact]
    public void AClosedDoorBlocksLightUntilItIsOpened()
    {
        var w = Walled();
        var door = Door(w);
        using var light = new LightMap(w);
        light.AddLight(new(8, 2, DoorZ), 8, 200);
        Assert.Equal(0, light.LightAt(new(12, 2, DoorZ)));

        door.Set(StateKeys.Open, true);
        Assert.True(light.LightAt(new(12, 2, DoorZ)) > 0);
        door.Set(StateKeys.Open, false);
        Assert.Equal(0, light.LightAt(new(12, 2, DoorZ)));
    }

    [Fact]
    public void AClosedDoorStopsABodyButCountsAsAWayThroughAtAPrice()
    {
        var w = Walled();
        var bare = Nav.FindPath(w, West, East)!;
        var door = Door(w);
        Int3 a = new(WallX - 1, 1, DoorZ), b = new(WallX, 1, DoorZ);

        Assert.True(w.Entities.FaceBlocksMovement(b, Axis.X));
        Assert.True(Nav.CanStep(w, a, b)); // somebody walking there will open it
        Assert.Equal(bare, Nav.FindPath(w, West, East));

        var list = new List<(Int3 Cell, float Cost)>();
        Nav.Neighbours(w, a, list);
        Assert.Equal(2f, list.Single(n => n.Cell == b).Cost); // one for the step, one for the door
        Assert.Equal(Nav.OrthogonalStepPoints + 1, Nav.StepPoints(w, a, b)); // the door's "open" costs 1

        door.Set(StateKeys.Open, true);
        Assert.False(w.Entities.FaceBlocksMovement(b, Axis.X));
        Nav.Neighbours(w, a, list);
        Assert.Equal(1f, list.Single(n => n.Cell == b).Cost);
        Assert.Equal(Nav.OrthogonalStepPoints, Nav.StepPoints(w, a, b));
    }

    [Fact]
    public void ARouteAvoidsAClosedDoorWhenAnOpenWayIsJustAsShort()
    {
        var w = Walled();
        ushort air = MaterialTable.Air;
        // A second doorway two cells along, left empty.
        w.SetFace(new(WallX, 1, DoorZ + 2), Axis.X, air);
        w.SetFace(new(WallX, 2, DoorZ + 2), Axis.X, air);
        var door = Door(w);
        Int3 from = new(8, 1, DoorZ + 1), to = new(11, 1, DoorZ + 1);

        Assert.Contains(new Int3(WallX, 1, DoorZ + 2), Nav.FindPath(w, from, to)!);
        door.Set(StateKeys.Open, true);
        w.Entities.SpawnOnFace("door", new(WallX, 1, DoorZ + 2), Axis.X);
        Assert.Contains(new Int3(WallX, 1, DoorZ), Nav.FindPath(w, from, to)!);
    }

    [Fact]
    public void NobodyCutsACornerThroughAClosedDoor()
    {
        // A door standing free on the floor: nothing but the door is in the way of a diagonal step past its edge.
        var w = Floor();
        var door = w.Entities.SpawnOnFace("door", new(5, 1, 5), Axis.X)!;
        Assert.False(Nav.CanStep(w, new(4, 1, 5), new(5, 1, 6)));
        Assert.False(Nav.CanStep(w, new(4, 1, 4), new(5, 1, 5)));
        Assert.True(Nav.CanStep(w, new(4, 1, 5), new(5, 1, 5)));
        door.Set(StateKeys.Open, true);
        Assert.True(Nav.CanStep(w, new(4, 1, 5), new(5, 1, 6)));
    }

    [Fact]
    public void AnAgentOrderedThroughAClosedDoorOpensItAndArrives()
    {
        var w = Walled();
        var door = Door(w);
        var sim = NewSim(w);
        var agent = sim.Spawn("a", West);
        var changes = new List<string>();
        w.Entities.StateChanged += (e, key) => changes.Add($"{e.Def.Name}.{key}={e.Get(key)}");

        Assert.True(sim.OrderMove(agent, East));
        for (int i = 0; i < 20; i++) sim.Step();
        Assert.False(door.IsOpen); // still on its way to the door
        Settle(sim);

        Assert.Equal(East, agent.Cell);
        Assert.True(door.IsOpen);
        Assert.Equal(new[] { "door.open=true" }, changes);
    }

    [Fact]
    public void ALockedDoorNeedsTheKey()
    {
        var w = Walled();
        var door = Door(w);
        door.Set(StateKeys.Key, "red");
        door.Set(StateKeys.Locked, true);
        var sim = NewSim(w);
        var agent = sim.Spawn("a", West);

        Assert.False(Nav.CanStep(w, new(WallX - 1, 1, DoorZ), new(WallX, 1, DoorZ)));
        Assert.Null(Nav.FindPath(w, West, East));
        Assert.False(sim.OrderMove(agent, East));

        // The wrong key does not help.
        var blue = w.Entities.Create("key");
        blue.Set(StateKeys.Key, "blue");
        Assert.True(w.Entities.GiveTo(agent, blue));
        Assert.False(sim.OrderMove(agent, East));

        // The right one, picked up off the floor, does: the door is unlocked and opened on the way.
        var red = w.Entities.Spawn("key", new(7, 1, DoorZ + 1))!;
        red.Set(StateKeys.Key, "red");
        Assert.True(sim.OrderInteract(agent, red, VerbNames.Take));
        Settle(sim);
        Assert.Equal(EntityPlacement.Held, red.Placement);

        Assert.NotNull(Nav.FindPath(w, West, East, mover: agent));
        Assert.Null(Nav.FindPath(w, West, East)); // still shut for anybody else
        Assert.True(sim.OrderMove(agent, East));
        Settle(sim);
        Assert.Equal(East, agent.Cell);
        Assert.False(door.IsLocked);
        Assert.True(door.IsOpen);
    }

    [Fact]
    public void LockingAndUnlockingAreVerbsThatNeedTheKey()
    {
        var w = Walled();
        var door = Door(w);
        door.Set(StateKeys.Key, "red");
        var sim = NewSim(w);
        var keeper = sim.Spawn("keeper", new(WallX - 1, 1, DoorZ));
        var thief = sim.Spawn("thief", new(WallX, 1, DoorZ));
        var key = w.Entities.Create("key");
        key.Set(StateKeys.Key, "red");
        w.Entities.GiveTo(keeper, key);

        Assert.Equal(InteractResult.Refused, sim.Interact(thief, door, VerbNames.Lock));
        Assert.Equal(InteractResult.Done, sim.Interact(keeper, door, VerbNames.Lock));
        Assert.True(door.IsLocked);
        Assert.Equal(InteractResult.Refused, sim.Interact(keeper, door, VerbNames.Open)); // unlock first
        Assert.Equal(InteractResult.Refused, sim.Interact(thief, door, VerbNames.Unlock));

        // A game can put its own rule in place of keys: here, a skill.
        w.Entities.UnlockRule = (agent, lockable) => agent.Name == "thief" || w.Entities.HasKeyFor(agent, lockable);
        Assert.Equal(InteractResult.Done, sim.Interact(thief, door, VerbNames.Unlock));
        Assert.Equal(InteractResult.Done, sim.Interact(thief, door, VerbNames.Open));
        Assert.True(door.IsOpen);
        Assert.Equal(InteractResult.Refused, sim.Interact(keeper, door, VerbNames.Lock)); // not while it stands open
        Assert.Equal(InteractResult.Done, sim.Interact(keeper, door, VerbNames.Close));
        Assert.False(door.IsOpen);
    }

    [Fact]
    public void AWindowLetsSightThroughButNeitherBodiesNorAllOfTheSound()
    {
        var w = Walled();
        // Glass filling the doorway, top to bottom.
        Assert.NotNull(w.Entities.SpawnOnFace("window", new(WallX, 1, DoorZ), Axis.X));
        Assert.NotNull(w.Entities.SpawnOnFace("window", new(WallX, 2, DoorZ), Axis.X));

        Assert.True(Perception.HasLineOfSight(w, Perception.EyePosition(w, West), Perception.EyePosition(w, East)));
        Assert.False(Nav.CanStep(w, new(WallX - 1, 1, DoorZ), new(WallX, 1, DoorZ)));
        Assert.Null(Nav.FindPath(w, West, East));
        var sim = NewSim(w);
        var agent = sim.Spawn("a", West);
        Assert.False(sim.OrderMove(agent, East));
        Assert.Equal(12, Sound.HearingAt(w, new(8, 1, DoorZ), 20, new(12, 1, DoorZ)), 6); // 16 less the window's 4
    }

    [Fact]
    public void ARoomBehindAClosedDoorIsReachableAndOneBehindALockedDoorIsRefusedQuickly()
    {
        // A small room in the middle of a large floor, with one doorway.
        var w = Floor(96);
        ushort brick = w.Materials.Id("brick");
        for (int y = 1; y <= 2; y++)
        {
            for (int x = 40; x <= 43; x++) { w.SetFace(new(x, y, 40), Axis.Z, brick); w.SetFace(new(x, y, 44), Axis.Z, brick); }
            for (int z = 40; z <= 43; z++) { w.SetFace(new(40, y, z), Axis.X, brick); w.SetFace(new(44, y, z), Axis.X, brick); }
            w.SetFace(new(40, y, 41), Axis.X, MaterialTable.Air);
        }
        var door = w.Entities.SpawnOnFace("door", new(40, 1, 41), Axis.X)!;
        door.Set(StateKeys.Key, "red");
        Int3 outside = new(2, 1, 2), inside = new(42, 1, 42);

        // Closed but not locked: the check that looks for shut-in goals must not refuse it.
        var path = Nav.FindPath(w, outside, inside);
        Assert.NotNull(path);
        Assert.Equal(inside, path![^1]);
        Assert.NotNull(Nav.FindPath(w, inside, outside));

        door.Set(StateKeys.Locked, true);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 20; i++) Assert.Null(Nav.FindPath(w, outside, inside, maxExpanded: int.MaxValue));
        Assert.True(watch.ElapsedMilliseconds < 200, $"20 refused searches took {watch.ElapsedMilliseconds} ms");

        // With the key the same search goes through, in both directions of the check.
        var sim = new Simulation(w);
        var agent = sim.Spawn("a", outside);
        var key = w.Entities.Create("key");
        key.Set(StateKeys.Key, "red");
        w.Entities.GiveTo(agent, key);
        Assert.NotNull(Nav.FindPath(w, outside, inside, mover: agent));
        Assert.True(sim.OrderMove(agent, inside));
        Settle(sim, 20000);
        Assert.Equal(inside, agent.Cell);
        Assert.True(door.IsOpen);
    }

    [Fact]
    public void InTurnModeWalkingThroughAClosedDoorCostsItsOpeningOnTop()
    {
        var w = Walled();
        var door = Door(w);
        var sim = NewSim(w);
        var agent = sim.Spawn("a", new(WallX - 2, 1, DoorZ));
        sim.EnterTurnMode();
        Int3 beyond = new(WallX, 1, DoorZ);

        Assert.Equal(2 * Nav.OrthogonalStepPoints + 1, sim.PathCost(agent, beyond));
        Assert.Equal(5, sim.ReachableCells(agent)[beyond]);
        Assert.True(sim.OrderMove(agent, beyond));
        Settle(sim);
        Assert.Equal(beyond, agent.Cell);
        Assert.True(door.IsOpen);
        Assert.Equal(12 - 5, agent.ActionPoints);

        // Open now, so going back is two plain steps.
        Assert.Equal(2 * Nav.OrthogonalStepPoints, sim.PathCost(agent, new(WallX - 2, 1, DoorZ)));
    }

    [Fact]
    public void InTurnModeALockedDoorIsOutOfReachWithoutTheKeyAndDearerWithIt()
    {
        var w = Walled();
        var door = Door(w);
        door.Set(StateKeys.Key, "red");
        door.Set(StateKeys.Locked, true);
        var sim = NewSim(w);
        var agent = sim.Spawn("a", new(WallX - 1, 1, DoorZ));
        sim.EnterTurnMode();
        Int3 beyond = new(WallX, 1, DoorZ);

        Assert.Null(sim.PathCost(agent, beyond));
        Assert.False(sim.ReachableCells(agent).ContainsKey(beyond));
        Assert.False(sim.OrderMove(agent, beyond));

        var key = w.Entities.Create("key");
        key.Set(StateKeys.Key, "red");
        w.Entities.GiveTo(agent, key);
        Assert.Equal(Nav.OrthogonalStepPoints + 2 + 1, sim.PathCost(agent, beyond)); // unlock 2, open 1
        Assert.True(sim.OrderMove(agent, beyond));
        Settle(sim);
        Assert.Equal(beyond, agent.Cell);
        Assert.Equal(12 - 5, agent.ActionPoints);
    }

    [Fact]
    public void ADoorLockedInAnAgentsFaceTurnsItBack()
    {
        var w = Walled();
        var door = Door(w);
        door.Set(StateKeys.Key, "red");
        var sim = NewSim(w);
        var agent = sim.Spawn("a", new(WallX - 1, 1, DoorZ));
        Assert.True(sim.OrderMove(agent, East));
        sim.Step(); // sets out and opens the door
        Assert.True(door.IsOpen);
        door.Set(StateKeys.Open, false);
        door.Set(StateKeys.Locked, true);
        Settle(sim);
        Assert.Equal(new Int3(WallX - 1, 1, DoorZ), agent.Cell);
        Assert.Equal(agent.Cell.X + 0.5, agent.X, 9);
        Assert.False(door.IsOpen);
    }
}
