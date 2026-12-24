using Sim;
using Sim.Ai;

namespace SnowDay;

public enum Phase
{
    /// <summary>Playing: clear a way out and get to the bus.</summary>
    Morning,
    /// <summary>At the stop: the clock hurries on until the bus is there.</summary>
    Waiting,
    /// <summary>On the bus as it drives off.</summary>
    Riding,
    /// <summary>The day's result is shown; upgrades can be bought before sleeping.</summary>
    DayEnd,
}

public enum Upgrade
{
    Shovel,
    Thermos,
    /// <summary>One bag of road salt; can be bought again and again.</summary>
    Salt,
    /// <summary>A snow blower, with a full tank.</summary>
    Blower,
    /// <summary>Fills the snow blower's tank.</summary>
    Fuel,
    /// <summary>Higher boots, to wade through deeper snow.</summary>
    Boots,
}

/// <summary>A spot where salt is melting the snow.</summary>
public sealed class SaltSpot(Int3 cell)
{
    /// <summary>The cells the salt works on, relative to where it landed.</summary>
    public static readonly (int Dx, int Dz)[] Shape = { (0, 0), (1, 0), (-1, 0), (0, 1), (0, -1) };

    public Int3 Cell { get; } = cell;
    public double MinutesLeft { get; internal set; } = SnowDayGame.SaltMinutes;
    internal double Pending;
}

/// <param name="Arrived">Whether the bus stop was reached in time.</param>
/// <param name="ArrivalClock">Minutes since midnight at the bus stop (or when the day was given up).</param>
/// <param name="Bus">Departure time of the bus taken, or null if none was.</param>
public readonly record struct DaySummary(int Day, bool Arrived, double ArrivalClock, int? Bus, double HoursWorked, int Wage, int JobPay, int Upkeep, int MoneyAfter);

/// <summary>
/// Rules of the snow game, independent of any engine. Each morning there is
/// fresh snow; shovelling costs energy; catching the bus at eight earns a
/// full day's wage, every later bus earns less; money buys better gear.
/// </summary>
public sealed class SnowDayGame
{
    public const int MorningStart = 6 * 60 + 30, WorkStart = BusService.First, WorkEnd = 17 * 60, TooLate = 12 * 60;
    /// <summary>Game minutes that pass per real second.</summary>
    public const double MinutesPerSecond = 0.8;
    /// <summary>How much faster the clock runs while waiting at the stop with no bus in sight.</summary>
    private const double WaitingSpeed = 20;
    public const int WagePerHour = 10, Upkeep = 30;
    public const double ScoopEnergy = 4, RestPerMinute = 1.2, ScoopSeconds = 1.6;

    public static readonly int[] ShovelSizes = { 60, 75, 95, 120 };
    public static readonly int[] ShovelCosts = { 0, 60, 180, 320 };
    public static readonly int[] ThermosEnergy = { 100, 140, 180 };
    public static readonly int[] ThermosCosts = { 0, 90, 180 };

    /// <summary>How much deeper than usual the snow can be, in 1/255 of a cell, for each level of boots.</summary>
    public static readonly int[] BootsBonus = { 0, 40, 75 };
    public static readonly int[] BootsCosts = { 0, 80, 160 };
    /// <summary>Energy for every cell of snow Dad wades through that he could not cross without boots.</summary>
    public const double WadeEnergy = 1;

    public const int SaltCost = 15, MaxSalt = 5;
    /// <summary>Salt: how far it can be thrown, how long it works in game minutes, and how much it melts per minute.</summary>
    public const int SaltReach = 3, SaltMinutes = 30, SaltMelt = 6;

