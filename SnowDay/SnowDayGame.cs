using Sim;

namespace SnowDay;

public enum Phase
{
    /// <summary>Playing: clear a way out and get to the bus.</summary>
    Morning,
    /// <summary>The day's result is shown; upgrades can be bought before sleeping.</summary>
    DayEnd,
}

public enum Upgrade { Shovel, Thermos }

/// <param name="Arrived">Whether the bus stop was reached in time.</param>
/// <param name="ArrivalClock">Minutes since midnight at arrival (or when the day was given up).</param>
public readonly record struct DaySummary(int Day, bool Arrived, double ArrivalClock, double HoursWorked, int Wage, int Upkeep, int MoneyAfter);

/// <summary>
/// Rules of the snow game, independent of any engine. Each morning there is
/// fresh snow; shovelling costs energy; reaching the bus stop by eight earns a
/// full day's wage, later arrival earns less; money buys better gear.
/// </summary>
public sealed class SnowDayGame
{
    public const int MorningStart = 6 * 60 + 30, WorkStart = 8 * 60, WorkEnd = 17 * 60, TooLate = 12 * 60;
    /// <summary>Game minutes that pass per real second.</summary>
    public const double MinutesPerSecond = 1.0;
    public const int WagePerHour = 10, Upkeep = 30;
    public const double ScoopEnergy = 2, RestPerMinute = 0.5, ScoopSeconds = 0.8;

    public static readonly int[] ShovelSizes = { 70, 110, 160, 230 };
    public static readonly int[] ShovelCosts = { 0, 60, 140, 280 };
    public static readonly int[] ThermosEnergy = { 100, 140, 180 };
    public static readonly int[] ThermosCosts = { 0, 70, 150 };

    private readonly ushort _snow;

    public SnowDayGame()
    {
        World = SnowLevel.Create();
        _snow = World.Materials.Id("snow");
        Sim = new Simulation(World)
        {
            WeatherArea = (0, 0, SnowLevel.SizeX - 1, SnowLevel.SizeZ - 1, SnowLevel.TopY + 2),
        };
        Sim.Materials.Bounds = (0, 0, SnowLevel.SizeX - 1, SnowLevel.SizeZ - 1);
        Dad = Sim.Spawn("Dad", SnowLevel.Bed);
        Sim.Scooped += (_, _) => Energy = Math.Max(0, Energy - ScoopEnergy);
        Day = 1;
        BeginMorning();
    }

    public World World { get; }
    public Simulation Sim { get; }
    public Agent Dad { get; }

    public Phase Phase { get; private set; }
    public int Day { get; private set; }
    /// <summary>Minutes since midnight.</summary>
    public double Clock { get; private set; }
    public double Energy { get; private set; }
    public int Money { get; private set; }
    public int ShovelLevel { get; private set; }
    public int ThermosLevel { get; private set; }
    public DaySummary? Summary { get; private set; }

    public double MaxEnergy => ThermosEnergy[ThermosLevel];
    public bool Resting => Phase == Phase.Morning && SnowLevel.IsIndoors(Dad.Cell) && !Dad.Moving && Dad.ShovelTarget == null && Energy < MaxEnergy;

    public static string FormatClock(double minutes) => $"{(int)minutes / 60:00}:{(int)minutes % 60:00}";

    /// <summary>Advances the game by one simulation tick.</summary>
    public void Step()
    {
        if (Phase != Phase.Morning) return;

        double minutes = MinutesPerSecond * Simulation.TickSeconds;
        if (Resting) Energy = Math.Min(MaxEnergy, Energy + RestPerMinute * minutes);
        Dad.CanWork = Energy >= ScoopEnergy;

        Sim.Step();
        Clock += minutes;

        if (SnowLevel.IsBusStop(Dad.Cell) && !Dad.Moving) EndDay(arrived: true);
        else if (Clock >= TooLate) EndDay(arrived: false);
    }

    private void EndDay(bool arrived)
    {
        double hours = arrived ? (WorkEnd - Math.Max(Clock, WorkStart)) / 60.0 : 0;
        int wage = (int)Math.Round(hours * WagePerHour);
        Money += wage - Upkeep;
        Summary = new DaySummary(Day, arrived, Clock, hours, wage, Upkeep, Money);
        Sim.Stop(Dad);
        Phase = Phase.DayEnd;
    }

