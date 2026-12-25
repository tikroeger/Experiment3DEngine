using System.Reflection;

namespace Sim.Tests;

/// <summary>The sound kit without a loudspeaker: which beats fall when, how loud each layer is, and who gets a player when there are too few.</summary>
public class SoundKitTests
{
    private static string File(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!;
        return new StreamReader(stream).ReadToEnd();
    }

    private static SoundBank Shipped() => SoundBank.Read(File("bank.json"), File("voices.json"));

    private const string Bank = """
        { "sounds": {
            "puff": { "takes": ["a", "b", "c"], "reach": 40, "seconds": 0.4 },
            "clack": { "takes": ["a"], "reach": 40, "seconds": 0.2 },
            "hum": { "takes": ["a"], "loop": true, "reach": 40 },
            "squeal": { "takes": ["a"], "loop": true, "reach": 40 },
            "roll": { "takes": ["a"], "loop": true, "rate": 8, "reach": 40 } } }
        """;

    private static SoundBank With(string layers) => SoundBank.Read(Bank, $$"""{ "voices": { "it": { "layers": [ {{layers}} ] } } }""");

    /// <summary>Writes down what is played, and when.</summary>
    private sealed class Players : ISoundPlayers
    {
        public double Now;
        public readonly List<(double At, string Sound, int Take, float Gain, float Rate)> Beats = new();
        public readonly Dictionary<int, (string Sound, float Gain, float Pan, float Rate)> Loops = new();
        public int Stopped, Started;
        public void StartLoop(int player, SoundDef sound, SoundBus bus, float gain, float pan, float rate) { Assert.False(Loops.ContainsKey(player)); Started++; Loops[player] = (sound.Name, gain, pan, rate); }
        public void ChangeLoop(int player, float gain, float pan, float rate) => Loops[player] = (Loops[player].Sound, gain, pan, rate);
        public void StopLoop(int player) => Assert.True(Loops.Remove(player));
        public void PlayBeat(int player, SoundDef sound, int take, SoundBus bus, float gain, float pan, float rate) => Beats.Add((Now, sound.Name, take, gain, rate));
        public void StopBeats() => Stopped++;
        public float GainOf(string sound) => Loops.Values.Where(l => l.Sound == sound).Select(l => l.Gain).DefaultIfEmpty(0).Max();
    }

    private sealed class Room
    {
        public readonly Players Out = new();
        public readonly SoundHall Hall;
        public Room(int loops = 20, int beats = 20) => Hall = new SoundHall(Out, loops, beats);
        public void Run(double seconds, params MachineValues[] machines)
        {
            const double Frame = 1 / 60.0;
            for (int i = 0; i < Math.Round(seconds / Frame); i++)
            {
                foreach (var m in machines) m.Run(Frame * Hall.Fast);
                Out.Now += Frame;
                Hall.Step(Frame);
            }
        }
    }

    [Fact]
    public void BeatsFallAtTheirPlacesInTheTurnAndAsFastAsTheMachineTurns()
    {
        var bank = With("""{ "sound": "puff", "at": [0.1, 0.6] }""");
        var room = new Room();
        var engine = new MachineValues { Speed = 1.5f };
        room.Hall.Add(bank.Voices["it"], engine);
        room.Run(10, engine);
        Assert.Equal(30, room.Out.Beats.Count);
        for (int i = 0; i < 30; i++) Assert.InRange(room.Out.Beats[i].At - (0.1 + 0.5 * i) / 1.5, -0.001, 0.035);
        engine.Speed = 0;
        room.Run(5, engine);
        Assert.Equal(30, room.Out.Beats.Count);
    }

    [Fact]
    public void TakesGoByTurnsAndNoTwoBeatsInARowAreTheSame()
    {
        var bank = With("""{ "sound": "puff", "at": [0] }""");
        var (a, b) = (new Room(), new Room());
        foreach (var room in new[] { a, b })
        {
            var engine = new MachineValues { Speed = 2 };
            room.Hall.Add(bank.Voices["it"], engine);
            room.Run(8, engine);
        }
        Assert.Equal(a.Out.Beats, b.Out.Beats);
        for (int i = 1; i < a.Out.Beats.Count; i++) Assert.NotEqual(a.Out.Beats[i - 1].Take, a.Out.Beats[i].Take);
    }