    public const int BlowerCost = 350, FuelCost = 12, FuelTank = 40;
    /// <summary>The snow blower's scoops: big, quick and easy, but each one burns a unit of fuel.</summary>
    public const int BlowerSize = 200;
    /// <summary>How many cells away snow lands: the blower clears its own banks.</summary>
    public const int ShovelReach = 2, BlowerReach = 4;
    public const double BlowerSeconds = 0.8, BlowerEnergy = 1;
    /// <summary>Using the blower before this time wakes the street and costs a fine, once a day.</summary>
    public const int QuietUntil = 7 * 60, NoiseFine = 15;

    /// <summary>Energy from the cup of cocoa a grateful client hands out.</summary>
    public const double CocoaEnergy = 25;

    /// <summary>
    /// Standing still outdoors, Dad catches his breath: slowly and only up to a little, but
    /// enough to dig himself out when the way home has snowed shut.
    /// </summary>
    public const double BreathPerMinute = 0.4, BreathLimit = 20;

    /// <summary>Blizzard: columns hit by falling snow in each material step.</summary>
    public const int BlizzardSnowfall = 20;
    /// <summary>Blizzard: minutes between two rounds of the plough.</summary>
    public const int PloughEvery = 10;
    /// <summary>Outdoor temperature in °C on ordinary and on thaw days.</summary>
    public const int Frost = -5, ThawTemperature = 1;
    /// <summary>
    /// How fast the thaw is, as a share of the engine's own rate: in the short mornings of this
    /// game, about one unit per column and game minute.
    /// </summary>
    private static readonly (int, int) ThawRate = (8, 25);
    /// <summary>How much heavier wet snow is to shovel.</summary>
    public const double WetSnowFactor = 1.5;
    /// <summary>On weekends the jobs pay this many percent.</summary>
    public const int WeekendPay = 150;

    /// <summary>For <see cref="SnowBot"/>: the tick at which it plans again after finding nothing to do.</summary>
    internal long BotLooksAgainAt;

    private readonly List<SaltSpot> _salted = new();
    private readonly ushort _snow;
    private int? _bus;
    private double _arrival;

    /// <summary>Starts in the given level, by default the first one.</summary>
    public SnowDayGame(SnowLevel? level = null) : this(level ?? new SmallHouse(), 1, null) { }

    /// <summary>The first morning in the corner house, with the tools a careful Dad has by then.</summary>
    public static SnowDayGame StartAtCornerHouse()
    {
        var before = new SmallHouse();
        return new SnowDayGame(before.Next, before.LastDay + 1, null, money: 150, shovel: 2, thermos: 2);
    }

    private SnowDayGame(SnowLevel level, int day, SnowDayGame? before, int money = 0, int shovel = 0, int thermos = 0)
    {
        Level = level;
        Money = before?.Money ?? money;
        ShovelLevel = before?.ShovelLevel ?? shovel;
        ThermosLevel = before?.ThermosLevel ?? thermos;
        BootsLevel = before?.BootsLevel ?? 0;
        Salt = before?.Salt ?? 0;
        HasBlower = before?.HasBlower ?? false;
        Fuel = before?.Fuel ?? 0;
        Board = new JobBoard(before?.Board);
        World = Level.Create();
        _snow = World.Materials.Id("snow");
        Sim = new Simulation(World)
        {
            WeatherArea = (0, 0, Level.SizeX - 1, Level.SizeZ - 1, SnowLevel.TopY + 2),
        };
        Sim.Materials.Bounds = (0, 0, Level.SizeX - 1, Level.SizeZ - 1);
        Dad = Sim.Spawn("Dad", Level.Bed);
        Sim.AmbientRate = ThawRate;
        Board.Completed += job =>
        {
            Speak(job.Client, "Thank you! Have some cocoa.");
            Money += job.Pay;
            Energy = Math.Min(MaxEnergy, Energy + CocoaEnergy);
        };
        Sim.Scooped += (agent, _) => { if (agent == Dad) OnScoop(); };
        MoveIn();
        Day = day;
        BeginMorning();
    }

    public SnowLevel Level { get; }
    public World World { get; }
    public Simulation Sim { get; }
    public Agent Dad { get; }
    public JobBoard Board { get; }

