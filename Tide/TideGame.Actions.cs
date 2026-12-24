using Sim;
using Sim.Rules;

namespace Tide;

/// <summary>Something somebody of the party could do, to a thing or to one of the others, for a menu, a hint or a bot.</summary>
/// <param name="WhyNot">Null if it can be done; otherwise what is in the way, for the player.</param>
/// <param name="Note">What to know before doing it ("44 % with Learning 3").</param>
public sealed record TideAction(string Label, string Verb, Entity? Thing, Member? Other, WorkCost Cost, string? WhyNot = null, string Note = "")
{
    public bool Possible => WhyNot == null;
    /// <summary>For handing something over: what.</summary>
    public Entity? Item { get; init; }
}

/// <summary>A test of skill that has been made: what was drawn and what came of it.</summary>
public sealed record TideCheck(Member Who, Hurdle Skill, int Value, int Difficulty, int Percent, string Token, int Modifier, bool Success);

public sealed partial class TideGame
{
    /// <summary>What is in the bag of tokens: how many of each, and what they do to a skill. The gull always succeeds, the undertow never.</summary>
    public static readonly IReadOnlyList<(string Token, int Value, int Count)> Bag =
        [("+1", 1, 3), ("0", 0, 4), ("-1", -1, 4), ("-2", -2, 2), ("-3", -3, 1), ("gull", 0, 1), ("undertow", 0, 1)];

    /// <summary>What can be done to another of the party.</summary>
    public const string Dress = "dress", Steady = "steady", Rouse = "rouse", Carry = "carry", LayDown = "lay_down", Hand = "hand";
    private const string TendJob = "tide.tend";
    /// <summary>A door that has more water than this against it cannot be opened by hand, in metres. So nobody lets the sea in by walking.</summary>
    public const double PressedShut = 0.3;
    /// <summary>The water must stand this high before a boat can cross the reef.</summary>
    public const double BoatFrom = 5.0;

    private Deck _bag = null!;
    /// <summary>A bit for every answer that was tried and was wrong. Saved.</summary>
    private ulong _tried;

    /// <summary>Somebody has made a test of skill.</summary>
    public event Action<TideCheck>? Checked;
    public TideCheck? LastCheck { get; private set; }

    private static Reason No(string why) => Reason.Refused.Saying(why);
    private static Reason Never => Reason.Refused.Hiding();

