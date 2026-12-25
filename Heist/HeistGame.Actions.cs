using Sim;
using Sim.Ai;

namespace Heist;

public sealed partial class HeistGame
{
    public const double PickLoudness = 4, BangLoudness = 16, GlassLoudness = 18, CoinLoudness = 11, BellLoudness = 24;
    public const double ThrowRange = 11;

    /// <summary>A coin landed, a pane broke: something that is heard and worth showing.</summary>
    private void MakeNoise(Int3 at, double loudness, Agent? by = null) => Sim.EmitNoise(Vec3d.CentreOf(at), loudness, by);

    private void RegisterVerbs()
    {
        VerbHandler breakIn = (_, agent, e, _) =>
        {
            e.Set(StateKeys.Locked, false);
            if (Picks(agent))
            {
                if (e.Def.Name == HeistDefs.Case) e.Set(StateKeys.Open, true);
                return true;
            }
            e.Set(HeistKeys.Broken, true);
            e.Set(StateKeys.Open, true);
            MakeNoise(agent.Cell, e.Def.Name == HeistDefs.Case ? GlassLoudness : BangLoudness, agent);
            return true;
        };
        Sim.Verbs.Register(HeistVerbs.BreakIn, breakIn);
        // Saves up to 17cb0d1 may have somebody at it under the names it had; nothing offers these any more.
        foreach (string old in new[] { HeistVerbs.OldPick, HeistVerbs.OldForce }) Sim.Verbs.Register(old, (sim, agent, e, with) => e.IsLocked && CanBreakIn(agent) && breakIn(sim, agent, e, with));

        Sim.Verbs.Register(HeistVerbs.Wire, (_, _, e, _) =>
        {
            e.Set(StateKeys.On, !e.IsOn);
            return true;
        });
        Sim.Verbs.Register(HeistVerbs.DriveOff, (_, agent, _, _) =>
        {
            foreach (var who in Free.Where(AtVan).ToArray()) Stow(who.Agent); // nobody drives off with it on their knees
            if (!Aboard(Find("crown"))) return false;
            Story.Raise("drive_off", agent);
            return true;
        });
        Sim.Verbs.Register(HeistVerbs.Throw, (_, agent, coin, _) =>
        {
            if (MemberOf(agent) is not { CoinTarget: { } target } who) return false;
            who.CoinTarget = null;
            if (!CanThrowTo(who, target) || !World.Entities.PlaceInCells(coin, target)) return false;
            MakeNoise(target, CoinLoudness); // nobody's: the guards hear a sound, not a person
            return true;
        });
    }

    /// <summary>While somebody works on a lock it scratches, once a second.</summary>
    private void ScratchAtLocks(StepInfo step)
    {
        if (!step.TimeAdvances || step.Tick % 60 != 0) return;
        foreach (var who in _crew)
            if (IsPicking(who)) MakeNoise(who.Agent.Cell, PickLoudness, who.Agent);
    }

    /// <summary>Is somebody at work on a lock, without a sound but for the scratching?</summary>
    public bool IsPicking(CrewMember who) => IsBreakingIn(who.Agent) && Picks(who.Agent);

    private static bool IsBreakingIn(Agent agent) => agent is { Moving: false, InteractVerb: HeistVerbs.BreakIn or HeistVerbs.OldPick or HeistVerbs.OldForce };

    /// <summary>A lock has been opened: whoever else is at it has nothing left to do there, and stops the noise.</summary>
    private void LeaveLock(Entity opened, Agent? by)
    {
        foreach (var who in Free)
            if (who.Agent != by && who.Agent.InteractTarget == opened && IsBreakingIn(who.Agent)) Sim.Stop(who.Agent);
    }

    // ---- throwing ----

    /// <summary>Can a coin be thrown so that it lands in a cell? It must be near enough, in view, and have a floor to land on.</summary>
    public bool CanThrowTo(CrewMember who, Int3 cell)
    {
        var agent = who.Agent;
        var eye = Perception.EyePosition(agent);
        var spot = new Vec3d(cell.X + 0.5, cell.Y + 0.4, cell.Z + 0.5);
        return eye.DistanceTo(spot) <= ThrowRange && Nav.IsStandable(World, cell, ignoreFill: true) && Perception.HasLineOfSight(World, eye, spot);
    }

    /// <summary>Throws one of the carried coins at a cell. False if there is none, or it cannot be.</summary>
    public bool OrderThrow(CrewMember who, Int3 cell)
    {
        if (who.Caught || CoinsOf(who).FirstOrDefault() is not { } coin || !CanThrowTo(who, cell)) return false;
        who.CoinTarget = cell;
        if (Sim.OrderInteract(who.Agent, coin, HeistVerbs.Throw)) return true;
        who.CoinTarget = null;
        return false;
    }

    /// <summary>Is somebody back at the van?</summary>
    public bool AtVan(CrewMember who) => World.Zones.Contains("van", who.Agent.Cell);
}
