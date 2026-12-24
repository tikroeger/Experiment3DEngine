using Sim;

namespace Sim.Tests;

/// <summary>What is thrown up under a ceiling stays under it, by the same definition of cover as everything else.</summary>
public class ThrowTests
{
    private static World Room(string ceiling, int ceilingY = 3)
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(8, 0, 8), stone);
        for (int x = 0; x < 9; x++)
        for (int z = 0; z < 9; z++)
        {
            var p = new Int3(x, ceilingY, z);
            if (ceiling == "slab") w.SetSolid(p, stone, CellShape.Slab);
            else if (ceiling == "face") w.SetFace(p, Axis.Y, stone);
            else if (ceiling == "block") w.SetSolid(p, stone);
        }
        return w;
    }

    private static long Fill(World w, int minY, int maxY)
    {
        long sum = 0;
        for (int x = -2; x < 11; x++)
        for (int z = -2; z < 11; z++)
        for (int y = minY; y <= maxY; y++)
            sum += w.GetFill(new(x, y, z)).Amt;
        return sum;
    }

    [Theory]
    [InlineData("slab")]
    [InlineData("face")]
    [InlineData("block")]
    public void AThrowRisesToJustUnderACeilingWhateverItIsMadeOf(string ceiling)
    {
        var w = Room(ceiling);
        Assert.Equal(2, w.HighestOpenAbove(new(4, 1, 4), 2));
        Assert.Equal(2, w.HighestOpenAbove(new(4, 1, 4), 9));
        Assert.Equal(1, w.HighestOpenAbove(new(4, 1, 4), 0));
        Assert.Equal(2, w.HighestOpenAbove(new(4, 2, 4), 3));
        // From on top of the roof it is the open sky.
        int roof = ceiling == "block" ? 4 : 3;
        Assert.Equal(roof + 5, w.HighestOpenAbove(new(4, roof, 4), 5));
    }

    [Fact]
    public void UnderTheOpenSkyAThrowRisesAsFarAsItIsGiven()
    {
        var w = Room("none");
        Assert.Equal(3, w.HighestOpenAbove(new(4, 1, 4), 2));
        Assert.Equal(1, w.HighestOpenAbove(new(4, 1, 4), -1));
        // Standing on a half block or a thin floor changes nothing: that is underfoot.
        w.SetSolid(new(5, 1, 5), w.Materials.Id("stone"), CellShape.Slab);
        w.SetFace(new(6, 1, 6), Axis.Y, w.Materials.Id("stone"));
        Assert.Equal(3, w.HighestOpenAbove(new(5, 1, 5), 2));
        Assert.Equal(3, w.HighestOpenAbove(new(6, 1, 6), 2));
    }

    /// <summary>The answer is the run of cells above the start that <see cref="World.CoverAt"/> calls open.</summary>
    [Fact]
    public void TheQueryAgreesWithCoverAtOnRandomColumns()
    {
        var r = new Random(1);
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone");
        for (int n = 0; n < 3000; n++)
        {
            var p = new Int3(r.Next(-3, 3), r.Next(-20, 20), r.Next(-3, 3));
            switch (r.Next(5))
            {
                case 0: w.SetSolid(p, stone); break;
                case 1: w.SetSolid(p, stone, CellShape.Slab); break;
                case 2: w.SetFace(p, Axis.Y, stone); break;
                default: w.SetSolid(p, 0); w.SetFace(p, Axis.Y, 0); break;
            }
            var from = new Int3(p.X, r.Next(-22, 22), p.Z);
            int rise = r.Next(0, 8), expect = from.Y;
            while (expect < from.Y + rise && w.CoverAt(new(from.X, expect + 1, from.Z)) == ColumnCover.None) expect++;
            Assert.Equal(expect, w.HighestOpenAbove(from, rise));
        }
    }

    [Theory]
    [InlineData("slab")]
    [InlineData("face")]
    [InlineData("block")]
    public void SnowThrownIndoorsDoesNotEndUpOnTheRoof(string ceiling)
    {
        var w = Room(ceiling);
        ushort snow = w.Materials.Id("snow");
        var mats = new MaterialSim(w);
        for (int i = 0; i < 17; i++)
            Assert.True(mats.DepositThrown(new(4, 1, 4), 5, 4, 2, snow, 30));
        Assert.Equal(510, Fill(w, 1, 2));
        Assert.Equal(0, Fill(w, 3, 9));
        // The heap has filled the room to the ceiling and takes no more, rather than going on above it.
        Assert.False(mats.DepositThrown(new(4, 1, 4), 5, 4, 2, snow, 30));
        Assert.Equal(510, Fill(w, 1, 9));
        // The plain deposit from the same height as before lands on the roof, which is why the throw exists.
        if (ceiling != "block")
        {
            Assert.True(mats.Deposit(5, 4, 3, snow, 30));
            Assert.Equal(30, Fill(w, 3, 3));
        }
    }

    [Fact]
    public void OutdoorsAThrowLandsOnABankOrLedgeUpToItsRiseAndNoHigher()
    {
        var w = Room("none");
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        var mats = new MaterialSim(w);
        w.SetSolidBox(new(5, 1, 4), new(5, 2, 4), stone);        // a wall two high: its top is within reach
        w.SetSolidBox(new(6, 1, 4), new(6, 3, 4), stone);        // three high: not
        w.SetSolid(new(7, 3, 4), stone, CellShape.Slab);         // a ledge at the top of the throw
        Assert.True(mats.DepositThrown(new(4, 1, 4), 5, 4, 2, snow, 40));
        Assert.Equal((snow, (byte)40), w.GetFill(new(5, 3, 4)));
        Assert.False(mats.DepositThrown(new(4, 1, 4), 6, 4, 2, snow, 40));
        Assert.True(mats.DepositThrown(new(4, 1, 4), 7, 4, 2, snow, 40));
        Assert.Equal((snow, (byte)40), w.GetFill(new(7, 3, 4)));
        // On the wall, the heap stops at the height of the throw: 255 fit in that cell and no more.
        Assert.False(mats.DepositThrown(new(4, 1, 4), 5, 4, 2, snow, 230));
        Assert.True(mats.DepositThrown(new(4, 1, 4), 5, 4, 2, snow, 215));
        Assert.Equal(0, w.GetFill(new(5, 4, 4)).Amt);
    }

    [Fact]
    public void AThrowOutFromUnderAPorchIsHeldDownByThePorch()
    {
        // Roof over the thrower only; the columns beside are open, one with a wall one high.
        var w = Room("none");
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolid(new(4, 2, 4), stone, CellShape.Slab);
        w.SetSolid(new(5, 1, 4), stone);
        var mats = new MaterialSim(w);
        Assert.Equal(1, w.HighestOpenAbove(new(4, 1, 4), 2));
        Assert.False(mats.DepositThrown(new(4, 1, 4), 5, 4, 2, snow, 40)); // cannot get over the wall
        Assert.True(mats.DepositThrown(new(4, 1, 4), 3, 4, 2, snow, 40));
        Assert.Equal((snow, (byte)40), w.GetFill(new(3, 1, 4)));
    }
}
