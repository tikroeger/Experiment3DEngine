using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Thrown and flying things: the way they take, what they meet, what becomes of them, and what is told.</summary>
public class FlightTests
{
    internal static EntityDefTable FlyingDefs()
    {
        var defs = Defs();
        defs.Add(new EntityDef("stone") { Carriable = true, Weight = 0.5, Flies = new FlightRules { Damage = 30 } });
        defs.Add(new EntityDef("dart") { Carriable = true, FaceMounted = true, Weight = 0.1, Flies = new FlightRules { Gravity = 0, SticksFrom = 10 } });
        defs.Add(new EntityDef("spear") { Carriable = true, FaceMounted = true, Weight = 1, Flies = new FlightRules { Pierces = true, SticksFrom = 50 } });
        defs.Add(new EntityDef("ball") { Carriable = true, Weight = 0.4, Flies = new FlightRules { Bounce = 70 } });
        defs.Add(new EntityDef("vase") { Carriable = true, Weight = 2, Slots = 2, StopsThrown = true, BreaksFrom = 30, Flies = new FlightRules { Noise = 14 } });
        defs.Add(new EntityDef("chair") { BlocksMovement = true, Weight = 6 });
        defs.Add(new EntityDef("lantern") { Carriable = true, Weight = 1, LightRadius = 5 });
        defs.Add(new EntityDef("torch") { Carriable = true, Weight = 1, Burn = Flammability.Torch, BurnsInHand = true });
        return defs;
    }

    internal static Simulation Field(int size = Size, bool walled = false)
    {
        var w = new World(MaterialTables.CreateFlammable(), FlyingDefs());
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        if (walled)
            for (int y = 1; y <= 3; y++)
            for (int z = 0; z < size; z++)
                if (z != DoorZ || y == 3) w.SetFace(new(WallX, y, z), Axis.X, w.Materials.Id("brick"));
        return NewSim(w);
    }

    internal static void Watch(Simulation sim, List<string> told) => sim.Flights.Happened += n => told.Add(
        $"{sim.Tick} {n.Kind} {n.Type} {n.Thing?.Id} by {n.By?.Id} {n.Cause} at {n.Point.X:R} {n.Point.Y:R} {n.Point.Z:R} {n.Cell} s{n.Strength} hit {n.Agent?.Id} {n.StruckType} {n.Struck?.Id} into {n.Into}");

    private static List<FlightNews> News(Simulation sim)
    {
        var news = new List<FlightNews>();
        sim.Flights.Happened += news.Add;
        return news;
    }

    private static void ComeDown(Simulation sim, int most = 3000)
    {
        sim.Step();
        for (int i = 0; i < most && sim.Flights.Count > 0; i++) sim.Step();
        Assert.Equal(0, sim.Flights.Count);
        sim.Step();
    }

    private static Entity Give(Simulation sim, Agent agent, string type)
    {
        var item = sim.Entities.Create(type);
        Assert.True(sim.Entities.GiveTo(agent, item));
        return item;
    }

    [Fact]
    public void A_thrown_stone_lands_in_the_cell_it_was_aimed_at_and_on_the_way_the_preview_showed()
    {
        var sim = Field();
        var a = sim.Spawn("a", new(3, 1, 3));
        foreach (var target in new Int3[] { new(9, 1, 6), new(4, 1, 3), new(3, 1, 13), new(3, 1, 3) })
        {
            var news = News(sim);
            var stone = Give(sim, a, "stone");
            var plan = sim.Flights.PlanThrow(a, stone, target)!;
            Assert.True(plan.Path.Reaches, $"{target}");
            Assert.True(sim.OrderThrow(a, stone, target));
            for (int i = 0; i < 100 && sim.Flights.Count == 0; i++) sim.Step();
            var flight = sim.Flights.Of(stone)!;
            Assert.Equal((a, EntityPlacement.None), (flight.By, stone.Placement));
            var seen = new List<Vec3d> { plan.From, flight.Position }; // it flies from the very tick in which it is thrown
            while (sim.Flights.Count > 0)
            {
                sim.Step();
                if (sim.Flights.Count > 0) seen.Add(flight.Position);
            }
            Assert.Equal(plan.Path.Points.Take(seen.Count), seen);
            Assert.Equal(plan.Path.Points.Count, seen.Count + 1);
            Assert.Equal((EntityPlacement.Cells, plan.Path.Cell), (stone.Placement, stone.Cell));
            Assert.InRange(Math.Max(Math.Abs(stone.Cell.X - target.X), Math.Abs(stone.Cell.Z - target.Z)), 0, 1);
            Assert.Equal(new[] { FlightNewsKind.Launched, FlightNewsKind.Landed }, news.Where(n => n.Thing == stone).Select(n => n.Kind).Where(k => k != FlightNewsKind.HitWall));
        }
    }

