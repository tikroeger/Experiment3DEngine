using System.Reflection;
using Sim;
using Xunit;

namespace Sim.Tests;

/// <summary>An agent with a speed below zero would leave its path, and a game saved then could not be loaded.</summary>
public class AgentSpeedTests
{
    [Theory]
    [InlineData(-2.4f)]
    [InlineData(-float.Epsilon)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void ASpeedThatCannotBeIsRefusedWhereItIsSetAndInAFile(float speed)
    {
        var sim = Make();
        var agent = sim.Spawn("walker", new(5, 1, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => agent.Speed = speed);
        Assert.Equal(3.2f, agent.Speed);

        typeof(Agent).GetField("_speed", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(agent, speed);
        var other = Make();
        var before = Save(other);
        Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(other.World, new MemoryStream(Save(sim))));
        Assert.Equal(before, Save(other)); // the game under way is untouched
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1e-30f)]
    [InlineData(50f)]
    [InlineData(1e30f)]
    public void AnyOtherSpeedCanBeSavedOnTheWay(float speed)
    {
        var sim = Make();
        var agent = sim.Spawn("walker", new(2, 1, 5));
        agent.Speed = speed;
        Assert.True(sim.OrderMove(agent, new(9, 1, 5)));
        for (int i = 0; i < 40; i++)
        {
            sim.Step();
            WorldSerializer.LoadInto(Make().World, new MemoryStream(Save(sim)));
        }
        if (speed == 0) Assert.Equal(new Int3(2, 1, 5), agent.Cell);
    }

    private static byte[] Save(Simulation sim)
    {
        using var file = new MemoryStream();
        WorldSerializer.Save(sim.World, file);
        return file.ToArray();
    }

    private static Simulation Make()
    {
        var world = new World(MaterialTable.CreateDefault());
        world.SetSolidBox(new(0, 0, 0), new(11, 0, 11), 1);
        return new Simulation(world);
    }
}
