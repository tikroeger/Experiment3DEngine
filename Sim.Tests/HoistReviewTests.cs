using Sim;
using Xunit.Abstractions;
using static Sim.Tests.MoverTestWorld;
using static Sim.Tests.HoistTestWorld;

namespace Sim.Tests;

/// <summary>What was found in reading the hoists: ends that are jammed and reversed, wires nobody asks, and blocks that are gone.</summary>
public class HoistReviewTests(ITestOutputHelper output)
{
    /// <summary>Two full blocks on one rope that a shaft turns. The lighter one goes down, and somebody stands where it is to be. Up again it goes without the shaft.</summary>
    private static (Simulation Sim, Hoist Hoist, Mover Jammed, Mover Docked, Agent InTheWay) Jam(bool otherJams)
    {
        var sim = Gallery();
        ushort wood = sim.World.Materials.Id("wood");
        MoverSpec Full(MoverSpec m) => m with { Body = MoverBody.Block(new(2, 1, 2), wood) };
        Basket(sim, "left", 5, up: !otherJams, Full);
        Basket(sim, "right", 9, up: otherJams, Full);
        var h = sim.Hoists.Add(new HoistSpec("pair", "left") { Other = "right", Weight = otherJams ? 90_000 : 60_000, Counterweight = otherJams ? 60_000 : 90_000, Node = "w" });
        Shaft(sim, "w");
        Run(sim, 120);
        var (jammed, docked) = otherJams ? (h.Other!, h.Mover) : (h.Mover, h.Other!);
        sim.Movers.GoTo(jammed, "down");
        Until(sim, () => jammed.Y < 1.4);
        var a = sim.Spawn("a", jammed.Points[0].Cell);
        Until(sim, () => docked.InGrid);
        Run(sim, 20);
        Assert.Equal((false, true, HoistState.Blocked), (jammed.InGrid, docked.InGrid, sim.Hoists.StateOf(h)));
        return (sim, h, jammed, docked, a);
    }

