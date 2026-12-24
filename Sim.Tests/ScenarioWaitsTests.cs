using Sim.Scenarios;
using Xunit;

namespace Sim.Tests;

/// <summary>Time passed inside what passed time set off: what Advance returns and what the overflow says.</summary>
public class ScenarioWaitsTests
{
    [Fact]
    public void AdvanceReturnsTheTimeThatPassed()
    {
        var s = ScenarioKit.Flat();
        Assert.Equal(0, s.Scenario.Clock.Advance(0));
        Assert.Equal(12345, s.Scenario.Clock.Advance(12345));
        Assert.Equal(12345, s.Scenario.Clock.Ticks);
    }

    [Fact]
    public void AWaitCutShortSaysHowMuchPassed()
    {
        var s = ScenarioKit.Flat();
        var sc = s.Scenario;
        sc.MaxEventsPerStep = 10;
        var waits = new List<(long Before, long Returned, long After)>();
        sc.RegisterAction("wait", (x, _, a) =>
        {
            long before = x.Clock.Ticks, got = x.Clock.Advance(long.Parse(a!));
            waits.Add((before, got, x.Clock.Ticks));
        });
        sc.LoadJson("""{ "timers":[{"name":"t","after":"1s","every":"1s","start":true}],"triggers":[{"name":"doze","on":{"timer":"t"},"do":[{"call":"wait","arg":"6000"}]}] }""");
        for (int i = 0; i < 60; i++) s.Step();

        // The first wait is an ordinary one and whole; its hundred beats are told after it. The wait of the
        // first of them gets the ten beats one cause may have, the others none.
        Assert.Equal((6000L, 6000L), (waits[0].Returned, waits[0].After - waits[0].Before));
        Assert.Equal((600L, 600L), (waits[1].Returned, waits[1].After - waits[1].Before));
        Assert.All(waits.Skip(2), w => Assert.Equal((0L, 0L), (w.Returned, w.After - w.Before)));
        // (Every wait but the first was cut short, the second after 600 ticks.)
        Assert.Equal(waits.Count - 1, sc.Overflows);
        Assert.Contains("0 of 6000 ticks passed", sc.LastOverflow);
        Assert.Contains("'doze'", sc.LastOverflow);
        // Whatever fired was told: the timer counts exactly the beats the clock has reached.
        Assert.Equal(sc.Clock.Ticks / 60, sc.Timers.All.Single(t => t.Name == "t").Fired);
    }

    [Fact]
    public void AWaitOfAListenerIsChargedForEverything()
    {
        var s = ScenarioKit.Flat();
        var sc = s.Scenario;
        sc.MaxEventsPerStep = 10;
        sc.LoadJson("""{ "timers":[{"name":"tick","after":"1s","every":"1s","start":true},{"name":"once","after":"2s","start":true},{"name":"alarm","after":"3s","start":true}] }""");
        long outer = -1, inner = -1;
        sc.Timers.Fired += t =>
        {
            if (t.Name == "once") outer = sc.Clock.Advance(6000);
            else if (t.Name == "alarm") inner = sc.Clock.Advance(6000);
        };
        for (int i = 0; i < 120; i++) s.Step();
        // No rule listens for the beats, but the game's listener hears every one of them.
        Assert.Equal((6000L, 600L), (outer, inner));
        Assert.Equal(1, sc.Overflows);
        Assert.Contains("600 of 6000 ticks passed", sc.LastOverflow);
    }
}
