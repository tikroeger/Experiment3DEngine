using Sim;
using Xunit.Abstractions;
using static Sim.Tests.MoverTestWorld;
using static Sim.Tests.HoistTestWorld;

namespace Sim.Tests;

/// <summary>Hoists that a shaft turns.</summary>
public class HoistShaftTests(ITestOutputHelper output)
{
    /// <summary>What a trip takes in ticks from the call, and in units off the shaft.</summary>
    private static (int Ticks, long Units) Trip(Simulation sim, Hoist h, NetworkNode winch, string to)
    {
        long before = winch.TotalCycles;
        Assert.True(sim.Movers.GoTo(h.Mover, to));
        int ticks = Until(sim, () => h.Mover.CurrentStop == to);
        Run(sim, 60);
        return (ticks, winch.TotalCycles - before);
    }

    [Fact]
    public void ItGoesUpOnThePowerOfTheShaftAndDownForNothing()
    {
        var (sim, h, _, winch) = Driven();
        Put(sim, "iron", new(6, 1, 5), 3);
        var up = Trip(sim, h, winch, "up");
        var down = Trip(sim, h, winch, "down");
        output.WriteLine($"up {up}, down {down}");
        // 505 kg by 5 m at 30 kg m a unit are 84.2, and some that it still has in hand.
        Assert.InRange(up.Units, 85, 95);
        Assert.InRange(up.Ticks, 300, 360); // 5 m at 1 m/s, and as long as it takes to get power
        Assert.Equal(0, down.Units);
        Assert.InRange(down.Ticks, 295, 305);
    }

    [Fact]
    public void ACounterweightSavesPower()
    {
        long Units(long counterweight, out int ticks)
        {
            var (sim, h, _, winch) = Driven(counterweight);
            Put(sim, "iron", new(6, 1, 5), 3);
            (ticks, long units) = Trip(sim, h, winch, "up");
            return units;
        }
        long plain = Units(0, out int t0), half = Units(200_000, out int t1), all = Units(500_000, out _);
        output.WriteLine($"without {plain}, 200 kg {half}, 500 kg {all}");
        Assert.InRange(half, 50, 62); // 305 kg
        Assert.InRange(all, 1, 3); // the friction
        Assert.InRange(t1 - t0, -10, 10);
    }

    [Fact]
    public void ACounterweightThatIsHeavierThanTheCageHasToBeLiftedItself()
    {
        var (sim, h, _, winch) = Driven(400_000);
        Assert.Equal(0, Trip(sim, h, winch, "up").Units); // 200 kg of cage: it is pulled up
        Assert.InRange(Trip(sim, h, winch, "down").Units, 34, 42);
    }

    [Fact]
    public void AHeavyLoadGoesSlower()
    {
        int Time(int iron)
        {
            var (sim, h, _, winch) = Driven(strength: 4);
            Put(sim, "iron", new(6, 1, 5), iron);
            return Trip(sim, h, winch, "up").Ticks;
        }
        // 4 units a step lift 1200 kg at 1 m/s.
        int light = Time(5), heavy = Time(20);
        output.WriteLine($"{light}, {heavy}");
        Assert.InRange(light, 300, 360);
        Assert.InRange(heavy, 540, 640); // 2205 kg
    }

    [Fact]
    public void AWeakEngineSlowsItAndWithoutOneItStandsOnItsBrake()
    {
        var (sim, h, motor, winch) = Driven();
        Put(sim, "iron", new(6, 1, 5), 20); // 2205 kg by 5 m are 368 units: nearly all that a shaft of eight cells holds at 300
        sim.Movers.GoTo(h.Mover, "up");
        Until(sim, () => Hoist.Height(h.Mover) > Mover.UnitsPerCell);
        motor.Enabled = false;
        long full = h.Mover.Velocity;
        Until(sim, () => Hoist.Height(h.Mover) > 3 * Mover.UnitsPerCell);
        long later = h.Mover.Velocity;
        Assert.InRange(later, 1, full - 1);
        Until(sim, () => sim.Hoists.StateOf(h) == HoistState.NoPower, 2000);
        Run(sim, 60);
        output.WriteLine($"{full}, {later}, stands at {Hoist.Height(h.Mover) / (double)Mover.UnitsPerCell:0.00}");
        long at = Hoist.Height(h.Mover);
        Assert.InRange(at, 3 * Mover.UnitsPerCell, 5 * Mover.UnitsPerCell - 1);
        for (int i = 0; i < 600; i++) { sim.Step(); Assert.Equal(at, Hoist.Height(h.Mover)); }
        motor.Enabled = true;
        motor.Throttle = 20;
        Until(sim, () => h.Mover.CurrentStop == "up");
        Run(sim, Simulation.MaterialInterval);
        Assert.Equal(0, winch.Throttle);
    }

