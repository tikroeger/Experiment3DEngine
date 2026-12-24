using Sim;
using Sim.Ai;
using Sim.Levels;
using Sim.Rules;

namespace Heist;

/// <summary>
/// Puts right what is not as it should be: shuts a door somebody left open, switches the light
/// of a dark room on again, puts the fuses back in.
/// </summary>
public sealed class PutRight : Behaviour
{
    private int _entity = -1;
    private string _verb = "";

    public PutRight() { Priority = 40; }

    public required HeistGame Game { get; init; }

    /// <summary>Remembers a thing to see to as soon as there is nothing more urgent.</summary>
    public void SeeTo(Entity e, string verb) => (_entity, _verb) = (e.Id, verb);

    public override double Score(NpcBrain brain)
    {
        if (_entity < 0 && Game.WhatDarkens(brain.Agent.Cell) is { } dark)
        {
            SeeTo(dark, dark.Def.Name == HeistDefs.FuseBox ? HeistVerbs.Wire : VerbNames.Toggle);
            Game.Notice(brain.Agent, "oddity", dark);
        }
        return _entity >= 0 ? Priority : 0;
    }

    public override void Update(NpcBrain brain, double dt)
    {
        var e = brain.World.Entities.Get(_entity);
        bool done = e == null || (_verb == VerbNames.Close ? !e.IsOpen : e.IsOn);
        if (!done && brain.Interact(e!, _verb) is not (WorkStatus.Done or WorkStatus.Failed)) return;
        _entity = -1;
    }
}

public sealed partial class HeistGame
{
    /// <summary>In less light than this (0 to 255) somebody is only seen from close by.</summary>
    public const int HiddenBelow = 40;
    /// <summary>
    /// What a guard has for a turn: walking on the rounds, and running after somebody. Hunting they are a shade faster
    /// than Wren (16), so nobody gets away in a straight line; one has to get out of sight.
    /// </summary>
    public const int RoundsPoints = 10, HuntingPoints = 17;
    public const string Winded = "winded";
    private const string OpenedByGuard = "guarded";

    private const string ChiefName = "Dorn";

    /// <summary>Is this the chief, who comes when the alarm is raised?</summary>
    public static bool IsChief(Agent guard) => ShortNameOf(guard) == ChiefName;
    /// <summary>What a guard is called where there is little room. (In saves up to af21576 the title is part of the name.)</summary>
    public static string ShortNameOf(Agent guard) => guard.Name[(guard.Name.LastIndexOf(' ') + 1)..];
    /// <summary>A guard's name with the rank, for a sentence.</summary>
    public static string TitleOf(Agent guard) => $"{(IsChief(guard) ? "Chief" : "Warden")} {ShortNameOf(guard)}";

    private NpcArchetype _guard = null!;