    public Phase Phase { get; private set; }
    public int Day { get; private set; }
    /// <summary>Minutes since midnight.</summary>
    public double Clock { get; private set; }
    public double Energy { get; private set; }
    public int Money { get; private set; }
    public int ShovelLevel { get; private set; }
    public int ThermosLevel { get; private set; }
    public int BootsLevel { get; private set; }
    public DaySummary? Summary { get; private set; }

    /// <summary>Bags of salt in the shed.</summary>
    public int Salt { get; private set; }
    public IReadOnlyList<SaltSpot> Salted => _salted;
    public bool HasBlower { get; private set; }
    /// <summary>Scoops left in the blower's tank.</summary>
    public int Fuel { get; private set; }
    public bool UsingBlower { get; private set; }
    /// <summary>Fine for noise this morning, taken off the day's money.</summary>
    public int Fine { get; private set; }
    /// <summary>Energy one scoop takes with the tool in hand.</summary>
    public double ScoopCost => UsingBlower ? BlowerEnergy : ScoopEnergy * (Weather == Weather.Thaw ? WetSnowFactor : 1);

    public Weather Weather => Calendar.WeatherOn(Day);
    /// <summary>No work and no bus: a morning for odd jobs.</summary>
    public bool Weekend => Calendar.IsWeekend(Day);

    public double MaxEnergy => ThermosEnergy[ThermosLevel];
    public bool Resting => Phase == Phase.Morning && Level.IsIndoors(Dad.Cell) && !Dad.Moving && Dad.ShovelTarget == null && Energy < MaxEnergy;

    public bool CatchingBreath => Phase == Phase.Morning && !Level.IsIndoors(Dad.Cell) && !Dad.Moving && Dad.ShovelTarget == null && Energy < BreathLimit;

    /// <summary>The bus Dad is waiting for or riding, or the next one he could still catch.</summary>
    public int NextBus => _bus ?? BusService.Next(Clock);
    /// <summary>The eight o'clock bus is gone and wages are being lost.</summary>
    public bool Late => !Weekend && NextBus > WorkStart;
    /// <summary>Wages already lost, even if the next bus is caught.</summary>
    public int WagesLost => Late ? Wage(WorkStart) - Wage(NextBus) : 0;

    /// <summary>A day's wage when taking the bus at the given time.</summary>
    public static int Wage(int bus) => (int)Math.Round((WorkEnd - bus) / 60.0 * WagePerHour);

    public static string FormatClock(double minutes) => $"{(int)minutes / 60:00}:{(int)minutes % 60:00}";

    /// <summary>Advances the game by one simulation tick.</summary>
    public void Step()
    {
        double minutes = MinutesPerSecond * Simulation.TickSeconds;
        if (Phase is Phase.Waiting or Phase.Riding)
        {
            StepBus(minutes);
            return;
        }
        if (Phase != Phase.Morning) return;

        if (Resting) Energy = Math.Min(MaxEnergy, Energy + RestPerMinute * minutes);
        else if (CatchingBreath) Energy = Math.Min(BreathLimit, Energy + BreathPerMinute * minutes);
        Dad.CanWork = Energy >= ScoopCost;
        MeltSalted(minutes);
        // In a blizzard the plough keeps the road open for the buses.
        bool round = Weather == Weather.Blizzard && (int)(Clock / PloughEvery) != (int)((Clock + minutes) / PloughEvery);
        foreach (var street in Level.Streets)
        {
            if (street.PloughAt > Clock && street.PloughAt <= Clock + minutes) Plough(street, ridge: true);
            else if (round && street.PloughAt <= Clock) Plough(street, ridge: false);
        }

        var before = Dad.Cell;
        Sim.Step();
        Clock += minutes;
        if (Dad.Cell != before && World.GetFill(Dad.Cell).Amt > World.Materials[_snow].WadeLimit)
            Energy = Math.Max(0, Energy - WadeEnergy);

        if (Sim.Tick % 15 == 0) Board.Update();
        if (!Weekend && Clock >= GiveUpWaitingAt) StopWaiting();

        if (!Weekend && Level.IsBusStop(Dad.Cell) && !Dad.Moving && Dad.ShovelTarget == null)
        {
            _arrival = Clock;
            _bus = BusService.Next(Clock);
            Phase = Phase.Waiting;
        }
        else if (Clock >= TooLate) EndDay();
    }

