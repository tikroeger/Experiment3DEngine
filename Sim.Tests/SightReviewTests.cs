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

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AWatchOfTheLevelThatTheGameEndedOrReplacedStaysSoAfterALoad(bool replaced, bool rulesFirst)
    {
        var (sim, ann, coin, _) = Two();
        sim.Scenario.LoadJson(Rules);
        string rules = sim.Scenario.ToJson();
        Steps(sim, 20);
        if (replaced) sim.Sight.Watch(new("doll", Viewers.Team(3), coin.Cell));
        else sim.Sight.Unwatch("doll");
        Assert.Equal(rules, sim.Scenario.ToJson()); // what the rules say has not changed
        Steps(sim, 20);
        var file = Saved(sim);

        var into = Empty();
        if (rulesFirst) into.Scenario.LoadJson(Rules);
        Load(into, file);
        if (!rulesFirst) into.Scenario.LoadJson(Rules);
        Assert.Empty(into.Scenario.FinishLoading());
        Assert.Equal(file, Saved(into));
        Assert.Equal(rules, into.Scenario.ToJson());
        int told = 0;
        into.Sight.Changed += (_, _) => told++;
        Look(ann); Look(into.Agents[0]);
        Steps(sim, 30); Steps(into, 30);
        Assert.Equal(0, told);
        Assert.Equal(0, into.Scenario.State.Counter("n"));
        Assert.Equal(Saved(sim), Saved(into));
    }

    [Fact]
    public void AnEarlierSaveBringsTheWatchOfTheLevelBack()
    {
        var (sim, _, _, _) = Two();
        byte[] before = Saved(sim); // without a word about sight
        sim.Scenario.LoadJson(Rules);
        Steps(sim, 10);
        byte[] watched = Saved(sim);
        sim.Sight.Unwatch("doll");
        byte[] ended = Saved(sim);
        Load(sim, watched);
        Assert.Equal("doll", Assert.Single(sim.Sight.Watches).Name);
        Load(sim, ended);
        Assert.Empty(sim.Sight.Watches);
        Load(sim, before);
        Assert.Equal("doll", Assert.Single(sim.Sight.Watches).Name);
    }

    [Fact]
    public void RulesAddedAfterALoadMayNameAWatchThatWasEnded()
    {
        var (sim, _, _, _) = Two();
        sim.Scenario.LoadJson(Rules);
        sim.Sight.Unwatch("doll");
        var into = Empty();
        into.Scenario.LoadJson(Rules);
        Load(into, Saved(sim));
        into.Scenario.Triggers.Add(new Trigger("late", TriggerSource.Seen("doll")));
        Assert.Empty(into.Sight.Watches);
    }

    [Fact]
    public void ADamagedBlockWithEndedWatchesIsRefusedWhole()
    {
        var (sim, ann, coin, _) = Two();
        sim.Scenario.LoadJson(Rules);
        sim.Sight.Watch(new("other", Viewers.Of(ann), coin));
        sim.Sight.Unwatch("doll");
        Steps(sim, 9);
        Assert.InRange(BlockDamage.Try(sim.World, "sight"), 30, 10000);
    }

    [Fact]
    public void ABlockFromBeforeEndedOnesWereSavedIsRead()
    {
        var (sim, ann, coin, _) = Two();
        sim.Sight.Watch(new("doll", Viewers.Of(ann), coin));
        Steps(sim, 9);
        var old = sim.World.CollectState().Select(b => b.Key == "sight" ? (b.Key, 1, b.Bytes[..^4]) : b).ToArray();
        var into = Empty();
        Load(into, OldFormats.Write(sim.World, 5, old));
        Assert.Equal(Saved(sim), Saved(into));
    }

    /// <summary>A level whose rules were changed after the save was made: the watch as they state it now is there, and the game can be saved again.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AWatchTheRulesStateOtherwiseThanTheFileCanBeSavedAgain(bool rulesFirst, bool twice)
    {
        var (sim, _, _, _) = Two();
        sim.Scenario.LoadJson(Rules);
        Steps(sim, 9);
        var def = sim.Sight.Find("doll")!.Def with { After = 7 };
        var into = Empty();
        if (rulesFirst) into.Sight.WatchForRules(def, afterLoad: false);
        Load(into, Saved(sim));
        if (!rulesFirst) into.Sight.WatchForRules(def, afterLoad: true);
        if (twice) into.Sight.WatchForRules(def with { After = 9 }, afterLoad: false);
        Assert.Equal(twice ? 9 : 7, Assert.Single(into.Sight.Watches).Def.After);
        byte[] file = Saved(into);
        Load(into, file);
        Assert.Equal(file, Saved(into));
        Assert.Equal(twice ? 9 : 7, Assert.Single(into.Sight.Watches).Def.After);
    }
}
