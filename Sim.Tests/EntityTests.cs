using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

public class EntityTests
{
    // ---- placement and index ----

    [Fact]
    public void ACellEntityOccupiesItsFootprintTurnedByItsRotation()
    {
        var w = Floor();
        var store = w.Entities;
        var m = store.Spawn("machine", new(3, 1, 4))!; // 2 x 2 x 3
        Assert.Equal(EntityPlacement.Cells, m.Placement);
        Assert.Equal(new Int3(2, 2, 3), m.Size);
        Assert.Equal(12, store.CellsOf(m).Count);
        Assert.Same(m, store.At(new(3, 1, 4)).Single());
        Assert.Same(m, store.At(new(4, 2, 6)).Single());
        Assert.Empty(store.At(new(5, 1, 4)));
        Assert.Empty(store.At(new(3, 3, 4)));
        Assert.Same(m, store.Get(m.Id));

        // A quarter turn swaps its X and Z extent.
        Assert.True(store.PlaceInCells(m, new(3, 1, 4), rotation: 1));
        Assert.Equal(new Int3(3, 2, 2), m.Size);
        Assert.Same(m, store.At(new(5, 1, 5)).Single());
        Assert.Empty(store.At(new(4, 1, 6)));
        Assert.Equal(12, store.CellsOf(m).Count);

        // Nothing solid goes where it stands, or into rock; a failed placement changes nothing.
        Assert.Null(store.Spawn("machine", new(5, 1, 5)));
        Assert.Null(store.Spawn("altar", new(4, 1, 4)));
        Assert.Null(store.Spawn("altar", new(4, 0, 4)));
        Assert.False(store.PlaceInCells(m, new(3, 0, 4)));
        Assert.Equal(new Int3(3, 1, 4), m.Cell);
        Assert.Equal(1, store.Count);
        // An item may lie in a cell something stands in (on the table).
        Assert.NotNull(store.Spawn("coin", new(4, 2, 4)));

        Assert.True(store.Remove(m));
        Assert.False(m.Alive);
        Assert.Single(store.At(new(4, 2, 4)));
        Assert.Empty(store.At(new(3, 1, 4)));
        Assert.Null(store.Get(m.Id));
        Assert.False(store.Remove(m));
    }

    [Fact]
    public void AFaceEntityCoversItsFacesAndSharesThemOnlyAcrossSides()
    {
        var w = Walled();
        var store = w.Entities;
        var door = Door(w); // one wide, two high
        Assert.Equal(EntityPlacement.Face, door.Placement);
        Assert.Equal(new[] { new FaceRef(new(WallX, 1, DoorZ), Axis.X), new FaceRef(new(WallX, 2, DoorZ), Axis.X) }, store.FacesOf(door));
        Assert.Same(door, store.OnFace(new(WallX, 1, DoorZ), Axis.X).Single());
        Assert.Same(door, store.OnFace(new(WallX, 2, DoorZ), Axis.X).Single());
        Assert.Same(door, store.Between(new(WallX - 1, 2, DoorZ), new(WallX, 2, DoorZ)).Single());
        Assert.Empty(store.OnFace(new(WallX, 3, DoorZ), Axis.X));
        Assert.Empty(store.OnFace(new(WallX, 1, DoorZ), Axis.Z));
        Assert.Empty(store.At(new(WallX, 1, DoorZ))); // it takes up no cell

        // Nothing else fits into a doorway that has a door, on either side.
        Assert.Null(store.SpawnOnFace("door", new(WallX, 2, DoorZ), Axis.X));
        Assert.Null(store.SpawnOnFace("painting", new(WallX, 1, DoorZ), Axis.X, FaceSide.Positive));
        // Two paintings back to back on a wall are fine; two on one side are not.
        var west = store.SpawnOnFace("painting", new(WallX, 2, 8), Axis.X, FaceSide.Negative);
        var east = store.SpawnOnFace("painting", new(WallX, 2, 8), Axis.X, FaceSide.Positive);
        Assert.NotNull(west);
        Assert.NotNull(east);
        Assert.Null(store.SpawnOnFace("painting", new(WallX, 2, 8), Axis.X, FaceSide.Positive));
        Assert.Equal(new[] { west, east }, store.OnFace(new(WallX, 2, 8), Axis.X));

        // Types are either for faces or for cells.
        Assert.Null(store.SpawnOnFace("altar", new(3, 1, 3), Axis.X));
        Assert.Null(store.Spawn("door", new(3, 1, 3)));

        // A floor hatch: two by two faces on the Y axis.
        w.EntityDefs.Add(new EntityDef("hatch") { FaceMounted = true, Size = new(2, 1, 2), BlocksSight = true });
        var hatch = store.SpawnOnFace("hatch", new(4, 4, 4), Axis.Y)!;
        Assert.Equal(4, store.FacesOf(hatch).Count);
        Assert.Same(hatch, store.OnFace(new(5, 4, 5), Axis.Y).Single());
        Assert.False(Perception.HasLineOfSight(w, new Vec3d(4.5, 3.5, 4.5), new Vec3d(4.5, 4.5, 4.5)));
    }

