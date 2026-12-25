using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sim;
using Steam;
using Xunit;

namespace Sim.Tests;

/// <summary>A boiler that is fired dry, with one more on another floor: what is said, what the blast tears, and that the works live on.</summary>
public class SteamBurstTests
{
    private static readonly Dictionary<string, byte[]> Kept = [];

    /// <summary>The mill on day 4 with a boiler in the cellar and one on the engine floor, right after one of them has burst.</summary>
    private static SteamGame Burst(string pump, List<string>? news = null)
    {
        var game = new SteamGame("steam-mill");
        lock (Kept)
        {
            if (!Kept.TryGetValue("ready", out var ready))
            {
                var bot = new SteamBot(new("mill", ["spinning", "weaving", "finishing"], ["boiler_mid", "engine_mid"]));
                while (game.Day < 4 || game.Clock.TimeOfDay < 10 * 3600)
                {
                    if (game.CanHireAnother) game.Hire();
                    bot.Act(game);
                    game.Step();
                }
                using var file = new MemoryStream();
                game.Save(file);
                Kept["ready"] = ready = file.ToArray();
            }
            game = new SteamGame("steam-mill");
            game.Load(new MemoryStream(ready));
        }
        Assert.Equal(2, game.Of("boiler").Count());
        if (news != null) game.News += n => news.Add(n.Text);
        for (int i = 0; i < 60 * 200 && !game.Of("boiler").Any(b => b.Broken); i++)
        {
            game.Sim.Machines.Of(game.Find(pump)!)!.Node!.Opening = 0;
            foreach (var fire in game.Of("firebox")) fire.Node!.Opening = 1000;
            game.Step();
        }
        Assert.Contains(game.Of("boiler"), b => b.Broken);
        for (int i = 0; i < 60; i++) game.Step(); // what the blast does to the pipes comes a moment later
        return game;
    }

    private static int Pipes(SteamGame game) => game.Sim.Networks.Segments.Count(s => game.Sim.Networks.Catalog.Kinds[s.Kind].Name.EndsWith("_pipe"));

    [Theory]
    [InlineData("pump", "boiler in the cellar")]
    [InlineData("pump_2", "boiler upstairs")]
    public void TheWorksComeBackForWhoeverDoesWhatTheCardSays(string pump, string name)
    {
        var news = new List<string>();
        var game = Burst(pump, news);
        Assert.Contains(news, n => n.Contains($"The {name} has burst! It was fired without water."));
        Assert.DoesNotContain(news, n => n.Contains("pipe has burst")); // one mishap, told once
        var broken = game.Of("boiler").Single(b => b.Broken).Entity!;
        int torn = SteamGame.TornPipes(broken), pipes = Pipes(game);
        Assert.True(torn > 0);
        var says = game.Advise();
        Assert.Equal($"Mend the {name}", says.Title);
        Assert.Contains("blast tore", says.How);

        // Also from a save made before the fitter came.
        using var file = new MemoryStream();
        game.Save(file);
        var again = new SteamGame("steam-mill");
        again.Load(new MemoryStream(file.ToArray()));
        foreach (var works in new[] { game, again })
        {
            Assert.True(works.Mend(works.Of("boiler").Single(b => b.Broken).Entity!).IsNone);
            Assert.Equal(pipes + torn, Pipes(works));
            Assert.All(works.Of("boiler"), b => Assert.Equal(0, SteamGame.TornPipes(b.Entity!)));
            var card = new AdviceBot();
            var after = new List<string>();
            works.News += n => after.Add(n.Text);
            for (int i = 0; i < 60 * 60 * 2 && works.Phase == SteamPhase.Day; i++)
            {
                card.Act(works);
                works.Step();
            }
            Assert.DoesNotContain(after, n => n.Contains("has burst"));
            Assert.True(works.Pressure >= 150 && works.UpperPressure >= 100, $"{works.Clock.TimeText}: {works.Pressure} below, {works.UpperPressure} upstairs");
        }
        Assert.Equal((game.Purse.Cents, game.Pressure), (again.Purse.Cents, again.Pressure));
    }

    [Fact]
    public void TheCardSaysWhichBoilerRunsDry()
    {
        var game = Burst("pump_2");
        game.Mend(game.Of("boiler").Single(b => b.Broken).Entity!);
        var told = new List<string>();
        for (int i = 0; i < 60 * 150 && !game.Of("boiler").Any(b => b.Broken) && game.Phase == SteamPhase.Day; i++)
        {
            game.Sim.Machines.Of(game.Find("pump_2")!)!.Node!.Opening = 0;
            game.Sim.Machines.Of(game.Find("fire_2")!)!.Node!.Opening = 1000;
            game.Step();
            if (i % 60 == 0) told.Add(game.Advise().Title);
        }
        Assert.True(told.Contains("The boiler upstairs runs dry!"), $"{game.Clock.TimeText}: {string.Join(", ", told.Distinct())}; {game.Sim.Networks.FindGauge("glass_2")?.Value} at {game.UpperPressure}, {game.Pressure}");
    }
}
