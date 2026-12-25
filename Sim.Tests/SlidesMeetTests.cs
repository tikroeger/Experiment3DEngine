using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Slides, lifts and gates that meet, overlap and pass over one another, with people and things on and around them.</summary>
public class SlidesMeetTests
{
    // ---- one thing on two movers ----

    /// <summary>A block that is a lift from y = 4 down to y = 1, and a thin floor at the height of its top that slides over it from x = 2 to x = 8, with a chest on it.</summary>
    private static (Simulation Sim, Mover Lift, Mover Sheet, Entity Chest) SheetOverLift()
    {
        var w = Floor(12);
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood");
        var sim = new Simulation(w);
        var lift = sim.Movers.Add(new MoverSpec("lift", new MoverBody(new[] { new MoverCell(default, stone) }), new MoverPoint[] { new(new(5, 4, 5), "up"), new(new(5, 1, 5), "down") }))!;
        var sheet = sim.Movers.Add(new MoverSpec("sheet", new MoverBody([], new[] { new MoverFace(default, Axis.Y, wood) }), new MoverPoint[] { new(new(2, 5, 5), "west"), new(new(8, 5, 5), "east") }))!;
        var chest = sim.Entities.Spawn("chest", new(2, 5, 5))!;
        return (sim, lift, sheet, chest);
    }

    [Fact]
    public void A_thing_that_slides_over_a_lift_as_that_sets_out_stays_on_what_carries_it()
    {
        int together = 0;
        for (int after = 60; after < 170; after += 2)
        {
            var (sim, lift, sheet, chest) = SheetOverLift();
            sim.Movers.GoTo(sheet, "east");
            Run(sim, after);
            sim.Movers.GoTo(lift, "down");
            for (int i = 0; i < 400; i++)
            {
                sim.Step();
                Assert.InRange(sim.Movers.All.Count(m => m.Entities.Exists(t => t.Id == chest.Id)), 0, 1);
                if (!lift.InGrid && !sheet.InGrid && chest.Cell == new Int3(5, 5, 5)) together++;
                if (i % 8 == 0) Assert.Equal(Save(sim), Save(Load(Save(sim))));
            }
            Assert.Equal((new Int3(8, 5, 5), new Int3(5, 1, 5)), (chest.Cell, lift.Origin));
        }
        Assert.True(together > 0); // or it has tried nothing
    }

    /// <summary>Made before a thing could be on one mover only.</summary>
    [Theory]
    [InlineData(false), InlineData(true)]
    public void A_file_with_a_thing_on_two_movers_is_loaded_and_one_of_them_has_it(bool fixedToTheSheet)
    {
        var (sim, lift, sheet, chest) = SheetOverLift();
        if (fixedToTheSheet) Assert.True(sim.Movers.Attach(sheet, chest));
        sim.Movers.GoTo(sheet, "east");
        Until(sim, () => chest.Cell == new Int3(5, 5, 5));
        sim.Movers.GoTo(lift, "down");
        Until(sim, () => !lift.InGrid);
        Assert.Equal((new Int3(5, 5, 5), new Int3(5, 4, 5)), (chest.Cell, lift.Origin));
        lift.Entities.Add(new Mover.Thing { Id = chest.Id, Offset = chest.Cell - lift.Origin });

        var other = Load(Save(sim));
        var has = Assert.Single(other.Movers.All, m => m.Entities.Exists(t => t.Id == chest.Id));
        Assert.Equal(fixedToTheSheet ? "sheet" : "lift", has.Name);
        Assert.Equal(Save(other), Save(Load(Save(other))));
        Run(other, 600);
        Assert.Equal(("down", "east"), (other.Movers.Find("lift")!.CurrentStop, other.Movers.Find("sheet")!.CurrentStop));
        Assert.Equal(has.Name == "lift" ? new Int3(5, 2, 5) : new Int3(8, 5, 5), other.Entities.Get(chest.Id)!.Cell);
    }

    [Fact]
    public void What_is_on_its_way_with_one_mover_cannot_be_fixed_to_another()
    {
        var (sim, lift, sheet, chest) = SheetOverLift();
        sim.Movers.GoTo(sheet, "east");
        Until(sim, () => chest.Cell == new Int3(5, 5, 5));
        Assert.False(sim.Movers.Attach(lift, chest));
        Until(sim, () => sheet.CurrentStop == "east");
        sim.Movers.GoTo(sheet, "west");
        Assert.True(sim.Movers.Attach(sheet, chest));
    }

    // ---- random play ----

    private const int N = 14;

