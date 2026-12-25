using System.Numerics;
using Sim;

namespace Sim.Tests;

/// <summary>The set of cells that fill is moved by: the same as a plain set, in the order of the keys, across chunks and below zero.</summary>
public class CellSetTests
{
    [Fact]
    public void ItIsASetInTheOrderOfTheKeys()
    {
        var r = new Random(4);
        var set = new CellSet();
        for (int round = 0; round < 40; round++)
        {
            var plain = new HashSet<Int3>();
            Int3 Any() => new(r.Next(-40, 40), r.Next(-20, 20), r.Next(-40, 40));
            for (int n = r.Next(200); n > 0; n--)
            {
                var c = Any();
                if (n % 2 == 0)
                {
                    set.Add(c);
                    plain.Add(c);
                    continue;
                }
                set.AddAround(c);
                foreach (var d in new Int3[] { new(0, 0, 0), new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1) }) plain.Add(c + d);
            }
            Assert.Equal(plain.Count, set.Count);
            Assert.Equal(plain.Select(CellKey.Pack).Order(), set.Keys());
            for (int n = 0; n < 200; n++)
            {
                var c = Any();
                Assert.Equal(plain.Contains(c), set.Contains(c));
            }
            set.Clear();
            Assert.Equal(0, set.Count);
            Assert.Empty(set.Keys());
        }
    }

    [Fact]
    public void AtTheEdgeOfTheNumbersTheKeysAreStillInTheirOrder()
    {
        const int Edge = 1 << 20;
        var set = new CellSet();
        var cells = new List<Int3>();
        foreach (int x in new[] { -Edge, -Edge + 1, 0, Edge - 1, Edge, Edge + 1 })
            foreach (int z in new[] { -Edge, 0, 1, Edge - 1, Edge }) cells.Add(new(x, 0, z));
        foreach (var c in cells) set.Add(c);
        Assert.Equal(cells.Select(CellKey.Pack).Order(), set.Keys());
    }

    [Fact]
    public void AfterALoadFillMovesInTheWorldThatWasLoaded()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), water = w.Materials.Id("water");
        w.SetSolidBox(new(1, 1, 1), new(6, 1, 6), stone);
        w.SetFill(new(3, 5, 3), water, 200);
        var fill = new MaterialSim(w);
        fill.WakeAll();
        using var file = new MemoryStream();
        WorldSerializer.Save(w, file);

        // All in one chunk, which the load replaces: what is asked of the old one would be about ground that is gone.
        w.SetSolidBox(new(1, 4, 1), new(6, 4, 6), stone);
        for (int i = 0; i < 5; i++) fill.Step();
        Assert.True(w.GetFill(new(3, 5, 3)).Amt > 0);
        file.Position = 0;
        WorldSerializer.LoadInto(w, file);
        for (int i = 0; i < 4; i++) fill.Step();
        Assert.Equal(0, w.GetFill(new(3, 5, 3)).Amt);
        int left = 0;
        for (int z = 1; z <= 6; z++) for (int x = 1; x <= 6; x++) left += w.GetFill(new(x, 2, z)).Amt;
        Assert.Equal(200, left);
    }

    [Fact]
    public void AStepOfWaterUnderWayAllocatesNothing()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(-20, 0, -20), new(20, 0, 20), w.Materials.Id("stone"));
        w.SetFill(new(0, 1, 0), w.Materials.Id("water"), 255);
        var fill = new MaterialSim(w);
        void Splash(int k) => w.SetFill(new(k % 7 - 3, 3, k % 5 - 2), w.Materials.Id("water"), 255);
        for (int i = 0; i < 60; i++)
        {
            Splash(i);
            fill.Step();
        }
        int n = 0;
        Assert.Equal(0, Allocations.Of(() =>
        {
            Splash(n++);
            fill.Step();
        }));
    }
}
