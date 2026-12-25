using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>
/// Somebody who runs the plant of <see cref="PlantTests"/> well or badly. What goes wrong has to announce itself early
/// enough for a hand to reach the valve, and what is run well has to be left alone. The numbers of <see cref="PlantKit"/> were set by this.
/// Every run starts from the same plant, two minutes old and in full work; times are seconds from there.
/// </summary>
public class PlantBotTests(ITestOutputHelper output)
{
    private static readonly Lazy<byte[]> InFullWork = new(() =>
    {
        var bot = new Bot(PlantTests.Build());
        bot.Run(120, b => { if (b.Boiler > 400) b["main"].Opening = 1000; });
        Assert.True(bot.Lit);
        using var file = new MemoryStream();
        WorldSerializer.Save(bot.Sim.World, file);
        return file.ToArray();
    });

    private sealed class Bot
    {
        public readonly Simulation Sim;
        public NetworkSim Net => Sim.Networks;
        public int Second, Highest, Stoked;
        public bool Stokes = true;
        /// <summary>When what was first heard of.</summary>
        public readonly Dictionary<string, double> First = new();
        private readonly long _from;

        public Bot(Simulation sim)
        {
            Sim = sim;
            Net.LoadPendingState();
            _from = Net.Tick;
            Net.Alarm += a => First.TryAdd((a.Mark != null ? a.What == NetworkAlarmKind.MarkReached ? a.Mark.Event : a.Mark.LeftEvent : null) ?? $"{a.What} {Net.Catalog.Kinds[a.Kind].Name}", (Net.Tick - _from) / 10.0);
        }

        public static Bot AtWork()
        {
            var w = new World(PlantTests.Materials());
            var sim = new Simulation(w);
            WorldSerializer.LoadInto(w, new MemoryStream(InFullWork.Value));
            PlantTests.Define(sim.Networks.Catalog);
            return new Bot(sim);
        }

        public NetworkNode this[string machine] => Net.FindNode(machine)!;
        public int Boiler => Net.FindGauge("boiler")!.Value;
        public bool Lit => this["lamps"].LastCycles >= 12;
        public double At(string what) => First.TryGetValue(what, out double at) ? at : double.PositiveInfinity;

        public void Manual(string machine, int opening)
        {
            if (Net.Controls.FirstOrDefault(c => c.Node == this[machine]) is { } control) Net.RemoveControl(control);
            this[machine].Opening = opening;
        }

        public void Stoke(byte coal) => Sim.World.SetFill(new(0, 1, 0), coal == 0 ? (ushort)0 : Sim.World.Materials.Id("coal"), coal);

        public void Run(int seconds, Action<Bot>? each = null)
        {
            for (int end = Second + seconds; Second < end; Second++)
            {
                each?.Invoke(this);
                if (Stokes && Sim.World.GetFill(new(0, 1, 0)).Item2 < 40) { Stoke(160); Stoked++; }
                for (int i = 0; i < 10; i++)
                {
                    PlantTests.Steps(Sim, 1);
                    Highest = Math.Max(Highest, Boiler);
                }
                if (!Lit) First.TryAdd("dark", Second);
            }
        }

        public override string ToString() => $"{string.Join(", ", First.OrderBy(f => f.Value).Select(f => $"{f.Key} {f.Value:0.0}"))}; highest {Highest}, stoked {Stoked}";
    }

    [Fact]
    public void RunWellItWantsCoalEveryOtherMinuteAndNothingElse()
    {
        var bot = Bot.AtWork();
        bot.Run(300);
        output.WriteLine($"{bot}");
        Assert.True(bot.Lit && bot.First.Count == 0, $"{bot}");
        Assert.InRange(bot.Stoked, 2, 3);
        Assert.InRange(bot.Highest, 500, 700);
    }

    [Fact]
    public void AFireThatIsNotFedGoesOutAndPressureTellsBeforeTheLampsDo()
    {
        var bot = Bot.AtWork();
        bot.Stokes = false;
        bot.Stoke(0);
        bot.Run(60);
        output.WriteLine($"{bot}");
        Assert.InRange(bot.At("dark"), 20, 50);
        Assert.InRange(bot.Boiler, 50, 250);
        bot.Stokes = true;
        bot.Run(60);
        Assert.True(bot.Lit);
    }

    [Fact]
    public void AFeedPumpThatStopsIsSeenInTheCondensateLongBeforeItIsDark()
    {
        var bot = Bot.AtWork();
        bot["feed"].Enabled = false;
        bot.Run(60);
        output.WriteLine($"{bot}");
        Assert.InRange(bot.At("dark") - bot.At("condensate_high"), 15, 60);
        Assert.True(bot.At("Burst boiler") > 60);
    }

    [Fact]
    public void TooMuchWaterIsSeenInTheGlassFirst()
    {
        var bot = Bot.AtWork();
        bot.Run(60, b => b.Net.Put(new(0, 2, 0), b.Net.Catalog.KindId("boiler"), "water", 20, 15));
        output.WriteLine($"{bot}");
        Assert.InRange(bot.At("dark") - bot.At("high_water"), 8, 60);
        Assert.False(bot.First.ContainsKey("Burst boiler"));
    }

    [Fact]
    public void WithTheValveShutTheDamperKeepsThePressureDownByItself()
    {
        var bot = Bot.AtWork();
        bot["main"].Opening = 0;
        bot.Run(60);
        output.WriteLine($"{bot}");
        Assert.InRange(bot.Highest, 650, 850);
        Assert.Equal(new[] { "dark" }, bot.First.Keys);
    }

