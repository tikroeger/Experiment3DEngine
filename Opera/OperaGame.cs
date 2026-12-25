using Sim;
using Sim.Ai;
using Sim.Levels;

namespace Opera;

public sealed record OperaOptions
{
    /// <summary>What It is out for each evening, what it is bound to, and every chance after that.</summary>
    public ulong Seed { get; init; } = 7;
    /// <summary>False: It never leaves what it is bound to. For looking at the house alone.</summary>
    public bool Haunted { get; init; } = true;
}

public enum Phase : byte
{
    /// <summary>The morning: time stands still, one builds.</summary>
    Building,
    /// <summary>The evening.</summary>
    Show,
    /// <summary>The evening is over; its bill lies on the table.</summary>
    Bill,
    /// <summary>Won or lost.</summary>
    Over,
}

public enum Ending : byte { None, Broke, SingerGone, Chandelier, SeasonSaved, LaidToRest }

/// <summary>
/// A haunted opera house. Something lives in it, and it can only act where nobody is looking. In the morning one builds: seats, lamps, mirrors,
/// posts for ushers. In the evening the guests look at the stage, and It looks for what they do not see. All the rules of the game,
/// without anything that draws.
///
/// The house is <c>Levels/opera-house.level</c>. Building is in OperaGame.Build.cs, the evening in OperaGame.Show.cs, who can be sent
/// about in OperaGame.Hands.cs, It in OperaGame.It.cs, the bill in OperaGame.Money.cs.
/// </summary>
public sealed partial class OperaGame
{
    public const byte Ambient = 12;
    public const int Width = 32, Depth = 30, FloorCells = Width * Depth, FloorY = 1;
    public const int TicksPerSecond = 60;

    /// <summary>Eyes of the audience: they look at something, and see little beside it.</summary>
    public static readonly SenseConfig GuestEyes = new() { FovRadians = 100 * Math.PI / 180, ViewRange = 26, ProximityRange = 1.5, MinLight = 46 };
    /// <summary>Eyes of those who are paid for looking.</summary>
    public static readonly SenseConfig StaffEyes = new() { FovRadians = 130 * Math.PI / 180, ViewRange = 13, ProximityRange = 2.2, MinLight = 34 };
    private static readonly NpcArchetype GuestKind = new() { Name = "guest", Senses = GuestEyes }, StaffKind = new() { Name = "staff", Senses = StaffEyes };

    /// <summary>Where the patron's party sits.</summary>
    public static readonly IReadOnlyList<Int3> BoxSeats = [new(7, 1, 14), new(7, 1, 15), new(7, 1, 16)];

    private readonly bool _haunted;
    private readonly bool[] _inside = new bool[FloorCells];

    public OperaGame(OperaOptions? options = null)
    {
        options ??= new();
        _haunted = options.Haunted;
        var level = LevelReader.Read(Resource("opera-house.level"), new LevelReadOptions
        {
            SourceName = "opera-house.level",
            NewWorld = materials => new World(materials, OperaDefs.Entities()),
        });
        Sim = new Simulation(level.World) { AllySpacing = false };
        Sim.Lights.Ambient = Ambient;
        LevelEntities.Spawn(level);
        for (int i = 0; i < FloorCells; i++) _inside[i] = Rooms.Any(zone => World.Zones.Contains(zone, FloorCell(i)));

        Npcs = Sim.EnableNpcs(options.Seed);
        Npcs.Register(GuestKind);
        Npcs.Register(StaffKind);
        SetUpHands();
        SetUpIt();
        SetUpBuilding();
        _forecast = new Forecast(this);
        World.Entities.BlockingChanged += _ => ForgetViews();
        World.Changed += _ => ForgetViews();
        World.Entities.Changed += _ => _stale = true;
        World.Reloaded += ForgetViews;
        SetUpSaving();
        SetUpSeason(options.Seed);
        // The evening belongs to the engine's step, so that whoever saves because of its news gets a whole tick (Simulation.AtSavePoint).
        Sim.AddSystem("opera.show", StepPhase.AfterAgents, 10, _ =>
        {
            if (Phase == Phase.Show) StepShow();
        });
    }

    private static string Resource(string name)
    {
        using var stream = typeof(OperaGame).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"{name} is missing from the library");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public Simulation Sim { get; }
    public World World => Sim.World;
    public NpcDirector Npcs { get; }
    public ulong Seed { get; private set; }
    public Phase Phase { get; private set; }
    public Ending Ending { get; private set; }
    public bool Over => Phase == Phase.Over;
    public bool Won => Ending is Ending.SeasonSaved or Ending.LaidToRest;

    /// <summary>The evening, from 0.</summary>
    public int EveningIndex { get; private set; }
    public Evening Tonight => Evening.All[EveningIndex];
    public int Money { get; private set; }
    /// <summary>What the town thinks of the house, 0 to 100.</summary>
    public int Reputation { get; private set; }

    /// <summary>
    /// Something has happened that the player should hear of. It is told in the middle of a tick: whoever saves because of it does
    /// it with <see cref="Simulation.AtSavePoint"/>.
    /// </summary>
    public event Action<OperaNews>? News;
    private void Tell(NewsKind kind, string text, Int3? cell = null, Why? why = null) => News?.Invoke(new(kind, text, cell, why));

    /// <summary>One tick, 1/60 s. Time passes only during the show.</summary>
    public void Step()
    {
        if (Phase == Phase.Show) Sim.Step();
    }

    // ---- places ----

    /// <summary>The rooms, which are zones of the level.</summary>
    public static readonly IReadOnlyList<string> Rooms = ["hall", "box", "stage", "trap", "west_wing", "east_wing", "backstage", "dressing", "meters", "store", "west_side", "east_side", "foyer"];