    [Fact]
    public void ARhythmMayBeLongerThanATurn()
    {
        var bank = With("""{ "sound": "clack", "at": [0.25, 1, 1.5], "every": 3 }""");
        var room = new Room();
        var engine = new MachineValues { Speed = 1 };
        room.Hall.Add(bank.Voices["it"], engine);
        room.Run(6.1, engine);
        Assert.Equal(new[] { 0.25, 1, 1.5, 3.25, 4, 4.5 }, room.Out.Beats.Select(b => Math.Round(b.At * 4 - 0.02) / 4));
    }

    [Fact]
    public void BeatsTooFastToTellApartBecomeALoopThatFollowsTheSpeed()
    {
        var bank = With("""{ "sound": "puff", "at": [0, 0.5], "roll": "roll" }""");
        var room = new Room();
        var engine = new MachineValues { Speed = 3 };
        room.Hall.Add(bank.Voices["it"], engine);
        room.Run(2, engine);
        Assert.Equal(0, room.Out.GainOf("roll"));
        int slow = room.Out.Beats.Count;
        Assert.InRange(slow, 11, 13);
        engine.Speed = 6;
        room.Run(2, engine);
        Assert.Equal(slow, room.Out.Beats.Count);
        Assert.InRange(room.Out.GainOf("roll"), 0.95f, 1);
        Assert.Equal(1.5f, room.Out.Loops.Values.Single().Rate, 2);
        engine.Speed = 0;
        room.Run(2, engine);
        Assert.Empty(room.Out.Loops);
    }

    [Fact]
    public void InFastTimeAMachineIsHeardInItsOwnTime()
    {
        var bank = With("""{ "sound": "puff", "at": [0, 0.5] }""");
        foreach (float fast in new[] { 2f, 4f, 8f })
        {
            var room = new Room();
            room.Hall.Fast = fast;
            var engine = new MachineValues { Speed = 1.5f };
            room.Hall.Add(bank.Voices["it"], engine);
            room.Run(10, engine);
            Assert.InRange(room.Out.Beats.Count, 29, 31);
            Assert.True(room.Out.Beats.Average(b => b.Gain) < 0.8f);
            // And back again, without a burst of what was left out.
            room.Hall.Fast = 1;
            int before = room.Out.Beats.Count;
            room.Run(2, engine);
            Assert.InRange(room.Out.Beats.Count - before, 5, 7);
        }
    }

    [Fact]
    public void ALoadedGameOrALongFrameMakesNoBurstOfBeats()
    {
        var bank = With("""{ "sound": "puff", "at": [0, 0.5] }""");
        var room = new Room();
        var engine = new MachineValues { Speed = 1, Phase = 1000.2 };
        room.Hall.Add(bank.Voices["it"], engine);
        room.Run(0.1, engine);
        Assert.Empty(room.Out.Beats);
        engine.Phase = 3.1;
        room.Run(0.1, engine);
        engine.Phase = 90000.1;
        room.Run(0.1, engine);
        Assert.Empty(room.Out.Beats);
        engine.Phase += 2.5;
        room.Run(0.05, engine);
        Assert.Single(room.Out.Beats);
    }

    [Fact]
    public void ACurveIsSilentBelowItsFirstPointAndStraightBetween()
    {
        var curve = new SoundCurve((100, -20), (300, -10), (500, 0));
        Assert.Equal(100, curve.Begins);
        Assert.Equal(-15, curve.Of(200));
        Assert.Equal(-5, curve.Of(400));
        Assert.Equal(0, curve.Of(1000));
        Assert.Throws<FormatException>(() => new SoundCurve((100, 0), (100, 1)));

        var bank = With("""{ "sound": "squeal", "loud": -6, "level": { "dry": [[100, -20], [500, 0]], "speed": [[50, 0]] } }""");
        var engine = new MachineValues { Speed = 1 };
        var voice = new MachineVoice(bank.Voices["it"], engine);
        float At(int dry)
        {
            engine.Set("dry", dry);
            voice.Step(0.1, 1, new SoundHall(new Players()));
            return voice.LoopGain[0];
        }
        Assert.Equal(0, At(99));
        Assert.Equal(MachineVoice.Gain(-26), At(100), 4);
        Assert.Equal(MachineVoice.Gain(-6), At(900), 4);
        engine.Speed = 0;
        Assert.Equal(0, At(900));
        engine.Set("something nobody listens for", 1000);
    }