    [Fact]
    public void IdsAreStableAndListsComeInOrderOfId()
    {
        var w = Floor();
        var store = w.Entities;
        var a = store.Spawn("coin", new(2, 1, 2))!;
        var b = store.Spawn("coin", new(2, 1, 2))!;
        var c = store.Spawn("coin", new(2, 1, 2))!;
        Assert.Equal(new[] { 1, 2, 3 }, new[] { a.Id, b.Id, c.Id });

        store.Unplace(a);
        store.PlaceInCells(a, new(2, 1, 2)); // put back last, still listed first
        Assert.Equal(new[] { a, b, c }, store.At(new(2, 1, 2)));
        Assert.Equal(new[] { a, b, c }, store.All);

        store.Remove(b);
        var d = store.Spawn("coin", new(2, 1, 2))!;
        Assert.Equal(4, d.Id); // ids are not handed out twice
        Assert.Equal(new[] { a, c, d }, store.At(new(2, 1, 2)));
    }

    [Fact]
    public void EventsFollowAnEntityThroughItsLife()
    {
        var w = Floor();
        var store = w.Entities;
        var log = new List<string>();
        store.Added += e => log.Add($"added {e} {e.Placement}");
        store.Moved += e => log.Add($"moved {e} {e.Placement}");
        store.StateChanged += (e, key) => log.Add($"state {e} {key}={e.Get(key)}");
        store.Removed += e => log.Add($"removed {e}");

        var chest = store.Spawn("chest", new(3, 1, 3))!;
        var coin = store.Create("coin");
        chest.Set(StateKeys.Open, true);
        chest.Set(StateKeys.Open, true); // no change, no event
        store.PutInto(chest, coin);
        store.PlaceInCells(chest, new(5, 1, 5));
        store.Remove(chest);

        Assert.Equal(new[]
        {
            "added chest#1 Cells", "added coin#2 None", "state chest#1 open=true",
            "moved coin#2 Contained", "moved chest#1 Cells", "removed coin#2", "removed chest#1",
        }, log);
    }

    [Fact]
    public void StateIsATypedBagOnTopOfTheTypesProperties()
    {
        var w = Floor();
        var painting = w.Entities.Create("painting");
        Assert.Empty(painting.State);
        Assert.Equal(EntityValueKind.None, painting.Get("charge").Kind);
        Assert.False(painting.Get("charge").AsBool);
        Assert.Equal(0, painting.Get("charge").AsNumber);
        Assert.Equal("", painting.Get("charge").AsText);

        // Type properties show through until the instance says otherwise.
        Assert.Equal(5000, painting.Get("value").AsNumber);
        Assert.Equal("unknown", painting.Get("artist").AsText);
        painting.Set("artist", "Vermeer");
        painting.Set("value", 2.5e7);
        painting.Set("forged", true);
        Assert.Equal("Vermeer", painting.Get("artist").AsText);
        Assert.Equal(EntityValueKind.Text, painting.Get("artist").Kind);
        Assert.Equal(2.5e7, painting.Get("value").AsNumber);
        Assert.Equal(EntityValueKind.Bool, painting.Get("forged").Kind);
        Assert.Equal(new[] { "artist", "forged", "value" }, painting.State.Keys); // ordered by name

        painting.Set("value", default);
        Assert.Equal(5000, painting.Get("value").AsNumber);
        Assert.Equal(2, painting.State.Count);

        // A type's initial state is copied into each instance.
        var stove = w.Entities.Create("stove");
        Assert.Equal(EntityValueKind.Bool, stove.Get(StateKeys.On).Kind);
        Assert.False(stove.IsOn);
    }

    // ---- in the way ----