    private void SetUpGuards()
    {
        _guard = Npcs.Register(new NpcArchetype
        {
            Name = "museum.guard",
            Senses = new SenseConfig
            {
                FovRadians = 95 * Math.PI / 180, ViewRange = 12, AwarenessGain = 1.5, AwarenessDecay = 0.3,
                SuspiciousAt = 0.35, HearingThreshold = 0.8, MemorySeconds = 25,
                // The dark hides: below this light nobody is seen from more than two steps away.
                MinLight = HiddenBelow, ProximityRange = 2.2,
            },
            ShoutLoudness = 13, TurnSeconds = 2, ReactionSeconds = 0.6,
            Behaviours = [new Patrol(), new PutRight { Game = this }, new Investigate { LookSeconds = 4 }, new Pursue { UseGait = Gait.Run, SearchSeconds = 6, SearchRadius = 4 }],
        });
        Rules.Effects.Define(new EffectDef { Name = Winded, Duration = Duration.Turns(1) });

        if (_options.Guards)
        {
            AddGuard("Hask", "ground_rounds", FirstStop(1));
            AddGuard("Pell", "upper_rounds", FirstStop(2));
        }

        Npcs.TargetSpotted += (guard, target) => Story.Raise("spotted", target, guard.Id);
        Npcs.AlertChanged += (guard, _, now) =>
        {
            guard.MaxActionPoints = now == AlertLevel.Alert ? HuntingPoints : RoundsPoints;
            if (now == AlertLevel.Suspicious && Npcs.BrainOf(guard)?.Interest is { Kind: InterestKind.Glimpse, Source: { } source }) Story.Raise("glimpse", source, guard.Id);
        };
        Npcs.NoiseHeard += (guard, noise, _) =>
        {
            if (noise.Kind != NoiseKind.Alarm && noise.Source is { } source && MemberOf(source) != null) Story.Raise("heard", source, guard.Id);
        };
        Npcs.ExpectationBroken += (guard, e) =>
        {
            var thing = Find(e.Name);
            Notice(guard, thing.Def.Name == HeistDefs.Case ? "theft" : "oddity", thing);
            if (thing.Def.PassableWhenOpen && !thing.Get(HeistKeys.Broken).AsBool) Npcs.BrainOf(guard)?.Behaviour<PutRight>()?.SeeTo(thing, VerbNames.Close);
        };
        Npcs.Caught += OnCaught;
        Rules.Effects.Expired += (effect, _) =>
        {
            if (effect.Name == Winded && effect.Owner.Kind == OwnerKind.Agent && Npcs.BrainOf(Sim.Agents[effect.Owner.Id]) is { } brain) brain.Enabled = true;
        };
        Sim.TurnStarted += agent =>
        {
            if (MemberOf(agent) is { Caught: false } who && Known(who)) who.Warned = true;
        };
        Npcs.GaveUp += (_, target) =>
        {
            if (MemberOf(target) is { } who && !Known(who)) who.Warned = false;
        };
        Sim.TurnStarted += PassKeptTurn;
        Sim.AddSystem("heist.locks", StepPhase.BeforeAgents, 10, ScratchAtLocks);
        Sim.AddSystem("heist.watch", StepPhase.AfterAgents, 60, _ =>
        {
            if (Sim.Mode == TimeMode.RealTime && Watched()) Story.Raise("in_view");
        });
        StateExpectations();
    }

    /// <summary>Where on the round a guard begins this evening.</summary>
    private int FirstStop(ulong guard)
    {
        // SplitMix64: seeds next to each other must not give evenings like each other.
        ulong x = _options.Seed + guard * 0x9E3779B97F4A7C15;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EB;
        return (int)((x ^ (x >> 31)) % 1000);
    }

