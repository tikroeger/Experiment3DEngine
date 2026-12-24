using System.Text;
using Sim;

namespace Sim.Tests;

public class WadeBonusTests
{
    private const int Size = 12;
    private const int Deep = 150;  // snow wades to 100 by default
    private const int Boots = 60;  // so to 160 with these

    /// <summary>A floor with a band of deep snow across it at x = 5 (to <paramref name="bandTo"/>), open from z = <paramref name="gapFrom"/> on.</summary>
    private static Simulation Banded(int bandTo = 5, int gapFrom = Size)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), w.Materials.Id("stone"));
        ushort snow = w.Materials.Id("snow");
        for (int x = 5; x <= bandTo; x++)
        for (int z = 0; z < gapFrom; z++)
            w.SetFill(new(x, 1, z), snow, Deep);
        return new Simulation(w);
    }

    private static void Run(Simulation sim, int ticks = 600)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private static string Signature(Simulation sim)
    {
        var sb = new StringBuilder();
        foreach (var a in sim.Agents)
            sb.Append($"{a.Id}:{a.Cell} {a.X:R} {a.Y:R} {a.Z:R} {a.Facing:R} ap{a.ActionPoints} {a.Goal}\n");
        for (int x = 0; x < Size; x++)
        for (int z = 0; z < Size; z++)
        for (int y = 1; y < 5; y++)
        {
            var (mat, amt) = sim.World.GetFill(new Int3(x, y, z));
            if (amt > 0) sb.Append($"{x},{y},{z}={mat}:{amt};");
        }
        return sb.ToString();
    }

    [Fact]
    public void ZeroBonusIsTheOldBehaviour()
    {
        var sim = Banded();
        var w = sim.World;
        var a = new List<(Int3, float)>();
        var b = new List<(Int3, float)>();
        for (int x = 0; x < Size; x++)
        for (int z = 0; z < Size; z++)
        {
            var c = new Int3(x, 1, z);
            Assert.Equal(Nav.IsStandable(w, c), Nav.IsStandable(w, c, wadeBonus: 0));
            Assert.Equal(x != 5, Nav.IsStandable(w, c));
            Nav.Neighbours(w, c, a);
            Nav.Neighbours(w, c, b, wadeBonus: 0);
            Assert.Equal(a, b);
        }
        Assert.Null(Nav.FindPath(w, new(1, 1, 1), new(9, 1, 1)));
        Assert.Null(Nav.FindPath(w, new(1, 1, 1), new(9, 1, 1), wadeBonus: 0));
        Assert.Equal(0, sim.Spawn("a", new(1, 1, 1)).WadeBonus);
    }

    [Fact]
    public void TheBonusRaisesTheLimitButNeverOpensABuriedCell()
    {
        var sim = Banded();
        var w = sim.World;
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        var c = new Int3(5, 1, 3);

        Assert.False(Nav.IsStandable(w, c, wadeBonus: 49)); // 149 < 150
        Assert.True(Nav.IsStandable(w, c, wadeBonus: 50));
        Assert.True(Nav.IsStandable(w, c, wadeBonus: int.MaxValue));
        Assert.True(Nav.IsStandable(w, c, ignoreFill: true));

        w.SetFill(c, snow, 254);
        Assert.True(Nav.IsStandable(w, c, wadeBonus: 1000));
        w.SetFill(c + Int3.Up, snow, 5); // something on top: buried
        Assert.False(Nav.IsStandable(w, c, wadeBonus: 1000));
        w.SetFill(c + Int3.Up, snow, 0);
        w.SetFill(c, snow, 255); // full to the top
        Assert.False(Nav.IsStandable(w, c, wadeBonus: 1000));
        Assert.True(Nav.IsStandable(w, c, ignoreFill: true, wadeBonus: 1000));

        // It is per material limit, so it helps in water too (140 by default).
        var pond = new Int3(8, 1, 8);
        w.SetFill(pond, water, 180);
        Assert.False(Nav.IsStandable(w, pond, wadeBonus: 39));
        Assert.True(Nav.IsStandable(w, pond, wadeBonus: 40));

        // Passable is not the same as quick: the price of a step does not change.
        w.SetFill(c, snow, Deep);
        Assert.Equal(2.5f, Nav.MoveCost(w, c));
        Assert.Equal(5, Nav.StepPoints(w, new(4, 1, 3), c));

        // The helpers for finding a place to stand take it too.
        Assert.Empty(Nav.NearbyStandable(w, c, 3));
        Assert.Equal(c, Nav.NearbyStandable(w, c, 3, Boots)[0]);
        Assert.NotEqual(c, Nav.SnapToStandable(w, c));
        Assert.Equal(c, Nav.SnapToStandable(w, c, wadeBonus: Boots));
    }

    [Fact]
    public void BootsWalkThroughSnowOthersCannot()
    {
        var sim = Banded();
        var plain = sim.Spawn("plain", new(1, 1, 1));
        var booted = sim.Spawn("booted", new(1, 1, 3));
        booted.WadeBonus = Boots;

        Assert.False(sim.OrderMove(plain, new(9, 1, 1)));
        Assert.True(sim.OrderMove(booted, new(9, 1, 3)));
        Run(sim);
        Assert.Equal(new Int3(1, 1, 1), plain.Cell);
        Assert.Equal(new Int3(9, 1, 3), booted.Cell);

        // Boots that are not high enough are no help.
        plain.WadeBonus = Deep - 100 - 1;
        Assert.False(sim.OrderMove(plain, new(9, 1, 1)));
        plain.WadeBonus++;
        Assert.True(sim.OrderMove(plain, new(9, 1, 1)));
    }

    [Fact]
    public void EachStepIsCheckedAgainstTheAgentsOwnLimit()
    {
        var sim = Banded();
        var a = sim.Spawn("a", new(1, 1, 3));
        a.WadeBonus = Boots;
        Assert.True(sim.OrderMove(a, new(9, 1, 3)));
        Run(sim, 20);
        a.WadeBonus = 0; // boots off on the way
        Run(sim);
        Assert.Equal(4, a.Cell.X);
        Assert.False(a.Moving);

        // And with them on, snow that got too deep ahead is walked round where it still can be.
        var sim2 = Banded();
        var b = sim2.Spawn("b", new(1, 1, 3));
        b.WadeBonus = Boots;
        Assert.True(sim2.OrderMove(b, new(9, 1, 3)));
        Run(sim2, 20);
        ushort snow = sim2.World.Materials.Id("snow");
        for (int z = 0; z <= 6; z++) sim2.World.SetFill(new(5, 1, z), snow, 165); // over 160
        bool crossedDeep = false;
        for (int i = 0; i < 900; i++)
        {
            sim2.Step();
            crossedDeep |= b.Cell.X == 5 && b.Cell.Z <= 6;
        }
        Assert.Equal(new Int3(9, 1, 3), b.Cell);
        Assert.False(crossedDeep);
    }

    [Fact]
    public void ShovelSpotIsChosenByTheAgentsOwnLimit()
    {
        // Two cells of deep snow: the far one can only be dug from a spot that is itself deep,
        // or from the other side, which nobody without boots can get to.
        foreach (bool turnBased in new[] { false, true })
        {
            var sim = Banded(bandTo: 6);
            var plain = sim.Spawn("plain", new(3, 1, 5));
            var booted = sim.Spawn("booted", new(3, 1, 6)); // near enough to have points left for a scoop
            booted.WadeBonus = Boots;
            var target = new Int3(6, 1, 5);
            if (turnBased) sim.EnterTurnMode();

            Assert.False(sim.OrderShovel(plain, target));
            if (turnBased) sim.EndTurn();
            Assert.True(sim.OrderShovel(booted, target));
            Assert.Equal(new Int3(5, 1, 5), booted.Goal);
            int scoops = 0;
            sim.Scooped += (_, _) => scoops++;
            for (int i = 0; i < 600 && sim.ActionInProgress; i++) sim.Step();
            Assert.Equal(new Int3(5, 1, 5), booted.Cell);
            Assert.True(scoops > 0, $"turnBased={turnBased}");

            // The near cell can be dug by anybody, from clear ground.
            if (turnBased) sim.LeaveTurnMode();
            Assert.True(sim.OrderShovel(plain, new(5, 1, 4)));
            Assert.Equal(4, plain.Goal!.Value.X);
        }
    }

    [Fact]
    public void GroupMoveRoutesEachMemberByItsOwnLimit()
    {
        // A gap at the far end: the long way round for one, straight through for the other.
        var sim = Banded(gapFrom: 10);
        var plain = sim.Spawn("plain", new(2, 1, 2));
        var booted = sim.Spawn("booted", new(2, 1, 3));
        booted.WadeBonus = Boots;

        Assert.Equal(2, sim.OrderGroupMove(new[] { plain, booted }, new(8, 1, 2)));
        bool plainInDeep = false, bootedInDeep = false;
        for (int i = 0; i < 1200; i++)
        {
            sim.Step();
            plainInDeep |= sim.World.GetFill(plain.Cell).Amt > 100;
            bootedInDeep |= sim.World.GetFill(booted.Cell).Amt > 100;
        }
        Assert.False(plainInDeep);
        Assert.True(bootedInDeep);
        Assert.False(plain.Moving || booted.Moving);
        Assert.NotEqual(plain.Cell, booted.Cell);
        Assert.True(plain.Cell.X >= 7 && booted.Cell.X >= 7);
    }

    [Fact]
    public void GroupSentIntoDeepSnowGathersWhereEachCanStand()
    {
        var sim = Banded();
        var plain = sim.Spawn("plain", new(2, 1, 4));
        var plain2 = sim.Spawn("plain2", new(2, 1, 5));
        var booted = sim.Spawn("booted", new(2, 1, 6));
        booted.WadeBonus = Boots;
        var goal = new Int3(5, 1, 5);

        Assert.Equal(3, sim.OrderGroupMove(new[] { plain, plain2, booted }, goal));
        Run(sim);
        Assert.Equal(goal, booted.Cell);
        Assert.NotEqual(plain.Cell, plain2.Cell);
        foreach (var p in new[] { plain, plain2 })
        {
            Assert.NotEqual(5, p.Cell.X);
            Assert.True(Math.Abs(p.Cell.X - 5) <= 2 && Math.Abs(p.Cell.Z - 5) <= 2, $"{p.Cell}");
        }

        // With nobody able to stand there, nobody goes, as before.
        Assert.Equal(0, sim.OrderGroupMove(new[] { plain, plain2 }, new(5, 1, 9)));
    }

    [Fact]
    public void TurnModeReachGrowsWithTheBonus()
    {
        var sim = Banded();
        var a = sim.Spawn("a", new(4, 1, 5));
        sim.EnterTurnMode();

        var without = sim.ReachableCells(a);
        Assert.DoesNotContain(without.Keys, c => c.X >= 5);
        Assert.Null(sim.PathCost(a, new(6, 1, 5)));
        Assert.False(sim.OrderMove(a, new(6, 1, 5)));

        a.WadeBonus = Boots;
        var with = sim.ReachableCells(a);
        Assert.True(with.Count > without.Count);
        foreach (var (cell, cost) in without) Assert.Equal(cost, with[cell]);
        Assert.Equal(5, with[new(5, 1, 5)]); // 2 x 2.5: deep snow is as dear as ever
        Assert.Equal(7, with[new(6, 1, 5)]);
        Assert.Equal(7, sim.PathCost(a, new(6, 1, 5)));

        Assert.True(sim.OrderMove(a, new(6, 1, 5)));
        for (int i = 0; i < 600 && sim.ActionInProgress; i++) sim.Step();
        Assert.Equal(new Int3(6, 1, 5), a.Cell);
        Assert.Equal(5, a.ActionPoints);
    }

    [Fact]
    public void SameOrdersGiveTheSameWorld()
    {
        string Play()
        {
            var sim = Banded(bandTo: 6, gapFrom: 10);
            sim.WeatherArea = (0, 0, Size - 1, Size - 1, 6);
            sim.Snowfall = 2;
            var plain = sim.Spawn("plain", new(2, 1, 2));
            var booted = sim.Spawn("booted", new(2, 1, 3));
            booted.WadeBonus = Boots;
            sim.OrderGroupMove(new[] { plain, booted }, new(9, 1, 2));
            Run(sim, 200);
            sim.OrderShovel(booted, new(6, 1, 5));
            Run(sim, 200);
            sim.EnterTurnMode();
            sim.OrderMove(plain, new(3, 1, 8));
            Run(sim, 120);
            sim.EndTurn();
            sim.OrderMove(booted, new(4, 1, 5));
            Run(sim, 120);
            sim.LeaveTurnMode();
            Run(sim, 60);
            return Signature(sim);
        }
        Assert.Equal(Play(), Play());
    }
}
