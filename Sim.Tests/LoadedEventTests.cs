using Sim;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>The event that says everything of a save is in place.</summary>
public class LoadedEventTests
{
    /// <summary>A game whose block sorts before all others and names an agent and an entity.</summary>
    private sealed class Game
    {
        public readonly Simulation Sim;
        public Agent? Hero;
        public Entity? Prize;
        public readonly List<string> Log = new();
        private int _hero = -1, _prize;

        public Game(World w)
        {
            Sim = NewSim(w);
            w.Reloaded += () => Log.Add("reloaded");
            w.Loaded += () =>
            {
                Log.Add("loaded");
                Hero = Sim.AgentById(_hero);
                Prize = w.Entities.Get(_prize);
            };
            w.AttachState("a-game", 1, b => { b.Write(Hero!.Id); b.Write(Prize!.Id); }, (r, _) =>
            {
                int hero = r.ReadInt32(), prize = r.ReadInt32();
                return () =>
                {
                    Log.Add($"block, {Sim.Agents.Count} agents");
                    (_hero, _prize) = (hero, prize);
                };
            });
        }
    }

    private static byte[] Save(out Game game)
    {
        game = new Game(Floor());
        game.Sim.Despawn(game.Sim.Spawn("gone", new(1, 1, 1)));
        game.Hero = game.Sim.Spawn("hero", new(3, 1, 3));
        game.Prize = game.Sim.Entities.Create("coin");
        game.Sim.Entities.GiveTo(game.Hero, game.Prize);
        return Saved(game.Sim.World);
    }

    [Fact]
    public void ItComesOnceAfterEveryBlock()
    {
        byte[] save = Save(out var before);
        var game = new Game(new World(MaterialTable.CreateDefault(), Defs()));
        WorldSerializer.LoadInto(game.Sim.World, new MemoryStream(save));
        Assert.Equal(new[] { "reloaded", "block, 0 agents", "loaded" }, game.Log);
        Assert.Equal(("hero", 1), (game.Hero!.Name, game.Hero.Id));
        Assert.Equal(game.Hero.Id, game.Sim.Entities.CarrierOf(game.Prize!));
        Assert.Equal(save, Saved(game.Sim.World));
        Assert.Empty(before.Log);
    }

    [Fact]
    public void ADamagedFileDoesNotRaiseItAndAFailingListenerStopsNobody()
    {
        byte[] save = Save(out _);
        var game = new Game(new World(MaterialTable.CreateDefault(), Defs()));
        Assert.ThrowsAny<Exception>(() => WorldSerializer.LoadInto(game.Sim.World, new MemoryStream(save[..(save.Length / 2)])));
        Assert.Empty(game.Log);

        int told = 0;
        var other = new Game(new World(MaterialTable.CreateDefault(), Defs()));
        other.Sim.World.Loaded += () => throw new InvalidOperationException("no");
        other.Sim.World.Loaded += () => told++;
        Assert.Throws<AggregateException>(() => WorldSerializer.LoadInto(other.Sim.World, new MemoryStream(save)));
        Assert.Equal(1, told);
        Assert.NotNull(other.Hero);
    }
}