    /// <summary>As good as its save, and that can be loaded.</summary>
    private static void CanBeSaved(Simulation sim)
    {
        byte[] file = Save(sim);
        Assert.Equal(file, Save(LoadKnown(file)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AJammedEndThatIsReversedAndCalledBack(bool otherJams, bool repeatedly)
    {
        var (sim, h, jammed, docked, a) = Jam(otherJams);
        Assert.True(sim.Movers.Reverse(jammed));
        Assert.True(sim.Movers.GoTo(jammed, "down"));
        for (int t = 0; t < 2000; t++)
        {
            if (t == 10) sim.Teleport(a, new(2, 1, 1)); // up it would only press against their head
            if (repeatedly && t < 300) sim.Movers.GoTo(jammed, "down"); // as somebody does who waits there
            sim.Step();
            Assert.True(h.SameCalls(), $"tick {t}");
            InStep(h);
            if (t % 50 == 0 || t < 40) CanBeSaved(sim);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReversedTwiceAndSentOn(bool otherJams)
    {
        // Back to where it stands, and then away: the end that is in its place leaves with the call to go there still on the other.
        var (sim, h, jammed, docked, a) = Jam(otherJams);
        Run(sim, 100); // the other one has stayed as long as it does at a stop
        sim.Movers.Reverse(jammed);
        sim.Movers.Reverse(jammed);
        sim.Movers.GoTo(jammed, "up");
        for (int t = 0; t < 1500; t++)
        {
            if (t == 0) sim.Teleport(a, new(2, 1, 1));
            sim.Step();
            Assert.True(h.SameCalls(), $"tick {t}");
            if (t % 50 == 0) CanBeSaved(sim);
        }
    }

    /// <summary>Blocks on ropes with people under them, who come and go, and all of it reversed and called at random; the copies go on as the first.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void JammedEndsReversedAndCalledAtRandom(int seed)
    {
        var sim = Gallery();
        ushort wood = sim.World.Materials.Id("wood");
        MoverSpec With(MoverSpec m, int z, bool up) => m with
        {
            Body = MoverBody.Block(new(2, 1, 2), wood), Start = up ? 2 : 0, Speed = 4000,
            Points = new MoverPoint[] { new(new(6, 1, z), "a", 1), new(new(6, 3, z), "b", 1), new(new(6, Top, z), "c", 1) },
        };
        Basket(sim, "left", 5, false, m => With(m, 5, false));
        Basket(sim, "right", 9, false, m => With(m, 9, true));
        // Halfway up for the one is halfway down for the other.
        sim.Movers.Remove(sim.Movers.Find("right")!);
        sim.Movers.Add(With(new MoverSpec("right", MoverBody.Block(new(2, 1, 2), wood), Array.Empty<MoverPoint>()), 9, true) with
            { Points = new MoverPoint[] { new(new(6, 1, 9), "a", 1), new(new(6, 4, 9), "b", 1), new(new(6, Top, 9), "c", 1) } });
        sim.Hoists.Add(new HoistSpec("pair", "left") { Other = "right", Weight = 60_000, Counterweight = 60_000, Node = "w" });
        Shaft(sim, "w");
        Run(sim, 120);
        for (int i = 0; i < 4; i++) sim.Spawn($"{i}", new(1 + i, 1, 1));
        var random = new Random(seed);
        int jams = 0, back = 0;
        Simulation? copy = null;
        for (int t = 0; t < 6000; t++)
        {
            int what = random.Next(100), which = random.Next(2), stop = random.Next(3), who = random.Next(4), dx = random.Next(2), dz = random.Next(2);
            Do(sim, count: true);
            if (copy != null) Do(copy, count: false);
            sim.Step();
            copy?.Step();
            var h = sim.Hoists.Find("pair")!;
            Assert.True(h.SameCalls(), $"tick {t}");
            Assert.Equal((Top - 1) * Mover.UnitsPerCell, Hoist.Height(h.Mover) + Hoist.Height(h.Other!));
            if (t % 100 != 0) continue;
            byte[] file = Save(sim);
            if (copy != null) Assert.Equal(file, Save(copy));
            copy = LoadKnown(file);
            Assert.Equal(file, Save(copy));

            void Do(Simulation s, bool count)
            {
                var m = s.Movers.Find(which == 0 ? "left" : "right")!;
                var a = s.Agents[who];
                if (count && s.Movers.All.Any(x => x.Docking)) jams++;
                // Who stands in its way before it is there goes away; under it they stay.
                foreach (var x in s.Movers.All)
                    if (!x.Docking && x.BlockedBy is { AgentId: >= 0 } b) s.Teleport(s.AgentById(b.AgentId)!, new(1 + b.AgentId % 4, 1, 1));
                switch (what)
                {
                    case < 5: s.Movers.GoTo(m, "abc"[stop].ToString()); break;
                    case 5: if (s.Movers.Reverse(m) && count) back++; break;
                    case < 8: // the jammed one, back and called to where it is
                        foreach (var j in s.Movers.All.Where(x => x.Docking).ToList())
                            if (s.Movers.Reverse(j)) s.Movers.GoTo(j, j.Points[j.At].Stop!);
                        break;
                    case < 60: // somebody under the one that comes down
                        if (m is { InGrid: false, Docking: false } && m.Points[0].Cell is var under && m.Y - under.Y < 1.6 && m.Y > under.Y + 0.1) s.Teleport(a, under + new Int3(dx, 0, dz));
                        break;
                    case < 62: s.Teleport(a, new(1 + who, 1, 1)); break;
                    case 62: if (which == 0) s.Hoists.Brake(m.Hoist!); break;
                    case < 70: s.Hoists.Release(m.Hoist!); break;
                }
            }
        }
        output.WriteLine($"{jams} ticks with a jam, {back} turned round");
        Assert.True(jams > 100 && back > 20);
    }

    [Fact]
    public void AnElectricWinchWithoutASourceHasNoPower()
    {
        var sim = Gallery();
        Basket(sim, "cage", 5, up: false);
        var h = sim.Hoists.Add(new HoistSpec("lift", "cage") { Weight = 200_000, Node = "w" });
        var nets = sim.Networks;
        for (int x = 2; x < 6; x++) nets.AddSegment(new(x, 1, 15), nets.Catalog.KindId(PlantKit.Wire.Name));
        nets.AddNode(PlantKit.HoistMachines.Single(d => d.Name == "electric_winch"), new(5, 1, 15)).Name = "w";
        Run(sim, 60);
        var a = sim.Spawn("a", new(3, 1, 5));
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, new(12, Top, 5)).Why);
        sim.Movers.GoTo(h.Mover, "up");
        for (int t = 0; t < 100; t++)
        {
            sim.Step();
            Assert.Equal(HoistState.NoPower, sim.Hoists.StateOf(h));
        }
        // With one it is a way, also before anybody asks the wire for anything.
        var source = nets.AddNode(new NetworkNodeDef("dynamo", 10, NetworkPortDef.Out(PlantKit.Power, 1)), new(2, 1, 15));
        Until(sim, () => h.Mover.CurrentStop == "up", 700);
        sim.Movers.GoTo(h.Mover, "down");
        Until(sim, () => h.Mover.CurrentStop == "down");
        Run(sim, 120);
        Assert.True(sim.OrderMove(a, new(12, Top, 5)));
        Until(sim, () => a.Cell == new Int3(12, Top, 5));
        source.Enabled = false;
        Run(sim, 60);
        Assert.Equal(Reason.Unreachable, sim.OrderMove(sim.Spawn("b", new(3, 1, 7)), new(12, Top, 7)).Why);
    }

    [Fact]
    public void WhatIsGoneIsInNobodysWay()
    {
        // By weight: the heavier end is blocked, then both weigh the same and nothing wants to move.
        var (sim, h) = Pair();
        var iron = Put(sim, "iron", new(6, Top, 5));
        sim.World.SetSolid(new(6, 3, 5), sim.World.Materials.Id("stone"));
        Until(sim, () => h.Mover.BlockedBy != null, 1000);
        sim.World.Entities.Remove(iron);
        Run(sim, 60);
        Assert.Equal(HoistState.Balanced, sim.Hoists.StateOf(h));
        sim.World.SetSolid(new(6, 3, 5), MaterialTable.Air);
        Run(sim, 60);
        Assert.Equal((null, null, HoistState.Balanced), (h.Mover.BlockedBy, h.Other!.BlockedBy, sim.Hoists.StateOf(h)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheEndThatIsBlockedSaysSo(bool secondFirst)
    {
        var (sim, h) = Pair();
        Put(sim, "iron", new(6, Top, 5));
        ushort stone = sim.World.Materials.Id("stone");
        // The left one goes down, the right one up.
        Int3 left = new(6, secondFirst ? 1 : 3, 5), right = new(6, 5, 9);
        var (first, then) = secondFirst ? (right, left) : (left, right);
        sim.World.SetSolid(first, stone);
        Until(sim, () => h.Mover.BlockedBy != null || h.Other!.BlockedBy != null, 1000);
        sim.World.SetSolid(then, stone);
        sim.World.SetSolid(first, MaterialTable.Air);
        Until(sim, () => (secondFirst ? h.Mover : h.Other!).BlockedBy != null, 1000);
        Run(sim, 30);
        Assert.Null((secondFirst ? h.Other! : h.Mover).BlockedBy);
        sim.World.SetSolid(then, MaterialTable.Air);
        Until(sim, () => h.Mover.CurrentStop == "down", 2000);
        Assert.NotEqual(HoistState.Blocked, sim.Hoists.StateOf(h));
    }

    [Fact]
    public void AWinchWithAnotherNameTakesNothingMore()
    {
        var (sim, h, motor, winch) = Driven();
        sim.Movers.GoTo(h.Mover, "up");
        Until(sim, () => h.Mover.Y > 2 && winch.Throttle > 0);
        winch.Name = "another";
        Run(sim, 12);
        long used = winch.TotalCycles;
        Run(sim, 1200);
        Assert.Equal((0, used), (winch.Throttle, winch.TotalCycles));
        long lifted = Hoist.Height(h.Mover) * (200_000 + 5_000);
        Assert.Equal(used * HoistSim.UnitLifts * Mover.UnitsPerCell, lifted + h.Paid);
        winch.Name = "coal winch";
        Until(sim, () => h.Mover.CurrentStop == "up");
    }

    // ---- what stands or lies before a cage ----

    /// <summary>A crate or sand under the end that goes down, in the open or where there is no room for it beside. A lone lift is asked first: a hoist does as that does.</summary>
    [Theory]
    [InlineData(false, "crate", false, false)]
    [InlineData(false, "crate", false, true)]
    [InlineData(true, "crate", false, false)]
    [InlineData(true, "crate", false, true)]
    [InlineData(false, "sand", false, false)]
    [InlineData(false, "sand", true, false)]
    [InlineData(false, "sand", true, true)]
    [InlineData(true, "sand", false, false)]
    [InlineData(true, "sand", false, true)]
    [InlineData(true, "sand", true, false)]
    [InlineData(true, "sand", true, true)]
    public void SomethingBeforeACage(bool block, string what, bool pit, bool second)
    {
        var (lone, m, _) = Before(hoist: false);
        lone.Movers.GoTo(m, "down");
        Run(lone, 900);
        var (sim, end, h) = Before(hoist: true);
        int fill = TotalFill(sim);
        var told = new List<MoverEvent>();
        sim.Movers.Happened += e => { if (e.Kind == MoverEventKind.Blocked) told.Add(e); };
        sim.Movers.GoTo(end, "down");
        for (int t = 0; t < 900; t++)
        {
            sim.Step();
            InStep(h!);
            Assert.Equal(fill, TotalFill(sim));
            if (t % 60 == 0) CanBeSaved(sim);
        }
        output.WriteLine($"lone at {m.Y:0.00} {m.BlockedBy}; on the rope at {end.Y:0.00} {end.BlockedBy}, {sim.Hoists.StateOf(h!)}, told {told.Count}");
        Assert.Equal((m.CurrentStop, m.BlockedBy?.Kind, m.Y), (end.CurrentStop, end.BlockedBy?.Kind, end.Y));
        Assert.Equal(end.BlockedBy != null ? HoistState.Blocked : HoistState.Resting, sim.Hoists.StateOf(h!));
        Assert.InRange(told.Count, end.BlockedBy != null ? 1 : 0, 1);
        if (end.BlockedBy == null) return;
        // Once it is gone it goes on by itself.
        foreach (var e in sim.Entities.All.Where(e => e.Def.Name == "crate").ToList()) sim.World.Entities.Remove(e);
        for (int x = 6; x <= 7; x++)
            for (int y = 1; y <= 3; y++)
                for (int z = 0; z < 2; z++) sim.World.SetFill(new(x, y, (second ? 9 : 5) + z), MaterialTable.Air, 0);
        Until(sim, () => end.CurrentStop == "down", 1000);
        Assert.Equal("up", h!.OtherOf(end)!.CurrentStop);

        (Simulation, Mover, Hoist?) Before(bool hoist)
        {
            var sim = Gallery();
            ushort wood = sim.World.Materials.Id("wood"), stone = sim.World.Materials.Id("stone"), sand = sim.World.Materials.Id("sand");
            MoverSpec Body(MoverSpec s) => block ? s with { Body = MoverBody.Block(new(2, 1, 2), wood) } : s;
            int z = second ? 9 : 5;
            Mover end;
            Hoist? h = null;
            if (hoist)
            {
                var left = Basket(sim, "left", 5, up: !second, Body);
                var right = Basket(sim, "right", 9, up: second, Body);
                end = second ? right : left;
                h = sim.Hoists.Add(new HoistSpec("pair", "left") { Other = "right", Weight = 60_000, Counterweight = 60_000, Node = "w" });
                Shaft(sim, "w");
            }
            else end = Basket(sim, "left", z, up: true, Body);
            if (pit)
                for (int x = 4; x <= 9; x++)
                    for (int y = 1; y <= 2; y++)
                        for (int w = z - 2; w <= z + 3; w++)
                            if (x is < 6 or > 7 || w < z || w > z + 1)
                                if (sim.Movers.All.All(m => !(m.Origin.Y <= 2 && x is 6 or 7 && w - m.Origin.Z is 0 or 1))) sim.World.SetSolid(new(x, y, w), stone);
            if (what == "crate") Put(sim, "crate", new(6, 1, z));
            else
                for (int x = 6; x <= 7; x++)
                    for (int w = z; w <= z + 1; w++) sim.World.SetFill(new(x, 1, w), sand, 200);
            Run(sim, 120);
            return (sim, end, h);
        }
    }

    /// <summary>A crate in front of it, and one that presses on things; power that comes and goes, or a brake, makes it press no oftener.</summary>
    [Theory]
    [InlineData("brake", true)]
    [InlineData("brake", false)]
    [InlineData("stop", true)]
    [InlineData("stop", false)]
    [InlineData("power", false)]
    public void BrakeAndStopPressNoOftener(string how, bool somebody)
    {
        var sim = Gallery();
        Basket(sim, "cage", 5, up: true, m => m with { OnAgent = MoverRule.Crush, OnEntity = MoverRule.Crush });
        var h = sim.Hoists.Add(new HoistSpec("coal", "cage") { Weight = 200_000, Counterweight = 400_000, Node = "w" });
        var (_, winch) = Shaft(sim, "w");
        if (somebody) sim.Spawn("a", new(6, 1, 5));
        else Put(sim, "crate", new(6, 1, 5));
        Run(sim, 120);
        var at = new List<int>();
        int now = 0;
        sim.Movers.Happened += e => { if (e.Kind == MoverEventKind.Crushed) at.Add(now); };
        sim.Movers.GoTo(h.Mover, "down");
        Until(sim, () => at.Count > 0);
        for (now = 1; now <= 1200; now++)
        {
            bool off = now % 20 < 2;
            if (how == "power") winch.Enabled = now % 12 >= 6;
            else if (how == "brake" && off) sim.Hoists.Brake(h);
            else if (how == "brake") sim.Hoists.Release(h);
            else if (off) sim.Movers.Stop(h.Mover);
            else sim.Movers.Start(h.Mover);
            sim.Step();
        }
        for (int i = 1; i < at.Count; i++) Assert.True(at[i] - at[i - 1] >= 60, string.Join(", ", at));
        Assert.InRange(at.Count, 14, 21);
    }
}
