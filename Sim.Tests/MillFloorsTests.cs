using System.Reflection;
using Steam;

namespace Sim.Tests;

/// <summary>What one hears of the mill of level 2: looms for each floor that runs, and one snap when threads break.</summary>
public class MillFloorsTests
{
    private sealed class Players : ISoundPlayers
    {
        public readonly Dictionary<int, (string Sound, float Gain, float Rate)> Loops = new();
        public readonly List<string> Beats = new();
        public void StartLoop(int player, SoundDef sound, SoundBus bus, float gain, float pan, float rate) => Loops[player] = (sound.Name, gain, rate);
        public void ChangeLoop(int player, float gain, float pan, float rate) => Loops[player] = (Loops[player].Sound, gain, rate);
        public void StopLoop(int player) => Loops.Remove(player);
        public void PlayBeat(int player, SoundDef sound, int take, SoundBus bus, float gain, float pan, float rate) => Beats.Add(sound.Name);
        public void StopBeats() { }
    }

    private static string File(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!;
        return new StreamReader(stream).ReadToEnd();
    }

    private static readonly SoundBank Bank = SoundBank.Read(File("bank.json"), File("voices.json"));

    /// <summary>A game and what is heard of its customers.</summary>
    private sealed class Heard
    {
        public readonly Players Out = new();
        public readonly SoundHall Hall;
        private readonly SteamGame _game;
        private readonly MillFloors _floors;

        public Heard(SteamGame game)
        {
            (_game, Hall) = (game, new SoundHall(Out) { Ear = new((9.5f, 11.5f, 1), (1, 0), 16, 26) });
            _floors = new MillFloors(game, (voice, source, at) => Hall.Add(Bank.Voices[voice], source, at));
            Listen(1);
        }

        /// <summary>Time goes by for the ear alone.</summary>
        public void Listen(double seconds)
        {
            for (int i = 0; i < seconds * 60; i++) Frame();
        }

        /// <summary>One step of the game and one frame.</summary>
        public void Step(SteamBot? bot = null)
        {
            bot?.Act(_game);
            _game.Step();
            Frame();
        }

        private void Frame()
        {
            bool still = _game.Phase != SteamPhase.Day;
            Hall.Paused = still;
            _floors.Step(still ? 0 : 1 / 60.0);
            Hall.Step(1 / 60.0);
        }

        public List<(string Sound, float Gain, float Rate)> Looms => Out.Loops.Values.Where(l => l.Sound == "looms").ToList();
    }

    [Fact]
    public void ANeighbourWithoutThreadsHasNoLooms() => Assert.Empty(new Heard(new SteamGame()).Hall.Machines);

    [Fact]
    public void EveryFloorThatRunsIsHeardAndThreadsThatBreakSnapOnceForAll()
    {
        var game = new SteamGame("steam-mill");
        var bot = new SteamBot(new("mill", ["spinning", "weaving", "finishing"], ["boiler", "engine_mid"])); // the old works alone cannot hold three floors
        var heard = new Heard(game);
        Assert.Empty(heard.Looms);
        while (!(game.Day >= 2 && game.Customers.Count(c => c.Spins) >= 3 && game.Clock.TimeOfDay > 10 * 3600) && game.Day < 8) heard.Step(bot);
        heard.Listen(3);
        int running = game.Customers.Count(c => c.Spins && c.Open);
        Assert.True(running >= 3);
        Assert.Equal(running, heard.Looms.Count);
        Assert.Equal(running, heard.Looms.Select(l => l.Rate).Distinct().Count());

        // A floor that is cut off runs down, and nothing breaks there.
        heard.Out.Beats.Clear();
        game.CutOff(game.Customer("spinning"), true);
        heard.Listen(0.5);
        Assert.Equal(running, heard.Looms.Count);
        heard.Listen(3);
        Assert.Equal(running - 1, heard.Looms.Count);
        Assert.Equal("looms_stop", Assert.Single(heard.Out.Beats));

        // Whoever listens from now on hears no news in it; when it is let on again it gets going, once.
        var later = new Heard(game);
        later.Listen(1);
        heard.Out.Beats.Clear();
        game.CutOff(game.Customer("spinning"), false);
        for (int i = 0; i < 60 * 60 && !game.Customer("spinning").Spins; i++) heard.Step();
        heard.Listen(1);
        Assert.Equal("looms_start", Assert.Single(heard.Out.Beats));
        Assert.Empty(later.Out.Beats);
        game.CutOff(game.Customer("spinning"), true);
        heard.Listen(3);

        // The shaft sags: the others break at once, and one hears it once.
        int before = game.Customers.Sum(c => c.Broken);
        heard.Out.Beats.Clear();
        for (int i = 0; i < 60 * 60 && game.Customers.Any(c => c.Spins); i++)
        {
            game.Sim.Machines.Of(game.Find("main")!)!.Node!.Opening = 0;
            heard.Step();
        }
        Assert.Equal(before + running - 1, game.Customers.Sum(c => c.Broken));
        Assert.Equal("thread_snap", Assert.Single(heard.Out.Beats, b => b != "looms_stop"));
        var warnings = new List<Warning>();
        heard.Hall.Warnings(warnings);
        Assert.Equal(MillFloors.Snapped, Assert.Single(warnings).Condition);
        heard.Listen(3);
        heard.Hall.Warnings(warnings);
        Assert.Empty(warnings);
        Assert.Empty(heard.Looms);

        // What a save says is no news, and neither is a new morning, when the count begins again.
        var again = new Heard(game);
        again.Listen(2);
        for (int day = game.Day; game.Day == day && game.Phase != SteamPhase.Lost;)
        {
            game.Sim.Machines.Of(game.Find("main")!)!.Node!.Opening = 0;
            if (game.Phase == SteamPhase.Night) game.NextMorning();
            again.Step();
        }
        again.Listen(1);
        Assert.Equal(0, game.Customers.Sum(c => c.Broken));
        Assert.Empty(again.Out.Beats);
    }

    /// <summary>All four floors together stay under every fault that has been there for a while, and a single one under every machine that is well.</summary>
    [Fact]
    public void TheLoomsCoverNothing()
    {
        var looms = Bank.Voices[MillFloors.Looms].Layers.Single(l => l.Sound.Name == "looms");
        Assert.False(looms.Warns);
        float four = looms.Loud + 6;
        foreach (string condition in Bank.Conditions.Keys)
        {
            float loudest = Bank.Voices.Values.SelectMany(v => v.Layers.Select(l => (v, l))).Where(x => x.l.Level.Any(r => x.v.Values[r.Value] == condition))
                .Max(x => x.l.Loud + x.l.Level.Single(r => x.v.Values[r.Value] == condition).Curve.Of(450));
            Assert.True(loudest >= four + 5, $"{condition}: {loudest} dB, the looms {four}");
        }
        foreach (string voice in new[] { "steam_pump", "steam_engine", "great_engine", "dynamo", "belt" })
            Assert.True(Bank.Voices[voice].Layers.Where(l => !l.Warns).Max(l => l.Loud) >= looms.Loud + 3, voice);
    }
}
