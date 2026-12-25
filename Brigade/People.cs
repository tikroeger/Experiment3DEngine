using Sim;

namespace Brigade;

public enum PersonKind : byte { Crew, Adult, Child, Old }

public enum PersonState : byte
{
    /// <summary>On their feet.</summary>
    Up,
    /// <summary>Asleep in bed and does not know of anything.</summary>
    Asleep,
    /// <summary>A child under the bed: it stays there until somebody searches the room.</summary>
    Hiding,
    /// <summary>Lies on the floor. Not dead yet.</summary>
    Down,
    /// <summary>Over somebody's shoulder.</summary>
    Carried,
    /// <summary>In the street, and staying there. Not for the crew, who can go in again.</summary>
    Safe,
    Dead,
}

public enum HarmKind : byte { None, Smoke, Heat, Flames, Blow }

/// <summary>What somebody of the crew is good at. Data, like the numbers in <see cref="BrigadeDefs"/>.</summary>
public sealed record CrewProfile(string Name, string Trade, string About)
{
    public float Speed { get; init; } = 1.5f;
    /// <summary>How long it takes to force a door or cut through a wall, as a factor.</summary>
    public double Axe { get; init; } = 3;
    /// <summary>How fast somebody finds a child under a bed, as a factor on the time.</summary>
    public double Search { get; init; } = 1;
    /// <summary>Seconds the mask lasts.</summary>
    public int Mask { get; init; }

    public static readonly IReadOnlyList<CrewProfile> All =
    [
        new("Jory", "nozzle", "Holds the nozzle. Knows where the water has to go."),
        new("Pell", "hose hand", "Pulls the hose. With both at it the stream is twice as strong."),
        new("Magda", "axe", "Doors, walls, the hatch in the roof.") { Axe = 1, Speed = 1.5f },
        new("Finn", "searcher", "Has the one smoke mask, good for a minute and a half.") { Search = 0.45, Mask = 90, Speed = 1.7f },
    ];
}

public enum TaskKind : byte { None, Go, Open, Shut, Force, Feel, Take, Search, Nozzle, Hydrant, Cut, Hatch, Jump, Help }

/// <summary>
/// What somebody has been told to do, or a resident has made up their mind to do: walk to where it can
/// be done, then so many ticks of doing it. The whole of it is saved.
/// </summary>
/// <param name="Cell">Where to go, or the cell it is about.</param>
/// <param name="Target">Id of an entity, or for <see cref="TaskKind.Take"/> and <see cref="TaskKind.Help"/> of an agent. -1 for none.</param>
public readonly record struct PersonTask(TaskKind Kind, Int3 Cell = default, int Target = -1, string Zone = "")
{
    public static readonly PersonTask None = new(TaskKind.None);
}

/// <summary>Somebody in the game, of the crew or of the house. The body belongs to the engine, as an <see cref="Agent"/>; the rest is here.</summary>
public sealed class Person
{
    private readonly BrigadeGame _game;

    internal Person(BrigadeGame game, int id, string name, PersonKind kind) => (_game, Id, Name, Kind) = (game, id, name, kind);

    /// <summary>That of the agent, and the position in <see cref="BrigadeGame.People"/>.</summary>
    public int Id { get; }
    public string Name { get; }
    public PersonKind Kind { get; }
    /// <summary>For the crew, otherwise null.</summary>
    public CrewProfile? Profile { get; internal init; }
    /// <summary>The flat somebody of the house lives in, "" for the crew.</summary>
    public string Flat { get; internal init; } = "";
    public string Family { get; internal init; } = "";

    public bool IsCrew => Kind == PersonKind.Crew;
    public Agent Agent => _game.Sim.AgentById(Id)!;
    public Int3 Cell => Agent.Cell;

    public PersonState State { get; internal set; }
    public PersonTask Task { get; internal set; } = PersonTask.None; // not default: its zone would be null
    /// <summary>The way still to go, the next cell first.</summary>
    public IReadOnlyList<Int3> Way => Path;
    internal List<Int3> Path = new();
    /// <summary>Ticks left of whatever takes time where one stands; and of how many, for a bar on the screen.</summary>
    public int Busy { get; internal set; }
    public int BusyOf { get; internal set; }
    /// <summary>What the time is spent on is the next door on the way (feeling it, unlocking it, breaking it), not the task.</summary>
    internal bool Feeling;
    /// <summary>The door that was felt last and not yet gone through, -1 for none. It is felt once: whoever is sent through a hot door again goes.</summary>
    internal int FeltDoor = -1;

    public bool Crawls { get; internal set; }
    /// <summary>Shuts the doors behind them. On from the start for the crew: it is what they were taught.</summary>
    public bool ShutsDoors { get; internal set; }
    /// <summary>The id of the crew member somebody walks behind, or who carries them; -1 for nobody.</summary>
    public int Leader { get; internal set; } = -1;
    /// <summary>Whom somebody of the crew has over the shoulder; -1 for nobody.</summary>
    public int Carrying { get; internal set; } = -1;
    /// <summary>The door this person has just come through and means to shut; -1 for none.</summary>
    internal int DoorBehind = -1;

    /// <summary>Somebody who got out has said that this person is still inside, and where.</summary>
    public bool Reported { get; internal set; }
    /// <summary>
    /// Where somebody who was reported is said to be, or was heard since: the middle of the room, not where they really are. Null if nobody has said so, or
    /// if that room was searched and they were not in it. Once they are <see cref="Found"/> it means nothing any more.
    /// </summary>
    public Int3? SaidAt { get; internal set; }
    /// <summary>Known only from what was said: nobody of the crew has seen them yet.</summary>
    public bool OnlySaid => Reported && !Found;
    /// <summary>Has the crew ever seen this person? And at which step of the world last.</summary>
    public bool Found { get; internal set; }
    public long SeenAt { get; internal set; } = -1;
    /// <summary>When a resident last called for help, in ticks; -1 for never.</summary>
    public long CalledAt { get; internal set; } = -1;
    /// <summary>When somebody of the crew last heard them, without knowing who or where exactly; -1 for never.</summary>
    public long HeardAt { get; internal set; } = -1;
    /// <summary>What took health from them last: what they died of, if they died.</summary>
    public HarmKind HarmedBy { get; internal set; }
    /// <summary>Where a resident who thinks has no way out waits for help: at the window.</summary>
    internal bool Waits;

    public bool OnFeet => State == PersonState.Up;
    public bool Out => State is PersonState.Safe or PersonState.Dead;
    /// <summary>"Finn", or "Rosa Quist" for somebody of the house.</summary>
    public string FullName => Family.Length == 0 || Kind == PersonKind.Old ? Name : $"{Name} {Family}";
}