    [Fact]
    public void ACellEntityBlocksMovementSightAndSoundAsItsTypeSays()
    {
        var w = Floor();
        Int3 from = new(2, 1, 5), to = new(9, 1, 5);
        var straight = Nav.FindPath(w, from, to)!;
        var eyeA = Perception.EyePosition(w, from);
        var eyeB = Perception.EyePosition(w, to);
        double heard = Sound.HearingAt(w, new(4, 1, 5), 20, new(8, 1, 5));

        var m = w.Entities.Spawn("machine", new(5, 1, 4))!; // x 5..6, y 1..2, z 4..6
        Assert.False(Nav.IsStandable(w, new(5, 1, 5)));
        Assert.False(Nav.IsStandable(w, new(6, 1, 6)));
        var round = Nav.FindPath(w, from, to)!;
        Assert.NotEqual(straight, round);
        Assert.DoesNotContain(round, c => w.Entities.At(c).Count > 0);
        Assert.Null(Nav.FindPath(w, from, new(5, 1, 5)));
        Assert.False(Perception.HasLineOfSight(w, eyeA, eyeB));
        Assert.False(Perception.HasLineOfSight(w, eyeB, eyeA));
        Assert.True(Sound.HearingAt(w, new(4, 1, 5), 20, new(8, 1, 5)) < heard);

        w.Entities.Remove(m);
        Assert.Equal(straight, Nav.FindPath(w, from, to));
        Assert.True(Perception.HasLineOfSight(w, eyeA, eyeB));
        Assert.Equal(heard, Sound.HearingAt(w, new(4, 1, 5), 20, new(8, 1, 5)));

        // Something hanging at head height blocks the cell below it for walking.
        w.EntityDefs.Add(new EntityDef("beam") { BlocksMovement = true });
        w.Entities.Spawn("beam", new(5, 2, 5));
        Assert.False(Nav.IsStandable(w, new(5, 1, 5)));
    }

    [Fact]
    public void AWorldWithoutEntitiesIsExactlyAsBefore()
    {
        // Two identical worlds; one has had every kind of entity come and go.
        var plain = Walled();
        var used = Walled();
        Assert.Null(plain.Blockers);

        var door = Door(used);
        var machine = used.Entities.Spawn("machine", new(4, 1, 8))!;
        Assert.NotNull(used.Blockers);
        used.Entities.Remove(door);
        used.Entities.Remove(machine);
        Assert.Null(used.Blockers);
        // Things that block nothing never switch the checks on at all.
        used.Entities.Spawn("coin", new(4, 1, 4));
        used.Entities.SpawnOnFace("switch", new(WallX, 2, 3), Axis.X, FaceSide.Negative);
        Assert.Null(used.Blockers);

        Int3 from = new(3, 1, 12), to = new(16, 1, 2);
        Assert.Equal(Nav.FindPath(plain, from, to), Nav.FindPath(used, from, to));
        var eye = Perception.EyePosition(plain, new Int3(7, 1, 6));
        Assert.Equal(
            Perception.VisibleCells(plain, eye, 1.0, 2.0, 14),
            Perception.VisibleCells(used, eye, 1.0, 2.0, 14));
        Assert.Equal(
            Sound.EmitSound(plain, new Int3(8, 1, 6), 15).Cells().ToList(),
            Sound.EmitSound(used, new Int3(8, 1, 6), 15).Cells().ToList());

        // And a simulation on such a world runs the same course.
        string Run(World w)
        {
            var sim = NewSim(w);
            ushort snow = w.Materials.Id("snow");
            for (int x = 12; x < 16; x++) w.SetFill(new(x, 1, 8), snow, 180);
            var a = sim.Spawn("a", new(3, 1, 3));
            var b = sim.Spawn("b", new(4, 1, 12));
            sim.OrderMove(a, new(15, 1, 15));
            sim.OrderShovel(b, new(13, 1, 8));
            var log = new System.Text.StringBuilder();
            sim.Scooped += (who, amount) => log.Append($"{sim.Tick}:{amount} ");
            for (int i = 0; i < 900; i++) sim.Step();
            return $"{a.X:R},{a.Z:R} {b.X:R},{b.Z:R} {b.Facing:R} {w.GetFill(new(13, 1, 8))} {log}";
        }
        string course = Run(plain);
        Assert.Contains(":", course); // there was shovelling
        Assert.Equal(course, Run(used));
    }