    private void SetUpActions()
    {
        _bag = Rules.Chance.CreateDeck("bag", DrawOrder.Random);
        foreach (var (token, value, count) in Bag)
            for (int i = 0; i < count; i++)
            {
                var piece = _bag.Add(token, Fixed.Of(value));
                if (token == "gull") piece.Set(Check.ForceProperty, 1);
                if (token == "undertow") piece.Set(Check.ForceProperty, -1);
            }

        foreach (string door in new[] { TideDefs.Door, TideDefs.GlassDoor })
            Sim.Verbs.SetTerms(door, VerbNames.Close, new VerbTerms
            {
                Label = (_, u) => $"Shut the {Label(u.Target)}",
                Note = (_, _) => "a shut door holds the water back, and the Drowned out",
                Refusal = (_, u) => u.Target.Get(TideKeys.Broken).AsBool ? No("the water has broken it") : !u.Target.IsOpen ? Never : Reason.None,
            });

        Lamp(TideVerbs.Light, (_, lamp) => lamp.IsOn ? Never : Drowns(lamp) ? No("it is under water") : OilIn(lamp) <= 0 ? No("it is dry: fill it first") : Reason.None,
            lamp => $"Light the {Label(lamp)}", lamp => $"{OilIn(lamp)} s of oil", lamp => lamp.Set(StateKeys.On, true));
        Lamp(TideVerbs.Douse, (_, lamp) => lamp.IsOn ? Reason.None : Never, lamp => $"Put the {Label(lamp)} out", lamp => $"saves its {OilIn(lamp)} s of oil", lamp => lamp.Set(StateKeys.On, false));
        Lamp(TideVerbs.Fill, (_, lamp) => Flasks <= 0 ? No("no oil left: look for a can") : OilIn(lamp) > Holds(lamp) - 15 ? No("it is full") : Reason.None,
            lamp => $"Fill the {Label(lamp)}{(lamp.IsOn || Drowns(lamp) ? "" : " and light it")}", lamp => $"one of {Flasks} flasks, {FlaskSeconds} s more", lamp =>
            {
                Rules.Stats.Change(_oil, -Fixed.One);
                lamp.Set(TideKeys.Oil, Math.Min(Holds(lamp), OilIn(lamp) + FlaskSeconds));
                if (!Drowns(lamp)) lamp.Set(StateKeys.On, true);
            });

        Sim.Verbs.SetTerms(VerbNames.Take, new VerbTerms
        {
            Label = (_, u) => $"Take the {Label(u.Target)}",
            Note = (_, u) => u.Target.Def.Name == TideDefs.OilCan ? $"{FlasksInCan} flasks of oil" : u.Target.Def.Name == TideDefs.Lantern ? $"{OilIn(u.Target)} s of oil" : "one of the four things",
            Refusal = (_, u) => u.Target.Placement == EntityPlacement.Held ? Never : Reason.None,
        });
        Sim.Verbs.Register(TideDefs.OilCan, VerbNames.Take, (_, agent, can, _) =>
        {
            Rules.Stats.Change(_oil, Fixed.Of(FlasksInCan));
            World.Entities.Remove(can);
            Say($"{agent.Name[..agent.Name.IndexOf(' ')]} finds {FlasksInCan} flasks of oil.");
            return true;
        });
        Register(TideVerbs.SetDown, u => $"Set the {Label(u.Target)} down", _ => "here", u => u.Target.Placement == EntityPlacement.Held ? Reason.None : Never,
            (agent, item) => World.Entities.PlaceInCells(item, agent.Cell));

        Register(TideVerbs.Study, u => StudyLabel(ClueOf(u.Target)), u => StudyNote(u.Agent, u.Target), u =>
            u.Target.Get(TideKeys.Known).AsBool ? No("you know what it says: see the notebook (N)")
            : !IsLit(u.Target.Cell) && !IsLit(u.Agent.Cell) ? No("too dark to make it out: bring a light") : Reason.None, Study);
        for (int i = 0; i < 4; i++)
        {
            int who = i;
            Register(TideVerbs.NameOne + who, u => RelicOf(u.Agent) is { } relic ? $"Name {Lore.Name(Question.Who, who)}, with {Lore.Name(Question.What, WhichOf(relic))}" : "Bind the tide here",
                _ => "right: the tide turns; wrong: the sea leaps up", u =>
                    RelicOf(u.Agent) is not { } relic ? who == 0 ? No("bring one of the four things here first") : Never
                    : (_tried >> new Answer(who, WhichOf(relic), WhichOf(u.Target)).Index & 1) != 0 ? No("that was tried, and was wrong") : Reason.None,
                (agent, place) => NameOne(agent, who, place));
        }
        Register(TideVerbs.Flare, _ => "Fire the flare", _ => "a boat takes three minutes, and takes off whoever is on the roof then: half a victory", _ =>
            Story.State.Flag("flare") ? No("it has been fired") : SeaLevel < BoatFrom ? No("no boat can cross the reef yet: the water must stand higher") : Reason.None,
            (agent, _) =>
            {
                Story.Raise("flare", agent);
                return true;
            });
        SetUpTending();
    }

