using Sim;
using static Sim.Tests.MoverTestWorld;
using static Sim.Tests.HoistTestWorld;

namespace Sim.Tests;

/// <summary>Hoists that somebody turns by hand.</summary>
public class HoistCrankTests
{
    private const long Strong = 15_000;

    /// <summary>A cage of 60 kg at the bottom and a crank beside it that belongs to it.</summary>
    private static (Simulation Sim, Hoist Hoist, Entity Crank) ByHand(long weight = 60_000, long counterweight = 0, string? node = null, Func<HoistSpec, HoistSpec>? with = null)
    {
        var sim = Gallery();
        Basket(sim, "cage", 5, up: false);
        var spec = new HoistSpec("coal", "cage") { Weight = weight, Counterweight = counterweight, Node = node, Crank = Strong };
        var h = sim.Hoists.Add(with == null ? spec : with(spec));
        return (sim, h, Crank(sim, new(4, 1, 9)));
    }

    private static Entity Crank(Simulation sim, Int3 at, string? stop = null)
    {
        AddCrank(sim);
        var crank = Put(sim, "crank", at);
        crank.Set("hoist", "coal");
        if (stop != null) crank.Set("stop", stop);
        return crank;
    }

    internal static void AddCrank(Simulation sim)
    {
        if (!sim.World.EntityDefs.TryGet("crank", out _))
            sim.World.EntityDefs.Add(new EntityDef("crank") { BlocksMovement = true, Verbs = new VerbDef[] { new(HoistSim.CrankVerb, 0.5, 1) } });
    }

    private static int TicksUp(Simulation sim, Hoist h, int most = 60_000)
    {
        int n = 0;
        for (; h.Mover.CurrentStop != "up" && n < most; n++) sim.Step();
        Assert.Equal("up", h.Mover.CurrentStop);
        return n;
    }

    [Fact]
    public void SomebodyWindsItUpAndIsDoneWhenItIsThere()
    {
        var (sim, h, crank) = ByHand();
        var a = sim.Spawn("a", new(2, 1, 9));
        string? ended = null;
        sim.WorkCompleted += (_, job) => ended = "done";
        sim.WorkFailed += (_, _, why) => ended = why.ToString();
        Assert.True(sim.OrderInteract(a, crank, HoistSim.CrankVerb));
        int ticks = TicksUp(sim, h);
        // 65 kg by five metres at 15 kg m a second: 21.7 seconds, and the way there.
        Assert.InRange(ticks, 1300, 1550);
        Run(sim, 60);
        Assert.Equal("done", ended);
        Assert.Null(a.Work);
        // There it stays, and goes down again by itself when it is called.
        Run(sim, 600);
        Assert.Equal("up", h.Mover.CurrentStop);
        Assert.Equal(Reason.None, sim.ActionOn(a, crank, HoistSim.CrankVerb).Refusal);
        Assert.True(sim.OrderInteract(a, crank, HoistSim.CrankVerb));
        Until(sim, () => h.Mover.CurrentStop == "down", 600);
        Assert.Equal("done", ended);
    }

    [Fact]
    public void ItMovesWithoutStandingBetweenTheGoes()
    {
        var (sim, h, crank) = ByHand();
        sim.OrderInteract(sim.Spawn("a", new(3, 1, 9)), crank, HoistSim.CrankVerb);
        Until(sim, () => h.Mover.Y > 1.5, 1000);
        for (int i = 0; i < 300; i++)
        {
            sim.Step();
            Assert.True(h.Mover.Velocity > 0, $"it stands in tick {i}");
        }
    }

    [Fact]
    public void HeavierIsSlowerAndACounterweightOrASecondPersonHelps()
    {
        int light = Time(60_000, 0), heavy = Time(120_000, 0), balanced = Time(120_000, 90_000), two = Time(120_000, 0, people: 2);
        Assert.InRange(heavy, light * 17 / 10, light * 21 / 10);
        Assert.True(balanced < light);
        Assert.InRange(two, heavy * 45 / 100, heavy * 60 / 100);

        static int Time(long weight, long counterweight, int people = 1)
        {
            var (sim, h, crank) = ByHand(weight, counterweight);
            foreach (int i in Enumerable.Range(0, people)) sim.OrderInteract(sim.Spawn($"{i}", new(3 + 2 * i, 1, 9)), crank, HoistSim.CrankVerb);
            return TicksUp(sim, h);
        }
    }

