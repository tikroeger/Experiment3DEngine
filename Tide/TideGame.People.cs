using Sim;
using Sim.Ai;
using Sim.Rules;

namespace Tide;

/// <summary>What the evening does to people: wounds, nerve, fright, falling and drowning, and being carried.</summary>
public sealed partial class TideGame
{
    /// <summary>Nerve a second, in thousandths: lost alone in the dark, lost in the dark with somebody near, won back in the light.</summary>
    private const int DarkAlone = -28, DarkTogether = -12, InLight = 12;
    private const int FrightTicks = 5 * 60, SightAgainTicks = 40 * 60;
    /// <summary>How long somebody who is down lives with their face in the water, in seconds.</summary>
    private const int BreathSeconds = 40;
    /// <summary>Deeper than this, in metres, nobody can stand: it wears them out until they go under.</summary>
    private const double OverTheHead = 1.3;
    public const float CarryingPace = 0.62f;

    private void SetUpParty()
    {
        var start = World.Routes["party"].Points;
        foreach (var profile in MemberProfile.All)
        {
            var who = new Member(this, _party.Count, profile);
            _party.Add(who);
            var agent = Sim.Spawn(profile.Name, start[who.Index].Cell);
            agent.Speed = profile.Speed;
            agent.WadeBonus = profile.Wades;
            agent.CarrySlots = 4;
            agent.Initiative = 10 - who.Index; // the party moves before what hunts it
            var owner = RuleOwner.Of(agent);
            Rules.Stats.Define(owner, "learning", Fixed.Of(profile.Learning));
            Rules.Stats.Define(owner, "strength", Fixed.Of(profile.Strength));
            Rules.Stats.Define(owner, "calm", Fixed.Of(profile.Calm));
            Rules.Stats.DefinePool(owner, "wounds", Fixed.Of(profile.Wounds));
            Rules.Stats.DefinePool(owner, "nerve", Fixed.Of(profile.Nerve));
            Rules.Stats.DefinePool(owner, "dressings", Fixed.Of(profile.Dressings));
            Story.State.Tag(agent, "party");
        }
        // Two lanterns between three: the first choice of the evening.
        foreach (int bearer in new[] { 0, 1 })
        {
            var lantern = World.Entities.Create(TideDefs.Lantern);
            lantern.Set(TideKeys.Name, $"lantern_{bearer + 1}");
            lantern.Set(TideKeys.Oil, bearer == 0 ? TideDefs.LanternHolds : 180);
            lantern.Set(StateKeys.On, bearer == 0);
            World.Entities.GiveTo(_party[bearer].Agent, lantern);
        }
    }

    private void SetUpPeople()
    {
        Rules.Stats.Depleted += stat =>
        {
            if (stat.Owner.Kind != OwnerKind.Agent || MemberOf(Sim.AgentById(stat.Owner.Id)) is not { } who) return;
            if (stat.Name == "wounds") Fall(who);
            else if (stat.Name == "nerve") Frighten(who);
        };
        Sim.AddSystem("tide.people", StepPhase.AfterAgents, 30, step =>
        {
            foreach (var who in _party) Mind(who, step);
            PassForThoseWhoCannot();
        });
        Sim.TurnEnded += agent =>
        {
            if (MemberOf(agent) is not { State: MemberState.Frightened } who) return;
            who.Ran = false;
            who.Left -= FrightTicks / 2; // a fright lasts two turns
            if (who.Left <= 0) Recover(who);
        };
    }

    private Stat PoolOf(Member who, string name) => Rules.Stats.Get(RuleOwner.Of(who.Agent), name);

    /// <summary>Is anybody else of the party who is on their feet near?</summary>
    public bool HasCompany(Member who) => CompanyOf(who) > 0;

    /// <summary>How many others of the party who are on their feet are near.</summary>
    private int CompanyOf(Member? who) => who == null ? 0 : _party.Count(m => m != who && m.Able && Math.Abs(m.Agent.X - who.Agent.X) + Math.Abs(m.Agent.Z - who.Agent.Z) < 5 && Math.Abs(m.Agent.Y - who.Agent.Y) < 2);

    private void Mind(Member who, StepInfo step)
    {
        if (who.Used > 0) who.Used -= step.Elapsed;
        if (who.State == MemberState.Frightened) MindFright(who, step);
        if (!NewSecond(step) || who.State is MemberState.Drowned or MemberState.Away || who.CarriedBy >= 0) return;

        var cell = who.Agent.Cell;
        double depth = DepthAt(cell);
        if (who.State == MemberState.Down)
        {
            who.Left = depth > 0.4 ? who.Left - 1 : BreathSeconds;
            if (who.Left == BreathSeconds / 2) Say($"{who.First} is drowning! Somebody must pull {who.First} out of the water.");
            if (who.Left <= 0) Drown(who);
            return;
        }
        bool dark = !IsLit(cell);
        Rules.Stats.SetBaseRate(PoolOf(who, "nerve"), dark ? HasCompany(who) ? DarkTogether : DarkAlone : InLight);
        if (depth > OverTheHead && Sim.Time / 60 % 4 == 0) Wound(who, 1, $"{who.First} is out of their depth!");
        if (who.Used <= 0 && Drowned.Any(d => Sees(who, d)))
        {
            who.Used = SightAgainTicks;
            Unnerve(who, 1);
        }
    }

