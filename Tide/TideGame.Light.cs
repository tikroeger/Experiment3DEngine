using Sim;
using Sim.Rules;

namespace Tide;

/// <summary>Lamps and their oil. What comes out of the water does not enter a cell that is lit, and does not reach into one.</summary>
public sealed partial class TideGame
{
    /// <summary>From this light on (0 to 255) a cell counts as lit.</summary>
    public const int LitFrom = 64;
    /// <summary>Seconds of light in one flask of oil, and how many flasks the party brings and a can holds.</summary>
    public const int FlaskSeconds = 120, FlasksAtFirst = 3, FlasksInCan = 1;
    /// <summary>Water this deep, in metres, puts out a lamp that stands or hangs in it, and one that is carried through it.</summary>
    private const double LampDrownsAt = 0.35, CarriedLampDrownsAt = 0.62, HighLampDrownsAt = 0.97;

    private Stat _oil = null!;

    /// <summary>Is there enough light to somebody standing in a cell to keep the Drowned off?</summary>
    public bool IsLit(Int3 cell) => Sim.Lights.LightAt(cell + Int3.Up) >= LitFrom;

    /// <summary>Flasks of oil the party has with it, whoever carries them.</summary>
    public int Flasks => (int)Fixed.Whole(_oil.Current);
    public static bool IsLamp(Entity e) => e.Def.Name is TideDefs.Lantern or TideDefs.WallLamp;
    public static int OilIn(Entity lamp) => (int)lamp.Get(TideKeys.Oil).AsNumber;
    public static int Holds(Entity lamp) => lamp.Def.Name == TideDefs.Lantern ? TideDefs.LanternHolds : TideDefs.WallLampHolds;
    /// <summary>The lamp somebody has in hand, the one that burns first.</summary>
    public Entity? LampOf(Member who) => World.Entities.HeldBy(who.Agent).Where(IsLamp).OrderByDescending(l => l.IsOn).ThenByDescending(OilIn).FirstOrDefault();

    /// <summary>
    /// Which of the chosen does one of these to the lantern they carry, if one word is meant for all of them: oil goes where
    /// the least is left, and light to one that is out. With several chosen none is put out, also if the others can do
    /// nothing just now: that would leave somebody in the dark who only asked for light. What cannot be done comes
    /// with the reason; null if there is nothing to be done.
    /// </summary>
    public (Member Who, TideAction Action)? WithLantern(IEnumerable<Member> chosen, params string[] verbs)
    {
        var all = chosen.ToList();
        var bearers = all.Where(m => m.Able && LampOf(m) != null);
        if (verbs.Contains(TideVerbs.Fill)) bearers = bearers.OrderBy(m => OilIn(LampOf(m)!));
        var can = bearers.SelectMany(m => ActionsFor(m, LampOf(m)!).Where(a => verbs.Contains(a.Verb) && (all.Count == 1 || a.Verb != TideVerbs.Douse)).Select(a => (Who: m, Action: a))).ToList();
        int first = can.FindIndex(a => a.Action.Possible);
        return can.Count == 0 ? null : can[Math.Max(first, 0)];
    }

    private void SetUpLamps()
    {
        _oil = Rules.Stats.DefinePool(RuleOwner.Game, "oil", Fixed.Of(99), start: Fixed.Of(FlasksAtFirst));
        Sim.AddSystem("tide.lamps", StepPhase.AfterAgents, 20, step =>
        {
            if (!NewSecond(step)) return;
            foreach (var lamp in World.Entities.All.Where(IsLamp).ToArray())
                if (lamp.IsOn) Burn(lamp);
        });
    }

    /// <summary>Has a second of the game's time come full in this step?</summary>
    private bool NewSecond(StepInfo step) => step.TimeAdvances && Sim.Time / 60 != (Sim.Time - step.Elapsed) / 60;

    private void Burn(Entity lamp)
    {
        int left = OilIn(lamp) - 1;
        lamp.Set(TideKeys.Oil, Math.Max(0, left));
        string whose = MemberOf(BearerOf(lamp)) is { } who ? $"{who.First}'s lantern" : $"the {Label(lamp)}";
        if (left <= 0)
        {
            lamp.Set(StateKeys.On, false);
            Say($"{char.ToUpperInvariant(whose[0]) + whose[1..]} has burnt dry.");
        }
        else if (Drowns(lamp))
        {
            lamp.Set(StateKeys.On, false);
            Say($"The water puts {whose} out!");
        }
        else if (left == 30 && lamp.Placement == EntityPlacement.Held) Say($"{whose} is burning low.");
    }

    private Agent? BearerOf(Entity e) => World.Entities.CarrierOf(e) is >= 0 and var id ? Sim.AgentById(id) : null;

    /// <summary>Is there too much water where a lamp is for it to burn?</summary>
    public bool Drowns(Entity lamp) => MemberOf(BearerOf(lamp)) is { } who
        ? DepthAt(who.Agent.Cell) > (who.Profile.Wades > 100 ? HighLampDrownsAt : CarriedLampDrownsAt)
        : DepthAt(lamp.Cell) > (lamp.Def.Name == TideDefs.WallLamp ? 1.3 : LampDrownsAt);
}
