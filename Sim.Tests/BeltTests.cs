using System.Diagnostics;
using Sim;
using Sim.Levels;
using static Sim.Tests.PlantWorld;

namespace Sim.Tests;

public class BeltTests
{
    private static void Lay(Simulation sim, Int3 from, int rotation, int length, string kind = "belt")
    {
        for (int i = 0; i < length; i++) Assert.True(sim.Belts.Add(from + Times(Turning.Ahead(rotation), i), kind, rotation));
    }

    private static Int3 Times(Int3 a, int n) => new(a.X * n, a.Y * n, a.Z * n);

    private static List<BeltItem> Items(Simulation sim)
    {
        var list = new List<BeltItem>();
        sim.Belts.AllItems(list);
        return list;
    }

    [Fact]
    public void Goods_move_evenly_and_queue_at_the_end()
    {
        var sim = New();
        Lay(sim, new(2, 1, 5), 1, 3);
        Assert.True(sim.Belts.Put(new(2, 1, 5), sim.Good("ore")));
        Assert.False(sim.Belts.Put(new(2, 1, 5), sim.Good("ore"))); // right on top of it
        sim.Steps(3);
        var item = Assert.Single(Items(sim));
        Assert.Equal((new Int3(2, 1, 5), 800, 100, new Int3(1, 0, 0)), (item.Cell, item.Offset, item.Moved, item.Side));
        for (int i = 0; i < 20; i++)
        {
            sim.Belts.Put(new(2, 1, 5), sim.Good("plate"));
            sim.Steps(4);
        }
        sim.Steps(30);
        var places = Items(sim).Select(i => (i.Cell.X - 2) * 1000 + i.Offset).ToList();
        Assert.Equal(Enumerable.Range(0, places.Count).Select(i => 2875 - 250 * i), places);
        Assert.All(Items(sim), i => Assert.Equal(0, i.Moved));
        Assert.Equal("ore", sim.Belts.Take(new(4, 1, 5))!.Name);
        sim.Steps(1);
        Assert.All(Items(sim), i => Assert.Equal(100, i.Moved));
        Assert.Null(sim.Belts.Take(new(4, 1, 5), sim.Good("gear")));
    }

    /// <summary>However a line is cut into runs, its goods do what each of them would do by itself.</summary>
    [Theory]
    [InlineData("belt", 100)]
    [InlineData("fast belt", 250)]
    public void A_long_line_is_like_goods_moved_one_by_one(string kind, int speed)
    {
        var sim = New(Hall(128));
        Lay(sim, new(2, 1, 5), 1, 100, kind);
        var alone = new List<int>(); // places along the line, from the front
        var random = new Random(3);
        for (int step = 0; step < 1500; step++)
        {
            if (step < 700 || step > 1100)
            {
                int cell = random.Next(random.Next(4) == 0 ? 100 : 3), at = cell * 1000 + 500;
                bool free = alone.TrueForAll(p => Math.Abs(p - at) >= 250);
                Assert.Equal(free, sim.Belts.Put(new(2 + cell, 1, 5), sim.Good("ore")));
                if (free) alone.Insert(alone.FindIndex(p => p < at) is >= 0 and var i ? i : alone.Count, at);
            }
            if (random.Next(step < 500 ? 40 : 5) == 0)
            {
                int cell = random.Next(100), i = alone.FindIndex(p => p >= cell * 1000 && p < cell * 1000 + 1000);
                Assert.Equal(i >= 0, sim.Belts.Take(new(2 + cell, 1, 5)) != null);
                if (i >= 0) alone.RemoveAt(i);
            }
            sim.Steps(1);
            int ahead = 100_000 - 125 + 250;
            for (int i = 0; i < alone.Count; i++) ahead = alone[i] = Math.Min(alone[i] + speed, ahead - 250);
            Assert.Equal(alone, Items(sim).Select(i => (i.Cell.X - 2) * 1000 + i.Offset).OrderDescending());
        }
    }

