using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>
/// Searches for a way note what the cells are like for people (<c>NavCells</c>); those with a body of their own
/// (<see cref="AgentBody"/>) go by other rules, in the same world and with the same memory.
/// </summary>
public class NavGhostTests
{
    private static readonly AgentBody Ghost = new() { Walls = true, Floors = true, Things = true, Floats = true, Traceless = true };
    private static readonly AgentBody?[] Bodies =
    {
        Ghost, null, Ghost with { Floats = false, Floors = false }, Ghost with { Walls = false, Floors = false }, new() { Things = true }, null,
        Ghost with { StoppedBy = new[] { "stone" } },
    };

    [Fact]
    public void WaysAndPricesOfEveryBodyAreThoseOfThePlainSearch()
    {
        int found = 0, none = 0, through = 0;
        for (int seed = 0; seed < 4; seed++)
        {
            var r = new Random(seed);
            var sim = NavCellsTests.House(r);
            for (int i = 0; i < 42; i++)
            {
                NavCellsTests.Change(sim, r);
                var a = sim.Agents[i % 3];
                sim.Spirits.SetBody(a, Bodies[i % Bodies.Length]); // ghosts and people by turns
                Int3 from = a.Cell, to = new(r.Next(-10, 22), r.Next(1, 6), r.Next(-10, 22));
                var way = Nav.FindPath(sim.World, from, to, 6000, wadeBonus: a.WadeBonus, mover: a);
                Assert.Equal(NavCellsTests.PlainPath(sim.World, from, to, 6000, a.WadeBonus, a), way);
                if (way == null) none++; else found++;
                if (way != null && way.Exists(c => !Nav.IsStandable(sim.World, c, wadeBonus: a.WadeBonus))) through++;
                if (i % 3 != 0 || a.Body == null && !Nav.IsStandable(sim.World, from, ignoreFill: true)) continue;
                Assert.Equal(NavCellsTests.PlainCosts(sim.World, from, 12, a).ToList(), sim.WalkCosts(from, 12, a, 20000).ToList());
            }
        }
        Assert.True(found > 40 && none > 10 && through > 15, $"{found} ways, {through} of them not for people, {none} times none");
    }

    /// <summary>A cell shut in by blocks, a hall, and a visitor and a ghost before it; the wall between them and the hall has a gap at its end.</summary>
    private static (Simulation Sim, Agent Ghost, Agent Visitor) Walls()
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        w.SetSolidBox(new(0, 0, 0), new(19, 0, 19), w.Materials.Id("stone"));
        w.SetSolidBox(new(10, 1, 0), new(10, 4, 16), w.Materials.Id("brick"));
        var sim = new Simulation(w) { AllySpacing = false };
        var g = sim.Spawn("g", new(7, 1, 5));
        sim.Spirits.SetBody(g, Ghost);
        return (sim, g, sim.Spawn("v", new(7, 1, 6)));
    }

    private static readonly Int3 GhostTo = new(13, 1, 5), VisitorTo = new(13, 1, 6);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGhostAndAVisitorSetOutInOneStep(bool visitorFirst)
    {
        var (sim, g, v) = Walls();
        void Send(Agent a) => Assert.True(sim.OrderMove(a, a == g ? GhostTo : VisitorTo));
        Send(visitorFirst ? v : g);
        Send(visitorFirst ? g : v);
        Assert.Contains(g.Path!, c => c.X == 10 && c.Z == 5);
        Assert.Contains(v.Path!, c => c.X == 10 && c.Z > 16);
        bool inWall = false;
        int ghost = 0, visitor = 0;
        for (int i = 1; i < 2000 && visitor == 0; i++)
        {
            // A wall that comes and goes makes both look for their way again, on the same tick.
            sim.World.SetSolidBox(new(12, 1, 0), new(12, 2, 17), sim.World.Materials.Id(i / 30 % 2 == 0 ? "brick" : "air"));
            sim.Step();
            inWall |= sim.World.IsFullSolid(g.Cell);
            Assert.False(sim.World.IsFullSolid(v.Cell));
            if (g.Cell == GhostTo && ghost == 0) ghost = i;
            if (v.Cell == VisitorTo) visitor = i;
            else if (!v.Moving) Send(v);
            if (ghost == 0 && !g.Moving) Send(g);
        }
        Assert.True(inWall);
        Assert.True(ghost > 0 && ghost < visitor / 2, $"{ghost} and {visitor} ticks");
    }

    [Fact]
    public void InTurnModeBothPayForTheirOwnWay()
    {
        var (sim, g, v) = Walls();
        g.Initiative = 5;
        g.MaxActionPoints = v.MaxActionPoints = 100;
        sim.EnterTurnMode();
        // Asked in turns, a few cells at a time, neither search takes up what the other has noted.
        var (forGhost, forVisitor) = (sim.SearchTurnRoutes(g), sim.SearchTurnRoutes(v));
        bool a = false, b = false;
        while (!a || !b)
        {
            a = forGhost.Search(GhostTo, 5);
            b = forVisitor.Search(VisitorTo, 5);
        }
        Assert.Equal(6 * Nav.OrthogonalStepPoints, forGhost.CostTo(GhostTo));
        Assert.True(forVisitor.CostTo(VisitorTo) > 40);
        Assert.Equal(NavCellsTests.PlainCosts(sim.World, v.Cell, 100, v)[VisitorTo], forVisitor.CostTo(VisitorTo));
        foreach (var (who, to, points) in new[] { (g, GhostTo, 12), (v, VisitorTo, forVisitor.CostTo(VisitorTo)!.Value) })
        {
            Assert.Equal(who, sim.ActiveAgent);
            int had = who.ActionPoints;
            Assert.True(sim.OrderMove(who, to));
            for (int i = 0; i < 3000 && who.Moving; i++) sim.Step();
            Assert.Equal((to, had - points), (who.Cell, who.ActionPoints));
            sim.EndTurn();
        }
    }

    /// <summary>Where there are lifts, ways are looked for by another search; one inside a wall gets out of it there, too.</summary>
    [Fact]
    public void WhoWalksThroughWallsGetsOutOfOneWhereThereAreLifts()
    {
        var (sim, g, _) = Walls();
        sim.Spirits.SetBody(g, Ghost with { Floats = false, Floors = false });
        sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(2, 2, sim.World.Materials.Id("wood")),
            new MoverPoint[] { new(new(2, 1, 12), "down"), new(new(2, 6, 12), "up") }));
        sim.Step();
        sim.Teleport(g, new(10, 1, 5));
        Assert.True(sim.World.IsFullSolid(g.Cell));
        Assert.True(sim.OrderMove(g, GhostTo));
        for (int i = 0; i < 600 && g.Moving; i++) sim.Step();
        Assert.Equal(GhostTo, g.Cell);
    }
}
