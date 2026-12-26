using Sim;
using Sim.Levels;
using Sim.Scenarios;

namespace Steam;

public enum SteamPhase
{
    /// <summary>From 06:00 until the last customer shuts, the plant runs.</summary>
    Day,
    /// <summary>The page of the day, offers and catalogue; time stands still until <see cref="SteamGame.NextMorning"/>.</summary>
    Night,
    /// <summary>Under water a second time. The day or the level can be begun again from a save.</summary>
    Lost,
}

/// <summary>Something the player should hear of.</summary>
/// <param name="Where">The place it is about, if there is one.</param>
/// <param name="Bad">Trouble, not success.</param>
/// <param name="Great">The great order of the level has been kept: the moment it is won.</param>
/// <param name="Calls">Somebody waits for the player: an offer, a question, a sound that should not be there.</param>
public sealed record SteamNews(string Text, Int3? Where = null, bool Bad = false, bool Calls = false, bool Great = false)
{
    /// <summary>It is a blow of iron, and is to be heard as one.</summary>
    public bool Knocks { get; init; }
}

/// <summary>
/// A works that lives by what it delivers: customers pay for steam and power by amount and only if it is good enough, good service brings offers of more,
/// and what they pay buys the machines for it. The rules of the game, without anything that draws or listens to a mouse. Customers, prices and
/// locks stand in <c>Levels/steam-*.json</c>, the map in the <c>.level</c> beside it; what the player does is in SteamGame.Actions.cs.
/// </summary>
public sealed partial class SteamGame
{
    public const int Dawn = 6 * 3600;
    /// <summary>The clock runs so many times as fast as play: an hour in half a minute.</summary>
    public const int ClockRate = 120;
    /// <summary>Steps of the networks in a second.</summary>
    private const int StepsASecond = 10;
    /// <summary>Scuttles in the coal box every morning, and those a fire takes to be kept in overnight.</summary>
    public const int CoalAtDawn = 90, Banked = 2;
    /// <summary>What the boiler holds on the first morning, of 1600, and how warm it is; and how far the damper is open for a fire that is only kept in.</summary>
    private const int WaterAtFirst = 1000, WarmAtFirst = 85, BankedOpening = 100;
    /// <summary>Written on what came with the works: it is not the player's to sell.</summary>
    private const string Given = "given";
    public static readonly Reason BelongsToTheWorks = new("this belongs to the works");

    private readonly List<Customer> _customers;
    private readonly HashSet<string> _drawings = new();
    private long _netTick;
    private int _steps;
    private NetworkHeatBooks _atDawn;
    private long _heaterAtDawn;