    /// <summary>On a weekend, ends the morning early.</summary>
    public bool CallItADay()
    {
        if (Phase != Phase.Morning || !Weekend) return false;
        Board.Update();
        EndDay();
        return true;
    }

    // ---- the neighbours ----

    /// <summary>On working days, neighbours who got no promise by then dig themselves out, or stay in if there is a blizzard.</summary>
    public const int GiveUpWaitingAt = 7 * 60 + 20;
    /// <summary>Neighbours take their time: a small shovel, and a long breath between scoops.</summary>
    private const int NeighbourShovel = 45;
    private const double NeighbourScoopSeconds = 3, SpeechSeconds = 5;

    private readonly List<Agent> _neighbours = new();
    private readonly Dictionary<string, (string Text, long Until)> _speech = new();
    /// <summary>The day each neighbour last greeted Dad.</summary>
    private readonly Dictionary<string, int> _greetedOn = new();

    /// <summary>In the order of the level's <see cref="SnowLevel.Neighbours"/>.</summary>
    public IReadOnlyList<Agent> Neighbours => _neighbours;

    /// <summary>What a neighbour is saying at the moment, if anything.</summary>
    public string? SaidBy(Agent neighbour) =>
        _speech.TryGetValue(neighbour.Name, out var s) && Sim.Tick < s.Until ? s.Text : null;

    private void Speak(string who, string text) =>
        _speech[who] = (text, Sim.Tick + (long)(SpeechSeconds / Simulation.TickSeconds));

    private Job? JobOf(string client) => Board.Jobs.FirstOrDefault(j => j.Client == client);

    private void MoveIn()
    {
        if (Level.Neighbours.Count == 0) return;
        var npcs = Sim.EnableNpcs(seed: 1);
        int team = Sim.Factions.Define("neighbours");
        foreach (var n in Level.Neighbours)
        {
            var agent = Sim.Spawn(n.Name, n.Home);
            agent.Team = team;
            agent.ShovelSize = NeighbourShovel;
            agent.ShovelSeconds = NeighbourScoopSeconds;
            _neighbours.Add(agent);
            npcs.Add(agent, new NpcArchetype
            {
                Name = n.Name,
                Behaviours =
                [
                    new Acknowledge
                    {
                        Who = Dad,
                        CooldownSeconds = 0,
                        When = (_, _) => _greetedOn.GetValueOrDefault(n.Name) != Day,
                        OnAcknowledge = (_, _) =>
                        {
                            _greetedOn[n.Name] = Day;
                            Speak(n.Name, Greeting(n.Name));
                        },
                    },
                    // Snow falls faster than they dig: outdoors a blizzard would bury them.
                    new StayWhile { Place = n.Shelter, Needed = _ => Weather == Weather.Blizzard },
                    // Nobody digs where Dad has been asked to, or has promised to.
                    new WorkCells
                    {
                        Cells = Level.Jobs.Where(j => j.Client == n.Name).SelectMany(j => j.Place).ToArray(),
                        Allowed = _ => JobOf(n.Name) is not { State: JobState.Offered or JobState.Accepted },
                    },
                    new Patrol { Waypoints = n.Stroll },
                    new Idle { Post = n.Home, Facing = Math.PI },
                ],
            });
        }
    }