    private static readonly string[] Things = ["boulder", "rock", "barrel", "chair", "vase", "coin", "coin", "plate", "chair", "coin", "vase", "coin", "plate", "chair", "coin", "vase", "coin", "plate", "chair", "coin"];

    /// <summary>Overlapping slides that go out and home again and again, a lift, a cabin and a gate on their round, and what is broken, by kind (blocks, walls).</summary>
    private static (Simulation Sim, int[] Broken) House(int seed)
    {
        var r = new Random(seed);
        var w = new World(MaterialTables.CreateFlammable(), TrapTests.Defs());
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood");
        w.SetSolidBox(new(-1, -5, -1), new(N, 0, N), stone);
        for (int i = 0; i < 4; i++)
        {
            var pit = new Int3(r.Next(1, 10), -4, r.Next(1, 10));
            w.SetSolidBox(pit, pit + new Int3(3, 3, 3), MaterialTable.Air);
        }
        for (int i = 0; i < 5; i++)
        {
            var at = new Int3(r.Next(N - 1), 1, r.Next(N - 1));
            w.SetSolidBox(at, at + new Int3(r.Next(2), r.Next(3), r.Next(2)), r.Next(2) == 0 ? stone : wood);
        }
        for (int i = 0; i < 14; i++) w.SetFace(new(r.Next(N), r.Next(1, 4), r.Next(N)), (Axis)r.Next(3), wood);

        var sim = new Simulation(w);
        MoverPoint[] Way(Int3 from) => [new(from, "a", 30), new(from + new Int3(0, 4, 0), "b", 30)];
        MoverSpec Round(string name, MoverBody body, Int3 at) => new(name, body, Way(at)) { Schedule = MoverSchedule.Loop, Speed = 2000, OnAgent = MoverRule.PushOrCrush, OnEntity = MoverRule.PushOrCrush };
        FaceRef[] open = [new(new(0, 0, 0), Axis.X), new(new(0, 1, 0), Axis.X)];
        if (seed % 2 == 0) // (each may find no room)
        {
            sim.Movers.Add(Round("lift", MoverBody.Platform(2, 2, wood), new(r.Next(1, 4), 1, r.Next(1, 11))));
            sim.Movers.Add(Round("cabin", MoverBody.Cabin(new(2, 2, 2), wood, wood, open), new(r.Next(8, 11), 1, r.Next(1, 11))));
            sim.Movers.Add(Round("gate", new MoverBody([], Enumerable.Range(0, 6).Select(i => new MoverFace(new(0, i / 3, i % 3), Axis.X, wood))), new(r.Next(5, 8), 1, r.Next(1, 10))));
        }
        for (int i = 0; i < 12; i++)
        {
            // Half of them anything anywhere; the others blocks of the floor that go down, and thin floors on it that slide over those.
            bool any = i % 2 == 0, thin = i % 4 == 1;
            var a = new Int3(r.Next(N - 2), any && r.Next(3) == 0 ? r.Next(1, 3) : 0, r.Next(N - 2));
            var b = a + new Int3(r.Next(4), any && r.Next(3) == 0 ? r.Next(3) : 0, r.Next(4));
            int far = r.Next(1, 5) * (r.Next(2) == 0 ? 1 : -1);
            string by = (any ? r.Next(3) : thin ? r.Next(2) : 2) switch { 0 => $"{far},0,0", 1 => $"0,0,{far}", _ => $"0,{-Math.Abs(far)},0" };
            string side = thin ? " side=up" : any && r.Next(3) == 0 ? " side=" + new[] { "n", "e", "up", "down" }[r.Next(4)] : "";
            if (thin) foreach (var c in new Box3(a, b).Cells()) w.SetFace(c + Int3.Up, Axis.Y, wood);
            string line = $"trap t{i} every={r.Next(2, 6)}s phase={r.Next(1, 90)}t\nslide s{i} {a.X},{a.Y},{a.Z}..{b.X},{b.Y},{b.Z} by={by}{side} speed={r.Next(1, 9)}{(r.Next(4) == 0 ? " drops=true" : "")}\nwait {r.Next(1, 90)}t\nmove s{i} home\nend";
            try { sim.Traps.Add(TrapText.ReadTrap(line, default)); }
            catch (ArgumentException e) { Assert.Contains("take a part of the mover", e.Message); }
        }
        foreach (string type in Things)
            for (int k = 0; k < 20 && sim.Entities.Spawn(type, new(r.Next(N), 1, r.Next(N))) == null; k++) { }
        for (int i = 0; i < 12; i++)
        {
            var picture = sim.Entities.Create("painting");
            if (!sim.Entities.PlaceOnFace(picture, new(r.Next(N), r.Next(1, 3), r.Next(N)), r.Next(2) == 0 ? Axis.X : Axis.Z, r.Next(2) == 0 ? FaceSide.Positive : FaceSide.Negative)) sim.Entities.Remove(picture);
        }
        for (int i = 0; i < 4; i++)
            for (int k = 0; k < 30; k++)
                if (new Int3(r.Next(N), 1, r.Next(N)) is var c && Nav.IsStandable(w, c)) { sim.Spawn("a" + i, c); break; }
        var broken = new int[2];
        sim.Structure.Broken += e => broken[e.Piece.IsFace ? 1 : 0]++;
        return (sim, broken);
    }