    private void Register(string verb, Func<VerbUse, string> label, Func<VerbUse, string> note, Func<VerbUse, Reason> refusal, Func<Agent, Entity, bool> effect)
    {
        Sim.Verbs.SetTerms(verb, new VerbTerms
        {
            Label = (_, u) => label(u),
            Note = (_, u) => note(u),
            Refusal = (_, u) => refusal(u),
            Cost = verb == TideVerbs.Study ? (_, u, usual) => usual with { Seconds = Has(u.Agent, Hurdle.Learning) >= 5 ? 1.8 : usual.Seconds } : null,
        });
        Sim.Verbs.Register(verb, (_, agent, e, _) => effect(agent, e));
    }

    private void Lamp(string verb, Func<Agent, Entity, Reason> refusal, Func<Entity, string> label, Func<Entity, string> note, Action<Entity> effect) =>
        Register(verb, u => label(u.Target), u => note(u.Target), u => refusal(u.Agent, u.Target), (_, lamp) =>
        {
            effect(lamp);
            return true;
        });

    private VerbTerms DoorTerms() => new()
    {
        Label = (_, u) => $"Open the {Label(u.Target)}",
        Note = (_, u) => HeadAt(u.Target) > 0.05 ? "WATER STANDS BEHIND IT" : "",
        Refusal = (_, u) => u.Agent.Team == DrownedTeam ? Never : u.Target.IsOpen ? Never : HeadAt(u.Target) > PressedShut ? No($"the water presses it shut, {HeadAt(u.Target):0.0} m of it") : Reason.None,
    };

    private int Has(Agent agent, Hurdle skill) => MemberOf(agent)?.Skill(skill) ?? 0;

    /// <summary>The one of the four things somebody has with them.</summary>
    public Entity? RelicOf(Agent agent) => World.Entities.HeldBy(agent).FirstOrDefault(e => e.Def.Name == TideDefs.Relic);

    // ---- clues ----

    private static string StudyLabel(Clue clue) => (clue.Hurdle, clue.Look) switch
    {
        (Hurdle.Learning, _) => $"Decipher: {clue.Title.ToLowerInvariant()}",
        (Hurdle.Strength, _) => $"Force it open: {clue.Title.ToLowerInvariant()}",
        (Hurdle.Calm, _) => $"Look closely: {clue.Title.ToLowerInvariant()}",
        (_, "prints" or "portrait" or "box") => $"Look at: {clue.Title.ToLowerInvariant()}",
        _ => $"Read: {clue.Title.ToLowerInvariant()}",
    };

    private string StudyNote(Agent agent, Entity e)
    {
        var clue = ClueOf(e);
        if (clue.Hurdle == Hurdle.None) return "";
        string risk = clue.Hurdle switch { Hurdle.Learning => "failing costs 1 nerve", Hurdle.Strength => "failing is loud", _ => "failing costs 2 nerve" };
        return $"{Odds(MemberOf(agent)!, e)} % with {clue.Hurdle} {Has(agent, clue.Hurdle)}, {risk}";
    }

    private int Bonus(Member who, Entity e) => (int)e.Get(TideKeys.Tried).AsNumber + (HasCompany(who) ? 1 : 0);

    /// <summary>The chance, in percent, of somebody making out a clue now: skill, one for each try before, one for company, and what is in the bag.</summary>
    public int Odds(Member who, Entity e)
    {
        var clue = ClueOf(e);
        return clue.Hurdle == Hurdle.None ? 100 : Percent(who.Skill(clue.Hurdle) + Bonus(who, e) - clue.Difficulty);
    }

    private static int Percent(int ahead)
    {
        int all = Bag.Sum(t => t.Count);
        int good = Bag.Sum(t => t.Token == "gull" || t.Token != "undertow" && ahead + t.Value >= 0 ? t.Count : 0);
        return (good * 100 + all / 2) / all;
    }

