using Sim;
using Sim.Ai;
using Sim.Levels;
using Sim.Rules;
using Sim.Scenarios;

namespace Tide;

/// <summary>How to set up a game; the defaults are the game as it is played.</summary>
public sealed record TideOptions
{
    /// <summary>What makes one evening different from the next: the riddle, where things lie, and every chance after that.</summary>
    public ulong Seed { get; init; } = 7;
    /// <summary>Tests of single things are easier without company.</summary>
    public bool Drowned { get; init; } = true;
    /// <summary>For tests of the riddle: the answer of this evening, whatever the seed says.</summary>
    public Answer? Answer { get; init; }
}

/// <summary>
/// One evening in a house on a tidal rock: the sea climbs through it floor by floor, what comes with the sea keeps out of
/// the light, and three people have to find out who called it, with what, and where. The rules of the game, without
/// anything that draws or listens to a mouse.
///
/// What is where stands in <c>Levels/tern-house.level</c>, what follows from what in <c>Levels/tern-house.json</c> (both
/// embedded in this library). This class sets the engine up with them and does the parts that are neither: the sea
/// (TideGame.Water.cs), lamps (.Light.cs), what comes out of the water (.Drowned.cs), what people can do
/// (.Actions.cs), what is done to them (.People.cs) and the words the rules use (.Story.cs).
/// </summary>
public sealed partial class TideGame
{
    /// <summary>The light level of the dusk, 0 to 255.</summary>
    public const byte DuskLight = 10;

    private readonly TideOptions _options;
    private readonly List<Member> _party = new();

    public TideGame(TideOptions? options = null)
    {
        _options = options ?? new();
        var level = LevelReader.Read(Resource("tern-house.level"), new LevelReadOptions
        {
            SourceName = "tern-house.level",
            NewWorld = materials => new World(materials, TideDefs.Create()),
        });
        Sim = new Simulation(level.World);
        Sim.Lights.Ambient = DuskLight;
        LevelEntities.Spawn(level);

        Npcs = Sim.EnableNpcs(_options.Seed);
        Rules = new RulesKit(Sim, _options.Seed);
        Puzzle = MakePuzzle();
        LayOut();
        SetUpWater();
        SetUpParty();
        SetUpActions();
        SetUpLamps();
        SetUpPeople();
        SetUpDrowned();
        SetUpStory();
        SetUpSaving();
    }

    private static string Resource(string name)
    {
        using var stream = typeof(TideGame).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} is missing from the library");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public Simulation Sim { get; }
    public World World => Sim.World;
    public NpcDirector Npcs { get; }
    public RulesKit Rules { get; }
    public Puzzle Puzzle { get; private set; }
    /// <summary>The seed of this evening; that of the save after loading one.</summary>
    public ulong Seed => Rules.Seed;
    public Scenario Story => Sim.Scenario;

    /// <summary>The three of the party, whatever has become of them.</summary>
    public IReadOnlyList<Member> Party => _party;
    public IEnumerable<Member> Able => _party.Where(m => m.Able);
    public Member? MemberOf(Agent? agent) => agent != null && agent.Id < _party.Count ? _party[agent.Id] : null;

    public bool Over => Story.Outcome != ScenarioOutcome.None;

    /// <summary>One tick, 1/60 s. Nothing moves any more once the game is over.</summary>
    public void Step()
    {
        if (!Over) Sim.Step();
    }

    /// <summary>A thing by the name the level gave it.</summary>
    public Entity Find(string name) => Story.FindEntity(name) ?? throw new KeyNotFoundException($"There is no '{name}' in the house");

    /// <summary>The name of the room a cell is in, "" outside.</summary>
    public string RoomAt(Int3 cell) => World.Zones.FirstAt(cell, "room")?.Data.Text(TideKeys.Label) ?? "";

    /// <summary>The storey of the house a cell is on: 0 cellar, 1 ground floor, 2 upstairs, 3 roof.</summary>
    public static int FloorOf(int y) => Math.Clamp((y - 1) / 3, 0, 3);

