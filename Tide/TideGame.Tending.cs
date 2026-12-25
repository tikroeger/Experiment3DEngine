using Sim;
using Sim.Rules;

namespace Tide;

/// <summary>What people do for one another, and the one list of everything somebody can do.</summary>
public sealed partial class TideGame
{
    private static WorkCost CostOf(string verb) => verb switch
    {
        Dress => new(4, 6), Rouse => new(4, 6), Steady => new(3, 4), Carry => new(1.5, 4), LayDown => new(0.5, 1), _ => new(0.4, 1),
    };

    private void SetUpTending()
    {
        Sim.Jobs.Register(new JobDef(TendJob)
        {
            Stance = JobStance.Beside,
            Cost = (_, _, job) => CostOf(job.Data.AsText.Split(':')[0]),
            Check = (_, agent, job, _) => WhomAndHow(agent, job) is not var (who, verb, other) ? Reason.TargetGone
                : other.CarriedBy >= 0 ? No($"somebody carries {other.First} already")
                : other.Agent.Cell != job.Target.Cell ? No($"{other.First} is not there any more")
                : WhyNot(who, verb, other, job.With) is not { } why ? Reason.None
                : No(why != "" ? why : $"there is no need of that for {other.First} any more"),
            Complete = (_, agent, job) =>
            {
                if (WhomAndHow(agent, job) is not var (who, verb, other)) return JobResult.Failed(Reason.TargetGone);
                return Tend(who, verb, other, job.With) ? JobResult.Finished : JobResult.Failed(Reason.Refused);
            },
        });
    }

    /// <summary>
    /// What to tell the player when somebody of the party could not do what they were sent to do; null if there is nothing to
    /// tell: they were given another order or stopped, or it is about none of the party.
    /// </summary>
    public string? WhyFailed(Agent agent, Reason why) =>
        MemberOf(agent) is not { } who || why == Reason.Replaced || why == Reason.Cancelled || why == Reason.TurnOver ? null
        : (why.Text ?? (why == Reason.Unreachable ? "the way there is shut now" : null)) is { Length: > 0 } text ? $"{who.First}: {text}." : null;

    private (Member Who, string Verb, Member Other)? WhomAndHow(Agent agent, WorkOrder job)
    {
        string[] parts = job.Data.AsText.Split(':');
        return MemberOf(agent) is { } who && parts.Length == 2 && int.TryParse(parts[1], out int id) && id >= 0 && id < _party.Count ? (who, parts[0], _party[id]) : null;
    }

    private string? WhyNot(Member who, string verb, Member other, Entity? item) => verb switch
    {
        // Whoever is carried is with the bearer, not where they were picked up: nobody else can reach them.
        _ when who == other || other.State is MemberState.Drowned or MemberState.Away || other.CarriedBy >= 0 => "",
        Dress when who.Profile.Dressings == 0 || other.Wounds >= other.Profile.Wounds => "",
        Dress => who.Dressings > 0 ? null : "no dressings left",
        Rouse => other.State == MemberState.Down && who.Profile.Dressings == 0 ? null : "",
        Steady => other.State == MemberState.Frightened || other.State == MemberState.Well && other.Nerve < other.Profile.Nerve - 1 && who.Profile.Calm >= 4 ? null : "",
        Carry when other.State != MemberState.Down => "",
        Carry => who.Carrying == null ? null : $"{who.First} carries somebody already",
        Hand => item == null || item.HolderId != who.Agent.Id || other.State != MemberState.Well ? "" : null,
        _ => "",
    };

    private bool Tend(Member who, string verb, Member other, Entity? item)
    {
        switch (verb)
        {
            case Dress:
                if (!Rules.Stats.TrySpend(PoolOf(who, "dressings"), Fixed.One)) return false;
                Rules.Stats.Change(PoolOf(other, "wounds"), Fixed.Of(2));
                GetUp(other);
                Say($"{who.First} dresses {other.First}'s wounds.");
                return true;
            case Rouse:
                if (!Test(who, Hurdle.Calm, 3, 0))
                {
                    Say($"{other.First} does not come round.");
                    return true;
                }
                Rules.Stats.Change(PoolOf(other, "wounds"), Fixed.One);
                GetUp(other);
                Say($"{other.First} comes round.");
                return true;
            case Steady:
                if (other.State == MemberState.Frightened) Recover(other);
                else Rules.Stats.Change(PoolOf(other, "nerve"), Fixed.Of(3));
                Say($"{who.First} steadies {other.First}.");
                return true;
            case Carry:
                PickUp(who, other);
                return true;
            case Hand:
                return item != null && World.Entities.GiveTo(other.Agent, item);
            default:
                return false;
        }
    }

    private void GetUp(Member who)
    {
        if (who.State != MemberState.Down) return;
        who.State = MemberState.Well;
        who.Left = 0;
        who.Agent.CanWork = true;
        if (who.Nerve < 2) Rules.Stats.Set(PoolOf(who, "nerve"), Fixed.Of(2));
    }

    // ---- everything somebody can do ----

    /// <summary>What somebody could do to a thing, what a click does first. What is not possible is listed with the reason why.</summary>
    public List<TideAction> ActionsFor(Member who, Entity e)
    {
        if (!e.Alive || !who.Able) return [];
        return Sim.ActionsOn(who.Agent, e).Select(a => new TideAction(a.Label, a.Verb, e, null, a.Cost, a.Possible ? null : a.Refusal.Text ?? a.Refusal.ToString(), a.Note)).ToList();
    }

