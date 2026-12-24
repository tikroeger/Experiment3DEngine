using Sim;

namespace Sim.Tests;

/// <summary>An agent buried deeper than it can wade must still be able to work its way out.</summary>
public class DigOutTests
{
    private static (Simulation Sim, Agent Agent, Int3 Target) SnowedIn()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var agent = sim.Spawn("A", new Int3(8, 1, 8));
        ushort snow = w.Materials.Id("snow");
        // Snow falls on and around the agent until every cell, its own included, is past the limit.
        for (int x = 5; x <= 11; x++)
            for (int z = 5; z <= 11; z++)
                w.SetFill(new Int3(x, 1, z), snow, 165);
        Assert.False(Nav.IsStandable(w, agent.Cell));
        return (sim, agent, new Int3(9, 1, 8));
    }

    [Fact]
    public void AStandingStartIsAPathToItselfHoweverDeepTheSnow()
    {
        var (sim, agent, _) = SnowedIn();
        var path = Nav.FindPath(sim.World, agent.Cell, agent.Cell);
        Assert.NotNull(path);
        Assert.Equal(agent.Cell, Assert.Single(path!));
        // Walking into the deep snow next door is still refused.
        Assert.Null(Nav.FindPath(sim.World, agent.Cell, new Int3(9, 1, 8)));
    }

    [Fact]
    public void ASnowedInAgentCanShovelTheCellNextToIt()
    {
        var (sim, agent, target) = SnowedIn();
        int scoops = 0;
        sim.Scooped += (_, _) => scoops++;

        Assert.True(sim.OrderShovel(agent, target));
        for (int i = 0; i < 60 * 20 && agent.ShovelTarget != null; i++) sim.Step();

        Assert.True(scoops > 0);
        Assert.Equal(new Int3(8, 1, 8), agent.Cell);
        Assert.True(sim.World.GetFill(target).Amt < 165);
    }

    [Fact]
    public void ASnowedInAgentCanShovelInTurnModeToo()
    {
        var (sim, agent, target) = SnowedIn();
        int scoops = 0;
        sim.Scooped += (_, _) => scoops++;
        sim.EnterTurnMode();

        Assert.True(sim.OrderShovel(agent, target));
        for (int i = 0; i < 60 * 20 && sim.ActionInProgress; i++) sim.Step();
        Assert.True(scoops > 0);
    }
}
