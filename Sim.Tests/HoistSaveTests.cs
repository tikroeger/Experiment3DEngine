using Sim;
using static Sim.Tests.MoverTestWorld;
using static Sim.Tests.HoistTestWorld;

namespace Sim.Tests;

/// <summary>Hoists in saves: nothing without any, exactly on from everywhere with some, and no damaged file is taken.</summary>
public class HoistSaveTests
{
    /// <summary>A pair by weight, a cage on a shaft, a lift without a rope, and people who come and go on them.</summary>
    internal static Simulation Busy()
    {
        var sim = Gallery();
        sim.World.SetSolidBox(new(8, Top - 1, 0), new(20, Top - 1, 23), sim.World.Materials.Id("stone"));
        Basket(sim, "left", 1, up: true);
        Basket(sim, "right", 5, up: false);
        Basket(sim, "cage", 9, up: false);
        Basket(sim, "lift", 13, up: false, m => m with { Acceleration = 400 });
        sim.Hoists.Add(new HoistSpec("pair", "left") { Other = "right", Weight = 20_000, Counterweight = 20_000, SpeedPerKg = 7 });
        sim.Hoists.Add(new HoistSpec("coal", "cage") { Weight = 150_000, Counterweight = 60_000, Node = "w" });
        Shaft(sim, "w", strength: 1, z: 18);
        for (int i = 0; i < 4; i++) sim.Spawn($"{i}", new(2 + i, 1, 21));
        Put(sim, "iron", new(6, Top, 1));
        sim.World.SetFill(new(7, 1, 9), sim.World.Materials.Id("sand"), 60);
        return sim;
    }

    /// <summary>One tick of a play that depends on nothing but the world.</summary>
    internal static void Play(Simulation sim)
    {
        long t = sim.Tick;
        if (t % 700 == 20) sim.OrderMove(sim.Agents[0], new(12, Top, 9));
        if (t % 700 == 350) sim.OrderMove(sim.Agents[0], new(3, 1, 9));
        if (t % 900 == 100) sim.OrderMove(sim.Agents[1], new(6, 1, 5));
        if (t % 900 == 500) sim.OrderMove(sim.Agents[1], new(12, Top, 5));
        if (t % 400 == 60) sim.OrderMove(sim.Agents[2], t % 800 < 400 ? new(12, Top, 14) : new(3, 1, 14));
        if (t % 1100 == 250) sim.Movers.GoTo(sim.Movers.Find("cage")!, t % 2200 < 1100 ? "up" : "down");
        var pair = sim.Hoists.Find("pair")!;
        if (t % 650 == 300) sim.Hoists.Brake(pair);
        if (t % 650 == 420) sim.Hoists.Release(pair);
        if (t % 1300 == 640 && sim.World.Entities.At(sim.Movers.Find("left")!.Origin).FirstOrDefault() is { } iron) sim.World.Entities.Remove(iron);
        if (t % 1300 == 1000) sim.World.Entities.Spawn("iron", sim.Movers.Find("left")!.Origin);
        sim.Step();
        InStep(pair);
    }