    /// <summary>What a thing is called on the screen.</summary>
    public string Label(Entity e)
    {
        if (e.Def.Name == TideDefs.Clue) return ClueOf(e).Title.ToLowerInvariant();
        if (e.Def.Name == TideDefs.Relic) return Lore.Short(Question.What, WhichOf(e));
        string label = e.Get(TideKeys.Label).AsText;
        return label.Length > 0 ? label : e.Def.Name.Replace('_', ' ');
    }

    public static int WhichOf(Entity e) => (int)e.Get(TideKeys.Which).AsNumber;
    public Clue ClueOf(Entity e) => Puzzle.All[(int)e.Get(TideKeys.Clue).AsNumber];

    /// <summary>A line for the player.</summary>
    public event Action<string>? Said;
    /// <summary>The last line said, and the second it was said at.</summary>
    public (string Text, double At) LastSaid { get; private set; } = ("", 0);
    /// <summary>Seconds played; while somebody thinks about a turn none pass.</summary>
    public double Seconds => Sim.Time * Simulation.TickSeconds;

    internal void Say(string text)
    {
        LastSaid = (text, Seconds);
        Said?.Invoke(text);
    }

    // ---- what the seed decides ----

    /// <summary>The riddle hangs on the seed alone, so a save need not hold it. The stream is one of its own: nothing else moves it.</summary>
    private Puzzle MakePuzzle() => Puzzle.Make(new RulesKit(new World(MaterialTable.CreateDefault()), Rules.Seed).Chance.Stream("riddle"), _options.Answer);

    /// <summary>Puts the clues and the four things where they lie this evening, and jams a door or two.</summary>
    private void LayOut()
    {
        var chance = Rules.Chance.Stream("layout");
        // Two clues in the cellar, four on the ground floor, four upstairs. What is a mark or a picture is there to be seen, paper is in the furniture.
        int[] floors = [0, 0, 1, 1, 1, 1, 2, 2, 2, 2];
        chance.Shuffle(floors);
        var open = World.Markers.All.Where(m => m.Name.StartsWith("clue_", StringComparison.Ordinal)).Select(m => m.Cell).ToList();
        var closed = Unsearched.ToList();
        chance.Shuffle(open);
        chance.Shuffle(closed);
        foreach (var clue in Puzzle.All)
        {
            var e = World.Entities.Create(TideDefs.Clue);
            e.Set(TideKeys.Name, $"clue_{clue.Id}");
            e.Set(TideKeys.Clue, clue.Id);
            e.Set(TideKeys.Look, clue.Look);
            int floor = floors[clue.Id];
            if (clue.Look is "prints" or "portrait" or "box")
            {
                int spot = open.FindIndex(c => FloorOf(c.Y) == floor);
                World.Entities.PlaceInCells(e, open[spot]);
                open.RemoveAt(spot);
            }
            else Hide($"clue_{clue.Id}", floor);
        }
        foreach (string find in new[] { HiddenOil, HiddenOil, HiddenDressing, HiddenBrandy }) Hide(find, null);
        JamDoors();

        void Hide(string what, int? floor)
        {
            int spot = closed.FindIndex(e => floor is not { } f || FloorOf(e.Cell.Y) == f);
            closed[spot].Set(TideKeys.Hides, what);
            closed.RemoveAt(spot);
        }

        // Two of the four things stand on the ground floor, two upstairs.
        var stands = new List<Int3>();
        foreach (int floor in new[] { 1, 2 })
        {
            var free = World.Markers.All.Where(m => m.Name.StartsWith("relic_", StringComparison.Ordinal) && FloorOf(m.Cell.Y) == floor).Select(m => m.Cell).ToList();
            chance.Shuffle(free);
            stands.AddRange(free.Take(2));
        }
        chance.Shuffle(stands);
        for (int i = 0; i < 4; i++)
        {
            var e = Spawn(TideDefs.Relic, stands[i]);
            e.Set(TideKeys.Name, $"relic_{i}");
            e.Set(TideKeys.Which, i);
        }
    }

    private Entity Spawn(string type, Int3 cell) => World.Entities.Spawn(type, cell) ?? throw new InvalidOperationException($"No room for a {type} at {cell}");
}