    public SteamGame(string level = "steam-yard")
    {
        LevelName = level;
        Level = SteamLevel.Read(level);
        var map = LevelReader.Read(SteamLevel.Resource(Level.Map), new LevelReadOptions
        {
            SourceName = Level.Map, Materials = MaterialTables.CreateFlammable(), NewWorld = materials => new World(materials, SteamDefs.Entities()),
        });
        Sim = new Simulation(map.World);
        Things = Level.Things.ToDictionary(t => t.Name);
        SteamDefs.AddTo(Sim, Level, name => Things.TryGetValue(name, out var thing) ? thing.Cost : null);
        SetUpFaults();
        SetUpErrands();
        Purse = new Purse { Cents = (long)Math.Round(Level.Purse * 100), Limit = (long)Math.Round(Level.Limit * 100) };
        Sim.Building.Funds = Purse;
        Sim.Building.Unlocked = (_, def) => IsUnlocked(def.Name);
        Sim.Building.Built += (_, thing) => { _sets = default; ComesCold(thing); };
        Sim.Building.TakenDown += (_, _) => _sets = default;
        Sim.Building.TakeDownRule = (_, thing) => thing.Entity is { } e && e.Get(Given).AsBool ? BelongsToTheWorks : Reason.None;
        if (LevelPlant.Spawn(Sim, map, (_, e) => e.Set(Given, true), LevelMovers.Register(new(), Sim)) is { Count: > 0 } left) throw new InvalidDataException($"{Level.Map}: nobody knows what a {left[0].Type} is");
        _customers = Level.Customers.Select(c => new Customer(c, Level.Offers.First(o => o.Customer == c.Name))).ToList();
        foreach (var c in _customers)
        {
            var thing = Sim.Entities.Spawn(c.Def.Type, c.Def.Cell, c.Def.Turn) ?? throw new InvalidDataException($"{level}: '{c.Name}' does not fit at {c.Def.At}");
            thing.Set(InstrumentKeys.Name, c.Name);
            thing.Set(Given, true);
            c.Signed = c.Offer.Signed;
        }
        // The fire was kept in overnight: the water is warm, and there is a little coal on the grate.
        if (World.Markers.TryGet("boiler", out var warm)) Sim.Networks.Put(warm.Cell, Sim.Networks.Catalog.KindId("boiler"), PlantKit.Water, WaterAtFirst, WarmAtFirst);
        if (Find("fire") is { } fire)
        {
            Sim.Machines.Put(fire, World.EntityDefs["coal"], 1);
            Sim.Machines.Of(fire)!.Node!.Opening = BankedOpening;
        }
        Clock.SetRate(ClockRate);
        Clock.SetTime(1, _customers.Where(c => c.Signed).Min(c => c.Def.Hours[0].From));
        Clock.Paused = true; // until the first steam arrives; nobody is late on their first morning
        Sim.Networks.Alarm += Tell;
        Sim.Networks.SegmentDestroyed += Tear;
        _atDawn = Sim.Networks.HeatBooks;
        SetUpSaving();
    }

    public string LevelName { get; }
    public SteamLevel Level { get; }
    public Simulation Sim { get; }
    public World World => Sim.World;
    public ScenarioClock Clock => Sim.Scenario.Clock;
    public int Day => Clock.Day;
    public SteamPhase Phase { get; private set; }
    public Purse Purse { get; }
    public IReadOnlyDictionary<string, ThingDef> Things { get; }
    public IReadOnlyList<Customer> Customers => _customers;
    /// <summary>All customers of the goal were served well for a whole day. One may go on playing.</summary>
    public bool Done { get; private set; }
    /// <summary>The town has helped once; it does not do so again.</summary>
    public bool Helped { get; private set; }

    /// <summary>Told when a step or an action is whole.</summary>
    public event Action<SteamNews>? News;
    /// <summary>A customer has just paid so many cents.</summary>
    public event Action<Customer, long>? Paid;
    /// <summary>A rush went well: for whom, and how many hundredths of a crown it brought.</summary>
    public event Action<Customer, long>? RushDone;

    public Customer Of(CustomerDef def) => _customers.First(c => c.Def == def);
    public Customer Customer(string name) => _customers.FirstOrDefault(c => c.Name == name) ?? throw new KeyNotFoundException($"There is no customer '{name}'");
    /// <summary>A thing by the name the level or the player gave it.</summary>
    public Entity? Find(string name) => Sim.Entities.All.FirstOrDefault(e => e.Get(InstrumentKeys.Name).AsText == name);
    public IEnumerable<Machine> Of(string type) => Sim.Machines.All.Where(m => m.Entity is { Placement: EntityPlacement.Cells } e && e.Def.Name == type);

    private void Say(string text, Int3? where = null, bool bad = false, bool calls = false, bool great = false) => News?.Invoke(new(text, where, bad, calls, great));

    /// <summary>What the page of the day remembers of what happened, with the time.</summary>
    private readonly List<string> _notes = [];
    private const string ThreadsStrained = "The threads strained for the first time today";
    private const int MostNotes = 14;