    [Fact]
    public void Belts_merge_by_turns_and_split_by_turns()
    {
        var sim = New();
        // Two belts come together on a third, which splits into three.
        Lay(sim, new(2, 1, 10), 1, 6);
        for (int z = 5; z < 10; z++) Assert.True(sim.Belts.Add(new(5, 1, z), "belt", 2)); // from the north into its middle
        Assert.True(sim.Belts.Add(new(8, 1, 10), "belt", 1, splits: true));
        Lay(sim, new(9, 1, 10), 1, 4);
        Lay(sim, new(8, 1, 9), 0, 4);
        Lay(sim, new(8, 1, 11), 2, 4);
        int ore = 0, plate = 0;
        var late = new Dictionary<string, int> { ["ore"] = 0, ["plate"] = 0 }; // once goods come on both, for the way there is not equally long
        var came = new Dictionary<int, List<string>> { [0] = new(), [1] = new(), [2] = new() };
        for (int i = 0; i < 1200; i++)
        {
            if (sim.Belts.Put(new(2, 1, 10), sim.Good("ore"))) ore++;
            if (sim.Belts.Put(new(5, 1, 5), sim.Good("plate"))) plate++;
            sim.Steps(1);
            int end = 0;
            foreach (var cell in new Int3[] { new(12, 1, 10), new(8, 1, 6), new(8, 1, 14) })
            {
                if (sim.Belts.Take(cell) is { } got)
                {
                    came[end].Add(got.Name);
                    if (i >= 300) late[got.Name]++;
                }
                end++;
            }
            Assert.Equal(ore, sim.Belts.Held(sim.Good("ore")) + came.Values.Sum(c => c.Count(n => n == "ore")));
        }
        var all = came.Values.SelectMany(c => c).ToList();
        Assert.InRange(all.Count, 400, 480); // four to a cell, a cell a second: 480 at most
        Assert.InRange(late["ore"] - late["plate"], -2, 2);
        Assert.InRange(came.Values.Max(c => c.Count) - came.Values.Min(c => c.Count), 0, 2);

        // Ore only to the right (south), nothing else there.
        sim.Belts.SetFilter(new(8, 1, 10), 1, sim.Good("ore"));
        foreach (var c in came.Values) c.Clear();
        for (int i = 0; i < 600; i++)
        {
            sim.Belts.Put(new(2, 1, 10), sim.Good("ore"));
            sim.Belts.Put(new(5, 1, 5), sim.Good("plate"));
            sim.Steps(1);
            if (sim.Belts.Take(new(12, 1, 10)) is { } a && i > 60) came[0].Add(a.Name);
            if (sim.Belts.Take(new(8, 1, 6)) is { } b && i > 60) came[1].Add(b.Name);
            if (sim.Belts.Take(new(8, 1, 14)) is { } d && i > 60) came[2].Add(d.Name);
        }
        Assert.All(came[0].Concat(came[1]), n => Assert.Equal("plate", n));
        Assert.All(came[2], n => Assert.Equal("ore", n));
        Assert.InRange(came[2].Count, 90, 120);
        Assert.InRange(came[0].Count, 45, 60);
        Assert.InRange(came[0].Count - came[1].Count, -2, 2); // the plates still go by turns
    }