    [Fact]
    public void WhatWasTurnedIsInWhatWasLifted()
    {
        var (sim, h, crank) = ByHand();
        var a = sim.Spawn("a", new(3, 1, 9));
        int goes = 0;
        sim.Interacted += (_, _, _) => goes++;
        sim.OrderInteract(a, crank, HoistSim.CrankVerb);
        Until(sim, () => goes == 20);
        long lifted = Hoist.Height(h.Mover) * 65_000;
        Assert.Equal(20 * (Strong / 2) * Mover.UnitsPerCell, lifted + h.Paid);
        // Whoever lets go of it leaves it hanging there, and it does not go on for longer than two goes.
        sim.Stop(a);
        Run(sim, 90);
        double at = h.Mover.Y;
        Assert.InRange(at, 2, 5);
        Run(sim, 600);
        Assert.Equal(at, h.Mover.Y);
        Assert.Equal(HoistState.NoPower, sim.Hoists.StateOf(h));
        // Somebody else goes on with it.
        Assert.True(sim.OrderInteract(sim.Spawn("b", new(3, 1, 10)), crank, HoistSim.CrankVerb));
        TicksUp(sim, h);
    }

    [Fact]
    public void ACrankWithAStopBringsItThereAlsoFromTheMiddle()
    {
        var (sim, h, crank) = ByHand();
        var down = Crank(sim, new(4, 1, 11), "down");
        var a = sim.Spawn("a", new(3, 1, 10));
        Assert.Equal(Reason.AlreadyDone, sim.ActionOn(a, down, HoistSim.CrankVerb).Refusal);
        sim.OrderInteract(a, crank, HoistSim.CrankVerb);
        Until(sim, () => h.Mover.Y > 3);
        Assert.True(sim.OrderInteract(a, down, HoistSim.CrankVerb));
        Until(sim, () => h.Mover.CurrentStop == "down", 900);
        Run(sim, 100);
        Assert.Null(a.Work);
    }

    [Fact]
    public void WhatStandsInItsWay()
    {
        var (sim, h, crank) = ByHand();
        var a = sim.Spawn("a", new(3, 1, 9));
        sim.Hoists.Brake(h);
        Assert.Equal(Reason.OutOfService, sim.ActionOn(a, crank, HoistSim.CrankVerb).Refusal);
        sim.Hoists.Release(h);
        crank.Set("stop", "attic");
        Assert.Equal(Reason.OutOfService, sim.ActionOn(a, crank, HoistSim.CrankVerb).Refusal);
        crank.Set("stop", "");
        crank.Set("hoist", "none");
        Assert.Equal(Reason.OutOfService, sim.ActionOn(a, crank, HoistSim.CrankVerb).Refusal);
        crank.Set("hoist", "@coal"); // as a level says it
        Assert.Equal(Reason.None, sim.ActionOn(a, crank, HoistSim.CrankVerb).Refusal);

        // The brake while somebody is at it: the work fails and says so.
        Reason why = default;
        sim.WorkFailed += (_, _, w) => why = w;
        sim.OrderInteract(a, crank, HoistSim.CrankVerb);
        Until(sim, () => h.Mover.Y > 2);
        sim.Hoists.Brake(h);
        Run(sim, 60);
        Assert.Equal(Reason.OutOfService, why);

        // One without a crank has none.
        var other = Gallery();
        Basket(other, "cage", 5, up: false);
        other.Hoists.Add(new HoistSpec("coal", "cage"));
        Assert.Equal(Reason.OutOfService, other.ActionOn(other.Spawn("a", new(3, 1, 9)), Crank(other, new(4, 1, 9)), HoistSim.CrankVerb).Refusal);
    }

