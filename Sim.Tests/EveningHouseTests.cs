using Sim.Scenarios;
using Sim.Tests.Houses;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>A small haunted house written as an author would (Sim.Tests/Houses), and two visitors who walk through it.</summary>
public class EveningHouseTests(ITestOutputHelper output)
{
    private const int Longest = 60 * 120;

    [Fact]
    public void AnEveningIsPlayedThrough()
    {
        var house = new EveningHouse();
        var (sim, bot) = (house.Sim, new EveningBot());
        var news = new List<string>();
        void Tell(string what)
        {
            news.Add(what);
            output.WriteLine($"{sim.Tick / 60.0,6:0.0} s  {what,-32} fear {house.Nerves.FearOf(house.Wren) / 1000.0:0} and {house.Nerves.FearOf(house.Osk) / 1000.0:0}");
        }
        var doll = sim.Scenario.FindEntity("doll")!;
        var nearer = new List<Int3>();
        sim.World.Entities.Moved += e =>
        {
            if (e != doll) return;
            Assert.False(sim.Sight.AnyoneSees(Viewers.Tagged("visitors"), doll) && sim.Sight.Find("doll")!.Seen);
            nearer.Add(doll.Cell);
            Tell("the doll has moved");
        };
        sim.Rooms.Exchanged += (_, v) => Tell("the corridor is " + v);
        sim.Forces.Happened += n => Tell($"{n.Kind} {n.Thing.Def.Name}");
        house.Nerves.Reacts += (who, r, begins) => Tell($"{who.Name} {r.Name}{(begins ? "" : " no more")}");
        int said = 0;
        bool dark = false, ghostInPassage = false;
        while (sim.Scenario.Outcome == ScenarioOutcome.None && sim.Tick < Longest)
        {
            bot.Act(house);
            sim.Step();
            for (; said < house.Said.Count; said++) Tell(house.Said[said]);
            dark |= sim.World.Entities.All.Count(e => Scenario.HandleOf(e) == "corridor_lamp" && sim.LightPlays.ShareOf(e) == 0) == 3;
            bool inPassage = house.Ghost.Cell.Z < 7;
            if (sim.Rooms.Current("corridor") == "short") Assert.False(inPassage, "past the salt");
            ghostInPassage |= inPassage;
            Assert.False(house.Ghost.Cell.X < 6, "out of what it is bound to");
        }
        Tell("end: " + sim.Scenario.Outcome);
        Assert.Equal(ScenarioOutcome.Won, sim.Scenario.Outcome);
        Assert.True(dark, "the lamps never went out");
        Assert.True(ghostInPassage, "it stayed behind the salt, which is not in the doorway any more");
        Assert.True(nearer.Count >= 1 && nearer[0] == new Int3(9, 1, 2));
        string[] order = ["The door!", "the corridor is long", "Was the door not over there?", "Thrown vase", "osk panicked", "Out! Out of here!", "end: Won"];
        Assert.Equal(order, order.OrderBy(news.IndexOf));
        Assert.All(order, x => Assert.Contains(x, news));
        Assert.DoesNotContain("wren panicked", news);
    }

    [Theory]
    [InlineData(23)]
    [InlineData(131)]
    public void SavedAndLoadedOnTheWay_ItIsTheSameEvening(int every)
    {
        var (whole, bot) = (new EveningHouse(), new EveningBot());
        var (parts, other) = (new EveningHouse(), new EveningBot());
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
