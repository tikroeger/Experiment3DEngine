using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

public class SightTests
{
    private static readonly Int3 DollCell = new(14, 1, 5);

    /// <summary>One of the player's people looking along +x through the doorway at a doll.</summary>
    private static (Simulation Sim, Agent Ann, Entity Doll) Nursery(double facing = 0)
    {
        var w = Walled();
        w.Markers.Set(new Marker("corner", new(20, 1, 20), 90));
        var doll = w.Entities.Spawn("coin", DollCell)!;
        doll.Set("name", "doll");
        var sim = NewSim(w);
        var ann = sim.Spawn("Ann", new(6, 1, 5));
        ann.Facing = facing;
        return (sim, ann, doll);
    }

    private static void Steps(Simulation sim, int n) { for (int i = 0; i < n; i++) sim.Step(); }

    private static double TowardsX(Agent a)
    {
        foreach (double f in new[] { 0, Math.PI / 2, Math.PI, -Math.PI / 2 })
            if (Perception.InViewCone(Perception.EyePosition(a), f, 1, 30, new Vec3d(a.X + 5, a.Y + 1.6, a.Z))) return f;
        throw new InvalidOperationException();
    }

    [Fact]
    public void SheSeesWhatIsInFrontOfHer_AndNotBehindHerOrBehindAWall()
    {
        var (sim, ann, doll) = Nursery();
        ann.Facing = TowardsX(ann);
        Assert.True(sim.Sight.Sees(ann, doll));
        Assert.True(sim.Sight.Sees(ann, DollCell));
        Assert.True(sim.Sight.AnyoneSees(Viewers.Team(0), SightTarget.Things("doll")));
        Assert.False(sim.Sight.AnyoneSees(Viewers.Team(1), doll));
        Assert.False(sim.Sight.Sees(ann, new Int3(14, 1, 15))); // the wall
        ann.Facing += Math.PI;
        Assert.False(sim.Sight.Sees(ann, doll));
        Assert.Null(sim.Sight.WhoSees(Viewers.Everybody, doll));
    }

    [Fact]
    public void AShutDoorHidesIt_AndTheDoorItselfIsSeen()
    {
        var (sim, ann, doll) = Nursery();
        ann.Facing = TowardsX(ann);
        var door = Door(sim.World);
        Assert.False(sim.Sight.Sees(ann, doll));
        Assert.True(sim.Sight.Sees(ann, door));
        door.Set(StateKeys.Open, true);
        Assert.True(sim.Sight.Sees(ann, doll));
    }

    [Fact]
    public void InTheDarkPeopleSeeNothing_NorSomebodyTakenOut()
    {
        var (sim, ann, doll) = Nursery();
        ann.Facing = TowardsX(ann);
        sim.Lights.Ambient = 0;
        Assert.False(sim.Sight.Sees(ann, doll));
        sim.Lights.Ambient = 60;
        Assert.True(sim.Sight.Sees(ann, doll));
        sim.TakeOut(ann);
        Assert.False(sim.Sight.Sees(ann, doll));
        Assert.False(sim.Sight.Sees(ann, DollCell));
    }

    [Fact]
    public void ZonesAgentsAndThingsInHands()
    {
        var (sim, ann, doll) = Nursery();
        ann.Facing = TowardsX(ann);
        sim.World.Zones.Set(new Zone("far", [Box3.Of(new(12, 1, 0), new(20, 2, 23))]));
        sim.World.Zones.Set(new Zone("hidden", [Box3.Of(new(11, 1, 12), new(20, 2, 23))]));
        var bob = sim.Spawn("Bob", new(15, 1, 5));
        Assert.True(sim.Sight.Sees(ann, SightTarget.Zone("far")));
        Assert.False(sim.Sight.Sees(ann, SightTarget.Zone("hidden")));
        Assert.False(sim.Sight.Sees(ann, SightTarget.Zone("nowhere")));
        Assert.True(sim.Sight.Sees(ann, bob));
        Assert.False(sim.Sight.Sees(ann, ann));
        Assert.True(sim.World.Entities.GiveTo(bob, doll));
        Assert.True(sim.Sight.Sees(ann, doll));
        Assert.True(sim.Sight.Sees(bob, doll));
        sim.Teleport(bob, new(15, 1, 15));
        Assert.False(sim.Sight.Sees(ann, doll));
    }

