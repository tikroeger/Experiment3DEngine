using Sim;

namespace Tomb;

/// <summary>Who one of the two is, as numbers. Weights in kg, distances in metres, speeds in metres per second.</summary>
public sealed record ExplorerProfile(string Name, string Role, string Good)
{
    public double Body { get; init; }
    public double Carries { get; init; }
    public float Speed { get; init; }
    /// <summary>From how far this one sees that something is wrong with a floor, walking and running.</summary>
    public double Notices { get; init; }
    public double NoticesRunning { get; init; }
    /// <summary>Can wedge a loose slab so that it does nothing any more.</summary>
    public bool Fingers { get; init; }
    /// <summary>Can lift a shut gate.</summary>
    public bool Shoulders { get; init; }

    public static readonly IReadOnlyList<ExplorerProfile> All =
    [
        new("Nessa", "the light one", "50 kg and quick. Sees loose slabs in time if she walks, and can wedge them.")
            { Body = 50, Carries = 24, Speed = 3.2f, Notices = 5, NoticesRunning = 2.5, Fingers = true },
        new("Bo", "the strong one", "90 kg. Carries a granite block, and lifts a shut gate if need be.")
            { Body = 90, Carries = 64, Speed = 2.7f, Notices = 2, NoticesRunning = 1, Shoulders = true },
    ];
}

/// <summary>One of the two in a game.</summary>
public sealed class Explorer
{
    public const int MaxHearts = 3;
    private readonly TombGame _game;

    internal Explorer(TombGame game, int index, ExplorerProfile profile) => (_game, Index, Profile) = (game, index, profile);

    /// <summary>Place in <see cref="TombGame.Party"/>, and the id of the agent.</summary>
    public int Index { get; }
    public ExplorerProfile Profile { get; }
    public string Name => Profile.Name;
    /// <summary>Looked up each time: loading a save replaces the agents.</summary>
    public Agent Agent => _game.Sim.Agents[Index];

    public int Hearts { get; internal set; } = MaxHearts;
    /// <summary>Out of it for good: too badly hurt, or shut in.</summary>
    public bool Down => Agent.TakenOut;
    public bool Running { get; internal set; }
    public double Load => _game.World.Entities.CarriedWeight(Agent);
    /// <summary>What every plate feels: the body and the load.</summary>
    public double Weight => Profile.Body + Load;

    /// <summary>Until this tick nothing hurts again: one blow at a time.</summary>
    internal long SafeUntil { get; set; }
    /// <summary>Since when somebody has been resting at the camp, or without air; 0 for not.</summary>
    internal long RestsSince { get; set; }
    internal long ChokesSince { get; set; }
    public bool Chokes => ChokesSince > 0;
    /// <summary>What to do once the way that was ordered is over; an order of the player's, not in a save.</summary>
    internal Action? Then { get; set; }
    /// <summary>Is there an order that is not carried out yet?</summary>
    public bool Busy => Agent.Moving || Agent.InteractTarget != null || Then != null;
}
