using Sim;
using Sim.Levels;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Plates, wires and pedestals; what they set off, when and how often; who knows of it and walks round it.</summary>
public class TrapTests
{
    internal static EntityDefTable Defs()
    {
        var defs = RollingTests.RollingDefs();
        defs.Add(new EntityDef("plate")
        {
            Senses = new SenseRules { Weight = 30 },
            Verbs = new VerbDef[] { new(VerbNames.Disarm, 0.5, 2) },
        });
        defs.Add(new EntityDef("wire") { Senses = new SenseRules { Crossed = true }, Verbs = new VerbDef[] { new(VerbNames.Disarm, 0.5, 2) } });
        defs.Add(new EntityDef("thread") { Size = new(3, 1, 1), Senses = new SenseRules { Crossed = true, Stays = true } });
        defs.Add(new EntityDef("pedestal")
        {
            BlocksMovement = true, Slots = 1, Senses = new SenseRules { Weight = 3 },
            Verbs = new VerbDef[] { new(VerbNames.Put, 0.3, 1) },
        });
        defs.Add(new EntityDef("floor plate") { FaceMounted = true, Senses = new SenseRules { Weight = 30 } });
        defs.Add(new EntityDef("banner") { FaceMounted = true, Carriable = true, Size = new(2, 1, 1), Weight = 2 });
        defs.Add(new EntityDef("eye") { Senses = new SenseRules { Light = 100 } });
        defs.Add(new EntityDef("idol") { Carriable = true, Weight = 4, Verbs = new VerbDef[] { new(VerbNames.Take, 0.3, 1) } });
        defs.Add(new EntityDef("spikes") { InitialState = new Dictionary<string, EntityValue> { ["out"] = false } });
        return defs;
    }

    internal static World Room(int size = Size)
    {
        var w = new World(MaterialTables.CreateFlammable(), Defs());
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        return w;
    }

    private static Simulation New(int size = Size) => new(Room(size));

    private static Entity Put(Simulation sim, string type, Int3 cell, string? name = null)
    {
        var e = sim.Entities.Spawn(type, cell)!;
        if (name != null) e.Set("name", name);
        return e;
    }

