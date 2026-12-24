using Sim; using Sim.Ai; using Xunit.Abstractions;
namespace Sim.Tests;
/// <summary>Defects the second review found that were there before the round too.</summary>
public class NpcReview2OldTests(ITestOutputHelper o)
{
    static (Simulation Sim, NpcDirector Npcs, int G) Flat() { var w = new World(MaterialTable.CreateDefault()); w.SetSolidBox(new(0, 0, 0), new(39, 0, 39), w.Materials.Id("stone")); var s = new Simulation(w); var n = s.EnableNpcs(7); int g = s.Factions.Define("guards"); s.Factions.Set(g, 0, Relation.Hostile); return (s, n, g); }
    static Agent Put(Simulation sim, int team, Int3 at, double facing = Math.PI / 2) { var a = sim.Spawn("a" + sim.Agents.Count, at); a.Team = team; a.Facing = facing; return a; }
    static void MustLoad(byte[] f, params NpcArchetype[] kinds) { var (s, n, _) = Flat(); foreach (var k in kinds) n.Register(k); LoadFixTests.Load(s.World, f); s.Step(); }
    [Theory] [InlineData(false)] [InlineData(true)] public void AQueuedWalkOfARemovedNpc(bool replace)
    {
        var (sim, npcs, g) = Flat(); var kind = new NpcArchetype { Name = "walker", ThinkInterval = 1, Behaviours = new Behaviour[] { new Patrol { Waypoints = new Waypoint[] { new(new(20, 1, 20)), new(new(5, 1, 5)) } } } };
        for (int i = 0; i < 8; i++) npcs.Add(Put(sim, g, new(2 + 2 * i, 1, 2)), kind);
        sim.Step(); var last = sim.Agents[7]; npcs.Remove(last); if (replace) { npcs.Add(last, kind); npcs.BrainOf(last)!.MoveTo(new(9, 1, 9)); }
        MustLoad(LoadFixTests.Saved(sim.World), kind);
    }
    [Fact] public void AFacingThatIsNoNumber()
    {
        var (sim, npcs, g) = Flat(); var kind = new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Idle { Facing = double.NaN } } };
        npcs.Add(Put(sim, g, new(2, 1, 2)), kind); for (int i = 0; i < 20; i++) sim.Step(); MustLoad(LoadFixTests.Saved(sim.World), kind);
    }
    /// <summary>Endless footsteps are as loud as a number gets; an endless shout is refused where the archetype is made.</summary>
    [Theory] [InlineData(false)] [InlineData(true)] public void AnEndlessLoudnessDoesNotThrowInTheStep(bool shout)
    {
        var (sim, npcs, g) = Flat(); Put(sim, 0, new(9, 1, 5)); var a = Put(sim, g, new(3, 1, 5)); if (!shout) a.FootstepLoudness = double.PositiveInfinity;
        if (shout) { Assert.Throws<ArgumentOutOfRangeException>(() => new NpcArchetype { ShoutLoudness = double.PositiveInfinity }); return; }
        npcs.Add(a, new NpcArchetype { Behaviours = new Behaviour[] { new Pursue() } }); for (int i = 0; i < 300; i++) sim.Step();
    }
    [Fact] public void SwitchedOffInTheSpottedHandlerKeepsTheGamesOrder()
    {
        var (sim, npcs, g) = Flat(); Put(sim, 0, new(8, 1, 5)); var guard = Put(sim, g, new(3, 1, 5)); var mark = new Int3(3, 1, 20);
        npcs.Add(guard, new NpcArchetype { Behaviours = new Behaviour[] { new Idle(), new Pursue() } });
        npcs.TargetSpotted += (a, _) => { npcs.BrainOf(a)!.Enabled = false; sim.OrderMove(a, mark); }; for (int i = 0; i < 900; i++) sim.Step(); Assert.Equal(mark, guard.Cell);
    }
    /// <summary>A guard walks on its turn; an intruder far off is half noticed. The second look of a turn counts no time — unless the game was loaded in between.</summary>
    [Fact] public void ALoadInTheMiddleOfATurnGivesTheNpcNoSecondHelpingOfTime()
    {
        var kind = new NpcArchetype { Name = "k", Senses = new SenseConfig { AwarenessGain = 1, SuspiciousAt = 2 }, Behaviours = new Behaviour[] { new Patrol { Waypoints = new Waypoint[] { new(new(5, 1, 5)), new(new(6, 1, 5)), new(new(7, 1, 5)), new(new(8, 1, 5)) } } } };
        var (a, na, g) = Flat(); var hero = Put(a, 0, new(15, 1, 5)); var guard = Put(a, g, new(3, 1, 5)); guard.Initiative = 5; na.Add(guard, kind); a.EnterTurnMode(); a.Step(); a.Step();
        Assert.True(guard.Moving); double before = na.BrainOf(guard)!.AwarenessOf(hero);
        var (b, nb, _) = Flat(); nb.Register(kind); LoadFixTests.Load(b.World, LoadFixTests.Saved(a.World));
        for (int i = 0; i < 60; i++) { a.Step(); b.Step(); }
        double x = na.BrainOf(guard)!.AwarenessOf(hero), y = nb.BrainOf(b.Agents[1])!.AwarenessOf(b.Agents[0]);
        o.WriteLine($"awareness at the save {before:F3}, a second later {x:F3} unbroken, {y:F3} after loading"); Assert.Equal(x, y);
    }
}