    private bool Test(Member who, Hurdle skill, int difficulty, int bonus)
    {
        int percent = Percent(who.Skill(skill) + bonus - difficulty);
        var result = Rules.Check(RuleOwner.Of(who.Agent), skill.ToString().ToLowerInvariant()).Against(Fixed.Of(difficulty)).With("help and earlier tries", Fixed.Of(bonus)).Draw(_bag).Resolve();
        string token = result.Drawn?.Kind ?? "";
        if (result.Drawn is { } piece) _bag.Return(piece);
        LastCheck = new(who, skill, who.Skill(skill) + bonus, difficulty, percent, token, (int)Fixed.Whole(result.DrawValue), result.Success);
        Checked?.Invoke(LastCheck);
        return result.Success;
    }

    private bool Study(Agent agent, Entity e)
    {
        var who = MemberOf(agent);
        if (who == null) return false;
        var clue = ClueOf(e);
        if (clue.Hurdle != Hurdle.None && !Test(who, clue.Hurdle, clue.Difficulty, Bonus(who, e)))
        {
            e.Set(TideKeys.Tried, e.Get(TideKeys.Tried).AsNumber + 1);
            switch (clue.Hurdle)
            {
                case Hurdle.Learning:
                    Say($"{who.First} cannot make sense of it yet. The next try will be easier.");
                    Unnerve(who, 1);
                    break;
                case Hurdle.Strength:
                    Say($"It will not give yet, and the noise carries. The next try will be easier.");
                    MakeNoise(agent.Cell, 16, agent);
                    break;
                default:
                    Say($"{who.First} has to look away. The next try will be easier.");
                    Unnerve(who, 2);
                    break;
            }
            return true;
        }
        e.Set(TideKeys.Known, true);
        Story.Raise("clue", agent, clue.Id, clue.Text);
        return true;
    }

    /// <summary>The clues the party has understood, in the order of their numbers.</summary>
    public IEnumerable<Clue> Known => World.Entities.All.Where(e => e.Def.Name == TideDefs.Clue && e.Get(TideKeys.Known).AsBool).Select(ClueOf).OrderBy(c => c.Id);

    /// <summary>What a clue the party has says outright is out. The rest is for the player to think about.</summary>
    public bool CrossedOut(Question q, int value) => Known.Any(c => c.CrossesOut is { } x && x.Question == q && x.Out == value);

    /// <summary>The answers that were tried and were wrong.</summary>
    public IEnumerable<Answer> Tried => Enumerable.Range(0, Answer.Count).Where(i => (_tried >> i & 1) != 0).Select(Answer.At);

    /// <summary>All answers that fit what the party knows. For bots, and for telling the player afterwards; the screen does not show it.</summary>
    public IEnumerable<Answer> StillPossible()
    {
        ulong left = ~_tried;
        foreach (var clue in Known) left &= clue.Allows;
        return Enumerable.Range(0, Answer.Count).Where(i => (left >> i & 1) != 0).Select(Answer.At);
    }

    // ---- the player's own marks in the notebook ----

    private readonly byte[] _marks = new byte[12];
    /// <summary>What the player has noted beside a name: 0 nothing, 1 crossed out, 2 ringed.</summary>
    public int MarkOf(Question q, int value) => _marks[4 * (int)q + value];
    public void SetMark(Question q, int value, int mark) => _marks[4 * (int)q + value] = (byte)(((mark % 3) + 3) % 3);

    // ---- the answer ----

    private bool NameOne(Agent agent, int who, Entity place)
    {
        if (RelicOf(agent) is not { } relic || _ebbing) return false;
        var said = new Answer(who, WhichOf(relic), WhichOf(place));
        if (said == Puzzle.Answer)
        {
            _ebbing = true;
            foreach (var d in Drowned) _dissolving.Add(d.Id);
            Story.Raise("right", agent);
            return true;
        }
        _tried |= 1ul << said.Index;
        _called++;
        LeapUp();
        foreach (var m in _party) Unnerve(m, 1);
        Story.Raise("wrong", agent, said.Index);
        if (_options.Drowned) Rise(agent.Cell);
        return true;
    }
}