    private static void Run(Simulation sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private static List<(TrapNewsKind Kind, string Trap, int Agent, long Tick)> News(Simulation sim)
    {
        var news = new List<(TrapNewsKind, string, int, long)>();
        sim.Traps.Happened += n => news.Add((n.Kind, n.Trap.Name, n.Agent?.Id ?? -1, sim.Tick));
        return news;
    }

    private static TrapDef Def(string text) => TrapText.ReadTrap(text, default);

    // ---- plates and wires ----

    [Fact]
    public void A_plate_is_on_while_enough_weight_is_on_it()
    {
        var sim = New();
        var plate = Put(sim, "plate", new(3, 1, 3));
        var a = sim.Spawn("a", new(1, 1, 3));
        sim.Step();
        Assert.False(plate.IsOn);
        sim.OrderMove(a, new(3, 1, 3));
        Run(sim, 120);
        Assert.True(plate.IsOn);
        sim.OrderMove(a, new(5, 1, 3));
        Run(sim, 120);
        Assert.False(plate.IsOn);
        // Things count, with what is in them; light ones do not suffice.
        var bag = Put(sim, "bag", new(3, 1, 3));
        sim.Step();
        Assert.False(plate.IsOn);
        var anvil = Put(sim, "anvil", new(3, 1, 3));
        sim.Step();
        Assert.False(plate.IsOn);
        for (int i = 0; i < 4; i++) sim.Entities.PutInto(bag, sim.Entities.Create("coin"));
        sim.Step();
        Assert.False(plate.IsOn); // 25 + 1 + 3 (three slots)
        plate.Set(TrapSim.SensesKey, 29);
        sim.Step();
        Assert.True(plate.IsOn);
        sim.Entities.Remove(anvil);
        sim.Step();
        Assert.False(plate.IsOn);
    }

    [Fact]
    public void A_boulder_that_rolls_over_a_plate_presses_it_and_a_plate_in_the_floor_works_the_same()
    {
        var sim = New();
        var plate = sim.Entities.SpawnOnFace("floor plate", new(6, 1, 3), Axis.Y, FaceSide.Positive)!;
        var boulder = Put(sim, "boulder", new(3, 1, 3));
        sim.Rolling.Push(boulder, new(1, 0, 0), 5000);
        bool pressed = false;
        for (int i = 0; i < 400; i++) { sim.Step(); pressed |= plate.IsOn; }
        Assert.True(pressed);
        Assert.False(plate.IsOn);
    }

    [Fact]
    public void A_wire_feels_who_walks_through_and_what_flies_through()
    {
        var sim = New();
        var wire = Put(sim, "wire", new(6, 1, 3));
        var thread = Put(sim, "thread", new(5, 1, 8));
        var news = new List<bool>();
        sim.Entities.StateChanged += (e, _) => { if (e == wire) news.Add(e.IsOn); };
        sim.Flights.Launch("stone", new Vec3d(3.5, 1.6, 3.5), new Int3(15_000, 0, 0));
        Run(sim, 60);
        Assert.Equal(new[] { true, false }, news);
        var a = sim.Spawn("a", new(3, 1, 3));
        sim.OrderMove(a, new(9, 1, 3));
        Run(sim, 200);
        Assert.Equal(new[] { true, false, true, false }, news);
        // One that has snapped stays so.
        sim.OrderMove(a, new(6, 1, 5));
        Run(sim, 200);
        sim.OrderMove(a, new(6, 1, 11));
        Run(sim, 400);
        Assert.Equal(new Int3(6, 1, 11), a.Cell);
        Assert.True(thread.IsOn);
        // Somebody who steps over it does not touch it.
        thread.Set("on", false);
        sim.Traps.StepsOver = (who, _) => who == a;
        sim.OrderMove(a, new(6, 1, 5));
        Run(sim, 400);
        Assert.False(thread.IsOn);
    }

    [Fact]
    public void An_eye_sees_light()
    {
        var sim = New();
        sim.Lights.Ambient = 10;
        var eye = Put(sim, "eye", new(6, 1, 6));
        Run(sim, 12);
        Assert.False(eye.IsOn);
        var torch = Put(sim, "lantern", new(7, 1, 6));
        Run(sim, 12);
        Assert.True(eye.IsOn);
        sim.Entities.Remove(torch);
        Run(sim, 12);
        Assert.False(eye.IsOn);
    }

    // ---- going off ----

    [Fact]
    public void Darts_fly_after_the_delay_and_hit_with_the_name_of_the_trap()
    {
        var sim = New();
        sim.Hazards.Everyone = "person";
        sim.Hazards.Define("person", new HazardLimits());
        var hits = new List<HazardEvent>();
        sim.Hazards.Exposed += e => { if (e.Kind == HazardKind.Impact) hits.Add(e); };
        Put(sim, "plate", new(6, 1, 3), "p");
        var news = News(sim);
        var trap = sim.Traps.Add(Def("trap darts when=p delay=0.5s reset=2s\nshoot dart 6,1,9;6,2,9 dir=n speed=20\nend"));
        var a = sim.Spawn("a", new(4, 1, 3));
        sim.OrderMove(a, new(6, 1, 3));
        while (news.Count == 0) sim.Step();
        long at = sim.Tick;
        Assert.Equal((TrapNewsKind.SetOff, "darts", a.Id, at), news[0]);
        Assert.Equal((TrapState.Acting, 30, a), (trap.State, trap.TicksLeft, trap.LastBy));
        Run(sim, 29);
        Assert.Equal(0, sim.Flights.Count);
        sim.Step();
        Assert.Equal(2, sim.Flights.Count);
        Run(sim, 60);
        Assert.Equal(2, hits.Count);
        Assert.All(hits, h => Assert.Equal((a, "darts", "dart", (Agent?)null), (h.Agent, h.Cause, h.ThingType, h.By)));
        Assert.Equal(TrapState.Resting, trap.State);
        Run(sim, 120);
        Assert.Equal(TrapState.Ready, trap.State);
        Assert.Equal(TrapNewsKind.Ready, news[^1].Kind);
        // Standing on it does not set it off again; stepping on it anew does.
        Assert.Equal(1, trap.Fired);
        sim.OrderMove(a, new(8, 1, 3));
        Run(sim, 120);
        sim.OrderMove(a, new(6, 1, 3));
        Run(sim, 120);
        Assert.Equal(2, trap.Fired);
    }

    [Fact]
    public void What_holds_from_the_start_does_not_set_it_off()
    {
        var sim = New();
        var pedestal = Put(sim, "pedestal", new(3, 1, 3), "stand");
        Assert.True(sim.Entities.PutInto(pedestal, sim.Entities.Create("idol")));
        var trap = sim.Traps.Add(Def("trap idol when=!stand once=true\nend"));
        Run(sim, 10);
        Assert.Equal(0, trap.Fired);
        // Swapped quickly enough for something as heavy, nothing happens.
        var idol = sim.Entities.ContentsOf(pedestal)[0];
        sim.Entities.Unplace(idol);
        Assert.True(sim.Entities.PutInto(pedestal, sim.Entities.Create("painting")));
        Run(sim, 10);
        Assert.Equal(0, trap.Fired);
        sim.Entities.Unplace(sim.Entities.ContentsOf(pedestal)[0]);
        sim.Step();
        Assert.Equal((1, TrapState.Spent), (trap.Fired, trap.State));
    }

    [Fact]
    public void Taken_opened_and_several_signs_together()
    {
        var sim = New();
        var a = sim.Spawn("a", new(3, 1, 3));
        var idol = Put(sim, "idol", new(4, 1, 3), "idol");
        var chest = Put(sim, "chest", new(8, 1, 3), "chest");
        var lamp = Put(sim, "plate", new(9, 1, 9), "p");
        var taken = sim.Traps.Add(Def("trap taken when=idol:taken\nend"));
        var opened = sim.Traps.Add(Def("trap opened when=chest:open\nend"));
        var both = sim.Traps.Add(Def("trap both when=chest:open,idol:taken need=all\nend"));
        var two = sim.Traps.Add(Def("trap two when=chest:open,idol:taken,p need=2\nend"));
        Run(sim, 3);
        Assert.Equal(InteractResult.Done, sim.Interact(a, idol, VerbNames.Take));
        sim.Step();
        Assert.Equal((1, a, 0, 0, 0), (taken.Fired, taken.LastBy, opened.Fired, both.Fired, two.Fired));
        chest.Set("open", true);
        sim.Step();
        Assert.Equal((1, 1, 1, 1), (taken.Fired, opened.Fired, both.Fired, two.Fired));
        _ = lamp;
    }

    [Fact]
    public void A_door_stays_open_while_a_plate_is_pressed()
    {
        var sim = New();
        var door = sim.Entities.SpawnOnFace("door", new(10, 1, 5), Axis.X)!;
        Put(sim, "plate", new(3, 1, 3), "p");
        Put(sim, "plate", new(5, 1, 3), "p");
        sim.Traps.Add(Def("trap gate when=p\n  set door open=true\nback\n  wait 0.5s\n  set door open=false\nend"));
        var a = sim.Spawn("a", new(1, 1, 3));
        Run(sim, 2);
        sim.OrderMove(a, new(3, 1, 3));
        Run(sim, 100);
        Assert.True(door.IsOpen);
        var b = sim.Spawn("b", new(5, 1, 3));
        sim.Step();
        sim.OrderMove(a, new(1, 1, 3));
        Run(sim, 100);
        Assert.True(door.IsOpen); // the other plate holds it
        sim.OrderMove(b, new(8, 1, 3));
        Run(sim, 20);
        Assert.True(door.IsOpen);
        Run(sim, 100);
        Assert.False(door.IsOpen);
    }

    [Fact]
    public void Spikes_come_out_in_a_rhythm_and_hit_each_who_is_there_or_comes_in_once()
    {
        var sim = New();
        sim.Hazards.Everyone = "person";
        sim.Hazards.Define("person", new HazardLimits());
        var hits = new List<(int, long)>();
        sim.Hazards.Exposed += e => { if (e.Kind == HazardKind.Impact) { hits.Add((e.Agent.Id, sim.Tick)); Assert.Equal(("spikes", null, null), (e.Cause, e.Thing, e.ThingType)); } };
        var spikes = Put(sim, "spikes", new(6, 1, 3));
        var trap = sim.Traps.Add(Def("trap spikes every=2s phase=1s\n  set spikes out=true\n  strike 6,1,3 strength=300 for=1s\n  wait 1s\n  set spikes out=false\nend"));
        var a = sim.Spawn("a", new(6, 1, 3));
        Run(sim, 60);
        Assert.Empty(hits);
        Run(sim, 5);
        Assert.Single(hits);
        Assert.True(spikes.Get("out").AsBool);
        Assert.Single(sim.Traps.Active);
        Run(sim, 40);
        Assert.Single(hits);
        var b = sim.Spawn("b", new(6, 1, 3));
        Run(sim, 5);
        Assert.Equal(b.Id, hits[1].Item1);
        Run(sim, 20);
        Assert.False(spikes.Get("out").AsBool);
        Assert.Empty(sim.Traps.Active);
        Run(sim, 60);
        Assert.Equal(4, hits.Count);
        Assert.Equal(120, hits[2].Item2 - hits[0].Item2);
        sim.Traps.Disarm(trap);
        Run(sim, 300);
        Assert.Equal(4, hits.Count);
        _ = a;
    }

    [Fact]
    public void What_a_trap_can_do()
    {
        var sim = New();
        var w = sim.World;
        ushort Mat(string name) => w.Materials.Id(name);
        w.SetSolid(new(2, 1, 2), Mat("brick"));
        w.SetFace(new(5, 1, 2), Axis.X, Mat("brick"));
        w.SetSolid(new(0, 1, 15), Mat("wood"));
        var boulder = Put(sim, "boulder", new(3, 1, 12), "ball");
        boulder.Set(RollSim.HeldKey, true);
        var vase = Put(sim, "vase", new(9, 1, 9));
        var lamp = Put(sim, "spikes", new(1, 1, 1), "s");
        double heard = 0;
        sim.NoiseEmitted += n => { if (n.Loudness == 33) heard = n.Position.X; };
        var second = sim.Traps.Add(Def("trap second\nend"));
        var trap = sim.Traps.Add(new TrapDef("all")
        {
            Do = TrapEffect.Read(w, "break 2,1,2", "break 4,1,2 side=e", "ignite 0,1,15", "roll ball dir=e speed=4", "strike 9,1,9 strength=100000", "toggle s out",
                "pour sand 12,1,12..13,1,12 amount=50", "pour water 15,1,15 amount=10 for=1s", "gas smoke 18,1,18 amount=99", "noise 7,1,7 loudness=33", "trap second setoff", "drop stone 20,5,3"),
        });
        Assert.True(sim.Traps.SetOff(trap));
        Assert.False(sim.Traps.SetOff(trap)); // it is at it
        sim.Step();
        Assert.False(w.IsFullSolid(new(2, 1, 2)));
        Assert.Equal(MaterialTable.Air, w.GetFace(new(5, 1, 2), Axis.X));
        Assert.True(sim.Fire.IsBurning(new Int3(0, 1, 15)));
        Assert.Equal("all", sim.Rolling.Of(boulder)!.Cause);
        Assert.False(vase.Alive);
        Assert.True(lamp.Get("out").AsBool);
        Assert.Equal((Mat("sand"), (byte)50), w.GetFill(new(13, 1, 12)));
        Assert.True(w.GetGas(new(18, 1, 18), Mat("smoke")) > 0);
        Assert.Equal(7.5, heard);
        Assert.Equal(1, second.Fired);
        Assert.Equal(1, sim.Flights.Count);
        Run(sim, 60);
        int water = 0;
        for (int x = 0; x < Size; x++)
        for (int z = 0; z < Size; z++)
            if (w.GetFill(new(x, 1, z)) is var (mat, amount) && mat == Mat("water")) water += amount;
        Assert.InRange(water, 1, 100);
    }

    // ---- disarming ----

    [Fact]
    public void Disarmed_jammed_and_armed_again()
    {
        var sim = New();
        var plate = Put(sim, "plate", new(3, 1, 3), "p");
        var news = News(sim);
        var trap = sim.Traps.Add(Def("trap t when=p hidden=true uses=2\nend"));
        var a = sim.Spawn("a", new(4, 1, 3));
        sim.Step();
        Assert.Equal(InteractResult.Refused, sim.Interact(a, plate, VerbNames.Disarm)); // knows nothing of it
        Assert.True(sim.Traps.Reveal(trap, a));
        var results = new Queue<DisarmResult>(new[] { DisarmResult.Failed, DisarmResult.SetOff, DisarmResult.Disarmed });
        sim.Traps.Disarming = (_, _) => results.Dequeue();
        for (int i = 0; i < 3; i++) Assert.Equal(InteractResult.Done, sim.Interact(a, plate, VerbNames.Disarm));
        Assert.Equal(InteractResult.Refused, sim.Interact(a, plate, VerbNames.Disarm));
        sim.Step();
        Assert.Equal(new[] { TrapNewsKind.Found, TrapNewsKind.NotDisarmed, TrapNewsKind.NotDisarmed, TrapNewsKind.SetOff, TrapNewsKind.Disarmed }, news.Select(n => n.Kind));
        Assert.Equal(TrapState.Disarmed, trap.State);
        news.Clear();
        sim.OrderMove(a, new(3, 1, 3));
        Run(sim, 60);
        Assert.Empty(news);
        sim.Traps.Jam(trap);
        sim.OrderMove(a, new(5, 1, 3));
        Run(sim, 60);
        sim.OrderMove(a, new(3, 1, 3));
        Run(sim, 60);
        Assert.Equal(new[] { TrapNewsKind.Jammed, TrapNewsKind.Stuck }, news.Select(n => n.Kind));
        Assert.Equal(TrapState.Jammed, trap.State);
        sim.Traps.Arm(trap);
        Assert.Equal((TrapState.Ready, 0), (trap.State, trap.Fired));
        Assert.True(sim.Traps.SetOff(trap) && trap.State == TrapState.Ready || trap.State == TrapState.Acting);
    }

    // ---- knowing ----

    [Fact]
    public void Hidden_traps_are_found_by_looking_and_known_to_a_team()
    {
        var sim = New();
        var plate = Put(sim, "plate", new(10, 1, 3), "p");
        var news = News(sim);
        var trap = sim.Traps.Add(Def("trap t when=p hidden=true notice=3 known=7\nend"));
        var far = sim.Traps.Add(Def("trap u when=p hidden=true\nend"));
        var a = sim.Spawn("a", new(3, 1, 3));
        var guard = sim.Spawn("g", new(3, 1, 10));
        guard.Team = 7;
        Run(sim, 12);
        Assert.False(sim.Traps.Knows(a, trap));
        Assert.True(sim.Traps.Knows(guard, trap));
        Assert.True(sim.Traps.IsConcealed(plate, a));
        Assert.False(sim.Traps.IsConcealed(plate, guard));
        Assert.Empty(sim.Traps.Unnoticed(a, 5));
        Assert.Equal(new[] { trap, far }, sim.Traps.Unnoticed(a, 10));
        sim.OrderMove(a, new(8, 1, 3));
        Run(sim, 200);
        Assert.True(sim.Traps.Knows(a, trap));
        Assert.False(sim.Traps.Knows(a, far));
        Assert.Equal((TrapNewsKind.Found, "t", a.Id), (news[0].Kind, news[0].Trap, news[0].Agent));
        sim.Traps.Mark(far);
        Assert.True(sim.Traps.Knows(a, far));
    }

    [Fact]
    public void Who_knows_a_trap_walks_round_it_in_both_modes_and_who_does_not_walks_in()
    {
        foreach (bool turns in new[] { false, true })
        {
            var sim = New();
            Put(sim, "plate", new(6, 1, 3), "p");
            var trap = sim.Traps.Add(Def("trap t when=p hidden=true area=6,1,2;6,1,4\nend"));
            var knows = sim.Spawn("knows", new(3, 1, 3));
            var not = sim.Spawn("not", new(3, 1, 4));
            sim.Step();
            sim.Traps.Reveal(trap, knows);
            if (turns) sim.EnterTurnMode();
            bool Crosses(Agent a, Int3 goal)
            {
                Assert.Contains(sim.PreviewMove(a, goal, out var route).Why, new[] { Reason.None, Reason.NotYourTurn });
                return route!.Cells.Any(c => c.X == 6 && c.Z is >= 2 and <= 4);
            }
            Assert.False(Crosses(knows, new(9, 1, 3)));
            Assert.True(Crosses(not, new(9, 1, 3)));
            Assert.True(Crosses(knows, new(6, 1, 3))); // sent onto it
            Assert.Equal(50, sim.Traps.DangerFor(knows, new(6, 1, 3)));
            sim.Traps.Disarm(trap);
            Assert.True(Crosses(knows, new(9, 1, 3)));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Through_the_only_way_they_go_unless_they_never_do(bool turns)
    {
        var sim = New();
        sim.World.SetSolidBox(new(6, 1, 0), new(6, 3, Size - 1), sim.World.Materials.Id("stone"));
        sim.World.SetSolidBox(new(6, 1, 5), new(6, 3, 5), 0);
        Put(sim, "plate", new(6, 1, 5), "p");
        var a = sim.Spawn("a", new(3, 1, 5));
        var trap = sim.Traps.Add(Def("trap t when=p\nend"));
        sim.Step();
        if (turns) sim.EnterTurnMode();
        Assert.True(sim.PreviewMove(a, new(8, 1, 5), out _).Accepted);
        sim.Traps.Put(trap.Def with { Avoid = TrapDef.Never });
        Assert.Equal(Reason.Unreachable, sim.PreviewMove(a, new(8, 1, 5), out _).Why);
        Assert.True(sim.PreviewMove(a, new(6, 1, 5), out _).Accepted);
    }

    [Fact]
    public void Whoever_finds_a_trap_on_the_way_goes_round_it_from_there()
    {
        var sim = New();
        var plate = Put(sim, "plate", new(8, 1, 3), "p");
        var trap = sim.Traps.Add(Def("trap t when=p hidden=true notice=3\nend"));
        var a = sim.Spawn("a", new(2, 1, 3));
        sim.Step();
        sim.OrderMove(a, new(14, 1, 3));
        for (int i = 0; i < 500; i++) { sim.Step(); Assert.False(plate.IsOn); }
        Assert.Equal((new Int3(14, 1, 3), 0), (a.Cell, trap.Fired));
    }

    [Fact]
    public void After_a_load_a_plate_that_is_renamed_still_releases_what_it_held()
    {
        var sim = New();
        var plate = Put(sim, "plate", new(3, 1, 3), "p");
        Put(sim, "anvil", new(3, 1, 3));
        Put(sim, "anvil", new(3, 1, 3));
        sim.Traps.Add(Def("trap t when=p\nwait 1t\nback\nnoise 1,1,1 loudness=3\nend"));
        plate.Set(TrapSim.SensesKey, 99);
        sim.Step();
        plate.Set(TrapSim.SensesKey, 40);
        Run(sim, 5);
        Assert.True(sim.Traps.Find("t")!.SignsHold);
        var world = Room();
        var again = new Simulation(world);
        WorldSerializer.LoadInto(world, new MemoryStream(FlightTests.Bytes(sim.World)));
        foreach (var s in new[] { sim, again })
        {
            s.Entities.Get(plate.Id)!.Set("name", "q");
            Run(s, 2);
            Assert.False(s.Traps.Find("t")!.SignsHold);
        }
        Assert.Equal(FlightTests.Bytes(sim.World), FlightTests.Bytes(world));
    }

    // ---- turn-based mode ----

    [Fact]
    public void In_turn_mode_a_delay_runs_only_while_somebody_acts()
    {
        var sim = New();
        Put(sim, "plate", new(4, 1, 3), "p");
        var trap = sim.Traps.Add(Def("trap t when=p delay=1s\nend"));
        var a = sim.Spawn("a", new(3, 1, 3));
        a.MaxActionPoints = 50;
        sim.Step();
        sim.EnterTurnMode();
        Assert.True(sim.OrderMove(a, new(4, 1, 3)).Accepted);
        Run(sim, 200);
        Assert.Equal(TrapState.Acting, trap.State);
        int left = trap.TicksLeft;
        Run(sim, 100);
        Assert.Equal(left, trap.TicksLeft);
        Assert.True(sim.OrderMove(a, new(12, 1, 3)).Accepted);
        Run(sim, 300);
        Assert.Equal(TrapState.Ready, trap.State);
    }

    // ---- definitions ----

    [Fact]
    public void Definitions_are_checked_and_written_as_they_were_read()
    {
        var sim = New();
        const string text = "trap \"a b\" when=p,!chest:open,idol:taken need=2 delay=30t reset=5s every=2s phase=1s uses=3 armed=false hidden=true notice=2 known=1,-2 area=1,1,1..2,1,2;4,1,4 avoid=never at=box data.find=15\n" +
                            "  shoot dart 1,1,1 dir=45 speed=12.5\n  shoot dart 1,1,1 to=5,1,5 speed=20\n  drop stone 1,5,1\n  roll ball\n  roll ball dir=e speed=2\n  set door open=true note=\"x y\"\n" +
                            "  toggle lamp on\n  strike 1,1,1 strength=5 for=1s\n  pour sand 1,1,1 amount=9\n  gas smoke 1,1,1 amount=9 for=2s\n  ignite 1,1,1\n  break 1,1,1 side=up damage=7\n" +
                            "  explode 1,1,1 radius=3 power=100\n  noise 1,1,1 loudness=10\n  trap other jam\n  wait 1m\nback\n  toggle lamp on\nend\n";
        var trap = sim.Traps.Add(Def(text));
        Assert.Equal(text, trap.Def.ToString());
        Assert.Throws<ArgumentException>(() => sim.Traps.Add(trap.Def));
        Assert.Contains("no entity type 'lance'", Assert.Throws<ArgumentException>(() => sim.Traps.Add(Def("trap x\nshoot lance 1,1,1 dir=n\nend"))).Message);
        Assert.Contains("is no gas", Assert.Throws<ArgumentException>(() => sim.Traps.Add(Def("trap x\ngas sand 1,1,1 amount=3\nend"))).Message);
        Assert.Single(sim.Traps.All);
    }

    [Theory]
    [InlineData("trap x whem=p", "unknown trap setting 'whem'")]
    [InlineData("trap x when=p need=2", "can never be")]
    [InlineData("trap x when=", "is no sign")]
    [InlineData("trap x phase=1s", "needs 'every='")]
    [InlineData("trap x delay=soon", "length of time")]
    [InlineData("trap x once=true uses=2", "not both")]
    [InlineData("trap x area=1,1", "expected cells")]
    [InlineData("trap x area=0,0,0..9999,9999,9999", "more than")]
    [InlineData("trap x\nfire 1,1,1", "a trap cannot do 'fire'")]
    [InlineData("trap x\nshoot dart 1,1,1", "either dir= or to= is missing")]
    [InlineData("trap x\nshoot dart 1,1,1 dir=n speed=-1", "speed in metres")]
    [InlineData("trap x\nstrike 1,1,1", "strength= is missing")]
    [InlineData("trap x\nstrike 1,1,1 strength=0", "'strength' must be")]
    [InlineData("trap x\nstrike 1,1,1 power=3", "has no 'power'")]
    [InlineData("trap x\nroll", "a part is missing")]
    [InlineData("trap x\nroll ball dir=30", "expected a direction")]
    [InlineData("trap x\ntrap y explode", "expected setoff")]
    [InlineData("trap x\nback\nwait 1s", "needs 'when='")]
    public void Mistakes_are_named(string text, string message) =>
        Assert.Contains(message, Assert.ThrowsAny<FormatException>(() => Def(text)).Message);
}