    /// <summary>Said, and kept for the page of the day.</summary>
    private void Record(string text, Int3? where = null, bool bad = false) => Record(text, where, bad, false);
    private void Record(string text, Int3? where, bool bad, bool great)
    {
        if (_notes.Count < MostNotes || great) _notes.Add($"{Clock.TimeText}  {text}");
        Say(text, where, bad, great: great);
    }

    /// <summary>When the last customer of today shuts, and with that the day ends.</summary>
    public int Closing => _customers.Where(c => c.Signed && !c.Away).Select(c => c.Def.Hours[^1].To).DefaultIfEmpty(Dawn + 3600).Max();

    // ---- one step ----

    /// <summary>One tick, 1/60 s. Nothing moves while the page of the day is open.</summary>
    public void Step()
    {
        if (Phase != SteamPhase.Day) return;
        if (_steps == 0) Second();
        Sim.Step();
        if (Sim.Networks.Tick != _netTick)
        {
            _netTick = Sim.Networks.Tick;
            WarmFeed();
            foreach (var c in _customers)
            {
                if (!c.Open || c.Away || NodeOf(c) is not { } node) continue;
                int wants = WantsNow(c);
                c.Wanted += wants;
                c.Got += node.LastCycles;
            }
            if (++_steps >= StepsASecond)
            {
                _steps = 0;
                foreach (var c in _customers)
                {
                    if (c.Ties > 0) c.Ties--;
                    Reckon(c);
                }
                MindStock();
                WarmUp();
                WatchGlasses();
            }
        }
        if (_waiting != null && Sim.Tick % 6 == 0) PlaceWaiting();
        if (_errands.Count > 0 && Sim.Tick % 6 == 0) RunErrands();
        if (Clock.TimeOfDay >= Closing) EndDay();
    }

    /// <summary>A heater gets the exhaust of the engine it sits on.</summary>
    private void WarmFeed()
    {
        foreach (var heater in Sim.Machines.All)
            if (heater.Entity is { Placement: EntityPlacement.Cells } e && e.Def.Name == SteamDefs.Heater && heater.Node is { } node && EngineUnder(e.Cell) is { Node: { LastCycles: > 0 } engine })
                node.Add(0, engine.LastCycles * engine.Def.Ports[2].Amount);
    }

    /// <summary>The engine whose exhaust comes out in this cell.</summary>
    public Machine? EngineUnder(Int3 cell) => World.Entities.At(cell + Int3.Down).Where(e => e.Def.Name is SteamDefs.SmallEngine or SteamDefs.NewEngine).Select(Sim.Machines.Of).FirstOrDefault();

    /// <summary>At the beginning of each second: who is open, and what they ask for.</summary>
    private void Second()
    {
        HurryAlong();
        List<Customer> opened = [], shut = [];
        foreach (var c in _customers)
        {
            bool was = c.Open;
            c.Open = c.Signed && c.Def.OpenAt(Clock.TimeOfDay);
            if (!c.Open) c.Steadily = 0; // what stands still cannot break
            if (was != c.Open && !c.Away) (c.Open ? opened : shut).Add(c);
            if (NodeOf(c) is not { } node) continue;
            node.Throttle = node.Def.MaxCycles; // a save has the one of its day, when the largest wish may have been a smaller one
            node.Opening = c.Open && !c.Idles && !c.Away ? 1000 * WantsNow(c) / node.Def.MaxCycles : 0; // the node rounds up
        }
        // Nothing is said of the end of a day, whose page says it, nor of what the player has only just signed.
        if (shut.Count > 0 && _customers.Any(c => c.Signed && !c.Away && c.Def.Hours[^1].To > Clock.TimeOfDay))
            Say($"{Names(shut)} shut{(shut.Count == 1 ? "s" : "")}{(shut.All(c => c.Def.Hours.Any(h => h.From > Clock.TimeOfDay)) ? " for noon" : "")}. Less steam is wanted now, and the fire does not know it.", shut[0].Def.Cell);
        opened.RemoveAll(c => c.Def.Hours.All(h => Clock.TimeOfDay - h.From > ClockRate * 2));
        if (opened.Count > 0 && !Clock.Paused) Say($"{Names(opened)} open{(opened.Count == 1 ? "s" : "")}.", opened[0].Def.Cell);
        TendFires();
        Watch();
        foreach (var fire in Of("firebox"))
        {
            bool burns = CoalOn(fire.Entity!) > 0;
            if (burns) (_burnt[fire.Id], _whereTo[fire.Id]) = (Sim.Tick, StokerIsAway);
            if (!burns && _burnt.TryGetValue(fire.Id, out long last) && (_workers.Count == 0 || Sim.Tick - last >= ColdFire))
            {
                _burnt.Remove(fire.Id);
                // With a stoker it is no task for the player, but what it costs to have sent the stoker elsewhere.
                if (_workers.Count == 0) Record("The last coal has burnt, and the boiler lives on what heat it still holds. Put coal on.", fire.Entity!.Cell, true);
                else Record($"A fire has burnt down: {(_whereTo.GetValueOrDefault(fire.Id, "") is { Length: > 0 } busy ? $"{Stoker} was {busy}" : "nobody was there to stoke")}. {Stoker} puts coal on as soon as there is time.", fire.Entity!.Cell);
            }
        }
    }