    // ---- interaction ----

    [Fact]
    public void AnOrderedInteractionWalksUpTakesItsTimeAndIsReported()
    {
        var w = Floor();
        var sim = NewSim(w);
        var agent = sim.Spawn("a", new(2, 1, 5));
        var chest = w.Entities.Spawn("chest", new(8, 1, 5))!;
        var seen = new List<string>();
        sim.Interacted += (who, what, verb) => seen.Add($"{who.Name} {verb} {what}");

        Assert.False(sim.OrderInteract(agent, chest, "eat")); // not a verb of chests
        Assert.True(sim.OrderInteract(agent, chest, VerbNames.Open));
        Assert.True(sim.ActionInProgress);
        int ticks = 0, working = 0;
        while (sim.ActionInProgress && ticks++ < 5000)
        {
            if (agent.Working) working++;
            sim.Step();
        }

        Assert.True(chest.IsOpen);
        Assert.Equal(new Int3(7, 1, 5), agent.Cell); // the nearest cell beside it
        Assert.Equal(Math.PI / 2, agent.Facing, 6); // turned towards it
        Assert.InRange(working, 23, 25); // 0.4 s at 60 ticks a second
        Assert.Equal(new[] { "a open chest#1" }, seen);
        Assert.False(agent.Working);

        // A verb that is refused ends the order without a report.
        Assert.True(sim.OrderInteract(agent, chest, VerbNames.Open)); // already open
        Settle(sim);
        Assert.Single(seen);

        // An agent that may not work does not start, and stops if told so on the way.
        agent.CanWork = false;
        Assert.False(sim.OrderInteract(agent, chest, VerbNames.Close));
        Assert.Equal(InteractResult.CannotWork, sim.Interact(agent, chest, VerbNames.Close));
        agent.CanWork = true;
        Assert.True(sim.OrderInteract(agent, chest, VerbNames.Close));
        agent.CanWork = false;
        Settle(sim);
        Assert.True(chest.IsOpen);

        // Moving on cancels an order; so does the entity disappearing.
        agent.CanWork = true;
        sim.Teleport(agent, new(2, 1, 5));
        Assert.True(sim.OrderInteract(agent, chest, VerbNames.Close));
        Assert.True(sim.OrderMove(agent, new(2, 1, 9)));
        Assert.Null(agent.InteractTarget);
        Assert.True(sim.OrderInteract(agent, chest, VerbNames.Close));
        w.Entities.Remove(chest);
        Settle(sim);
        Assert.Single(seen);
        Assert.False(sim.OrderInteract(agent, chest, VerbNames.Close));
    }

    [Fact]
    public void AGameRegistersItsOwnVerbsWithoutTheFoundationKnowingThem()
    {
        var w = Floor();
        var sim = NewSim(w);
        var agent = sim.Spawn("a", new(2, 1, 5));
        var altar = w.Entities.Spawn("altar", new(6, 1, 5))!;
        var candle = w.Entities.Create("coin");
        w.Entities.GiveTo(agent, candle);

        // The "game": praying at an altar counts up, and uses up an offering if one is given.
        sim.Verbs.Register("pray", (s, who, target, with) =>
        {
            if (!who.Name.StartsWith('a')) return false;
            target.Set("prayers", target.Get("prayers").AsNumber + 1);
            if (with != null) s.Entities.Remove(with);
            return true;
        });
        var seen = new List<string>();
        sim.Interacted += (who, what, verb) => seen.Add(verb);

        Assert.True(sim.OrderInteract(agent, altar, "pray", candle));
        Settle(sim);
        Assert.Equal(1, altar.Get("prayers").AsNumber);
        Assert.False(candle.Alive);
        Assert.Equal(InteractResult.Done, sim.Interact(agent, altar, "pray"));
        Assert.Equal(2, altar.Get("prayers").AsNumber);
        var heathen = sim.Spawn("b", new(6, 1, 4));
        Assert.Equal(InteractResult.Refused, sim.Interact(heathen, altar, "pray"));

        // A verb the type lists but nobody registered just happens: the game hears of it.
        Assert.Equal(InteractResult.Done, sim.Interact(agent, altar, "inspect"));
        Assert.Equal(new[] { "pray", "pray", "inspect" }, seen);
        // A verb the type does not list is not on offer, registered or not.
        Assert.Equal(InteractResult.UnknownVerb, sim.Interact(agent, w.Entities.Spawn("chest", new(5, 1, 6))!, "pray"));

        // A handler for one type takes precedence over the general one.
        sim.Verbs.Register("altar", VerbNames.Use, (_, _, target, _) =>
        {
            target.Set("used", true);
            return true;
        });
        sim.Verbs.Register(VerbNames.Use, (_, _, _, _) => false);
        Assert.Equal(InteractResult.Done, sim.Interact(agent, altar, VerbNames.Use));
        Assert.True(altar.Get("used").AsBool);
    }

