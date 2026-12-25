using Sim;
using Sim.Rules;

namespace Tide;

/// <summary>Finding things out: going through the furniture, making out what a clue says, and tests of skill.</summary>
public sealed partial class TideGame
{
    public const string HiddenOil = "oil", HiddenDressing = "dressing", HiddenBrandy = "brandy";

    private void SetUpSearching() => Register(TideVerbs.Search, u => $"Search the {Label(u.Target)}", _ => "", u =>
        !u.Target.Get(TideKeys.Search).AsBool ? Never
        : u.Target.Get(TideKeys.Searched).AsBool ? No("it has been searched")
        : !IsLit(u.Target.Cell) && !IsLit(u.Agent.Cell) ? No("too dark to search: bring a light")
        : DepthAt(u.Target.Cell) > 1 ? No("it is under water") : Reason.None, Search);

    /// <summary>What can be searched and has not been.</summary>
    public IEnumerable<Entity> Unsearched => World.Entities.All.Where(e => e.Get(TideKeys.Search).AsBool && !e.Get(TideKeys.Searched).AsBool);

    private bool Search(Agent agent, Entity e)
    {
        if (MemberOf(agent) is not { } who) return false;
        e.Set(TideKeys.Searched, true);
        string found = e.Get(TideKeys.Hides).AsText, room = RoomAt(e.Cell);
        e.Set(TideKeys.Hides, "");
        bool more = Unsearched.Any(o => o.Get(TideKeys.Hides).AsText.Length > 0 && RoomAt(o.Cell) == room);
        string rest = more ? $"There is something else in the {room}." : Unsearched.Any(o => RoomAt(o.Cell) == room) ? $"Nothing else is hidden in the {room}." : "";
        string what = found switch
        {
            "" => "nothing",
            HiddenOil => "a flask of oil",
            HiddenDressing => "clean linen, good for dressings",
            HiddenBrandy => "brandy, and feels better for it",
            _ => ClueOf(Find(found)).Title.ToLowerInvariant(),
        };
        if (found == HiddenOil) Rules.Stats.Change(_oil, Fixed.One);
        else if (found == HiddenDressing) Rules.Stats.Change(PoolOf(_party[0], "dressings"), Fixed.One);
        else if (found == HiddenBrandy) Rules.Stats.Set(PoolOf(who, "nerve"), Fixed.Of(who.Profile.Nerve));
        else if (found.Length > 0) World.Entities.PlaceInCells(Find(found), agent.Cell);
        Say($"{who.First} finds {what}. {rest}".TrimEnd());
        Story.Raise("searched", agent, text: found);
        return true;
    }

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
}
