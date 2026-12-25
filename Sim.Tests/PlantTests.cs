using Sim;
using Sim.Levels;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>A small steam plant out of <see cref="PlantKit"/>, laid out in a level: coal to electricity and round again.</summary>
public class PlantTests(ITestOutputHelper output)
{
    internal const string Text = """
        level 1
        size 20 7 12
        origin -2,0,-5
        ambient 15
        legend
        # = solid stone
        c = fill coal 160
        end
        box # -2,0,-5..17,0,6
        box c 0,1,0..0,1,0
        object pipe 0,2,0 kind=boiler to=1;2;0,1;2;1,0;2;1 put=water units=1000 celsius=90
        object pipe 3,2,0 kind=steam_pipe to=5;2;0
        object pipe 6,3,0 kind=wrapped_steam_pipe to=8;3;0
        object pipe 6,3,0 kind=wrapped_steam_pipe to=6;3;1,3;3;1,3;2;1 sides=run
        object pipe 10,3,0 kind=water_pipe to=11;3;0 put=water units=30
        object pipe 13,3,0 kind=water_pipe put=water units=20
        object pipe 15,3,0 kind=water_pipe to=15;3;2,10;3;2,10;3;0 put=water units=200
        object pipe 7,2,0 kind=shaft to=7;2;-2
        object pipe 7,2,-2 kind=wire to=2;2;-2,2;2;1
        object pipe 7,2,-2 kind=wire to=12;2;-2,12;2;0,12;3;0
        object machine 0,1,0 type=firebox name=fire facing=s
        object machine 0,2,0 type=safety_valve name=safety
        object machine 2,2,0 type=steam_valve name=main open=0
        object machine 6,2,0 type=engine name=engine
        object machine 7,2,-2 type=generator name=generator
        object machine 9,3,0 type=condenser name=condenser
        object machine 12,3,0 type=electric_pump name=cooling priority=2
        object machine 14,3,0 type=cooling_tower name=tower
        object machine 2,2,1 type=electric_pump name=feed priority=2 facing=s
        object machine 9,2,-2 type=lamps name=lamps
        object gauge 0,2,0 name=boiler kind=boiler shows=pressure marks=400:steam_up,800:danger:safe_again
        object gauge 0,2,0 name=glass kind=boiler shows=level marks=300::low_water,750:high_water
        object gauge 6,3,0 name=condensate kind=wrapped_steam_pipe shows=level marks=250:condensate_high
        object gauge 7,2,0 name=turns kind=shaft shows=speed
        object control 0,1,0 gauge=boiler sets=fire target=700 band=150
        object control 0,1,0 gauge=glass sets=feed target=700 band=50
        """;

    internal static void Define(NetworkCatalog c)
    {
        PlantKit.AddTo(c);
        c.AddNode(new NetworkNodeDef("lamps", 16, NetworkPortDef.In("power", 1)));
    }

    internal static Simulation Build(string text = Text)
    {
        var level = LevelReader.Read(text, new LevelReadOptions { Materials = Materials() });
        var sim = new Simulation(level.World);
        Define(sim.Networks.Catalog);
        Assert.Empty(level.Build(LevelNetworks.Register(new LevelObjectFactories(), sim)));
        return sim;
    }

    internal static MaterialTable Materials() => MaterialTables.CreateFlammable();

    internal static void Steps(Simulation sim, int steps)
    {
        for (int i = 0; i < steps * Simulation.MaterialInterval; i++) sim.Step();
    }

    private static NetworkState State(Simulation sim, string kind, int x, int y, int z) => sim.Networks.StateAt(new(x, y, z), sim.Networks.Catalog.KindId(kind));

    [Fact]
    public void CoalBecomesLightAndTheWaterGoesRound()
    {
        var sim = Build();
        var net = sim.Networks;
        Steps(sim, 430);
        Assert.InRange(State(sim, "boiler", 0, 2, 0).Pressure, 300, 500);
        Assert.Equal(0, State(sim, "shaft", 7, 2, 0).Speed);
        long water = Water(net);
        net.FindNode("main")!.Opening = 1000;
        Steps(sim, 40);
        Assert.InRange(net.FindNode("engine")!.Speed, 500, 900); // on its way
        Steps(sim, 400);
        var lamps = net.FindNode("lamps")!;
        output.WriteLine($"{State(sim, "boiler", 0, 2, 0)} {State(sim, "shaft", 7, 2, 0)} lamps {lamps.LastCycles} {net.HeatBooks}");
        Assert.InRange(lamps.LastCycles, 8, 16);
        Assert.InRange(State(sim, "shaft", 7, 2, 0).Speed, 220, 330);
        Assert.InRange(State(sim, "boiler", 0, 2, 0).Level, 550, 720);
        Assert.Equal(water, Water(net)); // a closed circuit: not a unit less
        Assert.True(net.Ledger("ash").Emitted > 10 && net.Ledger("smoke").Emitted > 400);
        var b = net.HeatBooks;
        Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);