    public static Int3 FloorCell(int index) => new(index % Width, FloorY, index / Width);
    /// <summary>The place of a cell in lists of the floor, -1 if it is not on it.</summary>
    public static int FloorIndex(Int3 cell) => cell is { Y: FloorY, X: >= 0 and < Width, Z: >= 0 and < Depth } ? cell.Z * Width + cell.X : -1;
    public bool IsInside(Int3 cell) => FloorIndex(cell) is >= 0 and var i && _inside[i];
    public string RoomAt(Int3 cell) => Rooms.FirstOrDefault(z => World.Zones.Contains(z, cell)) is { } name ? World.Zones[name].Data.Text("label") ?? name : "outside";

    /// <summary>What the audience looks at: the middle of the stage.</summary>
    public static readonly (double X, double Z) Focus = (16, 10);
    internal static double Heading(double fromX, double fromZ, double toX, double toZ) => Math.Atan2(toX - fromX, toZ - fromZ);
    public static double ToStage(Int3 cell) => Heading(cell.X + 0.5, cell.Z + 0.5, Focus.X, Focus.Z);
    /// <summary>The way somebody at a post looks, from the quarter turns of the post: 0 south, 1 east, 2 north, 3 west, as a model of it is turned.</summary>
    public static double FacingOf(int rotation) => Facing.ToRadians((540 - 90 * (rotation & 3)) % 360);
    public static int RowOf(Int3 seat) => seat.Z - 14;

    private static bool IsHere(Agent a) => !a.TakenOut && !a.Gone;

    private Int3 Marker(string name) => World.Markers[name].Cell;

    // ---- the things it can lay hands on ----

    private readonly Dictionary<string, int> _things = new(), _relics = new();

    private void FindThings()
    {
        _things.Clear();
        _relics.Clear();
        foreach (var e in World.Entities.All)
        {
            if (e.Get(OperaKeys.Thing).AsText is { Length: > 0 } thing) _things[thing] = e.Id;
            if (e.Get(OperaKeys.Relic).AsText is { Length: > 0 } relic) _relics[relic] = e.Id;
        }
    }

    public Entity? ThingOf(string key) => _things.TryGetValue(key, out int id) ? World.Entities.Get(id) : null;
    public Entity RelicOf(string key) => World.Entities.Get(_relics[key])!;
    public string? KeyOf(Entity e) => e.Get(OperaKeys.Thing).AsText is { Length: > 0 } key ? key : null;

    /// <summary>Where a thing is; the singer is where she is, and in the morning in her room.</summary>
    public Int3 PlaceOf(string key) => key != Weak.Singer ? ThingOf(key)!.Cell : Phase == Phase.Building ? Marker("singer_room") : Singer.Cell;

    /// <summary>The things that are in play this evening, those of what it may be out for.</summary>
    public IEnumerable<string> InPlay => Weak.All.Select(w => w.Key).Where(k => Suspected.Any(p => Plot.Of(p).Things.Contains(k)));

    public bool IsBroken(string key) => key == Weak.Singer ? _singerScared : ThingOf(key)!.Get(OperaKeys.Broken).AsBool;

    private void SetBroken(string key, bool broken)
    {
        if (key == Weak.Singer) _singerScared = broken;
        else ThingOf(key)!.Set(OperaKeys.Broken, broken);
    }

    // ---- mirrors ----

    private IReadOnlyList<Glass>? _mirrors;

    public IReadOnlyList<Glass> Mirrors() => _mirrors ??= World.Entities.All.Select(Glass.Of).OfType<Glass>().ToArray();

    /// <summary>
    /// The one rule everything hangs on: does this person see that place now? The engine's rule of sight, and mirrors on top of it.
    /// </summary>
    public bool Sees(Agent who, Int3 cell)
    {
        if (Sim.Sight.Sees(who, cell)) return true;
        var mirrors = Mirrors();
        if (mirrors.Count == 0 || !IsHere(who)) return false;
        var eye = Eye.Of(Sim, who);
        if (Sim.Lights.LightAt(cell) < eye.With.MinLight) return false;
        for (int i = 0; i < mirrors.Count; i++) if (Looking.Reflects(World, eye, mirrors[i], cell)) return true;
        return false;
    }

    // ---- the forecast ----

    private readonly Forecast _forecast;
    private bool _stale = true;

    private void ForgetViews()
    {
        _forecast.ForgetViews();
        _mirrors = null;
        _stale = true;
    }

    /// <summary>What will be seen this evening as the house stands now.</summary>
    public Forecast Forecast
    {
        get
        {
            // During the show it stays what it was when the doors opened.
            if (!_stale || Phase == Phase.Show && _forecast.Version > 0) return _forecast;
            _mirrors = null;
            _stale = false;
            _forecast.Refresh(HouseLight, Expected(), PatronHere, Posts().Select(p => (p.Cell, FacingOf(p.Rotation))));
            return _forecast;
        }
    }
}

public enum NewsKind : byte { Act, Cue, CueDone, Sign, Deed, Mended, DrivenOff, Noise, Glimpse, Fled, Trouble, Looms, Averted, Happened, Rested, Info }

/// <summary>Something that has happened, with where, and for a deed why nobody saw it.</summary>
public sealed record OperaNews(NewsKind Kind, string Text, Int3? Cell, Why? Why);

/// <summary>Why It could act: whose view was missing, for the picture that shows it.</summary>
/// <param name="Text">In a sentence.</param>
/// <param name="Cell">Where it happened.</param>
/// <param name="Lookers">Who would have seen it, with what kept them from it.</param>
public sealed record Why(string Text, Int3 Cell, IReadOnlyList<Missed> Lookers);

public enum MissedBy : byte { TooDark, TurnedAway, Elsewhere }

public readonly record struct Missed(int AgentId, Vec3d Eye, MissedBy By);
