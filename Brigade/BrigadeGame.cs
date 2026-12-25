using Sim;
using Sim.Levels;
using Sim.Rules;

namespace Brigade;

/// <summary>Which call to go to; the defaults are the middle one.</summary>
public sealed record BrigadeOptions
{
    public string Call { get; init; } = "middle";
    /// <summary>What makes one night different from the next, see <see cref="CallSetup"/>.</summary>
    public ulong Seed { get; init; } = 7;
    /// <summary>Tests of single things are easier without anybody at home, or without a fire.</summary>
    public bool Residents { get; init; } = true;
    public bool Fire { get; init; } = true;
}

/// <summary>Something to tell the player, with the place it is about.</summary>
public readonly record struct Notice(long Tick, string Text, Int3 At, bool Bad);

/// <summary>
/// "Hold the Stairs": a fire brigade of four at a tenement that burns. The rules of the game, without
/// anything that draws or listens to a mouse.
///
/// The drama is the engine's: fire, smoke, water, falling floors. The game says how it is with the people
/// in the middle of it. One file for each question:
///   Danger   how bad a place is, what is about to come down, who falls
///   Route    which way somebody goes, given how bad places are
///   Walk     how they get there: one cell after the other, and doors
///   Orders   what the player can tell the crew, and how it is done
///   Hose     the hose, the nozzle, the water
///   Body     breath and health
///   House    what the residents do by themselves, who sees and hears whom
///   End      when it is over and what it was worth
///   Story    what will be told about it afterwards
///   Save     saving and loading
/// </summary>
public sealed partial class BrigadeGame
{
    private readonly List<Person> _people = new();
    private readonly List<Notice> _notices = new();
    private readonly Dictionary<string, Entity> _named = new();

    public BrigadeGame(BrigadeOptions? options = null) : this(options, forSave: false) { }

    /// <param name="forSave">A save is read into it next: then it need not burn first until the engine comes.</param>
    private BrigadeGame(BrigadeOptions? options, bool forSave)
    {
        Options = options ?? new();
        Book = CallBook.Load();
        Call = Book.Find(Options.Call);
        var level = LevelReader.Read(Resource(Call.Level), new LevelReadOptions
        {
            SourceName = Call.Level,
            Materials = BrigadeDefs.Materials(),
            NewWorld = materials => new World(materials, BrigadeDefs.Entities()),
            Prefabs = name => Resource(name + ".level"),
        });
        Sim = new Simulation(level.World) { AllySpacing = false }; // rescuers and rescued pass each other on narrow stairs
        if (LevelEntities.Spawn(level) is { Count: > 0 } unknown) throw new InvalidDataException($"{Call.Level}: there is no such thing as {unknown[0]}");
        Sim.Structure.Enabled = true;
        Sim.Structure.CollapseDelay = 30; // three seconds of creaking
        Rules = new RulesKit(Sim, Options.Seed);
        House = World.Zones["house"].Bounds;
        NameThings();
        SetUpDanger();
        Setup = CallSetup.Draw(Call, Book, Rules.Chance.Stream("setup"));
        PlaceHydrant();
        SetUpDoors();
        SetUpEnd();
        if (Options.Fire && !forSave) LightFires();
        if (Options.Fire) _began = Call.Burning * Simulation.MaterialInterval * 10L;
        SetUpPeople();
        SetUpHose();
        Sim.AddSystem("brigade people", StepPhase.AfterAgents, 100, info => { if (info.TimeAdvances) MovePeople(); });
        Sim.AddSystem("brigade world", StepPhase.AfterWorld, 100, info => { if (info.TimeAdvances) StepWorld(); });
        SetUpSaving();
        LookAround();
    }

    internal static string Resource(string name)
    {
        using var stream = typeof(BrigadeGame).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} is missing from the library");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public BrigadeOptions Options { get; }
    public CallBook Book { get; }
    public CallDef Call { get; }
    public CallSetup Setup { get; private set; }
    public Simulation Sim { get; }
    public World World => Sim.World;
    public RulesKit Rules { get; }
    /// <summary>The box the house fills, from the ground floor to the ceiling of the last.</summary>
    public Box3 House { get; }
    /// <summary>The place of the engine's pump, where the hose begins and masks are filled.</summary>
    public Int3 Pump => World.Markers["pump"].Cell;

    /// <summary>Everybody, the crew of four first. The position is the id.</summary>
    public IReadOnlyList<Person> People => _people;
    public IEnumerable<Person> Crew => _people.Where(p => p.IsCrew);
    public IEnumerable<Person> Residents => _people.Where(p => !p.IsCrew);
    public Person? PersonOf(Agent? agent) => agent != null && agent.Id < _people.Count ? _people[agent.Id] : null;

    /// <summary>What happened, oldest first; only the last ones are kept.</summary>
    public IReadOnlyList<Notice> Notices => _notices;
    /// <summary>Raised with every new notice.</summary>
    public event Action<Notice>? Told;

    internal void Tell(string text, Int3 at, bool bad = false)
    {
        // Once is enough, however often the same thing is tried.
        for (int i = _notices.Count - 1; i >= 0 && Sim.Tick - _notices[i].Tick < 8 * RulesKit.TicksPerSecond; i--) if (_notices[i].Text == text) return;
        var notice = new Notice(Sim.Tick, text, at, bad);
        _notices.Add(notice);
        if (_notices.Count > 40) _notices.RemoveAt(0);
        Told?.Invoke(notice);
    }

    /// <summary>One tick, 1/60 s. Nothing moves any more once the call is over.</summary>
    public void Step()
    {
        if (!Over) Sim.Step();
    }