    private const string WithTheOil = "away with the oil can", OnAnErrand = "on another errand";
    /// <summary>What the only stoker is doing instead of stoking; "" if nothing, or if there are two of them.</summary>
    private string StokerIsAway => _workers.Count != 1 || _errands.Count == 0 ? "" : _errands.Any(e => e.Fault == Bearing) ? WithTheOil : OnAnErrand;
    /// <summary>The same for each fire, as it was when it was last seen burning: what they were sent for later has nothing to do with it.</summary>
    private readonly Dictionary<int, string> _whereTo = new();
    /// <summary>When each fire was last seen burning, only to tell when one goes out.</summary>
    private readonly Dictionary<int, long> _burnt = new();
    /// <summary>With a stoker, a fire that is out for a moment between two buckets is not spoken of.</summary>
    private const int ColdFire = 4 * 60;

    private static string Names(IReadOnlyList<Customer> list) => string.Join(" and ", list.Select((c, i) => i == 0 ? c.Def.Title : c.Def.Title.ToLowerInvariant()));

    private NetworkNode? NodeOf(Customer c)
    {
        if (c.Node != null && c.Thing is { Alive: true }) return c.Node;
        Sim.Networks.LoadPendingState();
        c.Thing = Find(c.Name);
        return c.Node = c.Thing == null ? null : Sim.Machines.Of(c.Thing)?.Node;
    }