    /// <summary>What somebody could do for another of the party.</summary>
    public List<TideAction> ActionsFor(Member who, Member other)
    {
        var list = new List<TideAction>();
        if (!who.Able) return list;
        if (who == other)
        {
            if (who.Carrying is { } carried) list.Add(new($"Lay {carried.First} down", LayDown, null, who, CostOf(LayDown)));
            foreach (var item in World.Entities.HeldBy(who.Agent)) list.AddRange(ActionsFor(who, item));
            return list;
        }
        Offer(Dress, $"Dress {other.First}'s wounds", $"+2 health, {who.Dressings} {(who.Dressings == 1 ? "dressing" : "dressings")} left");
        Offer(Rouse, $"Bring {other.First} round", $"{Percent(who.Skill(Hurdle.Calm) - 3)} % with Calm {who.Skill(Hurdle.Calm)}");
        Offer(Carry, $"Carry {other.First}", who.Profile.Strength > 3 ? "" : "slow");
        Offer(Steady, $"Steady {other.First}", "+3 nerve");
        foreach (var item in World.Entities.HeldBy(who.Agent)) Offer(Hand, $"Give {other.First} the {Label(item)}", IsLamp(item) ? $"{OilIn(item)} s of oil" : "", item);
        return list;

        void Offer(string verb, string label, string note, Entity? item = null)
        {
            string? why = WhyNot(who, verb, other, item);
            if (why != "") list.Add(new(label, verb, null, other, CostOf(verb), why, note) { Item = item });
        }
    }

    /// <summary>
    /// Is this what somebody is about already, on the way there or at it? Told again they go on: from the start again,
    /// every impatient click would put off the end of it.
    /// </summary>
    private static bool IsAbout(Member who, TideAction action) => action.Thing is { } thing
        ? who.Agent.InteractTarget == thing && who.Agent.InteractVerb == action.Verb
        : action.Other is { } other && who.Agent.Job is { Name: TendJob } job && job.Data.AsText == TendData(action.Verb, other) && job.With == action.Item && job.Target.Cell == other.Agent.Cell;

    private static string TendData(string verb, Member other) => $"{verb}:{other.Index}";

    /// <summary>Who of the party is about to help somebody who is down, on the way there or at it; null if nobody.</summary>
    public Member? HelperOf(Member down) => _party.FirstOrDefault(m => m.Able && m.Agent.Job is { } job && job.Name == TendJob
        && WhomAndHow(m.Agent, job) is (_, Dress or Rouse or Carry, var other) && other == down);

    /// <summary>Walks there and does it. The answer says why not, if it is not possible (now).</summary>
    public OrderResult Order(Member who, TideAction action)
    {
        if (!who.Able) return No($"{who.First} cannot do anything now");
        if (!action.Possible) return No(action.WhyNot!);
        if (IsAbout(who, action)) return OrderResult.Ok;
        if (action.Thing is { } thing) return Sim.OrderInteract(who.Agent, thing, action.Verb);
        if (action.Verb == LayDown)
        {
            if (Sim.Mode == TimeMode.TurnBased && !Sim.SpendActionPoints(who.Agent, CostOf(LayDown).ActionPoints)) return Reason.NotEnoughPoints;
            PutDown(who);
            return OrderResult.Ok;
        }
        return Sim.OrderWork(who.Agent, TendJob, action.Other!.Agent.Cell, action.Item, TendData(action.Verb, action.Other));
    }

    public OrderResult OrderMove(Member who, Int3 goal) => who.Able ? Sim.OrderMove(who.Agent, goal) : No($"{who.First} cannot do anything now");

    /// <summary>
    /// Has the others go along with somebody who has just been sent off to do something far away: whoever is near enough
    /// already, or has work of their own, stays. So a party that is chosen together stays together, and in its light.
    /// Returns how many go. Not in turn mode, where everybody has a turn of their own.
    /// </summary>
    public int GoWith(IEnumerable<Member> others, Member who)
    {
        if (Sim.Mode == TimeMode.TurnBased || who.Agent.Goal is not { } goal) return 0;
        const int near = 4;
        var places = Nav.NearbyStandable(World, goal, 12, who.Agent.WadeBonus, who.Agent).Skip(1).ToList();
        int gone = 0;
        foreach (var other in others.Where(m => m != who && m.Able).ToList())
        {
            var agent = other.Agent;
            if (agent.InteractTarget != null || agent.Job != null || Math.Abs(agent.X - goal.X) + Math.Abs(agent.Z - goal.Z) <= near && Math.Abs(agent.Y - goal.Y) < 2) continue;
            int free = places.FindIndex(c => Sim.OrderMove(agent, c));
            if (free < 0) continue;
            places.RemoveAt(free);
            gone++;
        }
        return gone;
    }

    /// <summary>Sends several people to one place, each to a cell of their own. Returns how many go.</summary>
    public int OrderMove(IEnumerable<Member> group, Int3 goal) => Sim.OrderGroupMove(group.Where(m => m.Able).Select(m => m.Agent).ToList(), goal);
}