    [Fact]
    public void ASwitchIsWorkedFromItsOwnSideOfTheWall()
    {
        var w = Walled();
        var sim = NewSim(w);
        var lever = w.Entities.SpawnOnFace("switch", new(WallX, 2, 3), Axis.X, FaceSide.Positive)!; // on the east side
        var west = sim.Spawn("west", new(WallX - 1, 1, 3));
        var east = sim.Spawn("east", new(18, 1, 12));

        Assert.Equal(new[] { new Int3(WallX, 2, 3), new Int3(WallX, 1, 3), new Int3(WallX, 3, 3) }, sim.InteractionSpots(lever));
        Assert.Equal(InteractResult.OutOfReach, sim.Interact(west, lever, VerbNames.Toggle));
        Assert.True(sim.OrderInteract(east, lever, VerbNames.Toggle));
        Settle(sim);
        Assert.True(lever.IsOn);
        Assert.Equal(new Int3(WallX, 1, 3), east.Cell);
        Assert.Equal(-Math.PI / 2, east.Facing, 6); // facing the wall, -X
        Assert.Equal(InteractResult.Done, sim.Interact(east, lever, VerbNames.Toggle));
        Assert.False(lever.IsOn);

        // From the other side there is no reaching it; with the only spot taken... the west agent
        // walks round through the doorway once the spot is free.
        sim.Teleport(east, new(18, 1, 12));
        Assert.True(sim.OrderInteract(west, lever, VerbNames.Toggle));
        Settle(sim);
        Assert.True(lever.IsOn);
        Assert.Equal(new Int3(WallX, 1, 3), west.Cell);
    }

    [Fact]
    public void InTurnModeInteractingCostsTheVerbsActionPoints()
    {
        var w = Floor();
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(2, 1, 5));
        var b = sim.Spawn("b", new(9, 1, 9));
        var chest = w.Entities.Spawn("chest", new(5, 1, 5))!;
        var altar = w.Entities.Spawn("altar", new(2, 1, 7))!;
        var far = w.Entities.Spawn("chest", new(20, 1, 20))!;
        sim.EnterTurnMode();

        // Only the agent whose turn it is.
        Assert.False(sim.OrderInteract(b, chest, VerbNames.Open));
        Assert.Equal(InteractResult.NotYourTurn, sim.Interact(b, chest, VerbNames.Open));

        // Walk two cells (4 points), open (1 point).
        Assert.True(sim.OrderInteract(a, chest, VerbNames.Open));
        Settle(sim);
        Assert.Equal(new Int3(4, 1, 5), a.Cell);
        Assert.True(chest.IsOpen);
        Assert.Equal(12 - 4 - 1, a.ActionPoints);

        // On the spot: the price is taken at once, and a refusal costs nothing.
        Assert.Equal(InteractResult.Done, sim.Interact(a, chest, VerbNames.Close));
        Assert.Equal(6, a.ActionPoints);
        Assert.Equal(InteractResult.Refused, sim.Interact(a, chest, VerbNames.Close));
        Assert.Equal(6, a.ActionPoints);

        // Too far for this turn: as far as the points go, and no further.
        var why = Reason.None;
        sim.WorkFailed += (_, _, reason) => why = reason;
        Assert.True(sim.OrderInteract(a, far, VerbNames.Open));
        Settle(sim);
        Assert.InRange(a.ActionPoints, 0, 2); // the next step would be a diagonal one
        Assert.Null(a.InteractTarget);
        Assert.False(far.IsOpen);
        Assert.Equal(Reason.NotEnoughPoints, why);
        sim.Teleport(a, new(4, 1, 5));