    [Fact]
    public void Over_slopes_and_lifts_and_round_in_a_circle()
    {
        var sim = New();
        var b = sim.Belts;
        // Up a slope, over a corner, down through a lift the other way, and back.
        Assert.True(b.Add(new(5, 1, 5), "belt", 1));
        Assert.True(b.Add(new(6, 1, 5), "belt", 1, BeltWay.Up));
        Assert.True(b.Add(new(7, 2, 5), "belt", 1, BeltWay.Up));
        Assert.True(b.Add(new(8, 3, 5), "belt", 2));
        Assert.True(b.Add(new(8, 3, 6), "belt", 2, BeltWay.Drop));
        Assert.True(b.Add(new(8, 2, 6), "belt", 2, BeltWay.Drop));
        Assert.True(b.Add(new(8, 1, 6), "belt", 3));
        Assert.True(b.Add(new(7, 1, 6), "belt", 3));
        Assert.True(b.Add(new(6, 1, 6), "belt", 3));
        Assert.True(b.Add(new(5, 1, 6), "belt", 0));
        for (int i = 0; i < 3; i++) { Assert.True(b.Put(new(5, 1, 5), sim.Good("ore"))); sim.Steps(4); }
        var seen = new HashSet<Int3>();
        var start = Items(sim).Select(i => (i.Cell, i.Offset)).Order(Comparer<(Int3, int)>.Create((x, y) => x.ToString().CompareTo(y.ToString()))).ToList();
        for (int i = 0; i < 100; i++) // ten pieces, a second each
        {
            sim.Steps(1);
            Assert.All(Items(sim), x => { Assert.Equal(100, x.Moved); seen.Add(x.Cell); });
        }
        Assert.Equal(10, seen.Count);
        Assert.Equal(start, Items(sim).Select(i => (i.Cell, i.Offset)).Order(Comparer<(Int3, int)>.Create((x, y) => x.ToString().CompareTo(y.ToString()))));

        // All go at one speed, so what is too narrow for another item stays between them.
        for (int i = 0; i < 400; i++) { b.Put(new(5, 1, 5), sim.Good("ore")); sim.Steps(1); }
        int full = b.ItemCount;
        Assert.InRange(full, 28, 40);
        b.Take(new(7, 1, 6));
        sim.Steps(5);
        Assert.Contains(Items(sim), x => x.Moved > 0);
        Assert.Equal(full - 1, b.ItemCount);
    }

    [Fact]
    public void A_circle_keeps_going_however_much_is_fed_to_it()
    {
        var sim = New();
        Lay(sim, new(5, 1, 5), 1, 4);
        Lay(sim, new(9, 1, 5), 2, 4);
        Lay(sim, new(9, 1, 9), 3, 4);
        Lay(sim, new(5, 1, 9), 0, 4);
        Lay(sim, new(7, 1, 1), 2, 4); // from the north into the first side
        Assert.True(sim.Belts.Put(new(5, 1, 7), sim.Good("gear")));
        for (int i = 0; i < 1500; i++)
        {
            sim.Belts.Put(new(7, 1, 1), sim.Good("ore"));
            sim.Steps(1);
        }
        int round = Items(sim).Count(i => i.Cell.Z >= 5), moving = Items(sim).Count(i => i.Cell.Z >= 5 && i.Moved > 0);
        Assert.InRange(round, 60, 65); // of 64, with two that wait to get in
        Assert.True(moving > 0);
        // Everything comes by, so what is wanted can be picked out even now.
        Assert.True(Later(() => sim.Belts.On(new(9, 1, 7)).Any(g => g.Name == "gear")));
        Assert.True(Later(() => sim.Belts.On(new(5, 1, 7)).Any(g => g.Name == "gear")));

        bool Later(Func<bool> what)
        {
            for (int i = 0; i < 3000; i++)
            {
                if (what()) return true;
                sim.Steps(1);
            }
            return false;
        }
    }

    [Fact]
    public void Only_goods_can_be_a_filter()
    {
        var sim = New();
        sim.Belts.Add(new(5, 1, 5), "belt", 1, splits: true);
        Assert.Throws<ArgumentException>(() => sim.Belts.SetFilter(new(5, 1, 5), 0, sim.Good("press")));
        Assert.True(sim.Belts.SetFilter(new(5, 1, 5), 0, sim.Good("ore")));
        // In an order it is passed over like the name of something there is not.
        var item = new BuildItem("splitter", new(8, 1, 5), 1) { State = new[] { (StateKeys.Filter, (EntityValue)"press") } };
        Assert.True(sim.Building.Build(new BuildOrder(item)).Ok);
        Assert.Null(sim.Belts.FilterOf(new(8, 1, 5), 0));
        Same(sim, Load(Bytes(sim)));
    }

    [Fact]
    public void What_loses_its_belt_lies_there()
    {
        var sim = New();
        Lay(sim, new(2, 1, 5), 1, 5);
        for (int i = 0; i < 5; i++) Assert.True(sim.Belts.Put(new(2 + i, 1, 5), sim.Good("plate")));
        Assert.True(sim.Belts.Remove(new(3, 1, 5)));
        Assert.Equal("plate", Assert.Single(sim.Entities.At(new(3, 1, 5))).Def.Name);
        sim.World.SetSolid(new(5, 1, 5), sim.World.Materials.Id("stone"));
        Assert.Equal(3, sim.Belts.PieceCount);
        Assert.Equal(4, sim.Belts.ItemCount); // one of them on its way to the ground
        var twin = Load(Bytes(sim));
        sim.Steps(1);
        twin.Steps(1);
        Same(sim, twin);
        Assert.Equal((3, 5L), (sim.Belts.ItemCount, All(sim, "plate")));
    }

