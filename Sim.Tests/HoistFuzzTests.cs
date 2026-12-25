using Sim;
using Xunit.Abstractions;
using static Sim.Tests.MoverTestWorld;
using static Sim.Tests.HoistTestWorld;

namespace Sim.Tests;

/// <summary>Anything at any time to hoists of both kinds: both ends stay in step, nothing is lost, and every save goes on as it would have.</summary>
public class HoistFuzzTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void InStepWhateverHappens(int seed)
    {
        var sim = Gallery();
        MoverPoint[] Points(int z) => new MoverPoint[] { new(new(6, 1, z), "a", 20), new(new(6, 3, z), "b", 20), new(new(6, 4, z), "c", 20), new(new(6, Top, z), "d", 20) };
        MoverSpec With(MoverSpec m, int z, bool up) => m with { Points = Points(z), Start = up ? 3 : 0, Acceleration = seed % 2 * 700, OnAgent = MoverRule.PushOrCrush };
        // Side by side: what one shoves aside falls into the way of the other.
        for (int i = 0; i < 4; i++) { int z = 3 + 2 * i, k = i; Basket(sim, "abcd"[i].ToString(), z, up: false, m => With(m, z, k % 2 == 1)); }
        sim.Hoists.Add(new("weight", "a") { Other = "b", SpeedPerKg = 9 });
        sim.Hoists.Add(new("shaft", "d") { Other = "c", Weight = 90_000, Counterweight = 60_000, Node = "w" });
        var (motor, winch) = Shaft(sim, "w");
        for (int i = 0; i < 5; i++) sim.Spawn($"{i}", new(1 + i, 1, 1));
        var random = new Random(seed);
        ushort sand = sim.World.Materials.Id("sand"), stone = sim.World.Materials.Id("stone");
        var stones = new List<Int3>();
        int fill = 0, moved = 0, turned = 0, ways = 0;
        Simulation? copy = null;

        for (int t = 0; t < 5000; t++)
        {
            int what = random.Next(260), seed2 = random.Next();
            fill += Do(sim, what, seed2, count: true);
            if (copy != null) Do(copy, what, seed2, count: false);
            var before = sim.Movers.All.Select(m => m.Position.Y).ToArray();
            sim.Step();
            copy?.Step();
            int k = 0;
            foreach (var m in sim.Movers.All) if (m.Position.Y != before[k++]) moved++;
            foreach (var h in sim.Hoists.All)
            {
                InStep(h);
                Assert.True(h.SameCalls());
                Assert.True(h.Paid >= 0);
            }
            Assert.Equal(fill, TotalFill(sim));
            Assert.Equal(motor.TotalCycles, sim.Networks.Ledger(PlantKit.Rotation).Lost + sim.Networks.Held(PlantKit.Rotation) + winch.TotalCycles);
            if (t % 250 == 40) copy = LoadKnown(Save(sim));
            if (t % 250 == 39 && copy != null) Assert.Equal(Save(sim), Save(copy));
        }
        output.WriteLine($"{moved} moves, {turned} brakes and stops, {ways} ways found, {winch.TotalCycles} units");
        Assert.True(moved > 1500 && winch.TotalCycles > 0);

        int Do(Simulation s, int what, int seed2, bool count)
        {
            var r = new Random(seed2);
            var cell = new Int3(r.Next(6, 8), r.Next(1, Top + 1), r.Next(3, 11));
            var mover = s.Movers.All.ElementAt(r.Next(4));
            var hoist = s.Hoists.All.ElementAt(r.Next(2));
            switch (what)
            {
                case < 6: s.Movers.GoTo(mover, "abcd"[r.Next(4)].ToString()); break;
                case < 8: s.Movers.Reverse(mover); break;
                case 8: if (s.Movers.Stop(mover) && count) turned++; break;
                case < 12: s.Movers.Start(mover); break;
                case 12: if (s.Hoists.Brake(hoist) && count) turned++; break;
                case < 16: s.Hoists.Release(hoist); break;
                case < 24: if (s.OrderMove(s.Agents[r.Next(5)], new(r.Next(5, 12), r.Next(2) == 0 ? 1 : Top, r.Next(1, 12))) && count) ways++; break;
                case < 27: s.World.Entities.Spawn(r.Next(2) == 0 ? "iron" : "crate", cell); break;
                case < 31: if (s.World.Entities.All.FirstOrDefault(e => e.Id % 3 == r.Next(3)) is { } e) s.World.Entities.Remove(e); break;
                case 31:
                    if (s.World.GetFill(cell).Amt > 0 || s.World.GetSolid(cell) != MaterialTable.Air || s.World.ClaimedByMover(cell)) break;
                    s.World.SetFill(cell, sand, 60);
                    return 60;
                case 32:
                    if (s.World.GetSolid(cell) != MaterialTable.Air || s.World.GetFill(cell).Amt > 0 || s.World.ClaimedByMover(cell)) break;
                    s.World.SetSolid(cell, stone);
                    if (count) stones.Add(cell);
                    break;
                case < 37: foreach (var c in stones) s.World.SetSolid(c, MaterialTable.Air); break;
                case 37: s.Networks.FindNode("motor")!.Enabled = r.Next(3) > 0; break;
            }
            return 0;
        }
    }
}