    private string Greeting(string name) => JobOf(name) switch
    {
        { State: JobState.Offered } => "Good morning! Could you dig me out?",
        { State: JobState.Accepted } => "How kind of you to help!",
        _ => Board.BearsGrudge(name, Day) ? "Hmph. You promised."
            : Weather == Weather.Blizzard ? "What a storm! Take care out there." : "Good morning!",
    };

    private void StopWaiting()
    {
        foreach (var n in _neighbours)
            if (JobOf(n.Name) is { } job && Board.Withdraw(job)) Speak(n.Name, Weather == Weather.Blizzard ? "Never mind, I am staying in today." : "Never mind, I will do it myself.");
    }

    private void WakeNeighbours()
    {
        for (int i = 0; i < _neighbours.Count; i++) Sim.Teleport(_neighbours[i], Level.Neighbours[i].Home);
        _speech.Clear();
    }

    private void OnScoop()
    {
        Energy = Math.Max(0, Energy - ScoopCost);
        if (!UsingBlower) return;
        if (Clock < QuietUntil) Fine = NoiseFine;
        if (--Fuel == 0) TakeTool(blower: false);
    }

    /// <summary>Switches between shovel and snow blower. Returns false if there is no blower or no fuel.</summary>
    public bool UseBlower(bool on)
    {
        if (Phase != Phase.Morning || (on && (!HasBlower || Fuel == 0))) return false;
        TakeTool(on);
        return true;
    }

    private void TakeTool(bool blower)
    {
        UsingBlower = blower;
        Dad.ShovelSize = blower ? BlowerSize : ShovelSizes[ShovelLevel];
        Dad.ShovelSeconds = blower ? BlowerSeconds : ScoopSeconds;
        Dad.ThrowReach = blower ? BlowerReach : ShovelReach;
    }

    /// <summary>
    /// Throws a bag of salt onto a cell near Dad. The snow there and on the four cells
    /// around it melts away over the next half hour.
    /// </summary>
    public bool ThrowSalt(int x, int z)
    {
        var cell = new Int3(x, 1, z);
        if (Phase != Phase.Morning || Salt == 0 || Level.IsIndoors(cell)) return false;
        if (Math.Max(Math.Abs(x - Dad.Cell.X), Math.Abs(z - Dad.Cell.Z)) > SaltReach) return false;
        if (World.GetFill(cell).Amt == 0) return false;
        // Over a fence or out of the door is fine, through a wall is not.
        double top = 1;
        for (int y = 1; World.GetFill(new Int3(x, y, z)).Amt is > 0 and var amt; y++) top = y + amt / 255.0;
        if (!Perception.HasLineOfSight(World, Perception.EyePosition(Dad), new Vec3d(x + 0.5, top + 0.2, z + 0.5))) return false;
        Salt--;
        _salted.Add(new SaltSpot(cell));
        return true;
    }

    private void MeltSalted(double minutes)
    {
        const int portion = 4; // melt in small bites, so the snow is not redrawn every tick
        foreach (var spot in _salted)
        {
            spot.MinutesLeft -= minutes;
            spot.Pending += SaltMelt * minutes;
            if (spot.Pending < portion) continue;
            spot.Pending -= portion;
            foreach (var (dx, dz) in SaltSpot.Shape)
            {
                var cell = spot.Cell + new Int3(dx, 0, dz);
                if (!World.WallBetween(spot.Cell, cell)) Melt(cell, portion);
            }
        }
        _salted.RemoveAll(s => s.MinutesLeft <= 0);
    }

    /// <summary>Takes snow off the top of a column.</summary>
    private void Melt(Int3 cell, int amount)
    {
        if (World.GetFill(cell).Amt == 0) return;
        while (World.GetFill(cell + Int3.Up).Amt > 0) cell += Int3.Up;
        var (mat, amt) = World.GetFill(cell);
        if (mat == _snow) World.SetFill(cell, _snow, (byte)Math.Max(0, amt - amount));
    }