    [Fact]
    public void ItGoesDownWithoutAShaft()
    {
        var (sim, h, motor, winch) = Driven();
        Trip(sim, h, winch, "up");
        motor.Enabled = false;
        Run(sim, 3000);
        Assert.Equal(0, sim.Networks.Reading(winch, 0));
        sim.Movers.GoTo(h.Mover, "down");
        Until(sim, () => h.Mover.CurrentStop == "down", 400);
        sim.Movers.GoTo(h.Mover, "up");
        Run(sim, 400);
        Assert.Equal(("down", HoistState.NoPower), (h.Mover.CurrentStop, sim.Hoists.StateOf(h)));
    }

    [Fact]
    public void ItTakesPowerOnlyWhileItMovesAndTheBooksBalance()
    {
        var (sim, h, motor, winch) = Driven();
        var iron = Put(sim, "iron", new(6, 1, 5), 4);
        long lifted = 0;
        var nets = sim.Networks;
        for (int trip = 0; trip < 6; trip++)
        {
            string to = trip % 2 == 0 ? "up" : "down";
            sim.Movers.GoTo(h.Mover, to);
            for (int i = 0; i < 500; i++)
            {
                long before = Hoist.Height(h.Mover), weight = 205_000 + sim.Movers.LoadOf(h.Mover);
                sim.Step();
                if (trip == 2 && i == 200) sim.Hoists.Brake(h);
                if (trip == 2 && i == 300) sim.Hoists.Release(h);
                lifted += Math.Max(0, Hoist.Height(h.Mover) - before) * weight;
                Assert.Equal(motor.TotalCycles, nets.Ledger(PlantKit.Rotation).Lost + nets.Held(PlantKit.Rotation) + winch.TotalCycles);
                Assert.Equal(h.Seen * HoistSim.UnitLifts * Mover.UnitsPerCell, sim.Tick % Simulation.MaterialInterval == 0 ? lifted + h.Paid : h.Seen * HoistSim.UnitLifts * Mover.UnitsPerCell);
            }
            Assert.Equal(to, h.Mover.CurrentStop);
            long rested = winch.TotalCycles;
            Run(sim, 120);
            Assert.Equal(rested, winch.TotalCycles);
        }
        Assert.True(iron.Alive);
    }

    [Fact]
    public void TwoCagesOnOneShaftComeWhenEitherIsCalled()
    {
        var sim = Gallery();
        Basket(sim, "left", 5, up: true);
        Basket(sim, "right", 9, up: false);
        var h = sim.Hoists.Add(new HoistSpec("pair", "left") { Other = "right", Weight = 200_000, Counterweight = 200_000, Node = "w" });
        var (_, winch) = Shaft(sim, "w");
        Run(sim, 120);
        Put(sim, "iron", new(6, 1, 9), 3);
        Assert.True(sim.Movers.GoTo(h.Other!, "up"));
        for (int i = 0; i < 400; i++) { sim.Step(); InStep(h); }
        Assert.Equal(("down", "up"), (h.Mover.CurrentStop, h.Other!.CurrentStop));
        Assert.InRange(winch.TotalCycles, 50, 62); // the cages hold each other
        Assert.Empty(h.Mover.Calls);
        Assert.Empty(h.Other.Calls);
        Assert.True(sim.Movers.GoTo(h.Mover, "up"));
        Until(sim, () => h.Mover.CurrentStop == "up");
        Assert.True(h.Other.CurrentStop == "down");
    }