    [Fact]
    public void Arms_and_people_at_a_belt()
    {
        var sim = New();
        Lay(sim, new(2, 1, 9), 1, 12);
        // North of the belt a smelter fed from it by one arm, which hands back by another.
        var smelter = sim.Entities.Spawn("smelter", new(5, 1, 7))!;
        sim.Entities.Spawn("arm", new(5, 1, 8)); // takes from the south, puts to the north
        var back = sim.Entities.Spawn("arm", new(6, 1, 8), 2)!;
        for (int i = 0; i < 12; i++)
        {
            sim.Belts.Put(new(2, 1, 9), sim.Good(i % 3 == 0 ? "gear" : i % 3 == 1 ? "ore" : "coal"));
            sim.Steps(6);
        }
        sim.Steps(200);
        Assert.Equal(12, All(sim, "gear") + All(sim, "plate") * 2 + All(sim, "ore") + All(sim, "coal"));
        Assert.True(sim.Machines.Ledger(sim.Good("plate")).Made >= 2, string.Join("; ", sim.Machines.All));
        Assert.True(sim.Belts.Held(sim.Good("plate")) >= 2);

        var hand = sim.Spawn("hand", new(13, 1, 12));
        Do(sim.OrderWork(hand, JobNames.TakeOff, new Int3(13, 1, 9), data: "gear"));
        var gear = Assert.Single(sim.Entities.HeldBy(hand));
        Assert.Equal("gear", gear.Def.Name);
        long before = sim.Belts.Held(sim.Good("gear"));
        Do(sim.OrderWork(hand, JobNames.PutOn, new Int3(8, 1, 9), gear));
        Assert.Empty(sim.Entities.HeldBy(hand));
        Assert.Equal(before + 1, sim.Belts.Held(sim.Good("gear")));

        void Do(OrderResult order)
        {
            Assert.True(order, order.ToString());
            for (int i = 0; i < 2000 && hand.Job != null; i++) sim.Step();
            Assert.Null(hand.Job);
        }
    }

    [Fact]
    public void A_belt_drawn_on_from_its_end_goes_round_the_corner()
    {
        var sim = New();
        var b = sim.Building;
        b.Build(new BuildOrder(b.BeltLine("belt", new(3, 1, 5), new(6, 1, 5))));
        sim.Belts.Put(new(6, 1, 5), sim.Good("ore"));
        var on = new BuildOrder(b.BeltLine("belt", new(6, 1, 5), new(6, 1, 8)));
        Assert.Equal(BuildReason.NoSpace, b.Check(on).First);
        Assert.True(b.Build(on with { GoesOn = true }).Ok);
        sim.Belts.Put(new(3, 1, 5), sim.Good("ore"));
        sim.Steps(300);
        Assert.All(Items(sim), i => Assert.Equal(new Int3(6, 1, 8), i.Cell));
        Assert.Equal(2, Items(sim).Count);

        // Out of the middle of a belt nothing is led away.
        Assert.True(b.Build(new BuildOrder(b.BeltLine("belt", new(4, 1, 5), new(4, 1, 7))) { GoesOn = true }).Ok);
        Assert.True(sim.Belts.TryGet(new(4, 1, 5), out var middle) && middle.Rotation == 1);

        // Undone, the end is as it was; also out of a file.
        using var file = new MemoryStream();
        WorldSerializer.Save(sim.World, file);
        file.Position = 0;
        WorldSerializer.LoadInto(sim.World, file);
        Assert.True(b.Undo().IsNone && b.Undo().IsNone);
        Assert.True(sim.Belts.TryGet(new(6, 1, 5), out var end) && end.Rotation == 1);
        Assert.Equal(4, sim.Belts.PieceCount);
        Assert.Equal(3, Assert.Single(b.BeltLine("belt", new(9, 1, 9), new(9, 1, 9), rotation: 3)).Rotation);
    }