    [Fact]
    public void AWatchTellsWhenItGoesOutOfSightAndComesBack()
    {
        var (sim, ann, doll) = Nursery();
        ann.Facing = TowardsX(ann);
        var told = new List<(long, bool)>();
        sim.Sight.Changed += (w, seen) => told.Add((sim.Time, seen));
        sim.Sight.Watch(new("doll", Viewers.Team(0), doll) { After = 60 });
        Steps(sim, 12);
        Assert.Single(told);
        Assert.True(told[0].Item2);
        Assert.Equal(0, sim.Sight.UnseenFor("doll"));
        ann.Facing += Math.PI;
        Steps(sim, 48);
        Assert.Single(told); // a glance away does not count yet
        Steps(sim, 30);
        Assert.Equal(2, told.Count);
        Assert.False(told[1].Item2);
        Assert.InRange(sim.Sight.UnseenFor("doll")!.Value, 60, 90);
        ann.Facing += Math.PI;
        Steps(sim, 6);
        Assert.True(told[2].Item2);
        Assert.Equal(ann.Id, sim.Sight.Find("doll")!.By);
        Assert.True(sim.Sight.Unwatch("doll"));
        Assert.Null(sim.Sight.UnseenFor("doll"));
    }

    private const string Rules = """
        { "flags": { "moved": false },
          "watches": [ { "name": "doll", "by": "party", "thing": "doll", "after": "1s" } ],
          "triggers": [ { "name": "creep", "on": { "sight": "doll", "becomes": false }, "if": "out_of_sight(doll) >= 1 and not can_see(party, doll)",
             "do": [ { "move": "doll", "to": "corner" }, { "set": "moved", "to": true } ] } ] }
        """;

    [Fact]
    public void ByRulesAlone_ADollMovesWhileNobodyLooks()
    {
        var (sim, ann, doll) = Nursery();
        ann.Facing = TowardsX(ann);
        sim.Scenario.State.Tag(ann, "party");
        sim.Scenario.LoadJson(Rules);
        Steps(sim, 120);
        Assert.Equal(DollCell, doll.Cell);
        ann.Facing += Math.PI;
        Steps(sim, 90);
        Assert.Equal(new Int3(20, 1, 20), doll.Cell);
        Assert.Equal(1, doll.Rotation);
        Assert.True(sim.Scenario.State.Flag("moved"));

        // Written out and read again it is the same.
        string json = sim.Scenario.ToJson();
        var (other, _, _) = Nursery();
        other.Scenario.LoadJson(json);
        Assert.Equal(json, other.Scenario.ToJson());
    }

    [Theory]
    [InlineData("""{ "watches": [ { "name": "a", "thing": "x" } ] }""", "'by' is missing")]
    [InlineData("""{ "watches": [ { "name": "a", "by": "party" } ] }""", "needs one of")]
    [InlineData("""{ "watches": [ { "name": "a", "by": "party", "zone": "x" } ] }""", "unknown zone")]
    [InlineData("""{ "watches": [ { "name": "a", "by": "party", "thing": "x" }, { "name": "a", "by": "party", "thing": "y" } ] }""", "already a watch")]
    [InlineData("""{ "triggers": [ { "name": "a", "on": { "sight": "x" }, "do": [] } ] }""", "unknown watch")]
    [InlineData("""{ "triggers": [ { "name": "a", "on": { "event": "x" }, "do": [ { "move": "doll", "to": "x" } ] } ] }""", "unknown marker")]
    public void MistakesInTheRulesAreNamed(string json, string message)
    {
        var (sim, _, _) = Nursery();
        var ex = Assert.Throws<Scenarios.ScenarioDataException>(() => sim.Scenario.LoadJson(json));
        Assert.Contains(message, ex.Message);
        Assert.Empty(sim.Sight.Watches);
    }