        // Without coal it runs down by itself.
        sim.World.SetFill(new(0, 1, 0), 0, 0);
        Steps(sim, 700);
        Assert.Equal((0, 0), (net.FindNode("fire")!.Speed, lamps.LastCycles));
    }

    /// <summary>All of it, in units of steam: in pipes and in the buffers of machines.</summary>
    internal static long Water(NetworkSim net) => net.Held("water") * 8 + net.Held("steam");

    [Fact]
    public void MoreLampsPullTheSpeedDown()
    {
        (int Speed, int Pressure) With(int lamps)
        {
            var sim = Build();
            sim.Networks.FindNode("lamps")!.Throttle = lamps;
            Steps(sim, 430);
            sim.Networks.FindNode("main")!.Opening = 1000;
            Steps(sim, 260);
            return (State(sim, "shaft", 7, 2, 0).Speed, State(sim, "boiler", 0, 2, 0).Pressure);
        }
        var few = With(1);
        var many = With(16);
        output.WriteLine($"{few} {many}");
        Assert.True(few.Speed > many.Speed + 15 && few.Pressure >= many.Pressure);
    }

    [Fact]
    public void GaugesSpeakToTheScenario()
    {
        var sim = Build();
        var raised = new List<(string, long, string?)>();
        sim.Scenario.EventRaised += e => raised.Add((e.Name, e.Value, e.Text));
        var condition = sim.Scenario.Condition("reading('boiler') >= 400 and reading('nothing') == 0");
        Assert.False(condition.Holds(sim.Scenario));
        Steps(sim, 450);
        var up = Assert.Single(raised, e => e.Item1 == "steam_up");
        Assert.True(up.Item2 is >= 400 and < 440 && up.Item3 == "boiler");
        Assert.True(condition.Holds(sim.Scenario));
        Assert.Equal(sim.Networks.FindGauge("boiler")!.Value, sim.GaugeReading("boiler"));
    }

    [Fact]
    public void PeopleTurnHandwheelsThrowLeversAndMendPipes()
    {
        var sim = Build();
        PlantHands.AddTo(sim);
        var net = sim.Networks;
        var store = sim.World.Entities;
        var agent = sim.Spawn("stoker", new Int3(3, 1, 3));
        var wheel = store.Spawn("handwheel", new(3, 1, 4), 0)!;
        wheel.Set("sets", "main");
        var lever = store.Spawn("lever", new(2, 1, 3), 0)!;
        lever.Set("sets", "nobody");
        Assert.Equal(InteractResult.Done, sim.Interact(agent, wheel, PlantHands.OpenMore));
        Assert.Equal(250, net.FindNode("main")!.Opening);
        Assert.Equal(InteractResult.Done, sim.Interact(agent, wheel, PlantHands.OpenLess));
        Assert.NotEqual(InteractResult.Done, sim.Interact(agent, wheel, PlantHands.OpenLess, null, out var why));
        Assert.Equal(Reason.AlreadyDone, why);
        Assert.NotEqual(InteractResult.Done, sim.Interact(agent, lever, VerbNames.Toggle, null, out why));
        Assert.Equal(PlantHands.NoMachine, why);
        lever.Set("sets", "main");
        Assert.Equal(InteractResult.Done, sim.Interact(agent, lever, VerbNames.Toggle));
        Assert.Equal((1000, true), (net.FindNode("main")!.Opening, lever.IsOn));

        ushort pipe = net.Catalog.KindId("water_pipe");
        var cell = new Int3(3, 1, 2);
        Assert.True(net.AddSegment(cell, pipe));
        net.Damage(cell, pipe, 600);
        Assert.True(sim.OrderWork(agent, PlantHands.MendPipe, cell).Accepted);
        Steps(sim, 90);
        Assert.Equal(0, net.WearOf(cell, pipe));
        Assert.False(sim.OrderWork(agent, PlantHands.MendPipe, cell).Accepted);
        net.Damage(cell, pipe, 1000);
        Assert.True(net.NetworkAt(cell, pipe) < 0);
        Assert.True(sim.OrderWork(agent, PlantHands.MendPipe, cell, null, "water_pipe").Accepted);
        Steps(sim, 40);
        Assert.True(net.NetworkAt(cell, pipe) >= 0);
    }

    [Fact]
    public void APrefabWithPipesAndMachinesCanBeTurned()
    {
        var sim = Build("""
            level 1
            size 12 4 12
            legend
            end
            prefab pump_house
            size 5 2 1
            object pipe 0,0,0 kind=water_pipe facing=e run=f1
            object machine 2,0,0 type=hand_pump facing=n
            object pipe 3,0,0 kind=water_pipe facing=e run=f1,u1
            end prefab
            stamp pump_house 1,1,1
            stamp pump_house 8,1,2 rot=90
            """);
        var net = sim.Networks;
        Assert.Equal(10, net.SegmentCount);
        Assert.Equal(4, net.NetworkCount);
        net.Step();
        Assert.All(net.Nodes, n => Assert.True(n.Connected(0) && n.Connected(1)));
        Assert.NotEqual(net.Nodes[0].Def.Name, net.Nodes[1].Def.Name);
    }

    [Fact]
    public void InTurnModeThePlantStandsStillWhileThePlayerThinks()
    {
        var sim = Build();
        var agent = sim.Spawn("stoker", new Int3(3, 1, 3));
        Steps(sim, 60);
        sim.EnterTurnMode();
        while (sim.ActionInProgress) sim.Step();
        var (tick, books) = (sim.Networks.Tick, sim.Networks.HeatBooks);
        for (int i = 0; i < 300; i++) sim.Step();
        Assert.Equal((tick, books), (sim.Networks.Tick, sim.Networks.HeatBooks));
        Assert.True(sim.OrderMove(sim.ActiveAgent!, new(6, 1, 3)));
        while (sim.ActionInProgress) sim.Step();
        Assert.True(sim.Networks.Tick > tick && sim.Networks.HeatBooks != books);
    }

    [Theory]
    [InlineData("object pipe 0,1,3 kind=shaft run=f2", "facing=")]
    [InlineData("object pipe 0,1,3 kind=shaft facing=n run=x2", "as in f4")]
    [InlineData("object pipe 0,1,3", "needs kind=")]
    [InlineData("object pipe 0,1,3 kind=straw", "no kind 'straw'")]
    [InlineData("object pipe 0,1,3 kind=shaft to=2;1;4", "not straight")]
    [InlineData("object pipe 0,1,3 kind=shaft to=2,1,3", "no cell")]
    [InlineData("object pipe 0,1,3 kind=shaft to=0;0;3", "can be laid")]
    [InlineData("object pipe 0,1,3 kind=tank put=water units=300", "only 250 of 300")]
    [InlineData("object pipe 0,1,3 kind=water_pipe put=water units=40", "only 34 of 40")]
    [InlineData("object pipe 0,1,3 kind=tank colour=red", "no colour=")]
    [InlineData("object machine 0,1,3 type=dynamo", "no machine 'dynamo'")]
    [InlineData("object machine 0,1,3 type=tap name=main", "already a machine")]
    [InlineData("object machine 0,1,3 type=tap open=wide", "whole number")]
    [InlineData("object gauge 0,1,3 kind=tank name=boiler", "already a gauge")]
    [InlineData("object gauge 0,1,3 kind=tank name=x shows=colour", "should be one of pressure")]
    [InlineData("object gauge 0,1,3 kind=tank name=x marks=high", "should read reading:event")]
    [InlineData("object control 0,1,3 gauge=x sets=main target=1", "no gauge 'x'")]
    [InlineData("object control 0,1,3 gauge=boiler sets=main", "needs target=")]
    public void WhatALevelSaysWrongIsNamed(string line, string error)
    {
        var e = Assert.Throws<InvalidOperationException>(() => Build(Text + "\n" + line));
        Assert.Contains(error, e.Message);
        Assert.Contains("line", e.Message);
    }
}
