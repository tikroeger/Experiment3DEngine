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
