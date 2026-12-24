using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>What a view needs to draw movers without looking at everything every frame.</summary>
public class MoverViewTests
{
    /// <summary>
    /// A view that keeps what it has seen: <see cref="Look"/> after every step says whether a body
    /// looks different although its version is the same, and whether the lists hold what they should.
    /// </summary>
    internal sealed class View
    {
        private readonly Dictionary<Mover, (int Version, bool InGrid, string Broken, string Fill)> _last = new();
        private readonly List<(int EntityId, Mover Mover)> _displaced = new();
        private readonly List<int> _falling = new();

        /// <summary>How often fill changed on the way.</summary>
        public int FillOnTheWay { get; private set; }
        public int MostDisplaced { get; private set; }
        public int MostFalling { get; private set; }

        public void Look(Simulation sim)
        {
            foreach (var gone in _last.Keys.Where(m => !m.Alive).ToArray()) _last.Remove(gone);
            foreach (var m in sim.Movers.All)
            {
                var now = (m.Version, m.InGrid,
                    string.Concat(Enumerable.Range(0, m.Body.Cells.Count).Select(i => m.CellBroken(i) ? 'x' : '.')) + "|" +
                    string.Concat(Enumerable.Range(0, m.Body.Faces.Count).Select(i => m.FaceBroken(i) ? 'x' : '.')),
                    string.Join(" ", m.CarriedFill));
                if (_last.TryGetValue(m, out var then))
                {
                    bool same = then.Broken == now.Item3 && then.Fill == now.Item4;
                    Assert.True(same || then.Version < now.Version, $"{m.Name} at tick {sim.Tick}: {then} -> {now}");
                    if (!then.InGrid && !m.InGrid)
                    {
                        Assert.Equal(then.Broken, now.Item3);
                        if (then.Fill != now.Item4) FillOnTheWay++;
                    }
                }
                if (m.InGrid) Assert.Equal((0, 0, 0), m.Displacement);
                _last[m] = now;
            }

            sim.Movers.ListDisplaced(_displaced);
            Assert.Equal(_displaced.Count, _displaced.Select(d => d.EntityId).Distinct().Count());
            Assert.Equal(_displaced.OrderBy(d => d.Mover.Id).ThenBy(d => d.EntityId), _displaced);
            sim.Falls.ListFalling(_falling);
            Assert.Equal(_falling.Order().Distinct(), _falling);
            foreach (var e in sim.World.Entities.All)
            {
                var by = _displaced.Find(d => d.EntityId == e.Id).Mover;
                Assert.Equal(by?.Displacement ?? default, sim.Movers.EntityOffset(e));
                if (sim.Falls.HeightAbove(e) != 0) Assert.Contains(e.Id, _falling);
            }
            foreach (var m in sim.Movers.All)
                foreach (int id in m.CarriedEntities)
                    if (sim.World.Entities.Get(id) != null) Assert.Contains((id, m), _displaced);
            foreach (int id in _falling) Assert.NotNull(sim.World.Entities.Get(id));
            MostDisplaced = Math.Max(MostDisplaced, _displaced.Count);
            MostFalling = Math.Max(MostFalling, _falling.Count);
        }
    }

    [Fact]
    public void WhatIsPushedIsInTheListToo()
    {
        var sim = new Simulation(Floor());
        var block = sim.Movers.Add(new MoverSpec("block", MoverBody.Block(new(1, 2, 2), sim.World.Materials.Id("stone")),
            new MoverPoint[] { new(new(2, 1, 5), "a"), new(new(15, 1, 5), "b") }) { OnEntity = MoverRule.Push, Speed = 1000 })!;
        var crate = sim.World.Entities.Spawn("crate", new(5, 1, 6))!;
        var view = new View();
        var list = new List<(int EntityId, Mover Mover)>();
        sim.Movers.GoTo(block, "b");
        int pushed = 0;
        Until(sim, () =>
        {
            view.Look(sim);
            sim.Movers.ListDisplaced(list);
            if (list.Count > 0)
            {
                Assert.Equal((crate.Id, block), Assert.Single(list));
                Assert.Empty(block.CarriedEntities);
                pushed++;
            }
            return block.CurrentStop == "b";
        });
        Assert.True(pushed > 300);
        view.Look(sim);
        sim.Movers.ListDisplaced(list);
        Assert.Empty(list);
    }

    [Fact]
    public void ABodyLooksTheSameUntilItsVersionGoesUp()
    {
        var (sim, lift) = Lift();
        var w = sim.World;
        ushort snow = w.Materials.Id("snow");
        var view = new View();
        int Trip(string to, Action? halfWay = null)
        {
            sim.Movers.GoTo(lift, to);
            Until(sim, () => { view.Look(sim); return !lift.InGrid; });
            int version = lift.Version;
            Until(sim, () => { view.Look(sim); return lift.InGrid || lift.Y > 2.5 && lift.Y < 4; });
            halfWay?.Invoke();
            Until(sim, () => { view.Look(sim); return lift.InGrid; });
            return lift.Version - version;
        }

        Assert.Equal(0, Trip("up")); // nothing on it and nothing broken: one mesh does for ever
        Assert.Equal(0, lift.Version);
        Assert.Equal(0, Trip("down"));

        w.SetFill(new(6, 1, 5), snow, 120);
        int before = lift.Version;
        Assert.Equal(1, Trip("up")); // put down when it arrives
        Assert.Equal(2, lift.Version - before); // and taken up when it left
        w.SetFill(new(6, 6, 5), MaterialTable.Air, 0);
        Assert.Equal(0, Trip("down"));
        Assert.Equal(0, view.FillOnTheWay);

        // It goes up into snow: that is taken along, on the way.
        Assert.InRange(Trip("up", () => w.SetFill(new(7, lift.Origin.Y + 2, 6), snow, 90)), 2, 20);
        Assert.True(view.FillOnTheWay > 0);
        Assert.Equal(90, w.GetFill(new(7, 6, 6)).Amt);
        w.SetFill(new(7, 6, 6), MaterialTable.Air, 0);

        // Broken at a stop: noticed when it leaves.
        before = lift.Version;
        w.SetFace(new(7, 6, 6), Axis.Y, MaterialTable.Air);
        Assert.Equal(0, Trip("down"));
        Assert.Equal(1, lift.Version - before);
        Assert.Equal(1, Enumerable.Range(0, lift.Body.Faces.Count).Count(lift.FaceBroken));
    }

    [Fact]
    public void AskingEveryFrameAllocatesNothing()
    {
        var (sim, lift) = Lift();
        sim.Falls.Enabled = true;
        var chest = sim.World.Entities.Spawn("chest", new(6, 1, 5))!;
        var falling = sim.World.Entities.Spawn("crate", new(2, 25, 2))!;
        sim.Movers.GoTo(lift, "up");
        var view = new View();
        Until(sim, () => { view.Look(sim); return !lift.InGrid && sim.Falls.HeightAbove(falling) != 0; });
        var displaced = new List<(int EntityId, Mover Mover)>(4);
        var ids = new List<int>(4);
        Assert.Equal(0, Allocations.Of(() =>
        {
            for (int i = 0; i < 1000; i++) { sim.Movers.ListDisplaced(displaced); sim.Falls.ListFalling(ids); }
        }));
        Assert.Equal((chest.Id, lift), Assert.Single(displaced));
        Assert.Equal(falling.Id, Assert.Single(ids));
        Until(sim, () => { view.Look(sim); return sim.Falls.HeightAbove(falling) == 0 && lift.InGrid; });
        sim.Falls.ListFalling(ids);
        Assert.Empty(ids);
    }
}
