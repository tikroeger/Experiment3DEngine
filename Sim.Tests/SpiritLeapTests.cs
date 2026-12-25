using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Who has a body of its own (<see cref="AgentBody"/>) and can leap (<see cref="Agent.Leap"/>): not over what stops it, and one that floats not at all.</summary>
public class SpiritLeapTests
{
    /// <summary>A floor at y 5 with a gap one cell wide at x 6, all across.</summary>
    private static (Simulation Sim, Agent A) Gap()
    {
        var defs = Defs();
        defs.Add(new EntityDef("line") { Weight = 1 });
        var w = new World(MaterialTable.CreateDefault(), defs);
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(13, 0, 6), stone);
        w.SetSolidBox(new(0, 5, 0), new(5, 5, 6), stone);
        w.SetSolidBox(new(7, 5, 0), new(13, 5, 6), stone);
        var sim = NewSim(w);
        sim.Falls.Enabled = true;
        var a = sim.Spawn("a", new(3, 6, 3));
        a.Leap = new LeapRules();
        return (sim, a);
    }

    private static void Bar(World w, int x, int y, int z) => w.Entities.Spawn("line", new(x, y, z))!.Set(StateKeys.Ward, "salt");

    private static readonly Int3 From = new(5, 6, 3), To = new(7, 6, 3), Goal = new(10, 6, 3);

    [Fact]
    public void WhatFloatsDoesNotLeap_ButGoesAcross()
    {
        var (sim, a) = Gap();
        Assert.True(Nav.CanLeap(sim.World, From, To, mover: a));
        sim.Spirits.SetBody(a, new AgentBody { Floats = true });
        Assert.False(Nav.CanLeap(sim.World, From, To, mover: a));
        int leaps = 0;
        sim.Leapt += (_, _, _) => leaps++;
        Assert.True(sim.OrderMove(a, Goal).Accepted);
        bool over = false;
        for (int i = 0; i < 600 && a.Moving; i++) { sim.Step(); over |= a.Cell.X == 6; }
        Assert.Equal((Goal, 0, true), (a.Cell, leaps, over));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NobodyLeapsOverWhatStopsThem_OrToIt(bool walls)
    {
        var body = new AgentBody { Walls = walls, StoppedBy = ["salt"] };
        // Without salt it leaps as anybody does.
        var (sim, a) = Gap();
        sim.Spirits.SetBody(a, body);
        int leaps = 0;
        sim.Leapt += (_, _, _) => leaps++;
        Assert.True(sim.OrderMove(a, Goal).Accepted);
        for (int i = 0; i < 600 && a.Moving; i++) sim.Step();
        Assert.Equal((Goal, 1), (a.Cell, leaps));

        foreach (int x in new[] { 6, 7 }) // in the gap, down where nobody walks; and where the leap ends
        {
            (sim, a) = Gap();
            for (int z = 0; z < 7; z++) Bar(sim.World, x, x == 6 ? 4 : 6, z);
            var person = sim.Spawn("p", new(3, 6, 4));
            person.Leap = new LeapRules();
            sim.Spirits.SetBody(a, body);
            Assert.False(Nav.CanLeap(sim.World, From, To, mover: a));
            Assert.True(Nav.CanLeap(sim.World, From, To, mover: person));
            Assert.Null(Nav.FindPath(sim.World, a.Cell, Goal, mover: a));
            Assert.NotNull(Nav.FindPath(sim.World, person.Cell, Goal, mover: person));
            Assert.Equal(Reason.Unreachable, sim.OrderMove(a, Goal).Why);
            a.TakesTurns = true;
            sim.EnterTurnMode();
            a.MaxActionPoints = 60;
            Assert.DoesNotContain(To, sim.ReachableCells(a).Keys);
        }
    }

    [Fact]
    public void ALineWithAGapIsLeaptThroughThere()
    {
        var (sim, a) = Gap();
        for (int z = 0; z < 7; z++) if (z != 6) Bar(sim.World, 6, 4, z);
        sim.Spirits.SetBody(a, new AgentBody { StoppedBy = ["salt"] });
        var crossed = new List<Int3>();
        sim.Leapt += (_, from, _) => crossed.Add(from);
        Assert.True(sim.OrderMove(a, Goal).Accepted);
        for (int i = 0; i < 900 && a.Moving; i++) sim.Step();
        Assert.Equal(Goal, a.Cell);
        Assert.Equal([new Int3(5, 6, 6)], crossed);
    }

    /// <summary>Laid while it is in the air: before half way it comes down where it was, afterwards it is across.</summary>
    [Theory]
    [InlineData(0.2, 5)]
    [InlineData(0.6, 7)]
    public void SaltLaidUnderALeapTurnsItBackInTheFirstHalf(double progress, int landsAt)
    {
        var (sim, a) = Gap();
        sim.Spirits.SetBody(a, new AgentBody { StoppedBy = ["salt"] });
        Assert.True(sim.OrderMove(a, To).Accepted);
        for (int i = 0; i < 600 && !(a.InLeap?.Progress >= progress); i++) sim.Step();
        Assert.NotNull(a.InLeap);
        for (int z = 0; z < 7; z++) Bar(sim.World, 6, 4, z);
        for (int i = 0; i < 200; i++) sim.Step();
        Assert.Equal((new Int3(landsAt, 6, 3), 6.0), (a.Cell, a.Y));
        Assert.False(a.Moving);
    }
}
