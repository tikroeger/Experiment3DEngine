using NoticeToQuit;
using Sim.Scenarios;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>"Notice to Quit": the first night in Mrs Tonks's house, its rules one by one, and whole nights played by the bot.</summary>
public class HauntTests(ITestOutputHelper output)
{
    private void Tell(HauntGame game)
    {
        string At() => $"{game.Story.Clock.TimeText} {game.Seconds,4:0}s fear {string.Join("/", game.Visitors.Select(v => $"{game.Fear(v):0}"))}";
        game.Said += (who, text) => output.WriteLine($"{At()}  {who?.Name ?? "-"}: {text}");
        game.PaperFound += name => output.WriteLine($"{At()}  [{name}]");
        game.LookAt += e => output.WriteLine($"{At()}  look at {HauntGame.Label(e)}");
        game.Story.EventRaised += e =>
        {
            if (e.Kind is ScenarioEventKind.Objective or ScenarioEventKind.Room or ScenarioEventKind.Outcome) output.WriteLine($"{At()}  {e.Kind} {e.Name} {e.Text}");
        };
    }

    private static void Play(HauntGame game, HauntBot bot, int maxSeconds = 960)
    {
        for (long i = 0; i < maxSeconds * 60 * 12 && !game.Over && game.Seconds < maxSeconds; i++)
        {
            bot.Act(game);
            game.Step();
        }
    }

    [Fact]
    public void EveryRoomHasItsName()
    {
        var game = new HauntGame();
        Assert.Equal(("hall", "kitchen", "study", "back passage", ""), (game.RoomAt(new(13, 1, 6)), game.RoomAt(new(8, 1, 6)), game.RoomAt(new(22, 1, 13)), game.RoomAt(new(18, 1, 10)), game.RoomAt(new(13, 1, 1))));
    }

    [Fact]
    public void ItIsSaidWhySomebodyIsAfraidAndWhatHelps()
    {
        var game = new HauntGame();
        var (nell, tobit, imre) = (game.Visitors[0], game.Visitors[1], game.Visitors[2]);
        Assert.Equal(("in company", false), game.Mood(imre));
        foreach (var lamp in game.World.Entities.All.Where(e => e.Def.Name == "lamp").ToArray()) lamp.Set(StateKeys.On, false);
        game.Sim.Teleport(imre, new(22, 1, 14)); // the study, with nothing in the hand
        game.Step();
        Assert.Equal(("in the dark, alone", true), game.Mood(imre));
        double before = game.Fear(imre);
        for (int i = 0; i < 120; i++) game.Step();
        Assert.True(game.Fear(imre) > before);
        game.Sim.Teleport(imre, new(24, 1, 7));
        game.Step();
        Assert.Equal(("by the fire", false), game.Mood(imre));
    }

    [Fact]
    public void TheGardenIsNotHisRoom()
    {
        var game = new HauntGame();
        var imre = game.Visitors[2];
        game.Sim.Teleport(imre, new(15, 1, 13)); // where his room would be, if it were there
        for (int i = 0; i < 30; i++) game.Step();
        Assert.Equal("", game.RoomAt(imre.Cell));
        Assert.NotEqual(ObjectiveState.Active, game.Story.Objectives["settle"].State);
    }

    [Fact]
    public void WhoeverIsTheLastWithTheirNerveSaysSo()
    {
        var game = new HauntGame();
        var said = new List<(string? Who, string Text)>();
        game.Said += (who, text) => said.Add((who?.Name, text));
        game.Nerves.Frighten(game.Visitors[0], 95_000);
        for (int i = 0; i < 12; i++) game.Step();
        Assert.DoesNotContain(said, s => s.Text.StartsWith("Two of us"));
        game.Nerves.Frighten(game.Visitors[1], 95_000);
        for (int i = 0; i < 12; i++) game.Step();
        Assert.Single(said, s => s.Text.StartsWith("Two of us") && s.Who == game.Visitors[2].Name);
    }

    [Fact]
    public void WhatTheHouseDoesIsNoticedOnce()
    {
        var game = new HauntGame();
        Tell(game);
        var said = new List<string>();
        game.Said += (_, text) => said.Add(text);
        Play(game, new HauntBot(), 45); // he is there, and the book is read
        // They walk about, all together, and see what has become of the house in the meantime.
        Int3[] ways = [new(8, 1, 5), new(23, 1, 7), new(15, 1, 10), new(23, 1, 13), new(20, 1, 6), new(12, 1, 7)];
        for (int i = 0; i < 40 && !game.Over; i++)
        {
            foreach (var (who, n) in game.Visitors.Select((v, n) => (v, n)).ToArray())
                if (!game.IsPanicked(who)) game.Sim.OrderMove(who, ways[i % ways.Length] + new Int3(0, 0, n == 1 ? 1 : 0));
            for (int t = 0; t < 600 && !game.Over; t++) game.Step();
        }
        foreach (string words in new[] { "Did one of you move that chair?", "Two chairs side by side", "There goes the lamp" })
            Assert.Single(said, s => s.Contains(words));
        Assert.Contains(said, s => s.Contains("flame", StringComparison.Ordinal));
    }

    [Fact]
    public void WithHisNameAndHisKeyOnlyTheWayToHisDoorIsLit()
    {
        var game = new HauntGame();
        Tell(game);
        var bot = new HauntBot();
        var said = new List<string>();
        game.Said += (_, text) => said.Add(text);
        while (!game.Story.State.Flag("expected") && game.Seconds < 900)
        {
            bot.Act(game);
            game.Step();
        }
        foreach (var who in game.Visitors) game.Sim.OrderMove(who, new(22 + who.Id % 3, 1, 7));
        for (int i = 0; i < 420; i++) game.Step();
        Assert.All(game.World.Entities.All.Where(e => e.Def.Name == "lamp" && e.Placement == EntityPlacement.Face && e.Get("name").AsText != "lodger_lamp").ToArray(),
            lamp => Assert.Equal(lamp.Get("name").AsText == "passage_lamp", lamp.IsOn));
        Assert.Single(said, s => s.Contains("we are expected"));
        Assert.True(game.Find(HauntDefs.Hearth) is { } fire && (fire.Get(StateKeys.On).Kind == EntityValueKind.None || fire.IsOn));
    }

    [Fact]
    public void TheNightCanBePlayedTurnByTurn_AndSavedInTheMiddle()
    {
        var game = new HauntGame();
        Tell(game);
        game.Sim.EnterTurnMode();
        var bot = new HauntBot();
        for (int i = 0; i < 300_000 && !game.Over; i++)
        {
            bot.Act(game);
            game.Step();
            if (i % 2500 != 0) continue;
            using var save = new MemoryStream();
            game.Save(save);
            save.Position = 0;
            game.Load(save);
        }
        output.WriteLine($"{game.Ending} after {game.Seconds:0} s");
        Assert.Equal("settled", game.Ending);
    }

    [Theory, InlineData(3), InlineData(4), InlineData(5)]
    public void TheBotEndsTheTenancy(int seed)
    {
        var game = new HauntGame(new HauntOptions { Seed = (ulong)seed });
        Tell(game);
        Play(game, new HauntBot());
        output.WriteLine($"{game.Ending} after {game.Seconds:0} s; {string.Join(", ", game.Visitors.Select(v => v.Cell))}, he {game.Lodger?.Cell}");
        Assert.Equal("settled", game.Ending);
    }
}