    [Fact]
    public void LoopsGlideAndNeverJump()
    {
        var bank = With("""{ "sound": "hum", "level": { "on": [[1, 0]] } }""");
        var room = new Room();
        var it = new MachineValues();
        room.Hall.Add(bank.Voices["it"], it);
        float last = 0, step = 0;
        for (int i = 0; i < 120; i++)
        {
            it.Set("on", i is > 10 and < 60 ? 1000 : 0);
            room.Run(1 / 60.0);
            float now = room.Out.GainOf("hum");
            step = Math.Max(step, Math.Abs(now - last));
            last = now;
        }
        Assert.InRange(step, 0.05f, 0.3f);
        room.Run(1);
        Assert.Empty(room.Out.Loops);
    }

    [Fact]
    public void AValueThatRisesOrFallsPlaysOnce()
    {
        var bank = With("""{ "sound": "puff", "rises": { "blowing": 100 } }, { "sound": "clack", "falls": { "blowing": 60 } }""");
        var room = new Room();
        var valve = new MachineValues();
        valve.Set("blowing", 500);
        room.Hall.Add(bank.Voices["it"], valve);
        // It blew already when one came: no bang.
        room.Run(0.5);
        Assert.Empty(room.Out.Beats);
        foreach (int v in new[] { 80, 90, 80, 0, 40, 90, 200, 300, 200 })
        {
            valve.Set("blowing", v);
            room.Run(0.2);
        }
        Assert.Equal(new[] { "clack", "puff" }, room.Out.Beats.Select(b => b.Sound));
    }

    [Fact]
    public void WhatWarnsKeepsItsPlayerWhenThereAreTooFew()
    {
        var bank = SoundBank.Read(Bank, """
            { "voices": {
                "well": { "layers": [ { "sound": "hum" } ] },
                "ill": { "layers": [ { "sound": "squeal", "loud": -30, "warns": true } ] } } }
            """);
        var room = new Room(loops: 3);
        for (int i = 0; i < 10; i++) room.Hall.Add(bank.Voices["well"], new MachineValues(), (i * 3, 0, 0));
        room.Run(1);
        Assert.Equal(3, room.Out.Loops.Count);
        var ill = room.Hall.Add(bank.Voices["ill"], new MachineValues(), (12, 0, 0));
        room.Run(3);
        Assert.Contains(room.Out.Loops.Values, l => l.Sound == "squeal" && l.Gain > 0.005f);
        Assert.Equal(3, room.Out.Loops.Count);
        // Nobody takes turns for a player while nothing changes.
        int started = room.Out.Started;
        room.Run(5);
        Assert.Equal(started, room.Out.Started);
        room.Hall.Remove(ill);
        room.Run(3);
        Assert.DoesNotContain(room.Out.Loops.Values, l => l.Sound == "squeal");
    }

    [Fact]
    public void ABeatThatWarnsTakesThePlayerOfOneThatDoesNot()
    {
        var bank = SoundBank.Read(Bank, """
            { "voices": {
                "well": { "layers": [ { "sound": "puff", "at": [0] } ] },
                "ill": { "layers": [ { "sound": "clack", "at": [0.1], "loud": -30, "warns": true } ] } } }
            """);
        var room = new Room(beats: 2);
        var m = new MachineValues { Speed = 1 };
        for (int i = 0; i < 5; i++) room.Hall.Add(bank.Voices["well"], m);
        room.Hall.Add(bank.Voices["ill"], m);
        room.Run(5.5, m);
        Assert.Equal(6, room.Out.Beats.Count(b => b.Sound == "clack"));
    }

    [Fact]
    public void TheEarIsWhereTheCameraLooks()
    {
        var ear = new Ear((10, 0, 10), (1, 0), 16, 26);
        Assert.Equal((1f, 0f), ear.Of((10, 0, 10), 40));
        var right = ear.Of((22, 0, 10), 40);
        var left = ear.Of((-2, 0, 10), 40);
        Assert.InRange(right.Pan, 0.5f, 0.8f);
        Assert.Equal(-right.Pan, left.Pan, 3);
        Assert.InRange(right.Gain, 0.3f, 0.9f);
        Assert.Equal(0, ear.Of((60, 0, 10), 40).Gain);
        // Further away with the camera: softer. Turned round: the other side.
        Assert.True((ear with { Tall = 60, Wide = 96 }).Of((10, 0, 10), 40).Gain < 0.5f);
        Assert.Equal(-right.Pan, (ear with { Right = (-1, 0) }).Of((22, 0, 10), 40).Pan, 3);
        Assert.Equal((1f, 0f), ear.Of((500, 0, 0), 0));
    }

