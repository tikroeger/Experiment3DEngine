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
        object pipe 0,2,0 kind=boiler to=1;2;0,1;2;1,0;2;1 put=water units=650 celsius=90
        object pipe 3,2,0 kind=steam_pipe to=5;2;0
        object pipe 6,3,0 kind=wrapped_steam_pipe to=8;3;0
        object pipe 6,3,0 kind=wrapped_steam_pipe to=6;3;1,3;3;1,3;2;1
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
        object gauge 0,2,0 name=boiler kind=boiler shows=pressure marks=600:steam_up,900:danger:safe_again
        object gauge 0,2,0 name=glass kind=boiler shows=level
        object gauge 7,2,0 name=turns kind=shaft shows=speed
        object control 0,1,0 gauge=boiler sets=fire target=750 band=150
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

    [Fact]
    public void ItRuns()
    {
        var sim = Build();
        var net = sim.Networks;
        net.Alarm += a => output.WriteLine($"{net.Tick} {a.What} {a.Cell} {net.Catalog.Kinds[a.Kind].Name} {a.Value} {a.Node?.Name} {a.Mark}");
        for (int i = 0; i < 60; i++)
        {
            Steps(sim, 50);
            if (net.FindGauge("boiler")!.Value > 400) net.FindNode("main")!.Opening = 1000;
            string S(int x, int y, int z, string kind) { var s = net.StateAt(new(x, y, z), net.Catalog.KindId(kind)); return $"{s.Pressure}/{s.Celsius:0}°/{s.Liquid}w/{s.Gas}s/{s.Speed}"; }
            output.WriteLine($"{net.Tick}: boiler {S(0, 2, 0, "boiler")} main {S(3, 2, 0, "steam_pipe")} exhaust {S(6, 3, 0, "wrapped_steam_pipe")} cool {S(10, 3, 0, "water_pipe")} {S(13, 3, 0, "water_pipe")} shaft {S(7, 2, 0, "shaft")} "
                + string.Join(" ", net.Nodes.Select(n => $"{n.Name}:{n.Speed}/{n.LastCycles}/{n.Opening}")) + $" smoke {net.Ledger("smoke").Emitted} coal {net.Ledger("coal").Taken}");
        }
        var b = net.HeatBooks;
        output.WriteLine(b.ToString());
        Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);
    }
}
