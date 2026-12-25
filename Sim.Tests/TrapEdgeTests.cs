using Sim;

namespace Sim.Tests;

/// <summary>What flies, rolls and goes off at its edges: against each other, at lifts, and in games saved or loaded by a handler.</summary>
public class TrapEdgeTests
{
    private static Simulation Room() => new(TrapTests.Room(16));
    private static byte[] Save(Simulation sim) => FlightTests.Bytes(sim.World);
    private static void LoadInto(Simulation sim, byte[] file) => WorldSerializer.LoadInto(sim.World, new MemoryStream(file));

    private static Simulation Load(byte[] file)
    {
        var sim = new Simulation(new World(MaterialTables.CreateFlammable(), TrapTests.Defs()));
        LoadInto(sim, file);
        return sim;
    }

    private static void Run(Simulation sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private static Trap Add(Simulation sim, string text) => sim.Traps.Add(TrapText.ReadTrap(text + "\nend", default));

    // ---- one on the other ----

    [Theory]
    [InlineData("boulder", false), InlineData("boulder", true), InlineData("barrel", false), InlineData("rock", true)]
    public void What_lay_on_something_that_rolls_away_comes_down(string type, bool falls)
    {
        var sim = Room();
        sim.Falls.Enabled = falls;
        int turned = type == "barrel" ? 1 : 0;
        var low = sim.Entities.Spawn(type, new(3, 1, 3), turned)!;
        var top = sim.Entities.Spawn(type, new(3, 2, 3), turned)!;
        Run(sim, 30);
        Assert.Equal((new Int3(3, 1, 3), new Int3(3, 2, 3)), (low.Cell, top.Cell));
        Assert.True(sim.Rolling.Push(low, new(1, 0, 0), 3000));
        Run(sim, 60);
        var other = Load(Save(sim));
        Run(sim, 340);
        Run(other, 340);
        Assert.True(low.Cell.X > 3);
        Assert.Equal(1, top.Cell.Y);
        Assert.Equal(Save(sim), Save(other));
    }

    [Fact]
    public void Letting_go_what_rolls_already_changes_nothing_of_it()
    {
        var sim = Room();
        var ball = sim.Entities.Spawn("boulder", new(3, 1, 3))!;
        var thrower = sim.Spawn("a", new(1, 1, 9));
        Run(sim, 5);
        Assert.True(sim.Rolling.Push(ball, new(1, 0, 0), 2000));
        sim.Step();
        Assert.True(sim.Rolling.Release(ball, by: thrower, cause: "rope"));
        var other = Load(Save(sim));
        Assert.Equal((null, null), (sim.Rolling.Of(ball)!.By, sim.Rolling.Of(ball)!.Cause));
        // It comes to rest, and its floor goes: who let it go long ago has nothing to do with that.
        foreach (var s in new[] { sim, other })
        {
            for (int i = 0; i < 1000 && s.Rolling.Count > 0; i++) s.Step();
            var lying = s.Entities.Get(ball.Id)!;
            s.World.SetSolid(lying.Cell + Int3.Down, 0);
            s.Step();
            Assert.Null(s.Rolling.Of(lying)!.By);
        }
        Assert.Equal(Save(sim), Save(other));
    }

    // ---- known traps at a lift ----

    /// <summary>A lift from the ground (6..7, 5..6) to an upper floor from x = 8 on. Upstairs one gets off at 8,6,6 only, or at 8,6,5 too.</summary>
    private static (Simulation Sim, Mover Lift) House(bool twoDoors = false)
    {
        var w = TrapTests.Room(16);
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(8, 5, 0), new(15, 5, 15), stone);
        w.SetSolidBox(new(8, 1, 0), new(8, 4, 15), stone);
        w.SetSolidBox(new(8, 6, 0), new(8, 7, twoDoors ? 4 : 5), stone);
        w.SetSolidBox(new(8, 6, 7), new(8, 7, 15), stone);
        var sim = new Simulation(w);
        return (sim, MoverTestWorld.AddLift(sim, 6));
    }