    [Fact]
    public void AnEarToOneMachineBringsItForwardAndTurnsTheOthersDown()
    {
        var bank = With("""{ "sound": "hum", "loud": -6 }""");
        var room = new Room();
        var (near, far) = (room.Hall.Add(bank.Voices["it"], new MachineValues()), room.Hall.Add(bank.Voices["it"], new MachineValues(), (15, 0, 0)));
        float[] Gains() => room.Out.Loops.OrderBy(l => l.Key).Select(l => l.Value.Gain).ToArray();
        room.Run(2);
        var usual = Gains();
        room.Hall.Focus(far);
        room.Run(2);
        var focused = Gains();
        Assert.Equal(usual[0] * SoundHall.Aside, focused[0], 2);
        Assert.True(focused[1] > usual[0]);
        room.Hall.Focus(null);
        room.Run(2);
        Assert.Equal(usual[0], Gains()[0], 2);
        Assert.NotSame(near, far);

        // By itself the ear comes back after a while, also if a scene goes on asking for it.
        for (int i = 0; i < (int)SoundHall.Listens + 2; i++)
        {
            room.Hall.Focus(far);
            room.Run(1);
        }
        Assert.Null(room.Hall.Focused);
        Assert.Equal(usual[0], Gains()[0], 2);
    }

    [Fact]
    public void WhatWarnsIsNeverTurnedDownAndCanMakeTheOthersStepBack()
    {
        var bank = SoundBank.Read(Bank, """
            { "voices": { "it": { "hushes": { "danger": [[100, -6], [1000, -12]] }, "layers": [
              { "sound": "hum", "level": { "well": [[1, 0]] } }, { "sound": "hum", "level": { "danger": [[100, 0]] }, "warns": true } ] } } }
            """);
        var room = new Room();
        var (well, ill) = (new MachineValues(), new MachineValues());
        well.Set("well", 1000);
        var good = room.Hall.Add(bank.Voices["it"], well);
        var bad = room.Hall.Add(bank.Voices["it"], ill, (3, 0, 0));
        room.Run(2);
        float usual = room.Out.Loops.Values.Single().Gain;
        var warnings = new List<Warning>();
        room.Hall.Warnings(warnings);
        Assert.Empty(warnings);
        ill.Set("danger", 1000);
        room.Run(3);
        var gains = room.Out.Loops.Values.Select(l => l.Gain).OrderBy(g => g).ToArray();
        Assert.Equal(usual * MachineVoice.Gain(-12), gains[0], 2);
        Assert.Equal(usual, gains[1], 2);
        room.Hall.Warnings(warnings);
        var warning = Assert.Single(warnings);
        Assert.Equal((bad, "danger", 1000), (warning.Machine, warning.Condition, warning.Strength));
        Assert.True(warning.Pan > 0 && warning.Gain > 0.5f);
        room.Hall.Focus(good);
        room.Run(2);
        Assert.Equal(usual, room.Out.Loops.Values.Max(l => l.Gain), 2);
    }

    [Fact]
    public void WhileTheGameWaitsTheMachinesAreSilentAndThenGoOn()
    {
        var bank = With("""{ "sound": "hum" }, { "sound": "puff", "at": [0] }""");
        var room = new Room();
        var m = new MachineValues { Speed = 2 };
        room.Hall.Add(bank.Voices["it"], m);
        room.Run(2, m);
        room.Hall.Paused = true;
        int beats = room.Out.Beats.Count;
        room.Run(2);
        Assert.Empty(room.Out.Loops);
        Assert.Equal(beats, room.Out.Beats.Count);
        Assert.True(room.Out.Stopped > 0);
        room.Hall.Paused = false;
        room.Run(1, m);
        Assert.Single(room.Out.Loops);
        Assert.InRange(room.Out.Beats.Count - beats, 1, 3);
        room.Hall.Clear();
        Assert.Empty(room.Out.Loops);
    }