    private void StepBus(double minutes)
    {
        int bus = _bus!.Value;
        Sim.Step();
        // Skip most of the wait, but let the bus be seen coming in and driving off.
        double skip = bus - BusService.Approach - Clock;
        Clock += Phase == Phase.Waiting && skip > 0 ? Math.Min(minutes * WaitingSpeed, Math.Max(skip, minutes)) : minutes;

        if (Clock >= GiveUpWaitingAt) StopWaiting();

        if (Phase == Phase.Waiting && Clock >= bus + BusService.Dwell / 2) Phase = Phase.Riding;
        else if (Phase == Phase.Riding && Clock >= bus + BusService.Dwell + BusService.Leave) EndDay();
    }

    private void EndDay()
    {
        double hours = _bus is { } bus ? (WorkEnd - bus) / 60.0 : 0;
        int wage = _bus is { } taken ? Wage(taken) : 0;
        Money += wage - Upkeep - Fine;
        Summary = new DaySummary(Day, _bus != null, _bus != null ? _arrival : Clock, _bus, hours, wage, Board.Earned, Upkeep, Money);
        Board.Close(Day);
        Sim.Stop(Dad);
        Phase = Phase.DayEnd;
    }

    /// <summary>Price of an upgrade's next level, or null if there is nothing more to buy.</summary>
    public int? NextCost(Upgrade upgrade) => upgrade switch
    {
        Upgrade.Shovel => ShovelLevel + 1 < ShovelCosts.Length ? ShovelCosts[ShovelLevel + 1] : null,
        Upgrade.Thermos => ThermosLevel + 1 < ThermosCosts.Length ? ThermosCosts[ThermosLevel + 1] : null,
        Upgrade.Boots => BootsLevel + 1 < BootsCosts.Length ? BootsCosts[BootsLevel + 1] : null,
        Upgrade.Salt => Salt < MaxSalt ? SaltCost : null,
        Upgrade.Blower => HasBlower ? null : BlowerCost,
        Upgrade.Fuel => HasBlower && Fuel < FuelTank ? FuelCost : null,
        _ => null,
    };

    /// <summary>Buys the next level of an upgrade. Only possible at the end of a day, with enough money.</summary>
    public bool Buy(Upgrade upgrade)
    {
        if (Phase != Phase.DayEnd || NextCost(upgrade) is not { } cost || Money < cost) return false;
        Money -= cost;
        switch (upgrade)
        {
            case Upgrade.Shovel: ShovelLevel++; break;
            case Upgrade.Thermos: ThermosLevel++; break;
            case Upgrade.Boots: BootsLevel++; break;
            case Upgrade.Salt: Salt++; break;
            case Upgrade.Blower: HasBlower = true; Fuel = FuelTank; break;
            case Upgrade.Fuel: Fuel = FuelTank; break;
        }
        return true;
    }

    /// <summary>The family moves to the next level tonight.</summary>
    public bool MovesTonight => Level.Next != null && Day >= Level.LastDay;

    /// <summary>
    /// Ends the day screen and returns the game to go on with: this one, or a new one in the
    /// next level if the family moves tonight. Money, tools and broken promises come along.
    /// </summary>
    public SnowDayGame GoOn()
    {
        if (Phase != Phase.DayEnd) return this;
        if (MovesTonight) return new SnowDayGame(Level.Next!, Day + 1, this);
        Sleep();
        return this;
    }

    /// <summary>Ends the day screen and starts the next morning in the same place.</summary>
    public void Sleep()
    {
        if (Phase != Phase.DayEnd) return;
        Day++;
        BeginMorning();
    }

    private void BeginMorning()
    {
        Sim.Teleport(Dad, Level.Bed);
        TakeTool(blower: false);
        Dad.WadeBonus = BootsBonus[BootsLevel];
        _salted.Clear();
        Fine = 0;
        Dad.CanWork = true;
        Energy = MaxEnergy;
        Clock = MorningStart;
        _bus = null;
        Summary = null;
        Sim.Snowfall = Weather == Weather.Blizzard ? BlizzardSnowfall : 0;

        WakeNeighbours();
        World.AmbientTemperature = Frost;
        Overnight();
        if (Weather == Weather.Thaw) World.AmbientTemperature = ThawTemperature;
        OfferJobs();
        Phase = Phase.Morning;
    }