    /// <summary>A second is over: what was delivered is paid for, if it was at least half of what was wanted, and remembered.</summary>
    private void Reckon(Customer c)
    {
        var (wanted, got) = (c.Wanted, c.Got);
        c.Wanted = c.Got = 0;
        if (wanted == 0) return;
        if (Clock.Paused)
        {
            if (got == 0) return;
            Clock.Paused = false;
            Say($"{c.Def.Title}: the shaft turns! The day begins.", c.Def.Cell);
        }
        MindThreads(c);
        var rush = WishOf(c) is { State: RushState.On } wish ? wish : null;
        if (rush != null)
        {
            (rush.Wanted, rush.Got) = (rush.Wanted + wanted, rush.Got + got);
            rush.Dry |= Glasses.Any(g => g < 250); // from there on the pump cannot keep up, and a fire is kept low for it
            if (rush.Dry && Pressure < GoodNeedle && got * 1000 < wanted * 900) rush.Parched++;
            if (c.Bare) rush.Bare++;
            if (got * 1000 < wanted * 900) (rush.Short, rush.Off, rush.Weak, rush.Dragged, rush.Slowest) = (rush.Short + 1, rush.Off + (c.CutOff ? 1 : 0), rush.Weak + (Pressure < GoodNeedle ? 1 : 0), rush.Dragged + (Ails().Any(a => a.Fault.Name == Bearing && a.Fault.Stage >= FaultStage.Seen) ? 1 : 0), Math.Min(rush.Slowest, ShaftTurns));
        }
        // The day is judged by what they want every day; what a rush asks beyond that is judged by itself.
        long usual = rush != null ? wanted * c.Def.Wants / WantsNow(c) : wanted;
        c.WantedToday += usual;
        c.GotToday += Math.Min(got, usual);
        // Over three seconds, so that a pump stroke or an engine that comes and goes does not flicker.
        c.Share = (int)((c.Share * 2 + Math.Min(1000, got * 1000 / wanted)) / 3);
        if (c.Share >= Steam.Customer.Half)
        {
            // In cents times units, so that nothing is lost by rounding.
            c.Unpaid += got * (long)Math.Round(c.Def.Price * 100 * (rush?.Def.Pays ?? 1));
            long cents = c.Unpaid / c.Def.Per;
            if (cents > 0)
            {
                c.Unpaid -= cents * c.Def.Per;
                c.CentsToday += cents;
                Purse.Book(Entry.Sold, cents);
                Paid?.Invoke(c, cents);
            }
        }
        if (c.Share >= Steam.Customer.Enough)
        {
            bool offered = _customers.Any(IsOffered);
            c.Served++;
            c.Waits = 0;
            c.BadFor = 0;
            if (++c.MoodFor >= 6) (c.MoodFor, c.Mood) = (0, Math.Min(100, c.Mood + 1));
            if (!offered && _customers.FirstOrDefault(IsOffered) is { } next) Say($"{next.Def.Title}: they would like to sign as well.", next.Def.Cell, calls: true);
        }
        else if (c.Waits > 0) { c.Waits--; return; }
        else if (++c.MoodFor >= (c.Share >= Steam.Customer.Half ? 4 : 2)) (c.MoodFor, c.Mood) = (0, Math.Max(0, c.Mood - 1));
        if (c.Share >= Steam.Customer.Half || c.Idles) { c.BadFor = 0; return; }
        if (++c.BadFor < Steam.Customer.Patience) return;
        c.BadFor = 0;
        if (++c.Complaints < Steam.Customer.TooMany) { Say($"{c.Def.Title}: they complain. Hardly anything arrives.", c.Def.Cell, true); return; }
        c.Away = true;
        Record($"{c.Def.Title}: they have had enough for today.", c.Def.Cell, true);
    }

    /// <summary>Turns a minute of the line shaft, as the customers have them.</summary>
    public int ShaftTurns => _customers.Select(NodeOf).FirstOrDefault(n => n != null) is { } node ? Math.Max(0, Sim.Networks.Reading(node, 0)) : 0;
    /// <summary>Do threads run on a shaft that is too slow for them? They hold for some seconds more: time enough to cut a floor off.</summary>
    public bool ThreadsStrain => Phase == SteamPhase.Day && _customers.Any(c => c.Spins && c.Open && !c.Away && !c.Idles && ShaftTurns < c.Breaks);

