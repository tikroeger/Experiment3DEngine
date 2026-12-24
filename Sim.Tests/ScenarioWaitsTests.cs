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

    /// <summary>
    /// Random levels: timers some of which no rule hears, rules that wait, stop and start timers inside
    /// what waits set off. However they nest, one outside event passes a bounded number of moments:
    /// counted in firings, not in milliseconds.
    /// </summary>
    [Fact]
    public void RandomNestedWaitsPassABoundedNumberOfMoments()
    {
        string[] periods = ["0.1s", "0.5s", "1s", "2.5s"];
        long[] periodTicks = [6, 30, 60, 150];
        long[] waits = [60, 600, 3600, 36000, 216000];
        for (int seed = 0; seed < 150; seed++)
        {
            var rng = new Random(seed);
            int timers = rng.Next(2, 5), heard = rng.Next(1, timers + 1);
            long shortest = long.MaxValue;
            var json = new System.Text.StringBuilder("{ \"counters\":{\"n\":0},\"timers\":[");
            for (int t = 0; t < timers; t++)
            {
                int p = rng.Next(periods.Length);
                shortest = Math.Min(shortest, periodTicks[p]);
                json.Append(t > 0 ? "," : "").Append($"{{\"name\":\"t{t}\",\"after\":\"{periods[p]}\",\"every\":\"{periods[p]}\",\"start\":true}}");
            }
            json.Append("],\"triggers\":[");
            // What the outside event itself sets off: these waits are whole, whatever comes due in them.
            long outerTicks = 0;
            int outerWaits = rng.Next(1, 3);
            json.Append("{\"name\":\"go\",\"on\":{\"event\":\"go\"},\"do\":[");
            for (int k = 0; k < outerWaits; k++)
            {
                long w = waits[rng.Next(1, 4)];
                outerTicks += w;
                json.Append(k > 0 ? "," : "").Append($"{{\"call\":\"wait\",\"arg\":\"{w}\"}}");
            }
            json.Append("]}");
            // Rules on the first timers; the others nobody hears. Each rule stops, starts, counts and waits at random.
            for (int t = 0; t < heard; t++)
                for (int r = rng.Next(1, 3); r > 0; r--)
                {
                    json.Append($",{{\"name\":\"r{t}_{r}\",\"on\":{{\"timer\":\"t{t}\"}},\"do\":[");
                    int actions = rng.Next(1, 5);
                    for (int a = 0; a < actions; a++)
                    {
                        json.Append(a > 0 ? "," : "");
                        switch (rng.Next(5))
                        {
                            case 0: json.Append($"{{\"stop\":\"t{rng.Next(timers)}\"}}"); break;
                            case 1: json.Append($"{{\"start\":\"t{rng.Next(timers)}\"}}"); break;
                            case 2: json.Append("{\"add\":\"n\"}"); break;
                            default: json.Append($"{{\"call\":\"wait\",\"arg\":\"{waits[rng.Next(waits.Length)]}\"}}"); break;
                        }
                    }
                    json.Append("]}");
                }
            json.Append("] }");

            var s = ScenarioKit.Flat();
            var sc = s.Scenario;
            sc.MaxEventsPerStep = rng.Next(3) == 0 ? 20 : 1000;
            sc.MaxMomentsPerStep = rng.Next(2) == 0 ? 500 : 5000;
            // In the whole waits each timer fires once per period at most (and once more per wait); in all
            // the waits inside them together no more moments pass than allowed, each firing every timer once at most.
            long bound = timers * (outerTicks / shortest + outerWaits + sc.MaxMomentsPerStep);
            // (Should the bound not hold, the run ends here instead of taking minutes and gigabytes:
            // no further wait once it is passed or half a gigabyte has been allocated.)
            long before = GC.GetAllocatedBytesForCurrentThread(); // its own: other tests run beside it
            bool cut = false;
            sc.RegisterAction("wait", (x, _, a) =>
            {
                cut |= x.Timers.All.Sum(t => t.Fired) > bound || GC.GetAllocatedBytesForCurrentThread() - before > 512L << 20;
                if (!cut) x.Clock.Advance(long.Parse(a!));
            });
            sc.LoadJson(json.ToString());
            long told = 0;
            if (rng.Next(3) == 0) sc.Timers.Fired += _ => told++;

            sc.Raise("go");

            long fired = sc.Timers.All.Sum(t => t.Fired);
            Assert.False(cut, $"seed {seed}: cut off after {fired} firings, bound {bound}; {json}");
            Assert.True(fired <= bound, $"seed {seed}: {fired} firings, bound {bound}; {json}");
            if (told > 0) Assert.Equal(fired, told);
            Assert.Equal(0, sc.QueueCount);
            // And the game goes on: a save of it loads, and the next step is a step like any other.
            var bytes = LoadFixTests.Saved(s.World);
            LoadFixTests.Load(s.World, bytes);
            s.Step();
        }
    }

    [Fact]
    public void AWaitOfAListenerToARuleIsChargedForEverything()
    {
        // (As the test above, but the wait inside is made by a listener to Triggers.Fired: the game's, not the rule's.)
        var s = ScenarioKit.Flat();
        var sc = s.Scenario;
        sc.MaxEventsPerStep = 10;
        sc.LoadJson("""{ "counters":{"n":0},"timers":[{"name":"tick","after":"1s","every":"1s","start":true},{"name":"alarm","after":"3s","start":true}],"triggers":[{"name":"bed","on":{"event":"sleep"},"do":[{"add":"n"}]},{"name":"alarm","on":{"timer":"alarm"},"do":[{"add":"n"}]}] }""");
        long outer = -1, inner = -1;
        sc.Triggers.Fired += (t, _) =>
        {
            if (t.Name == "bed") outer = sc.Clock.Advance(6000);
            else if (t.Name == "alarm") inner = sc.Clock.Advance(6000);
        };
        sc.Raise("sleep");
        Assert.Equal((6000L, 600L), (outer, inner));
        Assert.Contains("a listener to trigger 'alarm'", sc.LastOverflow);
        Assert.Contains("600 of 6000 ticks passed", sc.LastOverflow);
    }

    [Fact]
    public void ABlockOfVersionThreeStillLoads()
    {
        // Version 3 did not count moments: the same block without its last list. What it holds is given the full allowance.
        const string J = """{ "counters":{"n":0},"triggers":[{"name":"l","on":{"event":"x"},"do":[{"add":"n"}]}] }""";
        var a = ScenarioKit.Flat();
        a.Scenario.LoadJson(J);
        byte[]? block = null;
        a.Scenario.EventRaised += _ => block ??= a.World.CollectState().First(b => b.Key == Scenario.StateKey).Bytes;
        a.Scenario.Raise("x");
        Assert.Equal(4, Scenario.StateVersion);
        byte[] old = block![..^8]; // one waiting event, one allowance: its moments and what the stages follow are the last eight bytes

        var w = new World(MaterialTable.CreateDefault());
        w.AttachState(Scenario.StateKey, 3, x => x.Write(old), (_, _) => () => { });
        var c = ScenarioKit.Flat();
        c.Scenario.LoadJson(J);
        LoadFixTests.Load(c.World, LoadFixTests.Saved(w));
        c.Step();
        // The event that waited in the file is handled from where it stood: the rule had not run yet.
        Assert.Equal(1, c.Scenario.State.Counter("n"));
        Assert.Empty(c.Scenario.LoadMismatches);
    }
}
