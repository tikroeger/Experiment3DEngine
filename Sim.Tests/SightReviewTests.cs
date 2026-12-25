using Sim;
using Sim.Scenarios;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>What the review of the watches and ghosts found.</summary>
public class SightReviewTests
{
    private const string Rules = """
        { "counters": { "n": 0 }, "watches": [ { "name": "doll", "by": "team:0", "thing": "coin" } ],
          "triggers": [ { "name": "s", "on": { "sight": "doll", "becomes": true }, "do": [ { "add": "n" } ] } ] }
        """;

    /// <summary>Ann looking away from two coins on an open floor.</summary>
    private static (Simulation Sim, Agent Ann, Entity Coin, Entity Other) Two()
    {
        var sim = NewSim(Floor());
        var ann = sim.Spawn("Ann", new(3, 1, 12));
        ann.Facing = -Math.PI / 2;
        return (sim, ann, sim.World.Entities.Spawn("coin", new(9, 1, 11))!, sim.World.Entities.Spawn("coin", new(9, 1, 13))!);
    }

    private static void Look(Agent ann) => ann.Facing = Math.PI / 2;
    private static void Steps(Simulation sim, int n) { for (int i = 0; i < n; i++) sim.Step(); }
    private static byte[] Saved(Simulation sim) => ScenarioKit.Saved(sim.World);
    private static void Load(Simulation into, byte[] file) => WorldSerializer.LoadInto(into.World, new MemoryStream(file));
    private static Simulation Empty() => NewSim(new World(MaterialTable.CreateDefault(), Defs()));

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AHandlerThatWatchesAgainIsToldOnceAStep(bool turns, bool other)
    {
        var (sim, ann, coin, second) = Two();
        Look(ann);
        int told = 0;
        var times = new HashSet<long>();
        SightWatchDef Def() => new("clue", Viewers.Team(0), other && told % 2 == 1 ? second : coin);
        sim.Sight.Changed += (_, _) =>
        {
            told++;
            if (!times.Add(sim.Time)) throw new InvalidOperationException("told twice in one step");
            if (!other) sim.Sight.Unwatch("clue");
            sim.Sight.Watch(Def());
        };
        sim.Sight.Watch(Def());
        if (turns) sim.EnterTurnMode();
        for (int i = 0; i < 60; i++)
        {
            if (turns && sim.ActiveAgent != null && !sim.ActionInProgress) sim.EndTurn();
            sim.Step();
        }
        Assert.True(told >= 5);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-2)]
    [InlineData(int.MinValue)]
    public void ATieToNoThingThereCanBeIsRefused(int thing)
    {
        var (sim, ann, _, _) = Two();
        Assert.Throws<ArgumentException>(() => sim.Spirits.SetBody(ann, new AgentBody { Tie = new Tie { Thing = thing } }));
        Assert.Null(ann.Body);
    }

    [Fact]
    public void WatchesMadeAfterALoadLookOnTheSameTicks()
    {
        var (sim, ann, coin, _) = Two();
        Look(ann);
        for (int i = 0; i < 3; i++) sim.Sight.Watch(new("w" + i, Viewers.Team(0), coin));
        Steps(sim, 7);
        for (int i = 0; i < 3; i++) sim.Sight.Unwatch("w" + i);
        var into = Empty();
        Load(into, Saved(sim));
        Assert.Equal(Saved(sim), Saved(into));
        var told = new List<string>();
        sim.Sight.Changed += (_, _) => told.Add($"ran {sim.Tick}");
        into.Sight.Changed += (_, _) => told.Add($"loaded {into.Tick}");
        sim.Sight.Watch(new("new", Viewers.Team(0), coin));
        into.Sight.Watch(new("new", Viewers.Team(0), into.World.Entities.Get(coin.Id)!));
        Steps(sim, 8); Steps(into, 8);
        Assert.Equal(2, told.Count);
        Assert.Equal(told[0].Split(' ')[1], told[1].Split(' ')[1]);
        Assert.Equal(Saved(sim), Saved(into));
    }
}