    [Fact]
    public void WhatNobodyHasSeenYetIsNotOutOfSight_UnlessTheWatchSaysSo()
    {
        var (sim, ann, doll) = Nursery();
        ann.Facing = TowardsX(ann) + Math.PI; // away from it
        var told = new List<string>();
        sim.Sight.Changed += (w, seen) => told.Add(w.Name + (seen ? " seen" : " unseen"));
        sim.Sight.Watch(new("met", Viewers.Team(0), doll) { After = 30 });
        sim.Sight.Watch(new("any", Viewers.Team(0), doll) { After = 30, NeverSeenCounts = true });
        Steps(sim, 60);
        Assert.Equal(["any unseen"], told);
        Assert.Equal(0, sim.Sight.UnseenFor("met"));
        Assert.InRange(sim.Sight.UnseenFor("any")!.Value, 60, 60);
        // The same after a load.
        WorldSerializer.LoadInto(sim.World, new MemoryStream(ScenarioKit.Saved(sim.World)));
        Assert.Equal((false, true), (sim.Sight.Find("met")!.Def.NeverSeenCounts, sim.Sight.Find("any")!.Def.NeverSeenCounts));
        ann = sim.Agents[0];
        Steps(sim, 60);
        Assert.Single(told);
        ann.Facing += Math.PI;
        Steps(sim, 12);
        ann.Facing += Math.PI;
        Steps(sim, 60);
        Assert.Equal(["any seen", "any unseen"], told.Skip(1).Where(t => t.StartsWith("any")));
        Assert.Equal(["met seen", "met unseen"], told.Where(t => t.StartsWith("met")));
        Assert.True(sim.Sight.UnseenFor("met") > 30);
    }

    [Fact]
    public void TheSettingOfAWatchIsWrittenAsRead()
    {
        var (sim, _, _) = Nursery();
        sim.Scenario.LoadJson("""{ "watches": [ { "name": "a", "by": "party", "thing": "x", "neverSeenCounts": true }, { "name": "b", "by": "party", "thing": "x" } ] }""");
        Assert.True(sim.Sight.Find("a")!.Def.NeverSeenCounts);
        string json = sim.Scenario.ToJson();
        Assert.Equal(2, json.Split("neverSeenCounts").Length);
        var (again, _, _) = Nursery();
        again.Scenario.LoadJson(json);
        Assert.Equal(json, again.Scenario.ToJson());
    }

    [Fact]
    public void AGameThatAsksNothingSavesNothing_AndASaveBringsItsWatches()
    {
        var (plain, _, _) = Nursery();
        Steps(plain, 7);
        var (asked, ann, doll) = Nursery();
        asked.Sight.Sees(ann, doll);
        Steps(asked, 7);
        Assert.Equal(ScenarioKit.Saved(plain.World), ScenarioKit.Saved(asked.World));

        asked.Sight.Watch(new("doll", Viewers.Of(ann), doll) { After = 30, Eyes = new SenseConfig { ViewRange = 9 } });
        Steps(asked, 10);
        var saved = ScenarioKit.Saved(asked.World);
        var into = NewSim(new World(MaterialTable.CreateDefault(), Defs())); // has never heard of sight
        WorldSerializer.LoadInto(into.World, new MemoryStream(saved));
        Assert.Equal(saved, ScenarioKit.Saved(into.World));
        Assert.Equal(asked.Sight.Find("doll")!.Def, into.Sight.Find("doll")!.Def);
        Steps(asked, 50); Steps(into, 50);
        Assert.Equal(ScenarioKit.Saved(asked.World), ScenarioKit.Saved(into.World));
    }