    [Fact]
    public void WithSomethingInTheWayNothingIsStoredUp()
    {
        var (sim, h, crank) = ByHand();
        Until(sim, () => h.Mover.InGrid, 10);
        sim.World.SetSolid(new(6, 4, 5), sim.World.Materials.Id("stone"));
        var a = sim.Spawn("a", new(3, 1, 9));
        sim.OrderInteract(a, crank, HoistSim.CrankVerb);
        Run(sim, 3000);
        Assert.Equal(HoistState.Blocked, sim.Hoists.StateOf(h));
        Assert.Equal(2 * (Strong / 2) * Mover.UnitsPerCell, h.Paid);
        Assert.NotNull(a.Work);
        sim.World.SetSolid(new(6, 4, 5), MaterialTable.Air);
        TicksUp(sim, h);
    }

    [Fact]
    public void TheShaftDoesItWhileItTurnsAndTheCrankWhenItStands()
    {
        var (sim, h, crank) = ByHand(weight: 4_000_000, node: "w", with: s => s with { Crank = 500_000 }); // more than the shaft holds when the motor is off
        var (motor, winch) = Shaft(sim, "w");
        Run(sim, 120);
        var a = sim.Spawn("a", new(3, 1, 9));
        // While it rests nobody knows yet whether the shaft will do it.
        Assert.Equal(Reason.None, sim.ActionOn(a, crank, HoistSim.CrankVerb).Refusal);
        sim.Movers.GoTo(h.Mover, "up");
        Until(sim, () => h.Mover.Y > 2);
        Assert.Equal(Reason.NothingToDo, sim.ActionOn(a, crank, HoistSim.CrankVerb).Refusal);
        motor.Enabled = false;
        Run(sim, 1200);
        Assert.Equal(HoistState.NoPower, sim.Hoists.StateOf(h));
        double at = h.Mover.Y;
        long used = winch.TotalCycles;
        Assert.True(sim.OrderInteract(a, crank, HoistSim.CrankVerb));
        Until(sim, () => h.Mover.Y > at + 0.5, 2000);
        Assert.Equal(used, winch.TotalCycles);
        // The engine runs again: it takes over, faster.
        Reason why = default;
        sim.WorkFailed += (_, _, w) => why = w;
        motor.Enabled = true;
        TicksUp(sim, h, 2000);
        Assert.Equal(Reason.NothingToDo, why);
    }