    /// <summary>Seconds since the engine arrived.</summary>
    public double Seconds => (Sim.Time - _began) * Simulation.TickSeconds;
    private long _began;
    /// <summary>Steps of the world so far, ten a second: the clock of everything that is not walking.</summary>
    internal long WorldSteps => Sim.Time / Simulation.MaterialInterval;

    /// <summary>What happens ten times a second, right after the engine has moved fire, smoke and heat on.</summary>
    private void StepWorld()
    {
        SprayWater();
        BreakGlass();
        WatchFloors();
        Smoulder();
        foreach (var p in _people) Suffer(p);
        LookAround();
        ThinkForResidents();
        KeepTheStory();
        CheckEnd();
    }

    // ---- places and things ----

    /// <summary>A thing by its name: "s2.left_door", "skylight".</summary>
    public Entity? Find(string name) => _named.TryGetValue(name, out var e) && e.Alive ? e : null;

    /// <summary>
    /// The level reader puts the name of a stamp before those of zones and markers, but not before what is
    /// written on objects, so every storey has a "left_door". Here they get the name of their storey.
    /// </summary>
    private void NameThings()
    {
        foreach (var e in World.Entities.All.ToArray())
        {
            string name = e.Get(BrigadeKeys.Name).AsText;
            if (name.Length == 0) continue;
            if (name.StartsWith("left_", StringComparison.Ordinal) || name.StartsWith("right_", StringComparison.Ordinal))
                e.Set(BrigadeKeys.Name, name = $"s{(e.Cell.Y - 1) / 3 + 1}.{name}");
        }
        IndexNames();
    }

    private void IndexNames()
    {
        _named.Clear();
        foreach (var e in World.Entities.All)
            if (e.Get(BrigadeKeys.Name).AsText is { Length: > 0 } name) _named[name] = e;
    }

    public static string Label(Entity e)
    {
        string label = e.Get(BrigadeKeys.Label).AsText;
        return label.Length > 0 ? label : e.Def.Name.Replace("house_", "").Replace('_', ' ');
    }

    /// <summary>The zone of the room somebody is in, null in the stairwell and in the street.</summary>
    public Zone? RoomAt(Int3 cell) => World.Zones.FirstAt(cell, "room");

    /// <summary>"kitchen, second floor, left", "the stairs, first floor", "the street".</summary>
    public string PlaceLabel(Int3 cell)
    {
        if (RoomAt(cell) is { } room) return $"{room.Data.Text("label")}, {CallSetup.FlatLabel(room.Name[..room.Name.IndexOf('_')])}";
        if (World.Zones.FirstAt(cell, "stairwell") is not null) return $"the stairs, {FloorOf(cell)}";
        return cell.Z < House.Min.Z ? "the yard" : "the street";
    }

    public bool Outside(Int3 cell) => cell.Y <= House.Min.Y + 1 && (cell.X < House.Min.X || cell.X > House.Max.X || cell.Z < House.Min.Z || cell.Z > House.Max.Z);

    public bool IsDoor(Entity e) => e.Def.Name is BrigadeDefs.FlatDoor or BrigadeDefs.RoomDoor or BrigadeDefs.FrontDoor;
    public bool IsWindow(Entity e) => e.Def.Name == BrigadeDefs.Window;

    private void PlaceHydrant()
    {
        var hydrant = Find("hydrant_1")!;
        if (Setup.HydrantEast) World.Entities.PlaceInCells(hydrant, new Int3(World.Zones["street"].Bounds.Max.X - 4, 1, 18));
    }

    private void SetUpDoors()
    {
        foreach (string name in Setup.OpenDoors) Find(name)?.Set(StateKeys.Open, true);
        foreach (string name in Setup.LockedDoors) Find(name)?.Set(StateKeys.Locked, true);
        // Who lives here can unlock; the crew has to break in. See also IgnoreLocks in the search for a way.
        World.Entities.UnlockRule = (agent, _) => _ignoreLocks || PersonOf(agent) is { IsCrew: false };
    }

    private static bool BesideRoom(Entity window, Zone room) => new FaceRef(window.Cell, window.Axis) is var face && (room.Contains(face.Cell) || room.Contains(face.Opposite));

    /// <summary>Sets fire to the rooms the call says, and lets it burn for as long as it took the engine to come.</summary>
    private void LightFires()
    {
        var dice = Rules.Chance.Stream("fire");
        ushort smoke = World.Materials.Id("smoke");
        foreach (string name in Setup.Burning)
        {
            var room = World.Zones[name];
            var things = World.Entities.All.Where(e => e.Def.Burn != null && !e.Def.FaceMounted && room.Contains(e.Cell)).ToList();
            dice.Shuffle(things);
            // A kitchen fire begins at the stove.
            foreach (var e in things.OrderByDescending(e => e.Def.Name == "stove").Take(Call.Pieces)) Sim.Fire.Ignite(e);
            foreach (var cell in room.Cells())
            {
                int height = cell.Y - room.Bounds.Min.Y;
                World.SetTemperature(cell, Call.Hot * (1 + height) / 3f);
                World.SetGas(cell, smoke, (byte)(30 + 50 * height));
            }
        }
        // Nobody is in the house yet as far as the engine knows: people begin to matter when we are there.
        for (int step = 0; step < Call.Burning * 10; step++)
        {
            // The first pane bursts while the engine is on its way: that is the glow the street sees, and the air without which a room behind
            // shut doors would choke its own fire before anybody is there.
            if (step == Call.Burning * 5)
                foreach (string name in Setup.Burning)
                    if (World.Entities.All.Where(e => IsWindow(e) && BesideRoom(e, World.Zones[name])).OrderBy(e => e.Id).ToList() is { Count: > 0 } panes && panes.All(e => !e.IsOpen)) Smash(panes[0]);
            for (int tick = 0; tick < Simulation.MaterialInterval; tick++) Sim.Step();
            BreakGlass();
        }
    }
}
