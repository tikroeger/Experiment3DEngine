using Sim;
using static Sim.Tests.MoverTestWorld;
using static Sim.Tests.HoistTestWorld;

namespace Sim.Tests;

/// <summary>Two movers over a wheel: weight, friction, the brake, in step.</summary>
public class HoistTests
{
    // ---- weight ----

    [Fact]
    public void WhatRidesHasWeight()
    {
        var sim = Gallery();
        var lift = Basket(sim, "lift", 5, up: false);
        Assert.Equal(0, sim.Movers.LoadOf(lift));
        var a = sim.Spawn("a", new(6, 1, 5));
        Assert.Equal(75_000, sim.Movers.LoadOf(lift));
        var iron = Put(sim, "iron", new(7, 1, 5), 3);
        Assert.Equal(375_000, sim.Movers.LoadOf(lift));
        sim.World.SetFill(new(7, 1, 6), sim.World.Materials.Id("sand"), 100);
        Assert.Equal(375_000 + 630_000, sim.Movers.LoadOf(lift));
        sim.Spawn("beside", new(5, 1, 5));

        // The same on the way, and at the other end.
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => !lift.InGrid && lift.BetweenCells);
        Assert.Equal(1_005_000, sim.Movers.LoadOf(lift));
        Until(sim, () => lift.CurrentStop == "up");
        Assert.InRange(sim.Movers.LoadOf(lift), 1_005_000 - 630_000, 1_005_000); // the sand may run off
        sim.World.Entities.Remove(iron);
        Assert.InRange(sim.Movers.LoadOf(lift), 75_000, 705_000);
        Assert.Equal("up", sim.Movers.MoverUnder(a)?.CurrentStop);
    }

    [Fact]
    public void PeopleWeighWhatTheyWeighOnAPlate()
    {
        var sim = Gallery();
        var lift = Basket(sim, "lift", 5, up: false);
        sim.Spawn("a", new(6, 1, 5));
        sim.Traps.BodyWeight = a => 51.5;
        Assert.Equal(51_500, sim.Movers.LoadOf(lift));
        sim.Traps.BodyWeight = a => double.NaN;
        Assert.Equal(0, sim.Movers.LoadOf(lift));
    }

    [Fact]
    public void AHeapWeighsWhatTheLumpsDo()
    {
        var w = PlantWorld.Hall();
        var sim = new Simulation(w);
        Assert.Equal(1000 / 51, sim.Movers.GramsPerUnit(w.Materials.Id("coal")));
        Assert.Equal(3_900, sim.Movers.GramsPerUnit(w.Materials.Id("water")));
    }

    [Fact]
    public void AskingForTheWeightChangesNothing()
    {
        var (sim, _) = Pair(s => s with { Braked = true });
        sim.Spawn("a", new(6, Top, 5));
        Put(sim, "iron", new(7, 1, 9));
        sim.World.SetFill(new(7, Top, 6), sim.World.Materials.Id("snow"), 100);
        Run(sim, 70);
        byte[] before = Save(sim);
        foreach (var m in sim.Movers.All) Assert.True(sim.Movers.LoadOf(m) > 0);
        Assert.Equal(before, Save(sim));
    }

    // ---- by weight ----

    [Fact]
    public void TheHeavierSideGoesDown()
    {
        var (sim, h) = Pair();
        var a = sim.Spawn("a", new(6, Top, 5));
        for (int i = 0; i < 1000 && !(h.Mover.CurrentStop == "down"); i++) { sim.Step(); InStep(h); Assert.Equal(h.Mover.InGrid, h.Other!.InGrid); }
        Assert.Equal(("down", "up"), (h.Mover.CurrentStop, h.Other!.CurrentStop));
        Assert.Equal(1, a.Cell.Y);
        // Off he goes; nothing calls it back.
        sim.OrderMove(a, new(3, 1, 5));
        Run(sim, 600);
        Assert.Equal((new Int3(3, 1, 5), "down"), (a.Cell, h.Mover.CurrentStop));
        // Two on the one that is up now, and iron on the other: that is heavier, and nothing moves. Without it they go down.
        sim.Spawn("b", new(6, Top, 9));
        var iron = Put(sim, "iron", new(6, 1, 5), 2);
        Run(sim, 300);
        Assert.Equal("up", h.Other.CurrentStop);
        sim.World.Entities.Remove(iron);
        Until(sim, () => h.Other.CurrentStop == "down");
        Assert.Equal("up", h.Mover.CurrentStop);
    }

    [Fact]
    public void FrictionHolds()
    {
        var (sim, h) = Pair(s => s with { Friction = 75_000 });
        sim.Spawn("a", new(6, Top, 5));
        Run(sim, 400);
        Assert.Equal(("up", HoistState.Balanced), (h.Mover.CurrentStop, sim.Hoists.StateOf(h)));
        Put(sim, "iron", new(7, Top, 5));
        Until(sim, () => h.Mover.CurrentStop == "down", 600);
    }

    [Fact]
    public void MoreDifferenceIsFasterUpToALimit()
    {
        int Time(int people, long friction = 5_000)
        {
            var (sim, h) = Pair(s => s with { Friction = friction, SpeedPerKg = 5 }, m => m with { Speed = 900 });
            for (int i = 0; i < people; i++) sim.Spawn($"{i}", new(6 + i % 2, Top, 5 + i / 2));
            Until(sim, () => !h.Mover.InGrid);
            return Until(sim, () => h.Mover.InGrid);
        }
        // 70 kg at 5 mm/s for each: 350 mm/s for five metres. 145 kg: 725. 220 and more: 900.
        Assert.InRange(Time(1), 840, 880);
        Assert.InRange(Time(2), 405, 435);
        Assert.InRange(Time(3), 325, 350);
        Assert.Equal(Time(3), Time(4));
    }

    [Fact]
    public void TheBrakeHoldsBothAndALeverLetsItGo()
    {
        var (sim, h) = Pair(s => s with { Braked = true });
        var a = sim.Spawn("a", new(6, Top, 5));
        var b = sim.Spawn("b", new(10, Top, 5));
        var lever = Put(sim, "brake lever", new(11, Top, 5));
        Run(sim, 300);
        Assert.Equal(("up", HoistState.Braked), (h.Mover.CurrentStop, sim.Hoists.StateOf(h)));

        Assert.Equal(Reason.OutOfService, sim.ActionOn(b, lever, HoistSim.BrakeVerb).Refusal);
        lever.Set("hoist", "pair");
        Assert.True(sim.OrderInteract(b, lever, HoistSim.BrakeVerb));
        Until(sim, () => h.Mover.BetweenCells && Hoist.Height(h.Mover) < 3 * Mover.UnitsPerCell);
        Assert.False(h.Braked);
        // On again half way: there they hang.
        Assert.True(sim.OrderInteract(b, lever, HoistSim.BrakeVerb));
        Until(sim, () => h.Braked);
        var at = (h.Mover.Position, h.Other!.Position, a.Y);
        Run(sim, 300);
        Assert.Equal(at, (h.Mover.Position, h.Other.Position, a.Y));
        Assert.False(h.Mover.Moving || h.Other.Moving);
        Assert.True(sim.Hoists.Release(h));
        Assert.False(sim.Hoists.Release(h));
        Until(sim, () => h.Mover.CurrentStop == "down");
    }

    [Fact]
    public void ACounterweightAloneWillDo()
    {
        var sim = Gallery();
        var gate = Basket(sim, "gate", 5, up: false);
        var h = sim.Hoists.Add(new HoistSpec("flown", "gate") { Weight = 50_000, Counterweight = 100_000 });
        Until(sim, () => gate.CurrentStop == "up");
        var a = sim.Spawn("a", new(6, Top, 5));
        Until(sim, () => gate.CurrentStop == "down");
        sim.Despawn(a);
        Until(sim, () => gate.CurrentStop == "up");
        Assert.Null(h.Other);
    }

    [Fact]
    public void WhenTheWeightChangesOnTheWayItTurnsRound()
    {
        var (sim, h) = Pair();
        sim.Spawn("a", new(6, Top, 5));
        var iron = Put(sim, "iron", new(7, Top, 5), 2);
        Put(sim, "iron", new(7, 1, 9));
        Until(sim, () => h.Mover.BetweenCells && Hoist.Height(h.Mover) < 2 * Mover.UnitsPerCell);
        sim.World.Entities.Remove(iron);
        for (int i = 0; i < 900 && h.Mover.CurrentStop == null; i++) { sim.Step(); InStep(h); }
        Assert.Equal(("up", "down"), (h.Mover.CurrentStop, h.Other!.CurrentStop));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IfOneIsHeldUpBothStand(bool atTheStart)
    {
        var (sim, h) = Pair();
        var stone = new Int3(6, 3, 9); // over the one that goes up
        sim.World.SetSolid(stone, sim.World.Materials.Id("stone"));
        if (atTheStart) sim.Spawn("b", new(6, 1, 9)); // whose head would be in it at once
        Put(sim, "iron", new(7, Top, 5), 2);
        for (int i = 0; i < 600; i++) { sim.Step(); InStep(h); }
        Assert.Equal(HoistState.Blocked, sim.Hoists.StateOf(h));
        Assert.Equal(MoverObstacle.Solid, h.Other!.BlockedBy?.Kind);
        if (atTheStart) Assert.Equal(("up", "down"), (h.Mover.CurrentStop, h.Other.CurrentStop)); // one can still get off
        else Assert.True(h.Mover.CurrentStop == null && h.Other.CurrentStop == null);
        sim.World.SetSolid(stone, MaterialTable.Air);
        Until(sim, () => h.Mover.CurrentStop == "down");
        Assert.Equal("up", h.Other.CurrentStop);
    }

    [Fact]
    public void StoppingOneStopsBoth()
    {
        var (sim, h) = Pair();
        sim.Spawn("a", new(6, Top, 5));
        Until(sim, () => h.Mover.BetweenCells);
        sim.Movers.Stop(h.Other!);
        var at = h.Mover.Position;
        Run(sim, 100);
        Assert.Equal((at, HoistState.Stopped), (h.Mover.Position, sim.Hoists.StateOf(h)));
        sim.Movers.Start(h.Other!);
        Until(sim, () => h.Mover.CurrentStop == "down");
    }

    [Fact]
    public void ItTakesNoCallsAndNoWayLeadsOverIt()
    {
        var (sim, h) = Pair();
        var a = sim.Spawn("a", new(3, 1, 9));
        Assert.False(sim.Movers.GoTo(h.Mover, "down"));
        Assert.False(sim.Movers.Reverse(h.Mover));
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, new(12, Top, 9)).Why);
        Assert.Equal(Reason.Unreachable, sim.PreviewMove(a, new(12, Top, 9), out _).Why);
        var lever = sim.World.Entities.SpawnOnFace("lever", new(3, 2, 9), Axis.X)!;
        lever.Set("mover", "left");
        lever.Set("stop", "down");
        Assert.Equal(Reason.OutOfService, sim.ActionOn(a, lever, MoverSim.CallVerb).Refusal);
        // But one may walk onto it, and is carried.
        Assert.True(sim.OrderMove(a, new(7, 1, 9)));
        Until(sim, () => a.Cell == new Int3(7, 1, 9));
        Put(sim, "iron", new(7, Top, 5), 3);
        Until(sim, () => h.Other!.CurrentStop == "up");
        Assert.Equal(Top, a.Cell.Y);
        Assert.True(sim.OrderMove(a, new(12, Top, 9)));
        Until(sim, () => a.Cell == new Int3(12, Top, 9));
    }

    [Fact]
    public void TakenOffTheRopeTheyGoByThemselves()
    {
        var (sim, h) = Pair();
        sim.Spawn("a", new(6, Top, 5));
        Until(sim, () => h.Mover.BetweenCells);
        var (left, right) = (h.Mover, h.Other!);
        sim.Movers.Remove(right);
        Assert.False(h.Alive);
        Assert.Equal((0, null), (sim.Hoists.Count, left.Hoist));
        Until(sim, () => left.CurrentStop == "down");
        Assert.True(sim.Movers.GoTo(left, "up"));
        Until(sim, () => left.CurrentStop == "up");
    }

    [Fact]
    public void WhatDoesNotFitIsRefused()
    {
        var sim = Gallery();
        Basket(sim, "left", 5, up: true);
        Basket(sim, "right", 9, up: true);
        Basket(sim, "short", 13, up: false, m => m with { Points = new MoverPoint[] { new(new(6, 1, 13), "a"), new(new(6, 3, 13), "b") } });
        Basket(sim, "bus", 1, up: false, m => m with { Points = new MoverPoint[] { new(new(6, 1, 1), "a"), new(new(2, 1, 1), "b") } });
        void Refused(HoistSpec s) => Assert.Throws<ArgumentException>(() => sim.Hoists.Add(s));
        Refused(new("h", "left") { Other = "right" }); // both up
        Refused(new("h", "left") { Other = "short" });
        Refused(new("h", "left") { Other = "left" });
        Refused(new("h", "left") { Other = "nobody" });
        Refused(new("h", "bus"));
        Refused(new("h", "left") { Weight = -1 });
        Refused(new("", "left"));
        Assert.Equal(0, sim.Hoists.Count);
        Assert.Null(sim.Movers.Find("left")!.Hoist);
        sim.Hoists.Add(new("h", "left"));
        Refused(new("h", "right"));
        Refused(new("i", "left"));
    }

    [Fact]
    public void AFailingRuleForWeightLetsItStandAndEverybodyElseGoesOn()
    {
        var (sim, h) = Pair();
        var other = Basket(sim, "lift", 13, up: false);
        sim.Movers.GoTo(other, "up");
        sim.Spawn("a", new(6, Top, 5));
        Run(sim, 60);
        sim.Traps.BodyWeight = _ => throw new InvalidOperationException("no scales");
        for (int i = 0; i < 100; i++) Assert.Throws<InvalidOperationException>(sim.Step);
        Assert.Equal("up", h.Mover.CurrentStop);
        Assert.False(other.InGrid);
        sim.Traps.BodyWeight = null;
        Until(sim, () => h.Mover.CurrentStop == "down");
    }

    // ---- turns ----

    [Fact]
    public void InTurnsItMovesWhileTimePasses()
    {
        var (sim, h) = Pair(s => s with { Braked = true });
        var a = sim.Spawn("a", new(6, Top, 5));
        var b = sim.Spawn("b", new(12, Top, 5));
        Run(sim, 70);
        sim.EnterTurnMode();
        sim.Hoists.Release(h);
        var at = h.Mover.Position;
        for (int i = 0; i < 200 && !sim.ActionInProgress; i++) { sim.Step(); Assert.Equal(at, h.Mover.Position); } // somebody thinks: no time passes
        for (int i = 0; i < 4000 && h.Mover.CurrentStop != "down"; i++)
        {
            if (!sim.ActionInProgress) sim.EndTurn();
            sim.Step();
            InStep(h);
        }
        Assert.Equal(("down", 1), (h.Mover.CurrentStop, a.Cell.Y));
        sim.LeaveTurnMode();
        Assert.True(sim.OrderMove(a, new(3, 1, 5)));
        Until(sim, () => a.Cell == new Int3(3, 1, 5));
        Assert.Equal(12, b.Cell.X);
    }
}
