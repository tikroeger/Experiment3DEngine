using Sim;
using static Sim.Tests.PlantWorld;

namespace Sim.Tests;

public class MachineRandomTests
{
    /// <summary>Anything at any time; nothing is lost or doubled, a run continued from a file goes on like the first, and the bookkeeping agrees with a machine made anew.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Random_play(int seed)
    {
        var random = new Random(seed);
        var sim = New();
        Simulation? twin = null;
        var added = new SortedDictionary<string, long> { ["ore"] = 0, ["coal"] = 0, ["plate"] = 0, ["gear"] = 0, ["slag"] = 0 };
        string[] types = { "press", "smelter", "engine", "box", "arm" };
        for (int turn = 0; turn < 500; turn++)
        {
            int what = random.Next(14), a = random.Next(1000), b = random.Next(1000), x = random.Next(2, 26), z = random.Next(2, 26);
            string good = added.Keys.ElementAt(a % added.Count);
            int before = 0;
            foreach (var s in twin == null ? new[] { sim } : new[] { sim, twin })
            {
                int put = Act(s, what, a, b, x, z, good);
                if (s == sim) before = put; else Assert.Equal(before, put);
                s.Steps(turn % 3);
            }
            added[good] += before;
            foreach (var (g, n) in added)
            {
                var l = sim.Machines.Ledger(sim.Good(g));
                Assert.Equal(n + l.Made - l.Used, All(sim, g));
            }
            if (twin != null) Same(sim, twin);
            if (turn % 25 == 10)
            {
                twin = Load(Bytes(sim));
                Same(sim, twin);
                if (turn % 2 == 0) twin.Networks.LoadPendingState(); // else its pipes are there with the first step or change
            }
        }
        Assert.True(sim.Machines.Ledger(sim.Good("plate")).Made > 0);
        // Its own pieces of pipe are those of the machines there are.
        foreach (var e in sim.Entities.All.ToList()) sim.Entities.Remove(e);
        Assert.All(sim.Networks.Nodes, n => Assert.Same(MotorNode, n.Def));

        int Act(Simulation s, int what, int a, int b, int x, int z, string good)
        {
            var all = s.Machines.All;
            var m = all.Count == 0 ? null : all[b % all.Count].Entity;
            var nets = s.Networks;
            switch (what)
            {
                case 0 or 1:
                    if (all.Count < 25 && s.Entities.Spawn(types[a % types.Length], new(x, 1, z), b % 4) is { } made && made.Def.Name == "press")
                        s.Machines.Choose(made, a % 3 == 0 ? "gears" : "plates");
                    return 0;
                case 2 or 3 or 4 when m != null: return s.Machines.Put(m, s.Good(good), 1 + a % 9);
                case 13 when m != null: s.Steps(8); return s.Machines.Put(m, s.Good(good), 2);
                case 5 when m != null:
                    int n = s.Machines.Take(m, s.Good(good), 1 + a % 5);
                    return s.Entities.SpawnGoods(s.Good(good), new(x, 1, z), n) - n; // what finds no place there is given up
                case 6 when m != null: s.Entities.PlaceInCells(m, new(x, 1, z), a % 4); return 0;
                case 7 when m != null && a % 3 == 0: s.Entities.Remove(m); return 0;
                case 7 when m != null && a % 3 == 1: s.Machines.Destroy(m); return 0;
                case 8 when m != null: s.Machines.Hit(m, a % 60); return 0;
                case 9 when m != null: s.Machines.Mend(m, 100); s.Machines.Switch(m, a % 4 != 0); return 0;
                case 10 or 11:
                    // A driven shaft beside a machine.
                    if (m == null) return 0;
                    nets.LoadPendingState();
                    ushort shaft = nets.Catalog.KindId("shaft");
                    foreach (var press in all)
                    {
                        if (press.Def!.Name != "press") continue;
                        var cell = press.Entity!.Cell + Turning.Cell(new(-1, 0, 1), press.Entity.Def.Size, press.Entity.Rotation);
                        if (!nets.AddSegment(cell, shaft)) continue;
                        nets.AddNode(MotorNode, cell);
                        break;
                    }
                    return 0;
                case 12:
                    nets.LoadPendingState();
                    if (nets.Segments.Any())
                    {
                        var seg = nets.Segments.OrderBy(q => (q.Cell.X, q.Cell.Y, q.Cell.Z, q.Kind)).ElementAt(a % nets.SegmentCount);
                        nets.DestroySegment(seg.Cell, seg.Kind);
                    }
                    return 0;
            }
            return 0;
        }
    }

    /// <summary>A handler that saves, removes, or loads while machines are being told of leaves everything whole.</summary>
    [Fact]
    public void Handlers_may_do_anything()
    {
        for (int kind = 0; kind < 4; kind++)
        {
            var sim = New();
            byte[]? start = null, last = null;
            var smelters = Enumerable.Range(0, 5).Select(i => sim.Entities.Spawn("smelter", new(4 + 3 * i, 1, 5))!).ToList();
            foreach (var s in smelters)
            {
                sim.Machines.Put(s, sim.Good("ore"), 2);
                sim.Machines.Put(s, sim.Good("coal"), 2);
            }
            start = Bytes(sim);
            int told = 0, thrown = 0;
            sim.Machines.StatusChanged += m =>
            {
                told++;
                last = Bytes(sim);
                if (kind == 1 && m.Entity!.Alive && told % 3 == 0) sim.Entities.Remove(m.Entity);
                if (kind == 2 && told == 7) WorldSerializer.LoadInto(sim.World, new MemoryStream(start));
                if (kind == 3) throw new InvalidOperationException("a handler");
            };
            for (int i = 0; i < 180; i++)
                try { sim.Step(); }
                catch (Exception e) when (kind == 3 && e.ToString().Contains("a handler")) { thrown++; }
            Assert.True(told > 0 && (kind != 3 || thrown > 0));
            var twin = Load(last!);
            twin.Steps(5);
            foreach (var good in new[] { "ore", "coal" })
                Assert.Equal(10, All(sim, good) + sim.Machines.Ledger(sim.Good(good)).Used);
            Assert.Equal(sim.Machines.Ledger(sim.Good("plate")).Made, All(sim, "plate"));
        }
    }

    [Fact]
    public void Idle_and_running_machines_allocate_nothing()
    {
        var sim = New();
        for (int i = 0; i < 8; i++) sim.Entities.Spawn(i % 2 == 0 ? "smelter" : "box", new(2 + 3 * i, 1, 5));
        sim.Entities.Spawn("press", new(5, 1, 15));
        sim.Steps(5);
        Assert.Equal(0, Allocations.Of(() => { for (int i = 0; i < 100; i++) sim.Machines.Step(); }));
    }
}