    [Fact]
    public void ACountInStepsBecomesAnEvenPhase()
    {
        // As a pump counts: whole cycles, ten to a stroke, looked at sixty times a second while the simulation takes twenty steps.
        var steady = new SteadyPhase();
        double counted = 0, last = 0, least = 9, most = 0;
        for (int i = 0; i < 1200; i++)
        {
            if (i % 3 == 0) counted += 1.3 / 20;
            steady.Follow(Math.Floor(counted * 10) / 10, 1 / 60.0);
            if (i > 600) (least, most) = (Math.Min(least, steady.Phase - last), Math.Max(most, steady.Phase - last));
            last = steady.Phase;
        }
        Assert.InRange(steady.Speed, 1.0f, 1.6f);
        Assert.InRange(least * 60, 0.7, 1.3);
        Assert.InRange(most * 60, 1.3, 1.9);
        Assert.InRange(counted - steady.Phase, -0.3, 0.3);
        steady.Follow(2, 1 / 60.0);
        Assert.Equal(2, steady.Phase);
    }

    [Fact]
    public void AMistakeInTheFilesIsNamed()
    {
        string Wrong(string layers) => Assert.Throws<InvalidDataException>(() => With(layers)).Message;
        Assert.Contains("it, layer 2", Wrong("""{ "sound": "hum" }, { "sound": "nothing" }"""));
        Assert.Contains("'loudness'", Wrong("""{ "sound": "hum", "loudness": 3 }"""));
        Assert.Contains("is no loop", Wrong("""{ "sound": "puff" }"""));
        Assert.Contains("is a loop", Wrong("""{ "sound": "hum", "at": [0] }"""));
        Assert.Contains("0 to 1", Wrong("""{ "sound": "puff", "at": [1.2] }"""));
        Assert.Contains("rate", Wrong("""{ "sound": "puff", "at": [0], "roll": "hum" }"""));
    }

    [Fact]
    public void TheShippedFilesAreWholeAndEveryConditionIsHeard()
    {
        var bank = Shipped();
        Assert.True(bank.Voices.Count >= 9);
        foreach (var condition in bank.Conditions.Keys)
        {
            var layers = bank.Voices.Values.SelectMany(v => v.Layers.Where(l => l.Warns || l.Sound.Name == "fire_lazy").Select(l => (v, l)))
                .Where(x => x.l.Level.Any(r => x.v.Values[r.Value] == condition)).ToList();
            Assert.True(layers.Count > 0, $"nothing is heard of {condition}");
            // Faint at 150, and clearly more at 450 and again at 800.
            float At(int value) => layers.Max(x => x.l.Level.Where(r => x.v.Values[r.Value] == condition).Select(r => value < r.Curve.Begins ? -99 : r.Curve.Of(value)).Sum() + x.l.Loud);
            Assert.InRange(At(150), -24, -7);
            Assert.True(At(450) >= At(150) + 6, $"{condition}: {At(150)} dB at 150, {At(450)} at 450");
            Assert.True(At(800) >= At(450) + 3, $"{condition}: {At(450)} dB at 450, {At(800)} at 800");
        }
        // Every file is used by something, or is one of the interface.
        var used = bank.Voices.Values.SelectMany(v => v.Layers).SelectMany(l => new[] { l.Sound.Name, l.Roll?.Name }).ToHashSet();
        Assert.All(bank.Sounds.Keys, s => Assert.True(used.Contains(s) || s.StartsWith("ui_"), $"{s} is never played"));
    }

    [Fact]
    public void AFrameAllocatesNothing()
    {
        var bank = Shipped();
        var hall = new SoundHall(new Deaf());
        var machines = new List<MachineValues>();
        foreach (var voice in bank.Voices.Values)
            for (int i = 0; i < 4; i++)
            {
                var m = new MachineValues { Speed = 1 + i };
                foreach (string name in bank.Conditions.Keys) m.Set(name, 300 + i * 150);
                m.Set("burning", 800);
                hall.Add(voice, m, (i * 5, 0, 0));
                machines.Add(m);
            }
        void Frames()
        {
            for (int i = 0; i < 600; i++)
            {
                foreach (var m in machines) m.Run(1 / 60.0);
                hall.Step(1 / 60.0);
            }
        }
        Frames();
        Assert.Equal(0, Allocations.Of(Frames));
    }

    private sealed class Deaf : ISoundPlayers
    {
        public void StartLoop(int player, SoundDef sound, SoundBus bus, float gain, float pan, float rate) { }
        public void ChangeLoop(int player, float gain, float pan, float rate) { }
        public void StopLoop(int player) { }
        public void PlayBeat(int player, SoundDef sound, int take, SoundBus bus, float gain, float pan, float rate) { }
        public void StopBeats() { }
    }
}