    [Fact]
    public void Too_far_is_refused_and_a_wall_in_the_way_is_seen_beforehand()
    {
        var sim = Field(walled: true);
        var a = sim.Spawn("a", new(7, 1, 12));
        var vase = Give(sim, a, "vase");
        Assert.Equal(Reason.OutOfReach, sim.OrderThrow(a, vase, new Int3(7, 1, 12 + 200)).Why);
        Assert.Equal(Reason.MissingItem, sim.OrderThrow(a, sim.Entities.Create("stone"), new Int3(5, 1, 12)).Why);
        for (int y = 4; y < 12; y++)
        for (int z = 0; z < Size; z++) sim.World.SetFace(new(WallX, y, z), Axis.X, sim.World.Materials.Id("brick"));
        var plan = sim.Flights.PlanThrow(a, vase, new Int3(12, 1, 12))!;
        Assert.False(plan.Path.Reaches);
        Assert.Equal(FlightNewsKind.Broke, plan.Path.End);
        Assert.Equal(9, plan.Path.Cell.X);
    }

    [Fact]
    public void Over_a_wall_it_takes_the_high_arc()
    {
        var sim = Field(walled: true);
        var a = sim.Spawn("a", new(7, 1, 12));
        var plan = sim.Flights.PlanThrow(a, Give(sim, a, "stone"), new Int3(13, 1, 12))!;
        Assert.True(plan.Path.Reaches);
        Assert.True(plan.Path.Points.Max(p => p.Y) > 4);
    }

    [Fact]
    public void Somebody_is_hit_and_it_is_told_who_how_hard_and_by_whom()
    {
        var sim = Field();
        sim.Hazards.Define("person", new HazardLimits());
        sim.Hazards.Everyone = "person";
        var hurt = new List<HazardEvent>();
        sim.Hazards.Exposed += hurt.Add;
        var news = News(sim);
        var (a, b) = (sim.Spawn("a", new(3, 1, 3)), sim.Spawn("b", new(8, 1, 3)));
        var stone = Give(sim, a, "stone");
        Assert.Equal(new[] { b }, sim.Flights.PlanThrow(a, stone, b)!.Path.Agents);
        Assert.True(sim.OrderThrow(a, stone, b));
        while (news.Count == 0) sim.Step();
        ComeDown(sim);
        var hit = Assert.Single(news, n => n.Kind == FlightNewsKind.HitAgent);
        Assert.Equal((b, a, stone), (hit.Agent, hit.By, hit.Thing));
        Assert.InRange(hit.Strength, 40, 80); // half a kilogram at eleven metres a second
        var blow = Assert.Single(hurt);
        Assert.Equal((b, HazardKind.Impact, HazardPhase.Struck, hit.Strength, stone, "stone", a), (blow.Agent, blow.Kind, blow.Phase, blow.Strength, blow.Thing, blow.ThingType, blow.By));
        Assert.Equal(7, stone.Cell.X); // it dropped off them
    }