    [Fact]
    public void WithTheDamperStuckTooTheSafetyValveHoldsItUntilTheBoilerIsDryAMinuteAndAHalfLater()
    {
        var bot = Bot.AtWork();
        bot["main"].Opening = 0;
        bot.Manual("fire", 1000);
        bot.Run(125);
        output.WriteLine($"{bot}");
        Assert.True(bot.At("danger") < bot.At("ValveOpened boiler") && bot.At("ValveOpened boiler") < bot.At("low_water"));
        Assert.InRange(bot.At("low_water"), 15, 45);
        Assert.InRange(bot.At("Creaking boiler") - bot.At("low_water"), 35, 100);
        Assert.InRange(bot.At("Burst boiler") - bot.At("Dry boiler"), 50, 90);
        Assert.InRange(bot.At("Burst boiler") - bot.At("Creaking boiler"), 25, 45);
    }

    [Theory]
    [InlineData(-1)] // nobody does anything
    [InlineData(3)]
    public void WithoutASafetyValveCreakingLeavesTimeToShutTheDamper(int secondsToAct)
    {
        var bot = Bot.AtWork();
        bot["main"].Opening = 0;
        bot.Manual("fire", 1000);
        bot.Net.RemoveNode(bot["safety"]);
        bot.Run(40, b => { if (secondsToAct >= 0 && b.Second >= b.At("Creaking boiler") + secondsToAct) b["fire"].Opening = 0; });
        output.WriteLine($"{bot}");
        Assert.True(bot.At("danger") < bot.At("Creaking boiler"));
        if (secondsToAct >= 0) Assert.False(bot.First.ContainsKey("Burst boiler"), $"{bot}");
        else Assert.InRange(bot.At("Burst boiler") - bot.At("Creaking boiler"), 8, 20);
    }

    [Theory]
    [InlineData("lamps")]
    [InlineData("generator")]
    public void LoadThrownOffNeitherRacesTheEngineNorBlowsTheValve(string load)
    {
        var bot = Bot.AtWork();
        bot[load].Enabled = false;
        int fastest = 0;
        bot.Run(60, b => fastest = Math.Max(fastest, b.Net.FindGauge("turns")!.Value));
        output.WriteLine($"{bot}; fastest {fastest}");
        Assert.InRange(fastest, 290, 340);
        Assert.False(bot.First.ContainsKey("Creaking shaft") || bot.First.ContainsKey("ValveOpened boiler"), $"{bot}");
        bot[load].Enabled = true;
        bot.Run(40);
        Assert.True(bot.Lit);
    }

    [Fact]
    public void ItStartsInTheFrostIfTheFireIsLitAtOnce()
    {
        var bot = new Bot(PlantTests.Build(PlantTests.Text.Replace("ambient 15", "ambient -15")));
        bot.Run(130, b => { if (b.Boiler > 400) b["main"].Opening = 1000; });
        output.WriteLine($"{bot}");
        Assert.True(bot.Lit);
        Assert.False(bot.First.Keys.Any(k => k.StartsWith("Frozen", StringComparison.Ordinal) || k.StartsWith("Burst", StringComparison.Ordinal)), $"{bot}");
    }

    [Theory]
    [InlineData(false, 250, 420)] // never lit
    [InlineData(true, 700, 900)] // lit, and out after 200 s
    public void LeftColdInTheFrostAPipeFreezesMinutesBeforeItBursts(bool lit, int from, int to)
    {
        var bot = new Bot(PlantTests.Build(PlantTests.Text.Replace("ambient 15", "ambient -15"))) { Stokes = lit };
        if (!lit) bot.Stoke(0);
        bot.Run(lit ? 1250 : 780, b =>
        {
            if (lit && b.Boiler > 400) b["main"].Opening = 1000;
            if (b.Second != 200) return;
            b.Stokes = false;
            b.Stoke(0);
        });
        output.WriteLine($"{bot}");
        Assert.InRange(bot.At("Frozen water_pipe"), from, to);
        Assert.InRange(bot.At("Creaking water_pipe") - bot.At("Frozen water_pipe"), 180, 600);
        Assert.InRange(bot.At("Burst water_pipe") - bot.At("Creaking water_pipe"), 5, 30);
    }

    [Fact]
    public void ABurstPipeShutOffAndMendedLeavesThePlantAsItWas()
    {
        var bot = Bot.AtWork();
        ushort pipe = bot.Net.Catalog.KindId("steam_pipe");
        var cell = new Int3(4, 2, 0);
        bot.Run(80, b =>
        {
            if (b.Second == 0) b.Net.Damage(cell, pipe, 1000);
            if (b.Second == 5) b["main"].Opening = 0;
            if (b.Second == 40) Assert.True(b.Net.AddSegment(cell, pipe));
            if (b.Second == 45) b["main"].Opening = 1000;
        });
        output.WriteLine($"{bot}");
        Assert.True(bot.Lit);
        Assert.False(bot.First.Keys.Any(k => k is "low_water" or "Creaking boiler" or "ValveOpened boiler"), $"{bot}");
    }

    [Fact]
    public void ABurstPipeLeftAloneEmptiesTheBoilerAndRuinsItAfterMoreThanAMinute()
    {
        var bot = Bot.AtWork();
        bot.Net.Damage(new(4, 2, 0), bot.Net.Catalog.KindId("steam_pipe"), 1000);
        bot.Run(110);
        output.WriteLine($"{bot}");
        Assert.InRange(bot.At("low_water"), 10, 30);
        Assert.InRange(bot.At("Creaking boiler"), 50, 80);
        Assert.InRange(bot.At("Burst boiler") - bot.At("Dry boiler"), 50, 90);
        Assert.InRange(bot.At("Burst boiler") - bot.At("Creaking boiler"), 25, 45);
    }
}
