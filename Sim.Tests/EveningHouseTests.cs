using Sim.Scenarios;
using Sim.Tests.Houses;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>A small haunted house written as an author would (Sim.Tests/Houses), and two visitors who walk through it.</summary>
public class EveningHouseTests(ITestOutputHelper output)
{
    // An evening takes some 20 seconds, in turns with all the waiting some 60.
    private const int Longest = 60 * 300;

    private sealed record Evening(List<string> News, bool Dark, bool GhostFollowed);

    private Evening Play(ulong seed, bool turns)
    {
        var house = new EveningHouse(seed, turns: turns);
        var (sim, bot) = (house.Sim, new EveningBot());
        var news = new List<string>();
        void Tell(string what)
        {
            news.Add(what);
            output.WriteLine($"{sim.Tick / 60.0,6:0.0} s  {what,-32} fear {house.Nerves.FearOf(house.Wren) / 1000.0:0} and {house.Nerves.FearOf(house.Osk) / 1000.0:0}");
        }
        var doll = sim.Scenario.FindEntity("doll")!;
        bool met = false;
        sim.Sight.Changed += (w, seen) => met |= seen;
        sim.World.Entities.Moved += e =>
        {
            if (e != doll) return;
            Assert.True(met, "it moved before anybody had seen it");
            Tell("the doll has moved");
        };
        sim.Rooms.Exchanged += (_, v) =>
        {
            Assert.False(sim.Sight.SeesInto(house.Wren, sim.Rooms.BoxOf("corridor")) || sim.Sight.SeesInto(house.Osk, sim.Rooms.BoxOf("corridor")), "somebody saw it");
            Tell("the corridor is " + v);
        };
        sim.Forces.Happened += n => Tell($"{n.Kind} {n.Thing.Def.Name}");
        house.Nerves.Reacts += (who, r, begins) => Tell($"{who.Name} {r.Name}{(begins ? "" : " no more")}");
        int said = 0;
        bool dark = false, followed = false;
        while (sim.Scenario.Outcome == ScenarioOutcome.None && sim.Tick < Longest)
        {
            bot.Act(house);
            sim.Step();
            for (; said < house.Said.Count; said++) Tell(house.Said[said]);
            dark |= sim.World.Entities.All.Count(e => Scenario.HandleOf(e) == "corridor_lamp" && sim.LightPlays.ShareOf(e) == 0) == 3;
            bool inPassage = house.Ghost.Cell.Z < 7;
            if (sim.Rooms.Current("corridor") == "short") Assert.False(inPassage, "past the salt");
            followed |= inPassage;
            Assert.False(house.Ghost.Cell.X < 6, "out of what it is bound to");
        }
        Tell("end: " + sim.Scenario.Outcome);
        return new Evening(news, dark, followed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TenEveningsArePlayedThrough(bool turns)
    {
        var evenings = Enumerable.Range(1, 10).Select(seed => Play((ulong)seed, turns)).ToList();
        Assert.All(evenings, e =>
        {
            // In every one of them, and in this order.
            string[] order = ["the doll has moved", "The door!", "the corridor is long", "Was the door not over there?", "Thrown vase", "end: Won"];
            Assert.All(order, x => Assert.Contains(x, e.News));
            Assert.Equal(order, order.OrderBy(e.News.IndexOf));
            Assert.True(e.Dark, "the lamps never went out");
            Assert.Contains("osk shaken", e.News);
            Assert.DoesNotContain("wren panicked", e.News);
        });
        // What the ghost makes of it is different from evening to evening.
        Assert.Contains(evenings, e => e.GhostFollowed);
        Assert.Contains(evenings, e => e.News.Contains("Out! Out of here!"));
        Assert.True(evenings.Select(e => string.Join("\n", e.News)).Distinct().Count() > 1);
    }

    [Theory]
    [InlineData(23, false)]
    [InlineData(131, false)]
    [InlineData(47, true)]
    public void SavedAndLoadedOnTheWay_ItIsTheSameEvening(int every, bool turns)
    {
        var (whole, bot) = (new EveningHouse(turns: turns), new EveningBot());
        var (parts, other) = (new EveningHouse(turns: turns), new EveningBot());
        var said = new List<string>();
        while (whole.Sim.Scenario.Outcome == ScenarioOutcome.None && whole.Sim.Tick < Longest)
        {
            bot.Act(whole);
            whole.Sim.Step();
            other.Act(parts);
            parts.Sim.Step();
            if (whole.Sim.Tick % every != 0) continue;
            byte[] file = parts.Save();
            Assert.True(whole.Save().AsSpan().SequenceEqual(file), $"another evening after {whole.Sim.Tick} ticks");
            said.AddRange(parts.Said);
            (parts, other) = (EveningHouse.Load(file), other.Copy());
        }
        Assert.Equal(ScenarioOutcome.Won, parts.Sim.Scenario.Outcome);
        Assert.Equal(whole.Said, said.Concat(parts.Said));
        Assert.True(whole.Save().AsSpan().SequenceEqual(parts.Save()));
    }

    [Fact]
    public void ItsRulesAreWrittenAsTheyWereRead()
    {
        string json = new EveningHouse().Sim.Scenario.ToJson();
        Assert.Equal(json, new EveningHouse(rules: json).Sim.Scenario.ToJson());
    }
}