    /// <param name="first">The stop on the route to begin at; it goes round.</param>
    private Agent AddGuard(string name, string route, int first = 0)
    {
        var walk = World.Routes[route];
        double[] waits = walk.Data.List("wait").Select(w => double.Parse(w, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var points = walk.Points.Select((p, i) => new Waypoint(p.Cell, i < waits.Length ? waits[i] : 0, p.FacingRadians)).ToArray();
        first %= points.Length;
        points = [.. points[first..], .. points[..first]];
        var guard = Sim.Spawn(name, points[0].Cell);
        guard.Team = GuardTeam;
        guard.MaxActionPoints = RoundsPoints;
        Npcs.Add(guard, _guard, new NpcParameters { Waypoints = points });
        SetPace(guard, 1.5f);
        return guard;
    }

    private void SetPace(Agent guard, float walk) => Npcs.SetGaitProfile(guard, new GaitProfile(walk, 7, 3.1f, 10, 1, 2));

    /// <summary>
    /// Tells every guard how the doors and cases should be. Said again after loading, since what an
    /// expectation asks is code; what each guard had noticed is in the save.
    /// </summary>
    private void StateExpectations()
    {
        foreach (var brain in Npcs.Brains) StateExpectations(brain);
    }

    private void StateExpectations(NpcBrain brain)
    {
        foreach (var e in World.Entities.All)
        {
            string name = e.Get(HeistKeys.Name).AsText;
            int id = e.Id;
            Entity Now() => World.Entities.Get(id)!;
            if (e.Def.Name is HeistDefs.SteelDoor or HeistDefs.Door)
            {
                // Judged from the side where there is light to see it by.
                var face = new FaceRef(e.Cell, e.Axis);
                brain.Expect(name, UsuallyLit(e.Cell) || !UsuallyLit(face.Opposite) ? e.Cell : face.Opposite, () => !Now().IsOpen || Now().Get(OpenedByGuard).AsBool);
            }
            else if (e.Def.Name == HeistDefs.Case)
                brain.Expect(name, e.Cell + Int3.Up, () => !Now().IsOpen && World.Entities.ContentsOf(Now()).Count > 0);
        }
    }

    /// <summary>Is a place in a room whose light burns when nobody has touched it?</summary>
    private bool UsuallyLit(Int3 cell) => _circuits.Any(c => c.UsuallyOn && c.Room.Contains(cell));

    /// <summary>A door a guard went through is no reason for the others to worry.</summary>
    private void NoteWhoOpened(Entity door)
    {
        double Off(Agent a) => Math.Abs(a.X - door.Cell.X - 0.5) + Math.Abs(a.Z - door.Cell.Z - 0.5) + 2 * Math.Abs(a.Y - door.Cell.Y);
        door.Set(OpenedByGuard, Sim.Agents.MinBy(Off) is { } nearest && nearest.Team == GuardTeam);
    }

    /// <summary>A guard found something amiss. What one of them has found is no news when another does, until it is put right.</summary>
    internal void Notice(Agent guard, string what, Entity thing)
    {
        if (thing.Get(HeistKeys.Noted).AsBool) return;
        thing.Set(HeistKeys.Noted, true);
        Story.Raise(what, guard, thing.Id, thing.Get(HeistKeys.Name).AsText);
    }

    /// <summary>Does a guard who has recognised an intruder have somebody of the crew in view?</summary>
    public bool Watched()
    {
        foreach (var brain in Npcs.Brains)
        foreach (var p in brain.Percepts)
            if (p.Detected && p.Visible && MemberOf(p.Target) is { Caught: false }) return true;
        return false;
    }

    /// <summary>Is a guard still after somebody, in view or not?</summary>
    public bool Hunted() => Npcs.Brains.Any(b => b.Threat != null);

    /// <summary>How nearly somebody has been recognised, 0 to 1, by the guard who is nearest to it.</summary>
    public double Noticed(CrewMember who)
    {
        double most = 0;
        foreach (var brain in Npcs.Brains) most = Math.Max(most, brain.AwarenessOf(who.Agent));
        return most;
    }

    /// <summary>How light it is where somebody stands, 0 to 255: what the guards see by.</summary>
    public byte LightOn(CrewMember who) => Sim.Lights.LightAt(new Vec3d(who.Agent.X, who.Agent.Y + Perception.EyeHeight, who.Agent.Z).Cell);

    /// <summary>Is somebody in the dark, where only a guard two steps away would see them?</summary>
    public bool Hidden(CrewMember who) => LightOn(who) < HiddenBelow;

    /// <summary>Has any guard recognised this one and not given up yet?</summary>
    private bool Known(CrewMember who)
    {
        foreach (var brain in Npcs.Brains)
            if (brain.PerceptOf(who.Agent) is { Detected: true }) return true;
        return false;
    }

    private void OnCaught(Agent guard, Agent target)
    {
        if (MemberOf(target) is not { Caught: false, Warned: true } who) return;
        if (Rules.Stats.TrySpend(Rules.Stats.Get(RuleOwner.Of(target), "slips"), Fixed.One))
        {
            // Wriggled free: the guard needs a moment to recover.
            Npcs.BrainOf(guard)!.Enabled = false;
            Rules.Effects.Apply(RuleOwner.Of(guard), Winded);
            Story.Raise("slipped", target, guard.Id);
            Say($"{who.Name} slips out of {TitleOf(guard)}'s grip! {(SlipsLeft(who) > 0 ? "That will work once more." : "That will not work again.")}");
            return;
        }
        Say($"{who.Name} is caught by {TitleOf(guard)}.");
        TakeAway(who);
        Story.Raise("caught", target, guard.Id);
    }
}