        // Too dear: praying costs 3.
        sim.EndTurn();
        sim.EndTurn(); // round 2, a again with 12 points
        Assert.Same(a, sim.ActiveAgent);
        Assert.Equal(12, a.ActionPoints);
        Assert.True(sim.OrderInteract(a, altar, "pray")); // to (3, 1, 7): one step, one diagonal, 3 to pray
        Settle(sim);
        Assert.True(sim.CanReach(a, altar));
        int left = a.ActionPoints;
        Assert.InRange(left, 1, 12 - 3 - 3);
        while (a.ActionPoints >= 3) Assert.Equal(InteractResult.Done, sim.Interact(a, altar, "pray"));
        Assert.Equal(InteractResult.NotEnoughPoints, sim.Interact(a, altar, "pray"));
        Assert.False(sim.OrderInteract(a, altar, "pray")); // already beside it and cannot pay
        Assert.Equal(left % 3, a.ActionPoints);
        Assert.Equal(InteractResult.Done, sim.Interact(a, altar, "inspect")); // free

        // The world moved while the agent acted, as for any other action.
        Assert.True(sim.ActionTicks > 0);
    }

    // ---- heat ----

    [Fact]
    public void AStoveHeatsWhileItIsPlacedAndSwitchedOn()
    {
        var w = Floor();
        var sim = NewSim(w);
        var agent = sim.Spawn("a", new(2, 1, 2));
        var stove = w.Entities.Spawn("stove", new(3, 1, 2))!;
        Assert.Equal(0, sim.Air.Thermal.SourceCount);

        Assert.Equal(InteractResult.Done, sim.Interact(agent, stove, VerbNames.Toggle));
        Assert.Equal(1, sim.Air.Thermal.SourceCount);
        for (int i = 0; i < 600; i++) sim.Step();
        Assert.True(w.GetTemperature(new(3, 1, 2)) > 50);

        Assert.True(w.Entities.PlaceInCells(stove, new(6, 1, 6)));
        Assert.Equal(1, sim.Air.Thermal.SourceCount);

        // Sources are not in the save, but the stove is: loading brings the source back.
        SaveAndLoad(w, w);
        Assert.Equal(1, sim.Air.Thermal.SourceCount);
        var loaded = w.Entities.All.Single();
        Assert.True(loaded.IsOn);

        loaded.Set(StateKeys.On, false);
        Assert.Equal(0, sim.Air.Thermal.SourceCount);
        loaded.Set(StateKeys.On, true);
        w.Entities.Remove(loaded);
        Assert.Equal(0, sim.Air.Thermal.SourceCount);
    }

    // ---- determinism ----

    [Fact]
    public void TheSameOrdersGiveTheSameWorldEveryTime()
    {
        string Run()
        {
            var w = Walled();
            var sim = NewSim(w);
            var door = Door(w);
            door.Set(StateKeys.Key, "red");
            door.Set(StateKeys.Locked, true);
            var a = sim.Spawn("a", new(3, 1, 3));
            var b = sim.Spawn("b", new(4, 1, 9));
            var key = w.Entities.Spawn("key", new(6, 1, 2))!;
            key.Set(StateKeys.Key, "red");
            var chest = w.Entities.Spawn("chest", new(15, 1, 8))!;
            for (int i = 0; i < 5; i++) w.Entities.Spawn("coin", new(5 + i, 1, 12));

            var log = new System.Text.StringBuilder();
            sim.Interacted += (who, what, verb) => log.Append($"{sim.Tick} {who.Name} {verb} {what}\n");
            w.Entities.StateChanged += (e, k) => log.Append($"{sim.Tick} {e} {k}\n");

            sim.OrderInteract(a, key, VerbNames.Take);
            foreach (var coin in w.Entities.All.Where(e => e.Def.Name == "coin").ToList())
            {
                sim.OrderInteract(b, coin, VerbNames.Take);
                for (int i = 0; i < 200; i++) sim.Step();
            }
            sim.OrderInteract(a, chest, VerbNames.Open);
            for (int i = 0; i < 900; i++) sim.Step();
            sim.OrderMove(b, new(15, 1, 9));
            for (int i = 0; i < 900; i++) sim.Step();
            foreach (var coin in w.Entities.HeldBy(b).ToList()) sim.Interact(b, chest, VerbNames.Put, coin);

            return $"{log}{Describe(w)}{a.Cell} {a.X:R} {a.Z:R} {b.Cell} {b.X:R} {b.Z:R}";
        }

        string first = Run();
        Assert.Contains("a open chest", first);
        Assert.Contains("Contained", first);
        Assert.Equal(first, Run());
    }
}
