using Sim;
using Sim.Ai;
using Xunit;

namespace Sim.Tests;

/// <summary>
/// <see cref="NpcBrain.WatchedCells"/> passes over most cells after one look at the arrays. That must never skip a cell one
/// can stand in, whatever carries it: blocks, slabs, thin floors, packed snow or ice, also across the borders of chunks.
/// </summary>
public class WatchedCellsTests
{
    [Theory]
    [InlineData(1, 0)] [InlineData(2, 0)] [InlineData(3, 60)] [InlineData(4, 60)] [InlineData(5, 0)] [InlineData(6, 200)]
    public void NoCellOneCanStandInIsPassedOver(int seed, int wadeBonus)
    {
        var random = new Random(seed);
        var world = new World(MaterialTables.Freezing(MaterialTable.CreateDefault()));
        ushort stone = world.Materials.Id("stone"), snow = world.Materials.Id("snow"), ice = world.Materials.Id("ice");
        // Pillars of all kinds, whose tops lie around the border between two chunks, and nothing at all here and there.
        for (int z = 0; z < 32; z++)
        for (int x = 0; x < 32; x++)
        {
            int top = random.Next(8) == 0 ? -1 : 10 + random.Next(9);
            for (int y = Math.Max(0, top - 2); y <= top; y++) world.SetSolid(new(x, y, z), stone);
            var feet = new Int3(x, top + 1, z);
            if (top < 0) feet = new(x, 14 + random.Next(4), z);
            switch (random.Next(7))
            {
                case 0: world.SetSolid(feet, stone, CellShape.Slab); break;
                case 1: world.SetFace(feet, Axis.Y, stone); break;
                case 2: world.SetFill(feet, snow, 255); break;
                case 3: world.SetFill(feet, snow, (byte)random.Next(1, 255)); break;
                case 4: world.SetFill(feet, ice, (byte)random.Next(1, 256)); break;
            }
        }
        world.SetSolid(new(16, 20, 16), stone);

        var sim = new Simulation(world);
        var npcs = sim.EnableNpcs(7);
        var kind = npcs.Register(new NpcArchetype
        {
            Name = "watcher", Behaviours = new Behaviour[] { new Idle() },
            Senses = new SenseConfig { ViewRange = 20, FovRadians = seed % 2 == 0 ? 2 : 2 * Math.PI },
        });
        var brain = npcs.Add(sim.Spawn("watcher", new(16, 21, 16)), kind);

        var watched = new Dictionary<Int3, double>();
        brain.WatchedCells(watched, wadeBonus);
        int seen = 0, onIce = 0, onSlabs = 0, onFloors = 0;
        for (int y = 0; y < 40; y++)
        for (int z = -2; z < 34; z++)
        for (int x = -2; x < 34; x++)
        {
            var cell = new Int3(x, y, z);
            double n = Nav.IsStandable(world, cell, wadeBonus: wadeBonus) ? brain.NoticeabilityAt(cell) : 0;
            Assert.Equal(n, watched.GetValueOrDefault(cell));
            if (n == 0) continue;
            seen++;
            if (world.IceCarries(cell)) onIce++;
            else if (world.GetSolid(cell) != MaterialTable.Air) onSlabs++;
            else if (world.GetFace(cell, Axis.Y) != MaterialTable.Air) onFloors++;
        }
        Assert.Equal(seen, watched.Count);
        Assert.True(onIce > 0 && onSlabs > 0 && onFloors > 0, $"seen {seen}, on ice {onIce}, slabs {onSlabs}, floors {onFloors}");
    }

    [Fact]
    public void LidsOnPondsAreNotPassedOver()
    {
        var world = new World(IceTests.Table(), FireScenes.Defs()) { AmbientTemperature = -5 };
        ushort stone = world.Materials.Id("stone"), water = world.Materials.Id("water");
        world.SetSolidBox(new(0, -3, 0), new(23, 0, 15), stone);
        // Both two cells deep. With little water in the upper cell the feet are in the cell of the ice, otherwise in the one above.
        for (int z = 4; z <= 9; z++)
        for (int x = 0; x < 6; x++)
        {
            for (int y = 0; y > -2; y--)
            {
                world.SetSolid(new(4 + x, y, z), 0);
                world.SetFill(new(4 + x, y, z), water, y == 0 ? (byte)90 : (byte)255);
                world.SetSolid(new(14 + x, y, z), 0);
                world.SetFill(new(14 + x, y, z), water, y == 0 ? (byte)220 : (byte)255);
            }
        }
        var sim = new Simulation(world) { WeatherArea = (0, 0, 23, 15, 8) };
        sim.Materials.Bounds = (0, 0, 23, 15);
        FireScenes.Steps(sim, 450);
        Int3 low = new(6, 0, 6), high = new(16, 0, 6);
        Assert.InRange(sim.Ice.LidIn(low), 1, 89);
        Assert.InRange(sim.Ice.LidIn(high), 1, 219);

        var npcs = sim.EnableNpcs(7);
        var kind = npcs.Register(new NpcArchetype
        {
            Name = "watcher", Behaviours = new Behaviour[] { new Idle() }, Senses = new SenseConfig { ViewRange = 20, FovRadians = 2 * Math.PI },
        });
        var brain = npcs.Add(sim.Spawn("watcher", new(11, 1, 6)), kind);
        var watched = new Dictionary<Int3, double>();
        brain.WatchedCells(watched);
        Assert.True(world.IceCarries(low) && watched.ContainsKey(low));
        Assert.True(world.IceCarries(high + Int3.Up) && watched.ContainsKey(high + Int3.Up));
        for (int y = -3; y < 5; y++)
        for (int z = 0; z < 16; z++)
        for (int x = 0; x < 24; x++)
        {
            var cell = new Int3(x, y, z);
            Assert.Equal(Nav.IsStandable(world, cell) ? brain.NoticeabilityAt(cell) : 0, watched.GetValueOrDefault(cell));
        }
    }
}