    [Fact]
    public void RulesReadAfterTheLoadTakeUpTheWatchOfTheSave()
    {
        var (sim, ann, _) = Nursery();
        ann.Facing = TowardsX(ann);
        sim.Scenario.State.Tag(ann, "party");
        sim.Scenario.LoadJson(Rules);
        Steps(sim, 20);
        ann.Facing += Math.PI; // out of sight, but not for long enough yet
        Steps(sim, 20);
        var saved = ScenarioKit.Saved(sim.World);
        var into = NewSim(new World(MaterialTable.CreateDefault(), Defs()));
        WorldSerializer.LoadInto(into.World, new MemoryStream(saved));
        into.Scenario.LoadJson(Rules);
        Steps(sim, 60); Steps(into, 60);
        Assert.True(into.Scenario.State.Flag("moved"));
        Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(into.World));

        // An old save without watches: those of the rules are still there, from their beginning.
        var (old, _, _) = Nursery();
        WorldSerializer.LoadInto(sim.World, new MemoryStream(ScenarioKit.Saved(old.World)));
        Assert.False(Assert.Single(sim.Sight.Watches).Seen);
        Steps(sim, 20);
        Assert.InRange(sim.Sight.UnseenFor("doll")!.Value, 0, 20);
    }

    [Fact]
    public void ADamagedBlockIsRefusedWhole()
    {
        var (sim, ann, doll) = Nursery();
        sim.Sight.Watch(new("doll", Viewers.Of(ann), doll));
        sim.Sight.Watch(new("zone", Viewers.Tagged("a", "b"), SightTarget.Zone("z")) { Eyes = new() });
        Steps(sim, 9);
        Assert.InRange(BlockDamage.Try(sim.World, "sight"), 100, 10000);
    }

    [Fact]
    public void AHandlerMayLoadOrEndWatches()
    {
        var (sim, ann, doll) = Nursery();
        for (int i = 0; i < 8; i++) sim.Sight.Watch(new("w" + i, Viewers.Of(ann), doll));
        var saved = ScenarioKit.Saved(sim.World);
        int told = 0;
        sim.Sight.Changed += (w, _) =>
        {
            told++;
            if (told == 3) WorldSerializer.LoadInto(sim.World, new MemoryStream(saved));
            else for (int i = 0; i < 8; i += 2) sim.Sight.Unwatch("w" + i);
        };
        Steps(sim, 30);
        Assert.True(told >= 4);
        Assert.Equal(4, sim.Sight.Watches.Count);
    }

    [Fact]
    public void BetweenRoundsWatchesAreLookedAtAsWell()
    {
        var (sim, ann, doll) = Nursery();
        ann.Facing = TowardsX(ann) + Math.PI;
        sim.Sight.Watch(new("doll", Viewers.Team(0), doll) { After = 60, NeverSeenCounts = true });
        sim.EnterTurnMode();
        var told = new List<bool>();
        sim.Sight.Changed += (_, seen) => told.Add(seen);
        for (int round = 0; round < 3; round++)
        {
            sim.EndTurn();
            for (int i = 0; i < 400 && sim.ActiveAgent != ann; i++) sim.Step();
        }
        Assert.Equal([false], told);
        long time = sim.Time;
        Steps(sim, 30); // the player thinks: no time passes
        Assert.Equal(time, sim.Time);
    }

    [Fact]
    public void LookingWithoutChangesAllocatesNothing()
    {
        var (sim, ann, doll) = Nursery();
        sim.World.Zones.Set(new Zone("z", [Box3.Of(new(11, 1, 12), new(20, 2, 23))]));
        sim.Sight.Watch(new("a", Viewers.Team(0), doll));
        sim.Sight.Watch(new("b", Viewers.Everybody, SightTarget.Things("doll")));
        sim.Sight.Watch(new("c", Viewers.Tagged("party", "team:0"), SightTarget.Zone("z")));
        Steps(sim, 30);
        Assert.Equal(0, Allocations.Of(() => Steps(sim, 60)));
    }
}
