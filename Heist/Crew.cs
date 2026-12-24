using Sim;
using Sim.Ai;

namespace Heist;

/// <summary>Who somebody of the crew is, as numbers. The skills become stats of the rules toolkit.</summary>
public sealed record CrewProfile(string Name, string Role, string Good)
{
    public float Speed { get; init; } = 2.6f;
    public double Loudness { get; init; } = 6;
    public int ActionPoints { get; init; } = 12;
    public double Carries { get; init; } = 7;
    /// <summary>Can pick locks (1) and knows electrics.</summary>
    public int Locks { get; init; }
    /// <summary>Can break locks and glass (1).</summary>
    public int Strength { get; init; }
    /// <summary>How often this one wriggles free before being caught for good.</summary>
    public int Slips { get; init; } = 1;
    public int Coins { get; init; } = 2;

    public static readonly IReadOnlyList<CrewProfile> All =
    [
        new("Wren", "the shadow", "Quick and quiet: 16 action points a turn, not 12. Slips free twice.") { Speed = 3.2f, Loudness = 4, ActionPoints = 16, Carries = 5, Slips = 2, Coins = 3 },
        new("Bram", "the porter", "Carries heavy things. Breaks locks and glass, loudly.") { Speed = 2.4f, Loudness = 7, Carries = 26, Strength = 1 },
        new("Odile", "the fingers", "Picks locks. Understands fuse boxes.") { Locks = 1 },
    ];
}

/// <summary>Somebody of the crew in a game.</summary>
public sealed class CrewMember
{
    private readonly HeistGame _game;

    internal CrewMember(HeistGame game, int index, CrewProfile profile) => (_game, Index, Profile) = (game, index, profile);

    /// <summary>Place in <see cref="HeistGame.Crew"/>, and the id of the agent.</summary>
    public int Index { get; }
    public CrewProfile Profile { get; }
    public string Name => Profile.Name;
    /// <summary>Looked up each time: loading a save replaces the agents.</summary>
    public Agent Agent => _game.Sim.Agents[Index];

    /// <summary>Caught, and out of the game: a guard has led them away. Nothing else takes anybody out here.</summary>
    public bool Caught => Agent.TakenOut;
    /// <summary>
    /// A guard knows of this one, and there has been a turn to do something about it since. Before that nobody
    /// is caught: whoever comes into view while others are moving first gets a turn of their own.
    /// </summary>
    public bool Warned { get; internal set; }
    public bool Sneaking => _game.Npcs.GaitOf(Agent) == Gait.Sneak;
    /// <summary>Where the coin that is being thrown is to land.</summary>
    public Int3? CoinTarget { get; internal set; }
}