    /// <summary>Price of the next level of an upgrade, or null if it is at its maximum.</summary>
    public int? NextCost(Upgrade upgrade) => upgrade switch
    {
        Upgrade.Shovel => ShovelLevel + 1 < ShovelCosts.Length ? ShovelCosts[ShovelLevel + 1] : null,
        _ => ThermosLevel + 1 < ThermosCosts.Length ? ThermosCosts[ThermosLevel + 1] : null,
    };

    /// <summary>Buys the next level of an upgrade. Only possible at the end of a day, with enough money.</summary>
    public bool Buy(Upgrade upgrade)
    {
        if (Phase != Phase.DayEnd || NextCost(upgrade) is not { } cost || Money < cost) return false;
        Money -= cost;
        if (upgrade == Upgrade.Shovel) ShovelLevel++;
        else ThermosLevel++;
        return true;
    }

    /// <summary>Ends the day screen and starts the next morning.</summary>
    public void Sleep()
    {
        if (Phase != Phase.DayEnd) return;
        Day++;
        BeginMorning();
    }

    private void BeginMorning()
    {
        Sim.Teleport(Dad, SnowLevel.Bed);
        Dad.ShovelSize = ShovelSizes[ShovelLevel];
        Dad.ShovelSeconds = ScoopSeconds;
        Dad.CanWork = true;
        Energy = MaxEnergy;
        Clock = MorningStart;
        Summary = null;

        Overnight();
        Phase = Phase.Morning;
    }

    /// <summary>Average depth of one night's snowfall, in 1/255 of a cell: more every day.</summary>
    public static int NightlySnow(int day) => Math.Min(240, 100 + 15 * day);

    /// <summary>
    /// What happens while Dad sleeps: old snow sags, new snow falls unevenly, and the
    /// plough clears the road, leaving a ridge along the pavement.
    /// </summary>
    private void Overnight()
    {
        // Old snow thaws and sags during the day: about a third of its depth is left.
        var old = new List<(Int3, byte)>();
        foreach (var (cc, chunk) in World.Chunks)
        {
            for (int i = 0; i < Chunk.Volume; i++)
            {
                if (chunk.FillAmt[i] == 0 || chunk.FillMat[i] != _snow) continue;
                int lx = i & Chunk.Mask, lz = (i >> Chunk.Bits) & Chunk.Mask, ly = i >> (2 * Chunk.Bits);
                old.Add((new Int3((cc.X << Chunk.Bits) + lx, (cc.Y << Chunk.Bits) + ly, (cc.Z << Chunk.Bits) + lz), chunk.FillAmt[i]));
            }
        }
        foreach (var (cell, amt) in old) World.SetFill(cell, _snow, (byte)(amt * 35 / 100));
        Settle();

        // New snow, in gentle drifts that differ from day to day.
        int average = NightlySnow(Day);
        int top = SnowLevel.TopY + 2;
        for (int z = 0; z < SnowLevel.SizeZ; z++)
        for (int x = 0; x < SnowLevel.SizeX; x++)
        {
            double drift = Math.Sin(x * 0.55 + Day * 1.7) * Math.Cos(z * 0.45 - Day * 0.9);
            Sim.Materials.Deposit(x, z, top, _snow, (int)(average * (1.0 + 0.3 * drift)));
        }

        // The plough: road cleared, a ridge thrown onto the pavement.
        for (int x = 0; x < SnowLevel.SizeX; x++)
        {
            for (int z = SnowLevel.RoadZ0; z <= SnowLevel.RoadZ1; z++)
            for (int y = 1; y <= 3; y++)
                World.SetFill(new Int3(x, y, z), 0, 0);
            Sim.Materials.Deposit(x, SnowLevel.PavementZ, top, _snow, 110);
        }
        Settle();
    }

    private void Settle()
    {
        for (int i = 0; i < 600 && Sim.Materials.AwakeCount > 0; i++) Sim.Materials.Step();
    }
}
