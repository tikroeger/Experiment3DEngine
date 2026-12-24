using Sim;
using Sim.Rules;

namespace Tide;

/// <summary>Who somebody of the party is, as numbers. The skills become stats of the rules toolkit.</summary>
public sealed record MemberProfile(string Name, string Role, string Good)
{
    public float Speed { get; init; } = 2.5f;
    public int Wounds { get; init; } = 4;
    public int Nerve { get; init; } = 6;
    public int Learning { get; init; } = 2;
    public int Strength { get; init; } = 2;
    public int Calm { get; init; } = 2;
    /// <summary>How deep this one can wade beyond the usual 0.55 m, in 1/255 of a metre.</summary>
    public int Wades { get; init; } = 60;
    /// <summary>Dressings to heal with, and steadying words for others.</summary>
    public int Dressings { get; init; }

    public static readonly IReadOnlyList<MemberProfile> All =
    [
        new("Ines Marrable", "the doctor", "Heals wounds and steadies the frightened. Keeps calm.") { Learning = 3, Calm = 4, Nerve = 7, Dressings = 4 },
        new("Berit Thole", "the ferrywoman", "Wades up to her chest. Forces what is stuck. Carries people.") { Strength = 5, Calm = 3, Learning = 1, Wounds = 5, Wades = 114 },
        new("Emlyn Roake", "the schoolteacher", "Reads what others cannot, and faster.") { Learning = 5, Strength = 1, Nerve = 5, Wounds = 3, Speed = 2.7f },
    ];
}

public enum MemberState { Well, Frightened, Down, Drowned, Away }

/// <summary>Somebody of the party in a game.</summary>
public sealed class Member
{
    private readonly TideGame _game;

    internal Member(TideGame game, int index, MemberProfile profile) => (_game, Index, Profile) = (game, index, profile);

    /// <summary>Place in <see cref="TideGame.Party"/>, and the id of the agent.</summary>
    public int Index { get; }
    public MemberProfile Profile { get; }
    public string Name => Profile.Name;
    public string First => Name[..Name.IndexOf(' ')];
    /// <summary>Looked up each time: loading a save replaces the agents.</summary>
    public Agent Agent => _game.Sim.AgentById(Index)!;

    private Stat Pool(string name) => _game.Rules.Stats.Get(RuleOwner.Of(Agent), name);
    public double Wounds => Pool("wounds").Current / (double)Fixed.One;
    public double Nerve => Pool("nerve").Current / (double)Fixed.One;
    public int Skill(Hurdle which) => which switch { Hurdle.Learning => Profile.Learning, Hurdle.Strength => Profile.Strength, Hurdle.Calm => Profile.Calm, _ => 0 };
    public int Dressings => (int)Fixed.Whole(Pool("dressings").Current);

    // What follows is saved by the game's own block, see TideGame.Save.cs.
    public MemberState State { get; internal set; }
    /// <summary>Who carries this one, or -1.</summary>
    public int CarriedBy { get; internal set; } = -1;
    /// <summary>Ticks of fright left, or of life for somebody down in the water.</summary>
    internal int Left;
    /// <summary>Has this one, frightened, run in the present turn?</summary>
    internal bool Ran;
    /// <summary>Ticks until this one minds the sight of the Drowned again.</summary>
    internal int Used;

    /// <summary>Can be given orders.</summary>
    public bool Able => State == MemberState.Well && Agent.IsHere();
    /// <summary>Still to be saved: on their feet, frightened or down.</summary>
    public bool Alive => State is not MemberState.Drowned;
    public Member? Carrying => _game.Party.FirstOrDefault(m => m.CarriedBy == Index);
}

internal static class Agents
{
    /// <summary>In the world and not taken out of it for the time being.</summary>
    public static bool IsHere(this Agent agent) => agent is { Gone: false, TakenOut: false };
}