    [Fact]
    public void AStopHalfWay()
    {
        var sim = Gallery();
        MoverPoint[] Points(int z) => new MoverPoint[] { new(new(6, 1, z), "a"), new(new(6, 3, z), "b"), new(new(6, 4, z), "c"), new(new(6, Top, z), "d") };
        Basket(sim, "left", 5, up: false, m => m with { Points = Points(5) });
        Basket(sim, "right", 9, up: false, m => m with { Points = Points(9), Start = 3 });
        var h = sim.Hoists.Add(new HoistSpec("pair", "left") { Other = "right", Node = "w" });
        Shaft(sim, "w");
        sim.Movers.GoTo(h.Mover, "d");
        sim.Movers.GoTo(h.Other!, "b"); // where the first is at c
        Until(sim, () => h.Mover.CurrentStop == "c");
        Assert.Equal("b", h.Other!.CurrentStop);
        Until(sim, () => h.Mover.CurrentStop != null && h.Mover.CurrentStop != "c");
        Assert.Equal(("d", "a"), (h.Mover.CurrentStop, h.Other.CurrentStop));
    }

    // ---- finding ways ----

    [Fact]
    public void NoWayIsPromisedThatItCannotGo()
    {
        var (sim, h, motor, winch) = Driven();
        var a = sim.Spawn("a", new(3, 1, 5));
        Int3 up = new(12, Top, 5), down = new(3, 1, 5);
        Assert.True(sim.PreviewMove(a, up, out var route));
        Assert.Null(route!.Ride!.Travel); // how long it takes depends on what the shaft gives
        Assert.True(sim.OrderMove(a, up));
        Until(sim, () => a.Cell == up);

        motor.Enabled = false;
        Run(sim, 3000);
        var b = sim.Spawn("b", new(3, 1, 7));
        Assert.Equal(Reason.Unreachable, sim.OrderMove(b, up).Why);
        // Down it needs no shaft: it is up here.
        Assert.True(sim.OrderMove(a, down));
        Until(sim, () => a.Cell == down);
        // But then it is down, and cannot come for whoever is up.
        var c = sim.Spawn("c", new(12, Top, 9));
        Assert.Equal(Reason.Unreachable, sim.OrderMove(c, down).Why);

        motor.Enabled = true;
        Run(sim, 300);
        Assert.True(sim.OrderMove(b, up));
        Until(sim, () => b.Cell == up);
        sim.Hoists.Brake(h);
        Assert.Equal(Reason.Unreachable, sim.OrderMove(b, down).Why);
        Assert.True(winch.TotalCycles > 0);
    }

