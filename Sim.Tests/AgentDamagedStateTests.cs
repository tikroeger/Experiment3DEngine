using Sim;
using Xunit;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>
/// A file whose block of agents is damaged is refused, or what comes of it can be played and saved: nobody
/// loses a game for good because a later save does not load.
/// </summary>
public class AgentDamagedStateTests
{
    /// <summary>Four agents on their way, over a step and through a door, one of them at work.</summary>
    private static Simulation Yard(bool turns)
    {
        var w = Floor(13);
        ushort stone = w.Materials.Id("stone");
        for (int x = 9; x <= 12; x++)
            for (int z = 0; z <= 6; z++) w.SetSolid(new(x, 1, z), stone, CellShape.Slab);
        w.SetFill(new(3, 1, 3), w.Materials.Id("snow"), 200);
        var sim = new Simulation(w);
        var a = sim.Spawn("a", new(7, 1, 2));
        var b = sim.Spawn("b", new(2, 1, 5));
        var c = sim.Spawn("c", new(4, 1, 3));
        sim.Spawn("d", new(10, 1, 10));
        if (turns) sim.EnterTurnMode();
        sim.OrderMove(a, new(11, 1, 3));
        sim.OrderMove(b, new(2, 1, 10));
        sim.OrderShovel(c, new(3, 1, 3));
        for (int i = 0; i < 16; i++) sim.Step();
        return sim;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatADamagedFileBringsCanBeSavedAgain(bool turns)
    {
        var donor = Yard(turns);
        var blocks = donor.World.CollectState();
        int at = blocks.FindIndex(b => b.Key == "simulation.agents");
        var good = blocks[at].Bytes;
        int loaded = 0, refused = 0;
        var wrong = new List<string>();
        for (int p = 0; p < good.Length; p++)
            foreach (int to in new[] { good[p] ^ 1, good[p] ^ 128, 255 })
            {
                var bytes = (byte[])good.Clone();
                bytes[p] = (byte)to;
                blocks[at] = (blocks[at].Key, blocks[at].Version, bytes);
                var sim = new Simulation(Floor(13));
                try { LoadFixTests.Load(sim.World, OldFormats.Write(donor.World, 5, blocks.ToArray())); }
                catch (InvalidDataException) { refused++; continue; }
                loaded++;
                string what = $"byte {p} from {good[p]} to {to}";
                try { for (int i = 0; i < 24; i++) sim.Step(); }
                catch (Exception e) { wrong.Add($"{what}: a step throws {e.GetType().Name} {e.Message}"); continue; }
                try { LoadFixTests.Load(new Simulation(Floor(13)).World, LoadFixTests.Saved(sim.World)); }
                catch (Exception e) { wrong.Add($"{what}: its own save does not load: {e.Message}"); }
            }
        Assert.True(wrong.Count == 0, $"{loaded} loaded, {refused} refused\n" + string.Join("\n", wrong.Take(40)));
        Assert.True(loaded > 100 && refused > 100);
    }
}