    [Fact]
    public void ItIsNoWayUpAloneButOneDown()
    {
        var (sim, h, crank) = ByHand();
        var a = sim.Spawn("a", new(3, 1, 5));
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, new(12, Top, 5)).Why);
        var b = sim.Spawn("b", new(12, Top, 5));
        // Two together: one stands in it, the other winds.
        sim.OrderMove(a, new(6, 1, 5));
        Until(sim, () => a.Cell == new Int3(6, 1, 5));
        sim.OrderInteract(sim.Spawn("c", new(3, 1, 9)), crank, HoistSim.CrankVerb);
        TicksUp(sim, h);
        Run(sim, 60);
        Assert.True(sim.OrderMove(a, new(12, Top, 6)));
        Until(sim, () => a.Cell == new Int3(12, Top, 6));
        // Down it goes on the brake.
        Assert.True(sim.OrderMove(b, new(2, 1, 5)));
        Until(sim, () => b.Cell == new Int3(2, 1, 5));
    }

    [Fact]
    public void InTurnsEachGoCostsItsPoints()
    {
        var (sim, h, crank) = ByHand();
        var a = sim.Spawn("a", new(3, 1, 9));
        sim.EnterTurnMode();
        int goes = 0;
        sim.Interacted += (_, _, _) => goes++;
        for (int turn = 0; turn < 40 && h.Mover.CurrentStop != "up"; turn++)
        {
            Until(sim, () => sim.ActiveAgent == a, 600);
            int points = a.ActionPoints, before = goes;
            Assert.True(sim.OrderInteract(a, crank, HoistSim.CrankVerb));
            for (int i = 0; i < 3000 && a.Work != null; i++) sim.Step();
            Assert.Null(a.Work);
            Assert.Equal(points - a.ActionPoints, goes - before);
            Assert.True(goes > before);
            sim.EndTurn();
        }
        Until(sim, () => h.Mover.CurrentStop == "up", 600);
    }

    [Fact]
    public void ASaveInTheMiddleGoesOnTheSame()
    {
        foreach (string? node in new[] { null, "w" })
        {
            var (sim, h, crank) = ByHand(node: node);
            if (node != null) Shaft(sim, "w").Motor.Enabled = false;
            sim.OrderInteract(sim.Spawn("a", new(3, 1, 9)), crank, HoistSim.CrankVerb);
            Until(sim, () => h.Mover.Y > 1.5, 2000);
            for (int n = 0; n < 3; n++)
            {
                Run(sim, 17);
                byte[] file = Save(sim);
                var again = new Simulation(Floor(1));
                Known(again);
                AddCrank(again);
                WorldSerializer.LoadInto(again.World, new MemoryStream(file));
                Assert.Equal(file, Save(again));
                Assert.Equal(Strong, again.Hoists.Find("coal")!.Spec.Crank);
                Run(sim, 200);
                Run(again, 200);
                Assert.Equal(Save(sim), Save(again));
            }
        }
    }

    /// <summary>A block as it was written before there were cranks, and as it is now.</summary>
    private static byte[] Block(int version, long crank, long paid, long handPace, int gap = 0)
    {
        var file = new MemoryStream();
        var w = new BinaryWriter(file);
        w.Write(1); w.Write("coal"); w.Write("cage"); w.Write(false);
        w.Write(60_000L); w.Write(0L); w.Write(5_000L); w.Write(20); w.Write(true); w.Write(false);
        if (version >= 2) w.Write(crank);
        w.Write(true);
        if (version >= 2 && crank > 0) { w.Write(paid); w.Write(gap); w.Write(handPace); }
        return file.ToArray();
    }

    private static HoistSim.Saved Read(byte[] block, int version) => Assert.Single(HoistSim.Read(new BinaryReader(new MemoryStream(block)), version));

    [Fact]
    public void ABlockFromBeforeThereWereCranksIsRead()
    {
        var saved = Read(Block(1, 0, 0, 0), 1);
        Assert.Equal(new HoistSpec("coal", "cage") { Weight = 60_000, Braked = true }, saved.Spec);
        Assert.True(saved.Braked);
        Assert.Equal((Strong, 5L, 7L), (Read(Block(2, Strong, 5, 7), 2) is var now ? now.Spec.Crank : 0, now.Paid, now.HandPace));
    }

    [Fact]
    public void ADamagedBlockIsNotTaken()
    {
        foreach (var (crank, paid, pace) in new[] { (-1L, 0L, 0L), (HoistSpec.MaxWeight + 1, 0, 0), (Strong, -1, 0), (Strong, long.MaxValue, 0), (Strong, 0, -1), (Strong, 0, long.MaxValue) })
            Assert.Throws<InvalidDataException>(() => Read(Block(2, crank, paid, pace), 2));
        foreach (int gap in new[] { -1, 61 }) Assert.Throws<InvalidDataException>(() => Read(Block(2, Strong, 5, 7, gap), 2));
        byte[] good = Block(2, Strong, 5, 7, 60);
        for (int n = 0; n < good.Length; n++) Assert.True(Record.Exception(() => Read(good[..n], 2)) is EndOfStreamException or InvalidDataException, $"cut at {n}");
        Assert.Throws<InvalidDataException>(() => Read(good.Append((byte)0).ToArray(), 2));
    }

    [Fact]
    public void ASpecOutOfRangeIsRefused()
    {
        foreach (long bad in new[] { -1, HoistSpec.MaxWeight + 1 })
            Assert.Contains("crank", Assert.Throws<ArgumentException>(() => ByHand(with: s => s with { Crank = bad })).Message);
    }
}