    [Fact]
    public void AWorldWithoutHoistsSaysNothingAboutThem()
    {
        var sim = Gallery();
        Basket(sim, "lift", 5, up: false);
        Run(sim, 50);
        byte[] before = Save(sim);
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == Hoists);
        var plain = LoadKnown(before);
        Assert.Null(plain.HoistsIfAny);
        Assert.DoesNotContain(HoistSim.SystemName, plain.SystemsIn(StepPhase.AfterWorld));
        Assert.Equal(before, Save(plain));
        var h = sim.Hoists.Add(new("h", "lift"));
        Assert.Contains(sim.World.CollectState(), b => b.Key == Hoists);
        sim.Hoists.Remove(h);
        Assert.Equal(before, Save(sim));
    }

    [Fact]
    public void TheSamePlayTwiceIsTheSame()
    {
        Simulation a = Busy(), b = Busy();
        for (int i = 0; i < 2600; i++)
        {
            Play(a);
            Play(b);
            if (i % 200 == 0) Assert.Equal(Save(a), Save(b));
        }
        Assert.Equal(Save(a), Save(b));
    }

    [Fact]
    public void ASaveAtAnyTickGoesOnExactly()
    {
        var sim = Busy();
        var saves = new List<(long Tick, byte[] File)>();
        int moving = 0, powered = 0;
        for (int i = 0; i < 2600; i++)
        {
            if (i % 37 == 5) saves.Add((sim.Tick, Save(sim)));
            Play(sim);
            var pair = sim.Hoists.Find("pair")!;
            var coal = sim.Hoists.Find("coal")!;
            if (pair.Mover.BetweenCells) moving++;
            if (coal.Mover.BetweenCells && coal.Paid > 0) powered++;
        }
        Assert.True(moving > 500 && powered > 300, $"{moving}, {powered}");
        byte[] end = Save(sim);
        foreach (var (tick, file) in saves)
        {
            var again = LoadKnown(file);
            Assert.Equal(file, Save(again));
            while (again.Tick < sim.Tick) Play(again);
            Assert.True(end.AsSpan().SequenceEqual(Save(again)), $"from tick {tick}");
        }
    }

    [Fact]
    public void AWorldReadBeforeThereIsASimulationHasItsHoists()
    {
        var sim = Busy();
        for (int i = 0; i < 400; i++) Play(sim);
        byte[] file = Save(sim);
        var world = Known(new Simulation(Floor(1))).World.EntityDefs is { } defs ? new World(MaterialTable.CreateDefault(), defs) : null!;
        WorldSerializer.LoadInto(world, new MemoryStream(file));
        var again = Known(new Simulation(world));
        Assert.Equal(2, again.Hoists.Count);
        Assert.Same(again.Movers.Find("right"), again.Hoists.Find("pair")!.Other);
        Assert.Equal(file, Save(again));
        for (int i = 0; i < 300; i++) { Play(sim); Play(again); }
        Assert.Equal(Save(sim), Save(again));
    }

    [Fact]
    public void AFileWithoutTheBlockLeavesNoHoists()
    {
        var sim = Busy();
        var h = sim.Hoists.Find("pair")!;
        WorldSerializer.LoadInto(sim.World, new MemoryStream(Save(new Simulation(Floor()))));
        Assert.Equal((0, false), (sim.Hoists.Count, h.Alive));
        Run(sim, 20);
    }

    [Fact]
    public void ADamagedBlockIsRefusedOrCanBePlayed()
    {
        var sim = Busy();
        for (int i = 0; i < 330; i++) Play(sim);
        Assert.InRange(BlockDamage.Try(sim.World, Hoists), 200, 5000);
    }

    [Theory]
    [InlineData("no movers")]
    [InlineData("another mover")]
    [InlineData("out of step")]
    [InlineData("two calls")]
    [InlineData("on a schedule")]
    [InlineData("after the end")]
    public void WhatDoesNotGoWithTheMoversIsRefused(string what)
    {
        var (sim, h) = Pair();
        sim.Spawn("a", new(6, Top, 5));
        Until(sim, () => h.Mover.BetweenCells);
        var blocks = sim.World.CollectState();
        byte[] hoists = blocks.Single(b => b.Key == Hoists).Bytes;

        // The movers of another world, in the place of its own.
        var other = Gallery();
        if (what != "no movers")
        {
            string second = what == "another mover" ? "wrong" : "right";
            Func<MoverSpec, MoverSpec>? with = what == "on a schedule" ? m => m with { Schedule = MoverSchedule.BackAndForth } : null;
            Basket(other, "left", 5, up: true, with);
            Basket(other, second, 9, up: false, with);
            if (what == "out of step") other.Movers.GoTo(other.Movers.Find("left")!, "down");
            if (what == "two calls") other.Movers.GoTo(other.Movers.Find("left")!, "up");
            Run(other, what == "out of step" ? 100 : 1);
            if (what == "two calls") other.Movers.GoTo(other.Movers.Find("right")!, "up"); // the first is not called
        }
        if (what == "after the end") hoists = hoists.Append((byte)0).ToArray();
        var state = other.World.CollectState();
        state.Add((Hoists, HoistSim.StateVersion, hoists));
        var target = Busy();
        for (int i = 0; i < 100; i++) Play(target);
        byte[] before = Save(target);
        byte[] file = OldFormats.Write(other.World, 5, state.ToArray());
        Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(target.World, new MemoryStream(file)));
        Assert.Equal(before, Save(target));
        Assert.Throws<InvalidDataException>(() => Load(file));
        // Read before anybody could check it: then they go without the rope.
        if (what == "after the end") return;
        var world = Floor(1);
        WorldSerializer.LoadInto(world, new MemoryStream(file));
        var late = new Simulation(world);
        Assert.Equal(0, late.Hoists.Count);
        Assert.All(late.Movers.All, m => Assert.Null(m.Hoist));
        Run(late, 100);
        Save(late);
    }
}