    [Fact]
    public void A_dart_out_of_a_wall_flies_straight_and_sticks_and_a_spear_goes_through_people()
    {
        var sim = Field(walled: true);
        var news = News(sim);
        var dart = sim.Flights.Launch("dart", new Vec3d(1.5, 2.3, 8.5), new Int3(30_000, 0, 0), cause: "darts")!;
        Assert.Equal(new Vec3d(30, 0, 0), dart.Velocity);
        ComeDown(sim);
        Assert.Equal((EntityPlacement.Face, new Int3(WallX, 2, 8), Axis.X, FaceSide.Negative), (dart.Thing.Placement, dart.Thing.Cell, dart.Thing.Axis, dart.Thing.Side));
        Assert.Equal((FlightNewsKind.Stuck, "darts", 2.3), (news[^1].Kind, news[^1].Cause, news[^1].Point.Y));

        // The place is taken: the next one drops.
        var second = sim.Flights.Launch("dart", new Vec3d(1.5, 2.3, 8.5), new Int3(30_000, 0, 0))!.Thing;
        ComeDown(sim);
        Assert.Equal((EntityPlacement.Cells, 1), (second.Placement, second.Cell.Y));

        var people = new[] { sim.Spawn("a", new(4, 1, 8)), sim.Spawn("b", new(6, 1, 8)) };
        news.Clear();
        sim.Flights.Launch("spear", new Vec3d(1.5, 2.2, 8.5), new Int3(25_000, 0, 0));
        ComeDown(sim);
        Assert.Equal(people, news.Where(n => n.Kind == FlightNewsKind.HitAgent).Select(n => n.Agent!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_shut_door_stops_it_and_an_open_one_does_not(bool open)
    {
        var sim = Field(walled: true);
        var door = Door(sim.World);
        door.Set(StateKeys.Open, open);
        var news = News(sim);
        var ball = sim.Flights.Launch("ball", new Vec3d(5.5, 2, DoorZ + 0.5), new Int3(9000, 1000, 0))!.Thing;
        ComeDown(sim);
        Assert.Equal(open, ball.Cell.X >= WallX);
        Assert.Equal(open ? 0 : 1, news.Count(n => n.Kind == FlightNewsKind.HitThing && n.Struck == door));
    }

    [Fact]
    public void A_vase_breaks_where_it_hits_and_when_it_is_hit_and_what_was_in_it_is_left()
    {
        var sim = Field(walled: true);
        var news = News(sim);
        var noises = new List<Noise>();
        sim.NoiseEmitted += noises.Add;
        var vase = sim.Entities.Create("vase");
        var coin = sim.Entities.Create("coin");
        Assert.True(sim.Entities.PutInto(vase, coin));
        sim.Flights.Launch(vase, new Vec3d(6.5, 2, 9.5), new Int3(8000, 0, 0));
        ComeDown(sim);
        Assert.False(vase.Alive);
        Assert.Equal((EntityPlacement.Cells, new Int3(9, 1, 9)), (coin.Placement, new Int3(coin.Cell.X, 1, coin.Cell.Z)));
        var broke = Assert.Single(news, n => n.Kind == FlightNewsKind.Broke);
        Assert.Equal(("vase", (Entity?)null), (broke.Type, broke.Thing));
        Assert.Contains(noises, n => n.Loudness == 14);

        var other = sim.Entities.Spawn("vase", new(5, 1, 15))!;
        sim.Flights.Launch("stone", new Vec3d(2.5, 1.5, 15.5), new Int3(12_000, 500, 0));
        ComeDown(sim);
        Assert.False(other.Alive);
        Assert.Contains(news, n => n.Kind == FlightNewsKind.BrokeThing && n.StruckType == "vase");
    }

    [Fact]
    public void A_pane_that_breaks_lets_it_through_at_half_its_speed_as_the_preview_said()
    {
        var sim = Field();
        for (int y = 1; y <= 3; y++) sim.World.SetFace(new(8, y, 5), Axis.X, sim.World.Materials.Id("glass"));
        var plan = sim.Flights.Preview("stone", new Vec3d(4.5, 2.7, 5.5), new Int3(14_000, 0, 0))!;
        var stone = sim.Flights.Launch("stone", new Vec3d(4.5, 2.7, 5.5), new Int3(14_000, 0, 0))!.Thing;
        ComeDown(sim);
        Assert.Equal(MaterialTable.Air, sim.World.GetFace(new(8, 2, 5), Axis.X));
        Assert.True(stone.Cell.X >= 8);
        Assert.Equal(plan.Cell, stone.Cell);
        // A brick wall holds.
        sim.World.SetFace(new(8, 2, 5), Axis.X, sim.World.Materials.Id("brick"));
        stone = sim.Flights.Launch("stone", new Vec3d(4.5, 2.7, 5.5), new Int3(14_000, 0, 0))!.Thing;
        ComeDown(sim);
        Assert.True(stone.Cell.X < 8);
        Assert.True(sim.Structure.DamageAt(Piece.Face(new(8, 2, 5), Axis.X)) > 0);
    }

    [Fact]
    public void In_water_it_sinks_in_snow_it_stays_and_out_of_the_world_it_is_gone()
    {
        var sim = Field();
        var w = sim.World;
        w.SetSolidBox(new(4, -4, 4), new(6, 0, 6), w.Materials.Id("stone"));
        w.SetSolidBox(new(5, -3, 5), new(5, 0, 5), 0);
        for (int y = -3; y <= 0; y++) w.SetFill(new(5, y, 5), w.Materials.Id("water"), 255);
        w.SetFill(new(9, 1, 5), w.Materials.Id("snow"), 200);
        var news = News(sim);
        var wet = sim.Flights.Launch("vase", new Vec3d(5.5, 6, 5.5), Int3.Zero)!.Thing;
        var cold = sim.Flights.Launch("vase", new Vec3d(9.5, 6, 5.5), Int3.Zero)!.Thing;
        var lost = sim.Flights.Launch("vase", new Vec3d(-3.5, 6, 5.5), Int3.Zero)!.Thing;
        ComeDown(sim);
        Assert.Equal((new Int3(5, -3, 5), new Int3(9, 1, 5), false), (wet.Cell, cold.Cell, lost.Alive));
        Assert.Equal(new[] { "water", "snow" }, news.Where(n => n.Kind == FlightNewsKind.Landed).Select(n => n.Into).OrderDescending());
        Assert.Single(news, n => n.Kind == FlightNewsKind.Lost);
    }

    [Fact]
    public void A_chair_comes_to_stand_where_nobody_is()
    {
        var sim = Field();
        var chair = sim.Entities.Spawn("chair", new(4, 1, 4), 1)!;
        var a = sim.Spawn("a", new(9, 1, 4));
        var flight = sim.Flights.Launch(chair, new Vec3d(4.5, 1.5, 4.5), FlightSim.Aim(new(4.5, 1.5, 4.5), new(9.5, 1.2, 4.5), 8000)!.Value)!;
        ComeDown(sim);
        Assert.Equal((EntityPlacement.Cells, 1), (chair.Placement, chair.Rotation));
        Assert.NotEqual(a.Cell, chair.Cell);
        Assert.False(flight.Thing != chair);
        Assert.Null(sim.Flights.Launch(sim.Entities.Create("door"), new Vec3d(4.5, 1.5, 4.5), Int3.Zero)); // part of a building
        Assert.Null(sim.Flights.Launch("stone", new Vec3d(4.5, 0.5, 4.5), Int3.Zero)); // inside the ground
    }

    [Fact]
    public void In_turn_mode_time_runs_until_it_has_come_down()
    {
        var sim = Field();
        var a = sim.Spawn("a", new(3, 1, 3));
        sim.EnterTurnMode();
        var stone = Give(sim, a, "stone");
        int points = a.ActionPoints;
        Assert.True(sim.OrderThrow(a, stone, new Int3(10, 1, 3)));
        Settle(sim);
        Assert.Equal((EntityPlacement.Cells, points - 2), (stone.Placement, a.ActionPoints));
        long ticks = sim.ActionTicks;
        sim.Step();
        Assert.Equal(ticks, sim.ActionTicks);
        // Something shot by nobody makes the time run as well.
        sim.Flights.Launch("dart", new Vec3d(1.5, 2.5, 8.5), new Int3(20_000, 0, 0));
        Assert.True(sim.ActionInProgress);
        Settle(sim);
        Assert.Equal(0, sim.Flights.Count);
    }

    [Fact]
    public void A_burning_torch_burns_on_in_the_air_and_a_lamp_shines_on_its_way()
    {
        var sim = Field();
        var torch = sim.Entities.Spawn("torch", new(3, 1, 3))!;
        Assert.True(sim.Fire.Ignite(torch));
        var lamp = sim.Entities.Spawn("lantern", new(3, 1, 9))!;
        sim.Flights.Launch(torch, new Vec3d(3.5, 1.5, 3.5), new Int3(5000, 6000, 0));
        sim.Flights.Launch(lamp, new Vec3d(3.5, 1.5, 9.5), new Int3(5000, 6000, 0));
        sim.Lights.Ambient = 0;
        for (int i = 0; i < 40; i++) sim.Step();
        Assert.Equal(2, sim.Flights.Count);
        Assert.True(sim.Fire.IsBurning(torch));
        Assert.True(sim.Shines(lamp));
        Assert.True(sim.Lights.LightAt(sim.Flights.Of(lamp)!.Cell) > sim.Lights.LightAt(new(3, 1, 9)));
        ComeDown(sim);
        Assert.True(sim.Fire.IsBurning(torch));
        Assert.True(sim.Shines(lamp));
    }

    [Fact]
    public void Handlers_may_throw_again_remove_and_fail_and_the_others_still_hear_of_it()
    {
        var sim = Field();
        int launched = 0, heard = 0;
        sim.Flights.Happened += n =>
        {
            if (n.Kind != FlightNewsKind.Landed) return;
            if (launched++ < 3) sim.Flights.Launch(n.Thing!, new Vec3d(5.5, 3, 5.5), new Int3(1000, 0, 0));
            else sim.Entities.Remove(n.Thing!);
            throw new InvalidOperationException("mine");
        };
        sim.Flights.Happened += n => heard += n.Kind == FlightNewsKind.Landed ? 1 : 0;
        sim.Flights.Launch("ball", new Vec3d(5.5, 3, 5.5), new Int3(1000, 0, 0));
        int failed = 0;
        for (int i = 0; i < 2000; i++)
        {
            try { sim.Step(); }
            catch (Exception) { failed++; }
        }
        Assert.Equal((4, 4, 0), (heard, failed, sim.Entities.All.Count(e => e.Def.Name == "ball")));
    }

    [Fact]
    public void Who_catches_it_or_takes_it_out_of_the_air_ends_the_flight()
    {
        var sim = Field();
        var a = sim.Spawn("a", new(3, 1, 3));
        var stone = sim.Flights.Launch("stone", new Vec3d(5.5, 3, 5.5), Int3.Zero)!.Thing;
        sim.Step();
        Assert.True(sim.Entities.GiveTo(a, stone));
        Assert.Equal(0, sim.Flights.Count);
        sim.Flights.Launch(stone, new Vec3d(5.5, 3, 5.5), Int3.Zero, a);
        sim.Entities.Remove(stone);
        Assert.Equal(0, sim.Flights.Count);
        sim.Step();
    }

    [Fact]
    public void A_game_that_throws_nothing_has_no_trace_of_it()
    {
        var sim = Field();
        var a = sim.Spawn("a", new(3, 1, 3));
        sim.OrderMove(a, new(8, 1, 8));
        for (int i = 0; i < 100; i++) sim.Step();
        Assert.DoesNotContain(FlightSim.SystemName, sim.SystemsIn(StepPhase.AfterAgents));
        var before = Bytes(sim.World);
        _ = sim.Flights;
        Assert.Equal(before, Bytes(sim.World));
        Assert.Equal(0, Allocations.Of(() => { for (int i = 0; i < 50; i++) sim.Flights.Step(new StepInfo(1, 1, false)); }));
    }

    internal static byte[] Bytes(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    [Fact]
    public void A_file_saved_in_the_middle_of_a_flight_shows_it_at_once_and_goes_on_the_same()
    {
        var sim = Field();
        var a = sim.Spawn("a", new(3, 1, 3));
        var stone = Give(sim, a, "stone");
        Assert.NotNull(sim.Flights.Launch(stone, new Vec3d(3.5, 2.4, 3.5), new Int3(6000, 5000, 3000), a, "why"));
        for (int i = 0; i < 20; i++) sim.Step();
        var bytes = Bytes(sim.World);
        var world = new World(MaterialTables.CreateFlammable(), FlyingDefs());
        var other = NewSim(world);
        bool seen = false;
        world.Loaded += () => seen = other.Flights.Count == 1;
        WorldSerializer.LoadInto(world, new MemoryStream(bytes));
        Assert.True(seen);
        var (one, two) = (sim.Flights.Of(stone)!, other.Flights.All.Single());
        Assert.Equal((one.Position, one.Velocity, one.Ticks, one.Cause, one.By!.Id), (two.Position, two.Velocity, two.Ticks, two.Cause, two.By!.Id));
        ComeDown(sim);
        ComeDown(other);
        Assert.Equal(Describe(sim.World), Describe(other.World));
    }
}
