using Sim;

namespace Sim.Tests;

/// <summary>Mouse picking has to hit what is drawn: see <see cref="Cutaway"/>.</summary>
public class CutawayRaycastTests
{
    private const int Roof = 4;

    /// <summary>Two houses with thin walls and snow on their roofs, x 2–6 and x 10–14, z 2–6, joined by a fence.</summary>
    private static World TwoHouses()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(17, 0, 9), stone);
        foreach (int x0 in new[] { 2, 10 })
        for (int i = 0; i < 5; i++)
        {
            for (int y = 1; y < Roof; y++)
            {
                w.SetFace(new(x0 + i, y, 2), Axis.Z, brick);
                w.SetFace(new(x0 + i, y, 7), Axis.Z, brick);
                w.SetFace(new(x0, y, 2 + i), Axis.X, brick);
                w.SetFace(new(x0 + 5, y, 2 + i), Axis.X, brick);
            }
            for (int k = 0; k < 5; k++)
            {
                w.SetFace(new(x0 + i, Roof, 2 + k), Axis.Y, brick);
                if (i != 2) w.SetFill(new(x0 + i, Roof, 2 + k), snow, 200);
            }
        }
        for (int x = 7; x < 10; x++) w.SetFace(new(x, 1, 2), Axis.Z, brick);
        return w;
    }

    private static RayHit Down(World w, double x, double z, Cutaway cut) => GridRaycast.Cast(w, x, 20, z, 0, -1, 0, 100, cut)!.Value;

    [Fact]
    public void TheNeighboursRoofIsHitAndOnesOwnIsNot()
    {
        var w = TwoHouses();
        foreach (bool lowWalls in new[] { true, false })
        {
            var cut = Cutaway.Around(w, new(4, 1, 4), lowWalls);
            // One's own: through the snow and the roof onto the floor.
            Assert.Equal(new Int3(3, 0, 4), Down(w, 3.5, 4.5, cut).Cell);
            Assert.Equal(new Int3(4, 0, 4), Down(w, 4.5, 4.5, cut).Cell);
            // The neighbour's: the snow on the roof, and the bare roof.
            Assert.Equal(new Int3(11, Roof, 4), Down(w, 11.5, 4.5, cut).Cell);
            Assert.True(Down(w, 12.5, 4.5, cut) is { IsFace: true, FaceAxis: Axis.Y });

            // A caller that keeps the level and the walls apart gets the same.
            foreach (double x in new[] { 3.5, 4.5, 11.5, 12.5 })
                Assert.Equal(Down(w, x, 4.5, cut), GridRaycast.Cast(w, x, 20, 4.5, 0, -1, 0, 100, cut.Y, cut.Walls));
        }
        // A level alone still cuts both.
        Assert.Equal(new Int3(3, 0, 4), GridRaycast.Cast(w, 3.5, 20, 4.5, 0, -1, 0, 100, Roof)!.Value.Cell);
        Assert.Equal(new Int3(11, 0, 4), GridRaycast.Cast(w, 11.5, 20, 4.5, 0, -1, 0, 100, Roof)!.Value.Cell);
    }

    [Fact]
    public void WallsAreHitWhereTheyAreDrawnInFull()
    {
        var w = TwoHouses();
        var low = Cutaway.Around(w, new(4, 1, 4));
        var full = Cutaway.Around(w, new(4, 1, 4), lowWalls: false);
        // From the west through both houses at z = 4: with lowered walls the first one hit is the neighbour's.
        Assert.Equal(new Int3(10, 2, 4), GridRaycast.Cast(w, -5, 2.5, 4.5, 1, 0, 0, 100, low)!.Value.FaceCell);
        Assert.Equal(new Int3(2, 2, 4), GridRaycast.Cast(w, -5, 2.5, 4.5, 1, 0, 0, 100, full)!.Value.FaceCell);
        // The fence begins at the corner of the house, but does not belong to it.
        Assert.Equal(new Int3(7, 1, 2), GridRaycast.Cast(w, 7.5, 1.5, -5, 0, 0, 1, 100, low)!.Value.FaceCell);
    }

    [Fact]
    public void RaysAllocateNothing()
    {
        var w = TwoHouses();
        var cut = Cutaway.Around(w, new(4, 1, 4));
        int hits = 0;
        Shoot(10);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Shoot(1000);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        Assert.Equal(2 * 1010, hits);

        void Shoot(int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (GridRaycast.Cast(w, 3.5, 20, 4.5, 0.1, -1, 0.1, 100, cut) != null) hits++;
                if (GridRaycast.Cast(w, 3.5, 20, 4.5, 0.1, -1, 0.1, 100, cut.Y, cut.Walls) != null) hits++;
            }
        }
    }
}