    /// <summary>
    /// Threads run once the shaft has had its full speed for some seconds. If it then sags under what they can bear they strain, and after a while they break: then the
    /// floor stands until they are tied again, and with it what it pays, its good day and what it was promised. A shaft that all but stops gives them no time.
    /// </summary>
    private void MindThreads(Customer c)
    {
        if (c.Def.Thread <= 0 || c.Node is not { } node) return;
        if (c.Idles || c.Away) { c.Steadily = 0; return; }
        const int full = Steam.Customer.Steady + Steam.Customer.Holds;
        int turns = Math.Max(0, Sim.Networks.Reading(node, 0));
        if (!c.Spins)
        {
            c.Steadily = turns >= c.Def.From * 4 / 3 ? c.Steadily + 1 : 0;
            if (c.Spins) c.Steadily = full;
            return;
        }
        int before = c.Steadily;
        c.Steadily = turns >= c.Breaks ? Math.Min(full, c.Steadily + 1) : c.Steadily - (turns >= c.Def.From ? 1 : 4);
        // Said once for all floors, a moment after it begins: a shaft that only grazes the red line is no news. It also ends the fast time.
        if (before > full - 2 && c.Steadily <= full - 2 && _customers.TakeWhile(o => o != c).All(o => !o.Spins || o.Steadily > full - 2))
        {
            Say($"The threads strain! The shaft makes only {turns} turns.", c.Def.Cell, bad: true);
            if (_notes.Count < MostNotes && !_notes.Any(n => n.Contains(ThreadsStrained))) _notes.Add($"{Clock.TimeText}  {ThreadsStrained}, at {turns} turns.");
        }
        if (c.Steadily > Steam.Customer.Steady) return;
        c.Steadily = 0;
        c.Broken++;
        c.Ties = c.Def.Thread * 60 / ClockRate;
        Record($"{c.Def.Title}: the shaft sagged and {ThreadsBroke}. The floor stands until {TiedAt(c)}.", c.Def.Cell, true);
    }

    private const string ThreadsBroke = "the threads broke";

    /// <summary>When a floor that ties its threads runs again, as on the clock.</summary>
    public string TiedAt(Customer c) => ScenarioClock.FormatTime((Clock.TimeOfDay + c.Ties * ClockRate + 59) / 60 * 60);

    /// <summary>Did threads of theirs break since then today? The page of the day knows.</summary>
    private bool BrokeSince(Customer c, string from) => _notes.Any(n => n.Contains($"{c.Def.Title}: ") && n.Contains(ThreadsBroke) && string.CompareOrdinal(n[..5], from) >= 0);

    private void Tell(NetworkAlarm alarm)
    {
        string kind = Sim.Networks.Catalog.Kinds[alarm.Kind].Name.Replace('_', ' ');
        if (alarm.What == NetworkAlarmKind.Burst) TellBurst(alarm, kind);
        else if (alarm.What == NetworkAlarmKind.Dry) Say($"The {(kind == "boiler" ? BoilerName(alarm.Cell) : kind)} is running dry. Shut the damper and open the pump all the way.", alarm.Cell, true);
        else if (alarm.What == NetworkAlarmKind.Creaking) Say(kind != "boiler" ? $"The {kind} creaks. It cannot stand this for long." : $"The {BoilerName(alarm.Cell)} creaks. {(alarm.Value < 1000 && Sim.Networks.StateAt(alarm.Cell, alarm.Kind).Dry ? "Its plates are getting hot: it bursts within the hour if it stays dry" : "It cannot stand this for long")}.", alarm.Cell, true);
    }

    // ---- the evening ----

    /// <summary>What a scuttle costs: less with a store, into which it is tipped by the wagon.</summary>
    public double ScuttleCosts => Level.Wagon > 0 && Of(SteamDefs.CoalStore).Any(m => !m.Broken) ? Level.Wagon : Level.Scuttle;

    /// <summary>Cents that a store saves on a bill for coal of so many.</summary>
    public long StoreSaved(long bill) => (long)Math.Round(Math.Abs(bill) * (Level.Scuttle / ScuttleCosts - 1));

    /// <summary>What will be asked for tonight as things stand: the coal burnt so far, wages and rent, in cents.</summary>
    public long DueTonight => Phase != SteamPhase.Day ? 0 : (long)Math.Round((Math.Max(0, CoalAtDawn - (Find("coal") is { } box ? Sim.Machines.CountOf(box, World.EntityDefs["coal"]) : 0)) * ScuttleCosts
        + Level.Rent + _workers.Count(w => w.Since < Day) * Level.Wage) * 100);