    [Fact]
    public void Built_copied_and_undone()
    {
        var sim = New();
        var b = sim.Building;
        b.Build(new BuildOrder(b.Area("planks", new(9, 3, 5), new(12, 3, 9))) { Quiet = true });
        var line = b.BeltLine("belt", new(3, 1, 5), new(9, 3, 7), "belt up");
        Assert.True(b.Check(new BuildOrder(line)).Ok, string.Join(",", b.Check(new BuildOrder(line)).Why));
        b.Build(new BuildOrder(line));
        b.Build(new BuildOrder(new BuildItem("splitter", new(9, 3, 8), 2) { State = new[] { ("filter.left", (EntityValue)"ore") } }));
        sim.Belts.Put(new(3, 1, 5), sim.Good("ore"));
        sim.Steps(80);
        Assert.Equal(new Int3(9, 3, 7), Assert.Single(Items(sim)).Cell);
        Assert.Equal(BuildReason.NoSpace, b.Check("sofa", new(3, 1, 5)).First);
        Assert.Equal(BuildReason.NoSpace, b.Check("belt", new(3, 1, 5)).First);
        Assert.Equal(BuildReason.Unsupported, b.Check("belt", new(3, 3, 15)).First);

        var print = b.Copy(new(3, 1, 5), new(9, 3, 8));
        var again = b.Build(new BuildOrder(print.At(new(15, 1, 15), 1)) { Partly = true });
        Assert.True(sim.Belts.TryGet(new(18, 1, 15), out var first)); // it began in the north west and now does in the north east
        Assert.Equal((2, BeltWay.Ahead), (first.Rotation, first.Way));
        Assert.Equal("ore", sim.Belts.FilterOf(again.Items.Single(i => i.Def == "splitter").Cell, 3)!.Name);
        int pieces = sim.Belts.PieceCount;
        Assert.True(b.Undo().IsNone && b.Undo().IsNone && b.Undo().IsNone);
        Assert.Equal(0, sim.Belts.PieceCount);
        Assert.True(pieces > 15);
        Assert.Equal(1, All(sim, "ore"));
    }