    /// <summary>Clear enough to walk on in ordinary shoes.</summary>
    public bool IsClear(Int3 cell) => Nav.IsStandable(World, cell);

    /// <summary>From the second day on somebody always needs help, the clients taking turns; on weekends all of them do.</summary>
    private void OfferJobs()
    {
        Board.Clear();
        if (Day < 2) return;
        int percent = Weekend ? WeekendPay : 100;
        for (int i = 0; i < Level.Jobs.Count; i++)
        {
            if (!Weekend && Day % Level.Jobs.Count != i) continue;
            var site = Level.Jobs[i];
            Board.Offer(new Job { Client = site.Client, Task = site.Task, Pay = site.Pay * percent / 100, Place = site.Place, IsCellDone = IsClear }, Day);
        }
    }

    /// <summary>
    /// Average depth of one night's snowfall, in 1/255 of a cell: more every day, up to a limit.
    /// Kept below a full cell: in much deeper snow the banks beside the path are as steep as
    /// they can get, and every scoop thrown onto them slides straight back.
    /// </summary>
    public static int NightlySnow(int day) => Math.Min(195, 130 + 12 * day);

    /// <summary>Percentage of the old snow's depth that is left the next morning.</summary>
    private const int OldSnowKept = 10;
    /// <summary>Depth of the ridge the plough throws onto the pavement, in 1/255 of a cell.</summary>
    private const int PloughRidge = 90;

    /// <summary>
    /// What happens while Dad sleeps: old snow sags, new snow falls unevenly, and the
    /// plough clears the road, leaving a ridge along the pavement.
    /// </summary>
    private void Overnight()
    {
        // Old snow thaws and sags during the day: only a little of its depth is left.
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
        foreach (var (cell, amt) in old) World.SetFill(cell, _snow, (byte)(amt * OldSnowKept / 100));
        Settle();

        // New snow, in gentle drifts that differ from day to day.
        int average = NightlySnow(Day) * Weather switch
        {
            Weather.Blizzard => 70, // the rest is still to come
            Weather.Thaw => 70,
            _ => 100,
        } / 100;
        int top = SnowLevel.TopY + 2;
        for (int z = 0; z < Level.SizeZ; z++)
        for (int x = 0; x < Level.SizeX; x++)
        {
            double drift = Math.Sin(x * 0.55 + Day * 1.7) * Math.Cos(z * 0.45 - Day * 0.9);
            Sim.Materials.Deposit(x, z, top, _snow, (int)(average * (1.0 + 0.3 * drift)));
        }

        foreach (var street in Level.Streets)
            if (street.PloughAt == 0) Plough(street, ridge: true);
        Settle();
    }

    /// <summary>Clears a street, leaving a ridge along its pavement unless it was just a quick round.</summary>
    private void Plough(Street street, bool ridge)
    {
        var road = street.Road;
        for (int x = road.X0; x <= road.X1; x++)
        for (int z = road.Z0; z <= road.Z1; z++)
        for (int y = 1; y <= 3; y++)
        {
            var cell = new Int3(x, y, z);
            if (World.GetFill(cell).Amt > 0) World.SetFill(cell, 0, 0);
        }
        if (!ridge) return;
        for (int x = street.Ridge.X0; x <= street.Ridge.X1; x++)
        for (int z = street.Ridge.Z0; z <= street.Ridge.Z1; z++)
            Sim.Materials.Deposit(x, z, SnowLevel.TopY + 2, _snow, PloughRidge);
    }

    private void Settle()
    {
        for (int i = 0; i < 600 && Sim.Materials.AwakeCount > 0; i++) Sim.Materials.Step();
    }
}