    private void EndDay()
    {
        var box = Find("coal")!;
        var coal = World.EntityDefs["coal"];
        int banked = Banked * Of("firebox").Count(m => m.Runs), missing = CoalAtDawn - Sim.Machines.CountOf(box, coal);
        Sim.Machines.Put(box, coal, Math.Max(0, missing));
        Purse.Book(Entry.Coal, -(long)Math.Round((Math.Max(0, missing) + banked) * ScuttleCosts * 100));
        Purse.Book(Entry.Rent, -(long)Math.Round(Level.Rent * 100));
        Purse.Book(Entry.Wages, -(long)Math.Round(_workers.Count(w => w.Since < Day) * Level.Wage * 100));
        Praised |= _customers.Count(c => c.GoodDay) >= Level.Goal;
        Done |= Level.Order == null ? Praised : OrderIsKept;
        Phase = SteamPhase.Night;
        if (Purse.Cents >= -Purse.Limit) return;
        if (Helped)
        {
            Phase = SteamPhase.Lost;
            return;
        }
        Helped = true;
        Purse.Owed = -Purse.Cents;
        Purse.Book(Entry.Town, -Purse.Cents);
    }

    /// <summary>What the day has been so far. It is made of what is kept anyway, whenever somebody looks: so it also has what is bought in the evening, and is the same after a load.</summary>
    public DayPage Page => PageNow();

    private DayPage PageNow()
    {
        var now = Sim.Networks.HeatBooks;
        // What the heater wins back is heat of coal that was counted already.
        long back = (Of(SteamDefs.Heater).Sum(m => m.Node!.TotalCycles) - _heaterAtDawn) * SteamDefs.HeaterGives * 256;
        long fired = now.Fired - _atDawn.Fired - back, worked = now.Worked - _atDawn.Worked, rooms = now.ToRooms - _atDawn.ToRooms, vented = now.Vented - _atDawn.Vented - back;
        return new(Day,
            _customers.Where(c => c.WantedToday > 0).Select(c => (c.Def.Title, c.CentsToday, (int)(c.GotToday * 1000 / c.WantedToday))).ToList(),
            Enum.GetValues<Entry>().Where(e => e != Entry.Sold && Purse.Today(e) != 0).Select(e => (e, Purse.Today(e))).ToList(),
            [("into work", worked), ("into the walls and the yard", Math.Max(0, rooms)), ("into the air with the exhaust", Math.Max(0, vented))], fired, [.. _notes]);
    }

    /// <summary>On to the next day. The night itself is not lived through: the fires are kept in and paid for.</summary>
    public bool NextMorning()
    {
        if (Phase != SteamPhase.Night) return false;
        Clock.JumpTo(Day + 1, Dawn);
        foreach (var c in _customers) c.NewDay();
        Purse.NewDay();
        _notes.Clear();
        _wishes.Clear();
        _atDawn = Sim.Networks.HeatBooks;
        _heaterAtDawn = Of(SteamDefs.Heater).Sum(m => m.Node!.TotalCycles);
        Phase = SteamPhase.Day;
        return true;
    }
}

/// <summary>The page of the day.</summary>
/// <param name="Sold">Each customer, what they paid in cents, and how much of what they wanted they got, 0 to 1000.</param>
/// <param name="Spent">What else came and went, in cents.</param>
/// <param name="Notes">What happened, with the time before it.</param>
/// <param name="Heat">Where the heat of the coal went, in the fine units of the books.</param>
public sealed record DayPage(int Day, IReadOnlyList<(string Title, long Cents, int Share)> Sold, IReadOnlyList<(Entry What, long Cents)> Spent, IReadOnlyList<(string Where, long Heat)> Heat, long Fired, IReadOnlyList<string> Notes)
{
    /// <summary>What share of all that went somewhere went there, in percent; together they are 100. (On a day without a fire the boiler gives what it still had.)</summary>
    public int Percent(int i) => UpTo(i + 1) - UpTo(i);
    private int UpTo(int i) => Heat.Sum(h => h.Heat) is > 0 and var all ? (int)((Heat.Take(i).Sum(h => h.Heat) * 100 + all / 2) / all) : 0;
}