    [Fact]
    public void In_level_text()
    {
        const string text = """
            level 1
            size 32 6 32
            legend
            # = solid stone
            end
            box # 0,0,0..31,0,31
            object belt 2,1,5 facing=e length=4 stock=plate:1,ore:2
            object belt 6,1,5 facing=e way=up length=2
            object belt 8,3,5 facing=e splits=true filter=ore filter.left=plate
            object belt 9,3,5 facing=e
            """;
        var level = LevelReader.Read(text, new LevelReadOptions { Materials = Hall().Materials, NewWorld = m => new World(m, Defs()) });
        var sim = New(level.World);
        Assert.Empty(LevelPlant.Spawn(sim, level));
        Assert.Equal((8, 3), (sim.Belts.PieceCount, sim.Belts.ItemCount));
        sim.Steps(100); // the plate may only go left, where there is no belt
        Assert.Equal(new[] { "ore", "ore" }, sim.Belts.On(new(9, 3, 5)).Select(g => g.Name));
        Assert.Equal("plate", Assert.Single(sim.Belts.On(new(8, 3, 5))).Name);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Random_belts(int seed)
    {
        var random = new Random(seed);
        var sim = New();
        Simulation? twin = null;
        long put = 0;
        for (int turn = 0; turn < 900; turn++)
        {
            int what = random.Next(20), a = random.Next(1000), x = random.Next(4, 12), z = random.Next(4, 12), y = random.Next(5) == 0 ? 2 : 1;
            int did = 0;
            foreach (var s in twin == null ? new[] { sim } : new[] { sim, twin })
            {
                did = Act(s, what, a, new(x, y, z));
                s.Steps(turn % 3);
            }
            put += did;
            Assert.Equal(put, All(sim, "ore") + All(sim, "plate"));
            foreach (var at in Items(sim).GroupBy(i => (i.Cell, i.Side)))
            {
                var offsets = at.Select(i => i.Offset).Order().ToList();
                for (int i = 1; i < offsets.Count; i++) Assert.True(offsets[i] - offsets[i - 1] >= 250, $"{at.Key}: {string.Join(",", offsets)}");
            }
            if (twin != null) Same(sim, twin);
            if (turn % 30 == 10) twin = Load(Bytes(sim));
        }
        Assert.True(sim.Belts.ItemCount > 5);

        static int Act(Simulation s, int what, int a, Int3 cell)
        {
            var b = s.Belts;
            switch (what)
            {
                case < 7: b.Add(cell, a % 7 == 0 ? "fast belt" : "belt", a % 4, a % 9 == 0 ? (BeltWay)(1 + a % 4) : BeltWay.Ahead, a % 9 == 1); return 0;
                case 7: if (a % 2 == 0) b.Remove(cell); return 0;
                case 8: b.SetFilter(cell, a % 3 == 2 ? 3 : a % 3, a % 5 == 0 ? null : s.Good("ore")); return 0;
                case 9: return b.Take(cell) == null ? 0 : -1;
                case 10: if (a % 4 == 0) s.World.SetSolid(cell, a % 8 == 0 ? s.World.Materials.Id("stone") : MaterialTable.Air); return 0;
                default: return b.Put(cell, s.Good(a % 2 == 0 ? "ore" : "plate")) ? 1 : 0;
            }
        }
    }

    [Fact]
    public void Damaged_blocks_are_refused()
    {
        var sim = New();
        Lay(sim, new(2, 1, 5), 1, 4);
        sim.Belts.Add(new(6, 1, 5), "fast belt", 1, splits: true);
        sim.Belts.SetFilter(new(6, 1, 5), 1, sim.Good("gear"));
        Lay(sim, new(6, 1, 6), 2, 2);
        sim.Belts.Put(new(3, 1, 5), sim.Good("ore"));
        sim.Belts.Put(new(6, 1, 6), sim.Good("plate"));
        byte[] block = sim.World.CollectState().Single(x => x.Key == "belts").Bytes;
        for (int cut = 0; cut < block.Length; cut++) Try(block[..cut], mustFail: true);
        var random = new Random(5);
        for (int i = 0; i < 3000; i++)
        {
            var bad = (byte[])block.Clone();
            bad[random.Next(bad.Length)] ^= (byte)(1 << random.Next(8));
            Try(bad, mustFail: false);
        }

        void Try(byte[] bytes, bool mustFail)
        {
            using var r = new BinaryReader(new MemoryStream(bytes));
            try
            {
                BeltSim.Check(sim.World, r, 1);
                Assert.False(mustFail && r.BaseStream.Position == bytes.Length);
            }
            catch (Exception e) { Assert.True(e is InvalidDataException or EndOfStreamException or ArgumentException or FormatException, e.ToString()); }
        }
    }
}

[Collection("Timing")]
public class BeltTimingTests
{
    /// <summary>Six thousand pieces with some twenty thousand goods, moving and queued.</summary>
    [Fact]
    public void Thousands_of_belts_cost_little()
    {
        var sim = New(Hall(160));
        for (int row = 0; row < 40; row++)
            for (int x = 0; x < 150; x++)
                sim.Belts.Add(new(4 + x, 1, 4 + 3 * row), "belt", 1);
        for (int i = 0; i < 140; i++)
        {
            for (int row = 0; row < 40; row++)
                for (int x = 0; x < 150; x += 2)
                    if ((x * 7 + row + i) % 3 != 0) sim.Belts.Put(new(4 + x, 1, 4 + 3 * row), sim.Good("ore"));
            sim.Belts.Step();
        }
        Assert.True(sim.Belts.ItemCount > 18000, $"{sim.Belts.ItemCount}");
        double best = double.MaxValue;
        for (int round = 0; round < 10; round++)
        {
            for (int row = 0; row < 40; row++) sim.Belts.Take(new(153, 1, 4 + 3 * row)); // so that they go on
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 10; i++) sim.Belts.Step();
            best = Math.Min(best, watch.Elapsed.TotalMilliseconds / 10);
        }
        Assert.True(best < 1, $"{best:0.000} ms for a step");
        Assert.Equal(0, Allocations.Of(() => { for (int i = 0; i < 10; i++) sim.Belts.Step(); }));
    }
}