    [Fact]
    public void InTurnsAWayLeadsOverItToo()
    {
        var (sim, h, motor, winch) = Driven();
        var a = sim.Spawn("a", new(5, 1, 5));
        sim.EnterTurnMode();
        Assert.True(sim.OrderMove(a, new(10, Top, 5)));
        for (int i = 0; i < 6000 && a.Cell != new Int3(10, Top, 5); i++)
        {
            if (!sim.ActionInProgress && sim.ActiveAgent != null && sim.Movers.TripOf(a) == null) sim.EndTurn();
            sim.Step();
        }
        Assert.Equal(new Int3(10, Top, 5), a.Cell);
        Assert.True(winch.TotalCycles > 40);
        // Without power it is no way in turns either.
        motor.Enabled = false;
        sim.LeaveTurnMode();
        Run(sim, 3000);
        sim.Movers.GoTo(h.Mover, "down");
        Until(sim, () => h.Mover.CurrentStop == "down");
        sim.EnterTurnMode();
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, new(3, 1, 5)).Why);
    }

    [Fact]
    public void WhoWaitsForItGivesUpWhenThePowerIsGone()
    {
        var (sim, h, motor, _) = Driven();
        sim.Movers.GoTo(h.Mover, "up");
        Until(sim, () => h.Mover.CurrentStop == "up");
        var a = sim.Spawn("a", new(3, 1, 5));
        var why = Reason.None;
        sim.Movers.TripFailed += (_, _, r) => why = r;
        Assert.True(sim.OrderMove(a, new(12, Top, 5)));
        motor.Enabled = false;
        for (int x = 3; x < 9; x++) sim.Networks.RemoveSegment(new(x, 1, 15), sim.Networks.Catalog.KindId(PlantKit.Shaft.Name)); // or it would go up on what the shaft holds
        int ticks = Until(sim, () => !why.IsNone, 6000);
        output.WriteLine($"{why} after {ticks}");
        Assert.Equal(Reason.Unreachable, why);
    }

    [Fact]
    public void ACallIsRefusedWhenItCannotCome()
    {
        var (sim, h, motor, _) = Driven();
        var a = sim.Spawn("a", new(3, 1, 5));
        var defs = sim.World.EntityDefs;
        defs.Add(new EntityDef("button") { Verbs = new VerbDef[] { new(MoverSim.CallVerb, 0.2, 1) } });
        var button = Put(sim, "button", new(3, 1, 6));
        button.Set("mover", "cage");
        button.Set("stop", "up");
        motor.Enabled = false;
        Run(sim, 3000);
        Assert.Equal(Reason.OutOfService, sim.ActionOn(a, button, MoverSim.CallVerb).Refusal);
        motor.Enabled = true;
        Run(sim, 300);
        Assert.True(sim.OrderInteract(a, button, MoverSim.CallVerb));
        Until(sim, () => h.Mover.CurrentStop == "up");
    }

    [Fact]
    public void AnElectricWinch()
    {
        var sim = Gallery();
        Basket(sim, "cage", 5, up: false);
        var h = sim.Hoists.Add(new HoistSpec("lift", "cage") { Weight = 200_000, Node = "w" });
        var nets = sim.Networks;
        for (int x = 2; x < 6; x++) nets.AddSegment(new(x, 1, 15), nets.Catalog.KindId(PlantKit.Wire.Name));
        var source = nets.AddNode(new NetworkNodeDef("dynamo", 10, NetworkPortDef.Out(PlantKit.Power, 1)), new(2, 1, 15));
        nets.AddNode(PlantKit.HoistMachines.Single(d => d.Name == "electric_winch"), new(5, 1, 15)).Name = "w";
        Run(sim, 60);
        sim.Movers.GoTo(h.Mover, "up");
        Until(sim, () => h.Mover.CurrentStop == "up", 500);
        Assert.True(source.TotalCycles > 30);
    }

    [Fact]
    public void AWinchAsAMachineOfThePlant()
    {
        var sim = new Simulation(PlantWorld.Hall());
        PlantMachines.AddTo(sim, ash: null, hoists: true);
        Assert.Contains(sim.Networks.Catalog.Nodes, n => n.Name == "winch");
        Assert.NotNull(sim.Machines.DefOf("winch"));
        // Built like any machine, and joined to the hoist by its name.
        var w = sim.World;
        w.SetSolidBox(new(12, 1, 3), new(14, 5, 6), w.Materials.Id("stone"));
        sim.Movers.Add(new MoverSpec("cage", MoverBody.Platform(1, 1, w.Materials.Id("wood")), new MoverPoint[] { new(new(11, 1, 4), "down"), new(new(11, 6, 4), "up") }) { Speed = 1000 });
        var h = sim.Hoists.Add(new HoistSpec("lift", "cage") { Weight = 300_000, Node = "my winch" });
        var winch = PlantBuildTests.Put(sim, "electric_winch", new(5, 1, 4));
        winch.Set(InstrumentKeys.Name, "my winch");
        var nets = sim.Networks;
        for (int x = 2; x < 9; x++) for (int z = 3; z < 6; z++) nets.AddSegment(new(x, 1, z), nets.Catalog.KindId(PlantKit.Wire.Name));
        nets.AddNode(new NetworkNodeDef("dynamo", 10, NetworkPortDef.Out(PlantKit.Power, 1)), new(2, 1, 3));
        Run(sim, 60);
        Assert.NotNull(nets.FindNode("my winch"));
        Assert.True(sim.Movers.GoTo(h.Mover, "up"));
        Run(sim, 100);
        Assert.InRange(Hoist.Height(h.Mover), 1, 5 * Mover.UnitsPerCell - 1);
        sim.Machines.Switch(winch, false);
        Run(sim, 60);
        Assert.Equal(HoistState.NoPower, sim.Hoists.StateOf(h));
        sim.Machines.Switch(winch, true);
        Until(sim, () => h.Mover.CurrentStop == "up", 600);
        Assert.InRange(nets.FindNode("my winch")!.TotalCycles, 51, 58); // 305 kg by 5 m

        var plain = new Simulation(PlantWorld.Hall());
        PlantMachines.AddTo(plain, ash: null);
        Assert.DoesNotContain(plain.Networks.Catalog.Nodes, n => n.Name == "winch");
    }
}