    private bool Sees(Member who, Agent other) =>
        Math.Abs(other.X - who.Agent.X) + Math.Abs(other.Z - who.Agent.Z) < 9 && Perception.HasLineOfSight(World, Perception.EyePosition(who.Agent), Perception.EyePosition(other));

    private void Unnerve(Member who, int points)
    {
        if (who.State == MemberState.Well) Rules.Stats.Change(PoolOf(who, "nerve"), -Fixed.Of(points));
    }

    /// <summary>Somebody is hurt.</summary>
    public void Wound(Member who, int points, string how)
    {
        if (who.State is not (MemberState.Well or MemberState.Frightened)) return;
        Say(how);
        Story.Raise("wounded", who.Agent, points);
        Rules.Stats.Change(PoolOf(who, "wounds"), -Fixed.Of(points));
    }

    private void Fall(Member who)
    {
        if (who.State is MemberState.Down or MemberState.Drowned) return;
        PutDown(who);
        who.State = MemberState.Down;
        who.Left = BreathSeconds;
        who.Agent.CanWork = false;
        Sim.Stop(who.Agent);
        Sim.PutDownEverything(who.Agent);
        Say($"{who.First} is down! The doctor can help, and anybody can carry {who.First} away.");
        Story.Raise("down", who.Agent);
    }

    private void Drown(Member who)
    {
        who.State = MemberState.Drowned;
        Say($"The water has taken {who.Name}.");
        Sim.TakeOut(who.Agent);
        Story.Raise("drowned", who.Agent);
    }

    // ---- fright ----

    private void Frighten(Member who)
    {
        if (who.State != MemberState.Well) return;
        PutDown(who);
        who.State = MemberState.Frightened;
        who.Left = FrightTicks;
        who.Ran = false;
        who.Agent.CanWork = false;
        Sim.Stop(who.Agent);
        Say($"{who.First}'s nerve breaks!");
        Story.Raise("frightened", who.Agent);
    }

    private void MindFright(Member who, StepInfo step)
    {
        bool turns = Sim.Mode == TimeMode.TurnBased;
        if (!who.Ran && who.Agent.IsHere() && (!turns || Sim.ActiveAgent == who.Agent))
        {
            who.Ran = true;
            if (Refuge(who) is { } safe && safe != who.Agent.Cell) RunTo(who, safe);
        }
        if (turns) return;
        who.Left -= step.Elapsed;
        if (who.Left <= 0) Recover(who);
    }

    private void RunTo(Member who, Int3 goal)
    {
        if (Sim.OrderMove(who.Agent, goal) || Sim.Mode != TimeMode.TurnBased) return;
        var reach = Sim.ReachableCells(who.Agent);
        if (reach.Count > 0) Sim.OrderMove(who.Agent, reach.Keys.MinBy(c => (Math.Abs(c.X - goal.X) + Math.Abs(c.Z - goal.Z) + 4 * Math.Abs(c.Y - goal.Y), c.Y, c.Z, c.X)));
    }

    /// <summary>Where somebody runs who has lost their nerve: to the nearest light, else away from what is after them.</summary>
    private Int3? Refuge(Member who)
    {
        Int3? best = null;
        double most = double.MinValue;
        int steps = 0;
        foreach (var cell in Nav.NearbyStandable(World, who.Agent.Cell, 160, who.Agent.WadeBonus, who.Agent))
        {
            double score = (IsLit(cell) ? 30 : 0) - 0.2 * steps++ - 20 * DepthAt(cell);
            foreach (var d in Drowned) score += Math.Min(8, Math.Abs(d.X - cell.X - 0.5) + Math.Abs(d.Z - cell.Z - 0.5));
            if (score > most) (best, most) = (cell, score);
        }
        return best;
    }

    private void Recover(Member who)
    {
        who.State = MemberState.Well;
        who.Left = 0;
        who.Agent.CanWork = true;
        Rules.Stats.Set(PoolOf(who, "nerve"), Fixed.Of(3));
        Say($"{who.First} has pulled together again.");
    }

    /// <summary>In turn mode nobody waits for somebody who can do nothing.</summary>
    private void PassForThoseWhoCannot()
    {
        if (Sim.Mode != TimeMode.TurnBased || Sim.ActionInProgress || MemberOf(Sim.ActiveAgent) is not { } who || who.Able) return;
        if (who.State != MemberState.Frightened || who.Ran) Sim.EndTurn();
    }

    // ---- carrying ----

    private void PickUp(Member who, Member other)
    {
        if (!Sim.TakeOut(other.Agent)) return;
        other.CarriedBy = who.Index;
        who.Agent.Speed = who.Profile.Speed * (who.Profile.Strength > 3 ? 0.9f : CarryingPace);
        Say($"{who.First} carries {other.First}.");
    }

    /// <summary>Whoever is carried is put down where the bearer stands.</summary>
    private void PutDown(Member bearer)
    {
        if (bearer.Carrying is not { } other) return;
        other.CarriedBy = -1;
        bearer.Agent.Speed = bearer.Profile.Speed;
        Sim.BringBack(other.Agent, bearer.Agent.Cell);
        other.Left = BreathSeconds;
    }
}