    private static void Play(Simulation sim, int seed)
    {
        var r = new Random((int)((seed * 7919L + sim.Tick * 104729L) & int.MaxValue));
        if (r.Next(15) == 0 && sim.Agents.Count > 0 && sim.Agents[r.Next(sim.Agents.Count)] is var a && !sim.Falls.IsFalling(a)) sim.OrderMove(a, new(r.Next(N), 1, r.Next(N)), 3000);
        sim.Step();
    }

    /// <summary>All blocks and thin walls there are, in the building and in what is on its way.</summary>
    private static (int Blocks, int Walls) Parts(Simulation sim)
    {
        int blocks = 0, walls = 0;
        foreach (var c in new Box3(new(-6, -10, -6), new(N + 6, 10, N + 6)).Cells())
        {
            if (sim.World.GetSolid(c) != MaterialTable.Air) blocks++;
            for (int axis = 0; axis < 3; axis++) if (sim.World.GetFace(c, (Axis)axis) != MaterialTable.Air) walls++;
        }
        foreach (var m in sim.Movers.All)
        {
            if (!m.InGrid) blocks += Enumerable.Range(0, m.Body.Cells.Count).Count(i => !m.CellBroken(i));
            // At a stop one may lie against a wall that is there already: then two are in one place.
            walls += m.FaceState.Count(state => state == Mover.Whole);
        }
        return (blocks, walls);
    }

    /// <summary>
    /// However they meet: every file loads, is the same again and goes on the same; nothing is on two movers; and no block or
    /// wall is gone or too many but what has been told to be broken, such as a thin floor on which a boulder has come down.
    /// </summary>
    [Fact]
    public void However_slides_meet_every_file_loads_and_nothing_vanishes()
    {
        int slid = 0;
        for (int seed = First; seed < First + Worlds; seed++)
        {
            var (sim, broken) = House(seed);
            byte[]? early = null;
            for (int tick = 0; tick < 420; tick++)
            {
                string at = $"seed {seed}, tick {sim.Tick}";
                var file = tick % 7 == 0 ? Save(sim) : null;
                if (tick == 140) early = file;
                Play(sim, seed);
                foreach (var m in sim.Movers.All)
                foreach (var t in m.Entities)
                    Assert.True(sim.Movers.All.Count(o => o.Entities.Exists(x => x.Id == t.Id)) == 1, $"{at}: {t.Id} is on two movers");
                if (file == null) continue;
                Simulation other;
                try { other = Reload(file); }
                catch (InvalidDataException e) { throw new InvalidOperationException($"{at}: the file cannot be loaded: {e.Message}", e); }
                Assert.True(Save(other).AsSpan().SequenceEqual(file), $"{at}: not the same file again");
                Play(other, seed);
                Assert.True(Save(other).AsSpan().SequenceEqual(Save(sim)), $"{at}: goes on differently");
            }
            var late = Reload(early!);
            while (late.Tick < sim.Tick) Play(late, seed);
            Assert.True(Save(late).AsSpan().SequenceEqual(Save(sim)), $"seed {seed}: goes on differently in the end");
            var (first, _) = House(seed);
            var (was, now) = (Parts(first), Parts(sim));
            Assert.True((was.Blocks - broken[0], was.Walls - broken[1]) == now, $"seed {seed}: {was}, broken {broken[0]} and {broken[1]}, but now {now}");
            slid += sim.Movers.All.Count();
        }
        Assert.True(slid > Worlds * 6, $"{slid}");
    }

/// <summary>In world 115 a thing got onto two movers (tick 293). For more than the suite has time for, set SLIDE_WORLDS and SLIDE_FIRST: the same numbers are always the same worlds.</summary>
    private static readonly int First = Number("SLIDE_FIRST", 108), Worlds = Number("SLIDE_WORLDS", 12);

    private static int Number(string name, int otherwise) => int.TryParse(Environment.GetEnvironmentVariable(name), out int n) ? n : otherwise;

    private static Simulation Reload(byte[] file) => Load(file, () => new World(MaterialTables.CreateFlammable(), TrapTests.Defs()));
}