    [Theory]
    [InlineData("8,6,6")] // where one gets off
    [InlineData("6,6,5..7,6,6")] // the deck, upstairs
    [InlineData("6,1,5..7,1,6")] // the deck, downstairs
    public void With_a_known_trap_on_the_only_way_off_or_onto_a_lift_there_is_no_way(string area)
    {
        var (sim, _) = House();
        Add(sim, $"trap pit every=1h avoid=never area={area}\nnoise 1,1,1 loudness=1");
        var a = sim.Spawn("a", new(2, 1, 2));
        sim.Step();
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, new(12, 6, 5)).Why);
        // Where the danger is only dear and not forbidden, they go.
        var (dear, _) = House();
        Add(dear, $"trap pit every=1h avoid=20 area={area}\nnoise 1,1,1 loudness=1");
        a = dear.Spawn("a", new(2, 1, 2));
        dear.Step();
        Assert.True(dear.OrderMove(a, new(12, 6, 5)));
        MoverTestWorld.Until(dear, () => a.Cell == new Int3(12, 6, 5));
    }

    [Theory]
    [InlineData("never", 6), InlineData("20", 6), InlineData("never", 5), InlineData("20", 5)]
    public void Of_two_ways_off_a_lift_the_one_without_a_known_trap_is_taken(string avoid, int z)
    {
        var (sim, _) = House(twoDoors: true);
        Add(sim, $"trap pit every=1h avoid={avoid} area=8,6,{z}\nnoise 1,1,1 loudness=1");
        var a = sim.Spawn("a", new(2, 1, 2));
        sim.Step();
        Assert.True(sim.OrderMove(a, new(12, 6, z)));
        MoverTestWorld.Until(sim, () =>
        {
            Assert.NotEqual(new Int3(8, 6, z), a.Cell);
            return a.Cell == new Int3(12, 6, z);
        });
    }

    [Fact]
    public void On_the_deck_of_a_lift_nobody_waits_in_a_trap_they_know()
    {
        foreach (string far in new[] { "7,1,5", "7,1,6", "6,1,5", "6,1,6" })
        {
            var (sim, lift) = House();
            Add(sim, $"trap pit every=1h avoid=never area={far}\nnoise 1,1,1 loudness=1");
            var trapped = sim.Traps.CellsOf(sim.Traps.Find("pit")!)[0];
            var a = sim.Spawn("a", new(2, 1, 2));
            sim.Step();
            Assert.True(sim.OrderMove(a, new(12, 6, 5)));
            MoverTestWorld.Until(sim, () =>
            {
                Assert.NotEqual(trapped, a.Cell);
                return a.Cell == new Int3(12, 6, 5);
            });
        }
    }

    /// <summary>The trap is upstairs, over part of where the deck comes to: whoever knows it takes a place below that does not end in it.</summary>
    [Theory]
    [InlineData("never", "7,6,5", false), InlineData("never", "6,6,5..6,6,6", false), InlineData("20", "6,6,5;7,6,5", false)]
    [InlineData("never", "6,6,5;7,6,5", true), InlineData("20", "6,6,6", true), InlineData("never", "6,6,5..6,6,6;7,6,5", false), InlineData("never", "6,6,5..6,6,6;7,6,5", true)]
    public void Nobody_is_carried_by_a_lift_into_a_trap_they_know(string avoid, string area, bool turns)
    {
        var (sim, lift) = House();
        var pit = Add(sim, $"trap pit every=1h avoid={avoid} area={area}\nnoise 1,1,1 loudness=1");
        var trapped = sim.Traps.CellsOf(pit).ToHashSet();
        Agent[] people = [sim.Spawn("a", new(2, 1, 5)), sim.Spawn("b", new(2, 1, 6))];
        foreach (var x in people) x.MaxActionPoints = x.ActionPoints = 400;
        sim.Step();
        if (turns) sim.EnterTurnMode();
        foreach (var x in people)
        {
            for (int i = 0; turns && sim.ActiveAgent != x; i++) { Assert.True(i < 9); sim.EndTurn(); }
            Assert.True(sim.OrderMove(x, new(12, 6, x.Cell.Z)));
        }
        // At the same time, or turn by turn; one waits for the next ride if there is only one place.
        MoverTestWorld.Until(sim, () =>
        {
            Assert.All(people, x => Assert.DoesNotContain(x.Cell, trapped));
            if (turns && sim.Tick % 60 == 0) sim.EndTurn();
            return people.All(x => x.Cell.X == 12);
        });
        Assert.Equal(6, lift.Origin.Y);
    }

    [Fact]
    public void Saved_on_the_way_to_a_lift_that_goes_into_a_known_trap_it_goes_on_the_same()
    {
        var (sim, _) = House();
        Add(sim, "trap pit every=1h avoid=never area=6,6,5..6,6,6;7,6,5\nnoise 1,1,1 loudness=1");
        var people = new[] { sim.Spawn("a", new(2, 1, 5)), sim.Spawn("b", new(2, 1, 6)) };
        foreach (var x in people) Assert.True(sim.OrderMove(x, new(12, 6, x.Cell.Z)));
        var files = new List<byte[]>();
        int ticks = 0;
        for (; ticks < 3000 && people.Any(x => x.Cell.X != 12); ticks++)
        {
            if (ticks % 25 == 0) files.Add(Save(sim));
            sim.Step();
        }
        Assert.InRange(ticks, 100, 2999);
        var end = Save(sim);
        for (int i = 0; i < files.Count; i++)
        {
            var other = Load(files[i]);
            for (int k = i * 25; k < ticks; k++) other.Step();
            Assert.Equal(end, Save(other));
        }
    }

    /// <summary>The preview names the place on the deck that the order then takes.</summary>
    [Theory]
    [InlineData("never", "7,1,5"), InlineData("never", "7,1,6"), InlineData("20", "7,1,5"), InlineData("20", "7,1,6"), InlineData("never", "7,1,5..7,1,6")]
    [InlineData("never", "7,6,5"), InlineData("20", "7,6,5"), InlineData("never", "6,6,5;7,6,5"), InlineData("20", "7,6,5..7,6,6")] // upstairs
    public void The_preview_of_a_lift_heeds_a_known_trap_on_its_deck(string avoid, string area)
    {
        var (sim, lift) = House();
        Add(sim, $"trap pit every=1h avoid={avoid} area={area}\nnoise 1,1,1 loudness=1");
        var a = sim.Spawn("a", new(2, 1, 5));
        sim.Step();
        Assert.True(sim.PreviewMove(a, new(12, 6, 5), out var route));
        var place = route!.Ride!.Then!.Cells[0] - lift.Points[1].Cell;
        Assert.True(sim.OrderMove(a, new(12, 6, 5)));
        MoverTestWorld.Until(sim, () => !lift.InGrid);
        Assert.Equal(lift.Riders.Contains(a.Id) ? place : null, (Int3?)(a.Cell - lift.Origin));
    }

    [Fact]
    public void Who_learns_of_a_trap_at_the_only_way_off_while_riding_gives_up()
    {
        var (sim, lift) = House();
        var pit = Add(sim, "trap pit every=1h avoid=never hidden=true area=8,6,6\nnoise 1,1,1 loudness=1");
        var a = sim.Spawn("a", new(2, 1, 2));
        Assert.True(sim.OrderMove(a, new(12, 6, 5)));
        MoverTestWorld.Until(sim, () => !lift.InGrid);
        sim.Traps.Reveal(pit, a);
        var why = Reason.None;
        sim.Movers.TripFailed += (_, _, reason) => why = reason;
        MoverTestWorld.Until(sim, () => sim.Movers.TripOf(a) == null);
        Assert.Equal((Reason.Unreachable, 6), (why, a.Cell.Y));
        Assert.True(a.Cell.X < 8);
    }

    // ---- saved and loaded by a handler ----

    [Theory]
    [InlineData("shoot stone 8,1,8;8,1,9;8,1,10 dir=e speed=5")]
    [InlineData("drop coin 8,3,8;9,3,8;10,3,8")]
    [InlineData("break 2,1,2..5,1,3")]
    [InlineData("break 2,1,2..5,1,3 damage=500")]
    [InlineData("ignite 2,1,2;3,1,2;4,1,2;5,1,2")]
    public void A_game_saved_between_two_cells_of_an_effect_does_the_rest(string effect)
    {
        byte[] want = [];
        int saves = 0;
        for (int at = 0; ; at++)
        {
            var sim = Room();
            for (int x = 2; x < 6; x++)
            {
                sim.World.SetSolid(new(x, 1, 2), sim.World.Materials.Id("wood"));
                sim.World.SetSolid(new(x, 1, 3), sim.World.Materials.Id("stone"));
            }
            Add(sim, "trap t\n" + effect);
            while (sim.Tick % 6 != 1) sim.Step();
            byte[]? file = null;
            int calls = 0;
            void Now() { if (file == null && calls++ == at) file = Save(sim); }
            sim.Entities.Changed += _ => Now();
            sim.World.Changed += _ => Now();
            sim.Structure.Broken += _ => Now();
            sim.Structure.Damaged += _ => Now();
            sim.Fire.Ignited += _ => Now();
            sim.Flights.Happened += _ => Now();
            sim.Traps.Happened += _ => Now();
            sim.Traps.SetOff(sim.Traps.Find("t")!);
            Run(sim, 15);
            bool got = file != null;
            file ??= []; // no more
            long until = sim.Tick + 120;
            while (sim.Tick < until) sim.Step();
            if (at == 0) want = Save(sim);
            if (!got) break;
            saves++;
            var other = Load(file);
            while (other.Tick < until) other.Step();
            Assert.True(want.AsSpan().SequenceEqual(Save(other)), $"saved at call {at}");
        }
        Assert.True(saves >= 3, $"{saves} saves");
    }

    [Theory]
    [InlineData("flight"), InlineData("roll"), InlineData("trap")]
    public void After_a_load_by_a_handler_nothing_of_the_file_is_told_in_the_same_step(string during)
    {
        foreach (string news in new[] { "flight", "roll", "trap" })
        {
            var sim = Room();
            Add(sim, "trap t\nnoise 1,1,1 loudness=2");
            var ball = sim.Entities.Spawn("boulder", new(8, 1, 12))!;
            sim.Entities.Spawn("plate", new(12, 1, 6));
            Run(sim, 9);
            if (news == "flight") sim.Flights.Launch("stone", new Vec3d(9.5, 3, 9.5), new Int3(2000, 0, 0));
            if (news == "roll") sim.Rolling.Push(ball, new(0, 0, -1), 3000);
            if (news == "trap") sim.Traps.SetOff(sim.Traps.Find("t")!);
            byte[] file = Save(sim);

            var game = Load(file);
            Run(game, 6);
            bool loaded = false;
            int early = 0;
            void Now()
            {
                if (loaded) return;
                loaded = true;
                LoadInto(game, file);
            }
            if (during == "trap") game.Entities.StateChanged += (_, key) => { if (key == StateKeys.On) Now(); };
            else game.Entities.Moved += _ => Now();
            game.Flights.Happened += _ => { if (loaded) early++; };
            game.Rolling.Happened += _ => { if (loaded) early++; };
            game.Traps.Happened += _ => { if (loaded) early++; };
            if (during == "flight") game.Flights.Launch("coin", new Vec3d(9.5, 1.3, 9.5), new Int3(100, 0, 0));
            if (during == "roll") game.Rolling.Push(game.Entities.Get(ball.Id)!, new(-1, 0, 0), 3000);
            if (during == "trap") game.Spawn("b", new(12, 1, 6));
            for (int i = 0; i < 200 && !loaded; i++) game.Step();
            Assert.True(loaded);
            Assert.Equal(0, early);
            Assert.True(file.AsSpan().SequenceEqual(Save(game)), $"a {news} waiting to be told");
            game.Step();
            Assert.True(early > 0);
        }
    }

    // ---- coming down ----

    [Theory]
    [InlineData(1, 1), InlineData(2, 1), InlineData(3, 1), InlineData(2, 2), InlineData(3, 2), InlineData(4, 3)]
    public void What_is_dropped_from_where_it_stood_comes_down_there(int length, int width)
    {
        for (int turned = 0; turned < 4; turned++)
        {
            var defs = TrapTests.Defs();
            defs.Add(new EntityDef("long") { Size = new(length, 1, width), BlocksMovement = true, Weight = 20 });
            var w = new World(MaterialTables.CreateFlammable(), defs);
            w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), w.Materials.Id("stone"));
            var sim = new Simulation(w);
            var thing = sim.Entities.Spawn("long", new(6, 1, 6), turned)!;
            for (int i = 0; i < 4; i++)
            {
                var size = thing.Size;
                var from = new Vec3d(thing.Cell.X + size.X / 2.0, 2.5, thing.Cell.Z + size.Z / 2.0);
                var path = sim.Flights.Preview(thing, from, Int3.Zero)!;
                Assert.NotNull(sim.Flights.Launch(thing, from, Int3.Zero));
                Run(sim, 200);
                Assert.Equal(new Int3(6, 1, 6), thing.Cell);
                Assert.Equal(thing.Cell, path.Cell);
            }
        }
    }

    [Fact]
    public void A_preview_knows_that_a_broken_thing_leaves_room()
    {
        var defs = TrapTests.Defs();
        defs.Add(new EntityDef("safe") { BlocksMovement = true, Carriable = true, Weight = 20 });
        defs.Add(new EntityDef("urn") { BlocksMovement = true, Weight = 5, BreaksFrom = 1 });
        var w = new World(MaterialTables.CreateFlammable(), defs);
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        sim.Entities.Spawn("urn", new(6, 1, 6));
        var path = sim.Flights.Preview("safe", new Vec3d(6.5, 4.5, 6.5), Int3.Zero)!;
        var chest = sim.Flights.Launch("safe", new Vec3d(6.5, 4.5, 6.5), Int3.Zero)!.Thing;
        Run(sim, 200);
        Assert.Equal(new Int3(6, 1, 6), chest.Cell);
        Assert.Equal(chest.Cell, path.Cell);
    }
}
