using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

public class SpiritTests
{
    private static readonly AgentBody Ghost = new() { Walls = true, Floors = true, Things = true, Floats = true, Traceless = true };

    /// <summary>The walled floor with a second storey of thin floor over all of it at y = 5, held by nothing (nobody asks here).</summary>
    private static World House()
    {
        var defs = Defs();
        defs.Add(new EntityDef("salt") { Properties = new Dictionary<string, EntityValue> { [StateKeys.Ward] = "salt" } });
        defs.Add(new EntityDef("saltline") { FaceMounted = true, Properties = new Dictionary<string, EntityValue> { [StateKeys.Ward] = "salt" } });
        defs.Add(new EntityDef("mirror") { FaceMounted = true, Size = new(2, 2, 1), Properties = new Dictionary<string, EntityValue> { [StateKeys.Mirror] = true } });
        defs.Add(new EntityDef("lens") { Carriable = true, Weight = 1, Properties = new Dictionary<string, EntityValue> { [StateKeys.Reveals] = "ghosts" } });
        defs.Add(new EntityDef("plate") { Senses = new SenseRules { Weight = 30 } });
        defs.Add(new EntityDef("lamp1") { LightRadius = 5, LightIntensity = 220 });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), w.Materials.Id("stone"));
        ushort brick = w.Materials.Id("brick");
        for (int y = 1; y <= 4; y++)
        for (int z = 0; z < Size; z++)
            if (z != DoorZ || y >= 3) w.SetFace(new(WallX, y, z), Axis.X, brick);
        for (int x = 0; x < Size; x++)
        for (int z = 0; z < Size; z++) w.SetFace(new(x, 5, z), Axis.Y, brick);
        return w;
    }

    private static (Simulation Sim, Agent Ghost) Haunted(AgentBody? body = null, Int3? at = null)
    {
        var sim = NewSim(House());
        var g = sim.Spawn("g", at ?? new(8, 1, 12));
        g.Team = 5;
        sim.Spirits.SetBody(g, body ?? Ghost);
        return (sim, g);
    }

    private static void Steps(Simulation sim, int n) { for (int i = 0; i < n; i++) sim.Step(); }

    private static void Walk(Simulation sim, Agent a, Int3 to)
    {
        Assert.True(sim.OrderMove(a, to));
        for (int i = 0; i < 1200 && a.Moving; i++) sim.Step();
        Assert.Equal(to, a.Cell);
    }

    [Fact]
    public void ItPassesWallsAndFloors_AndOthersGoRound()
    {
        var (sim, g) = Haunted();
        var solid = sim.Spawn("s", new(8, 1, 13));
        Int3 beyond = new(12, 1, 12), above = new(12, 5, 12);
        int through = Nav.FindPath(sim.World, g.Cell, beyond, mover: g)!.Count;
        Assert.Equal(5, through);
        Assert.True(Nav.FindPath(sim.World, solid.Cell, new(12, 1, 13), mover: solid)!.Count > 10);
        Walk(sim, g, beyond);
        Assert.Null(Nav.FindPath(sim.World, solid.Cell, above, mover: solid));
        Walk(sim, g, above);
        Walk(sim, g, new(3, 1, 3));
        sim.Spirits.SetBody(g, null);
        Assert.Null(g.Body);
        Assert.True(Nav.FindPath(sim.World, g.Cell, new(12, 1, 3), mover: g)!.Count > 9);
    }

    [Fact]
    public void OnlyWhatItsBodySaysIsOpenToIt()
    {
        var (sim, g) = Haunted(new AgentBody { Things = true });
        var w = sim.World;
        var door = Door(w);
        door.Set(StateKeys.Locked, true);
        // Through the locked door, but through no wall and not off the ground.
        Walk(sim, g, new(12, 1, 5));
        Assert.False(door.IsOpen);
        Assert.False(Nav.CanStep(w, new(9, 1, 12), new(10, 1, 12), mover: g));
        Assert.False(Nav.IsStandable(w, new(12, 2, 5), mover: g));
        sim.Spirits.SetBody(g, new AgentBody { Floats = true });
        Assert.True(Nav.CanStep(w, new(12, 1, 5), new(12, 2, 5), mover: g));
        Assert.False(Nav.CanStep(w, new(12, 3, 5), new(12, 4, 5), mover: g)); // its head would be in the floor above
        // Thick walls: through a block, but there is no way down into the ground.
        w.SetSolidBox(new(14, 1, 0), new(14, 4, Size - 1), w.Materials.Id("stone"));
        sim.Spirits.SetBody(g, Ghost);
        Assert.Equal(5, Nav.FindPath(w, new(12, 1, 5), new(16, 1, 5), mover: g)!.Count);
        w.SetSolidBox(new(12, -3, 5), new(12, -1, 5), w.Materials.Id("stone"));
        Assert.True(Nav.CanStep(w, new(12, 1, 5), new(12, 0, 5), mover: g));
        Assert.False(Nav.CanStep(w, new(12, 0, 5), new(12, -1, 5), mover: g));
    }

    [Fact]
    public void SaltStopsIt_OverAndUnderAndRoundTheCorner_UntilItIsSwept()
    {
        var (sim, g) = Haunted(Ghost with { StoppedBy = ["salt"] }, new(16, 1, 16));
        var w = sim.World;
        // A ring of salt about the cell it is in, open nowhere but in the corners that nobody can cut.
        var ring = new List<Entity>();
        for (int d = -1; d <= 1; d++)
        {
            ring.Add(w.Entities.Spawn("salt", new(16 + d, 1, 14))!);
            ring.Add(w.Entities.Spawn("salt", new(16 + d, 1, 18))!);
            ring.Add(w.Entities.Spawn("salt", new(14, 1, 16 + d))!);
            ring.Add(w.Entities.Spawn("salt", new(18, 1, 16 + d))!);
        }
        // Only over the storey above, which salt down here does not reach.
        Assert.Contains(Nav.FindPath(w, g.Cell, new(3, 1, 16), 60000, mover: g)!, c => c.Y > 4);
        Assert.False(Nav.CanStep(w, new(16, 1, 15), new(16, 1, 14), mover: g));
        Assert.False(Nav.CanStep(w, new(16, 3, 15), new(16, 3, 14), mover: g));
        Assert.False(Nav.CanStep(w, new(15, 1, 15), new(14, 1, 14), mover: g));
        ring[1].Set(StateKeys.Ward, "");
        w.Entities.Remove(ring[0]);
        Assert.True(Nav.CanStep(w, new(15, 1, 15), new(15, 1, 14), mover: g));
        // On a threshold, and by zone and by material.
        w.Entities.SpawnOnFace("saltline", new(6, 1, 6), Axis.X);
        Assert.False(Nav.CanStep(w, new(5, 1, 6), new(6, 1, 6), mover: g));
        Assert.False(Nav.CanStep(w, new(5, 2, 6), new(6, 2, 6), mover: g));
        sim.Spirits.SetBody(g, Ghost with { StoppedBy = ["holy", "brick"] });
        Assert.True(Nav.CanStep(w, new(5, 1, 6), new(6, 1, 6), mover: g));
        w.Zones.Set(new Zone("chapel", [Box3.Of(new(6, 1, 6), new(8, 3, 8))], ["holy"]));
        Assert.False(Nav.CanStep(w, new(5, 1, 6), new(6, 1, 6), mover: g));
        Assert.False(Nav.CanStep(w, new(9, 1, 12), new(10, 1, 12), mover: g)); // the brick wall
    }

    [Fact]
    public void ItKeepsOutOfTheLight_AndGetsOutOfIt()
    {
        var (sim, g) = Haunted(Ghost with { MaxLight = 40 }, new(3, 1, 12));
        sim.Lights.Ambient = 0;
        var lamp = sim.World.Entities.Spawn("lamp1", new(6, 1, 12))!;
        Assert.False(Nav.CanStep(sim.World, new(1, 1, 12), new(6, 1, 11), mover: g));
        var path = Nav.FindPath(sim.World, g.Cell, new(1, 1, 5), mover: g);
        Assert.NotNull(path); // from light into less light it may go
        Assert.True(Nav.FindPath(sim.World, new(1, 1, 5), new(6, 1, 11), 3000, mover: g) == null);
        lamp.Set(StateKeys.On, false);
        Assert.NotNull(Nav.FindPath(sim.World, new(1, 1, 5), new(6, 1, 11), 3000, mover: g));
    }

    private static double Towards(Agent a, Int3 c) => Math.Atan2(c.X + 0.5 - a.X, c.Z + 0.5 - a.Z);

    [Fact]
    public void ItIsSeenOnlyByThoseAndThenAsItsBodySays()
    {
        var (sim, g) = Haunted(Ghost with { Seen = [new SeenIf { By = "medium" }, new SeenIf { Through = "ghosts", Within = 6 }, new SeenIf { MinLight = 200, Strength = 0.5 }] }, new(5, 1, 12));
        sim.Lights.Ambient = 90;
        var ann = sim.Spawn("Ann", new(5, 1, 16));
        ann.Facing = Towards(ann, g.Cell);
        var guard = sim.Spawn("guard", new(6, 1, 16));
        guard.Facing = Towards(guard, g.Cell);
        guard.Team = 1;
        sim.Factions.Set(1, 5, Relation.Hostile);
        var npcs = sim.EnableNpcs();
        var brain = npcs.Add(guard, new NpcArchetype { Name = "guard", Behaviours = [new Idle()] });
        Assert.False(sim.Sight.Sees(ann, g));
        Assert.Equal(0, brain.NoticeabilityOf(g));
        Assert.False(brain.WouldSee(g.Cell, g));
        Steps(sim, 30);
        Assert.Null(brain.Threat);

        sim.Scenario.State.Tag(guard, "medium");
        Assert.True(brain.NoticeabilityOf(g) > 0);
        Assert.Equal(brain.NoticeabilityOf(g), sim.NoticeabilityOf(guard, g));
        Assert.Equal(brain.NoticeabilityOf(g), brain.NoticeabilityAt(g.Cell, g), 9);
        Assert.False(sim.Sight.AnyoneSees(Viewers.Team(0), g));

        var lens = sim.World.Entities.Spawn("lens", new(5, 1, 17))!;
        sim.World.Entities.GiveTo(ann, lens);
        Assert.True(sim.Sight.Sees(ann, g));
        lens.Set(StateKeys.On, false);
        Assert.False(sim.Sight.Sees(ann, g));
        sim.Lights.Ambient = 255;
        Assert.True(sim.Sight.Sees(ann, g));
        Assert.True(sim.Spirits.Hide(g));
        Assert.False(sim.Sight.Sees(ann, g));
        Assert.Equal(0, brain.NoticeabilityOf(g));
        sim.Spirits.Hide(g, false);
        sim.Spirits.SetBody(g, Ghost with { Seen = [] });
        Assert.False(sim.Sight.Sees(ann, g));
    }

    [Fact]
    public void ItIsSeenInAMirrorOnly()
    {
        var (sim, g) = Haunted(Ghost with { Seen = [new SeenIf { InMirror = true }] }, new(8, 1, 14));
        var ann = sim.Spawn("Ann", new(8, 1, 18));
        ann.Facing = Towards(ann, new(9, 1, 16)); // at the wall between them
        Assert.False(sim.Sight.Sees(ann, g));
        var mirror = sim.World.Entities.SpawnOnFace("mirror", new(WallX, 1, 16), Axis.X, FaceSide.Negative)!;
        Assert.NotNull(mirror);
        Assert.True(sim.Sight.Sees(ann, g));
        ann.Facing += Math.PI;
        Assert.False(sim.Sight.Sees(ann, g)); // she looks the other way
        ann.Facing -= Math.PI;
        // From the other side of the wall there is no reflection.
        sim.Teleport(ann, new(12, 1, 18));
        ann.Facing = Towards(ann, new(9, 1, 16));
        Assert.False(sim.Sight.Sees(ann, g));
        sim.Teleport(ann, new(8, 1, 18));
        sim.World.Entities.Remove(mirror);
        Assert.False(sim.Sight.Sees(ann, g));
    }

    [Fact]
    public void ItLeavesNoTraces()
    {
        var (sim, g) = Haunted();
        Assert.Equal(0, sim.FootstepsOf(g));
        Assert.False(g.LeavesTraces);
        Assert.Null(sim.OccupantOf(g.Cell));
        sim.World.Zones.Set(new Zone("plate", [Box3.Of(new(6, 1, 12), new(6, 1, 12))]));
        sim.Scenario.LoadJson("""{ "counters": { "clicks": 0 }, "triggers": [ { "name": "p", "on": { "enter": "plate" }, "if": "not agent.traceless", "do": [ { "add": "clicks" } ] } ] }""");
        var plate = sim.World.Entities.Spawn("plate", new(6, 1, 12))!;
        Walk(sim, g, new(6, 1, 12));
        Steps(sim, 6);
        Assert.False(plate.IsOn);
        Assert.Equal(0, sim.Scenario.State.Counter("clicks"));
        Walk(sim, sim.Spawn("s", new(3, 1, 12)), new(6, 1, 12)); // into the ghost, which is in nobody's way
        Steps(sim, 6);
        Assert.True(plate.IsOn);
        Assert.Equal(1, sim.Scenario.State.Counter("clicks"));
    }

    [Fact]
    public void BoundToAThing_ItStaysNear_AndRestsWhenThatIsBuried()
    {
        var (sim, g) = Haunted();
        var w = sim.World;
        var locket = w.Entities.Spawn("coin", new(5, 1, 12))!;
        w.Zones.Set(new Zone("grave", [Box3.Of(new(20, 1, 20), new(21, 1, 21))]));
        sim.Spirits.SetBody(g, Ghost with { Tie = new Tie { Thing = locket.Id, Reach = 4, RestsIn = "grave", Raises = "at_rest" } });
        sim.Scenario.LoadJson("""{ "flags": { "peace": false }, "triggers": [ { "name": "r", "on": { "event": "at_rest" }, "do": [ { "set": "peace", "to": true } ] } ] }""");
        Assert.Null(Nav.FindPath(w, g.Cell, new(12, 1, 12), mover: g));
        Assert.Equal(new Int3(5, 1, 12), sim.Spirits.HomeOf(g));
        // Carried off, it can only come nearer.
        var ann = sim.Spawn("Ann", new(4, 1, 12));
        w.Entities.GiveTo(ann, locket);
        sim.Teleport(ann, new(20, 1, 12));
        Assert.False(Nav.CanStep(w, new(8, 1, 12), new(7, 1, 12), mover: g));
        Walk(sim, g, new(17, 1, 12));
        int rested = 0;
        sim.Spirits.Rested += a => { rested++; Assert.True(a.Gone); };
        Steps(sim, 12);
        Assert.Equal(0, rested);
        w.Entities.PlaceInCells(locket, new(20, 1, 20));
        Steps(sim, 12);
        Assert.Equal(1, rested);
        Assert.True(g.Gone);
        Assert.True(sim.Scenario.State.Flag("peace"));
    }

    [Fact]
    public void InTurnsItPaysForItsWayAndGoesThroughWalls()
    {
        var (sim, g) = Haunted();
        var ann = sim.Spawn("Ann", new(3, 1, 3));
        g.Initiative = 5;
        sim.EnterTurnMode();
        Assert.Equal(g, sim.ActiveAgent);
        Assert.Contains(new Int3(10, 1, 12), sim.ReachableCells(g).Keys);
        Assert.Contains(new Int3(8, 3, 12), sim.ReachableCells(g).Keys);
        Assert.True(sim.OrderMove(g, new(11, 1, 12)));
        Settle(sim);
        Assert.Equal(new Int3(11, 1, 12), g.Cell);
        Assert.Equal(6, g.ActionPoints);
        Assert.NotNull(ann);
    }

    [Fact]
    public void WhoFloatsNeitherFallsNorRides_AndHoldsUpNoLift()
    {
        var (sim, lift) = MoverTestWorld.Lift();
        var g = sim.Spawn("g", new(6, 1, 5));
        sim.Spirits.SetBody(g, Ghost);
        var ann = sim.Spawn("Ann", new(7, 1, 6));
        Assert.True(sim.Movers.GoTo(lift, "up"));
        for (int i = 0; i < 900 && !(lift.InGrid && lift.CurrentStop == "up"); i++) sim.Step();
        Assert.Equal("up", lift.CurrentStop);
        Assert.Equal(6, ann.Cell.Y);
        Assert.Equal(new Int3(6, 1, 5), g.Cell);
        Assert.Null(sim.Movers.MoverUnder(g));
        Walk(sim, g, new(3, 3, 5)); // in mid air, and it stays there
        Steps(sim, 60);
        Assert.Equal(new Int3(3, 3, 5), g.Cell);
        Walk(sim, g, new(9, 6, 5)); // up by itself, not by the lift
        Assert.Equal("up", lift.CurrentStop);
        sim.Teleport(g, new(3, 3, 5));
        sim.Spirits.SetBody(g, null);
        Steps(sim, 120);
        Assert.Equal(new Int3(3, 1, 5), g.Cell); // solid again, it falls
    }

    [Fact]
    public void ABodyIsInTheSave_AndDamagedOnesAreRefused()
    {
        var (sim, g) = Haunted(Ghost with { StoppedBy = ["salt", "holy"], MaxLight = 99, Seen = [new SeenIf { By = "medium", Within = 5 }, new SeenIf { InMirror = true }], Tie = new Tie { Zone = "z", Raises = "x" } });
        sim.World.Zones.Set(new Zone("z", [Box3.Of(new(1, 1, 1), new(20, 6, 20))]));
        sim.Spawn("solid", new(3, 1, 3));
        sim.Spirits.Hide(g);
        sim.Lights.Ambient = 50;
        Assert.True(sim.OrderMove(g, new(14, 5, 14)));
        Steps(sim, 40);
        var saved = ScenarioKit.Saved(sim.World);
        var into = NewSim(new World(MaterialTable.CreateDefault(), sim.World.Entities.Defs));
        bool asked = false;
        into.World.Loaded += () => { asked = true; Assert.True(into.Spirits.IsHidden(into.Agents[0])); };
        WorldSerializer.LoadInto(into.World, new MemoryStream(saved));
        Assert.True(asked);
        Assert.Equal(saved, ScenarioKit.Saved(into.World));
        Assert.Equal(g.Body!.Seen, into.Agents[0].Body!.Seen);
        Steps(sim, 200); Steps(into, 200);
        Assert.Equal(new Int3(14, 5, 14), into.Agents[0].Cell);
        Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(into.World));
        Assert.InRange(BlockDamage.Try(sim.World, "spirits"), 100, 10000);

        // A game without ghosts has not a byte of it, and a load of one takes the bodies away.
        var plain = NewSim(House()); plain.Spawn("g", new(8, 1, 12)); Steps(plain, 3);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(ScenarioKit.Saved(plain.World)));
        Assert.Null(sim.Agents[0].Body);
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == "spirits");
    }

    [Fact]
    public void WhatABodyCannotBeIsRefused()
    {
        var (sim, g) = Haunted();
        Assert.Throws<ArgumentException>(() => sim.Spirits.SetBody(g, new AgentBody { MaxLight = 300 }));
        Assert.Throws<ArgumentException>(() => sim.Spirits.SetBody(g, new AgentBody { StoppedBy = [""] }));
        Assert.Throws<ArgumentException>(() => sim.Spirits.SetBody(g, new AgentBody { Seen = [new SeenIf { Within = double.NaN }] }));
        Assert.Throws<ArgumentException>(() => sim.Spirits.SetBody(g, new AgentBody { Tie = new Tie { Reach = -1 } }));
        Assert.True(g.Body!.Walls);
    }

    /// <summary>Where there are lifts, ways are looked for by another search; one inside a wall gets out of it there, too.</summary>
    [Fact]
    public void WhoWalksThroughWallsGetsOutOfOneWhereThereAreLifts()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(19, 0, 19), w.Materials.Id("stone"));
        w.SetSolidBox(new(10, 1, 0), new(10, 4, 16), w.Materials.Id("brick"));
        var sim = new Simulation(w) { AllySpacing = false };
        var ghost = sim.Spawn("g", new(7, 1, 5));
        sim.Spirits.SetBody(ghost, new AgentBody { Walls = true, Things = true, Traceless = true });
        sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(2, 2, w.Materials.Id("wood")),
            new MoverPoint[] { new(new(2, 1, 12), "down"), new(new(2, 6, 12), "up") }));
        sim.Step();
        sim.Teleport(ghost, new(10, 1, 5));
        Assert.True(w.IsFullSolid(ghost.Cell));
        Int3 there = new(13, 1, 5);
        Assert.True(sim.OrderMove(ghost, there));
        for (int i = 0; i < 600 && ghost.Moving; i++) sim.Step();
        Assert.Equal(there, ghost.Cell);
    }
}
