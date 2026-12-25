using Sim;
using Sim.Ai;
using Sim.Rules;

namespace Tide;

/// <summary>
/// What one of the Drowned does. It feels for the living and goes to them, but only through the dark: a lit cell it does
/// not enter, and what stands in one it does not touch. At the edge of the light it stands and waits. Caught in light it
/// makes for the dark, and comes apart if there is none near. It opens no doors.
/// </summary>
public sealed class Haunt : Behaviour
{
    private double _strike, _burning, _wait, _stuck;

    public Haunt() { Priority = 10; }

    public required TideGame Game { get; init; }

    public override double Score(NpcBrain brain) => Priority;

    public override void Update(NpcBrain brain, double dt)
    {
        _strike -= dt;
        _wait -= dt;
        _stuck -= dt;
        var me = brain.Agent;
        if (me.Moving) return;
        if (Game.IsLit(me.Cell))
        {
            _burning += dt;
            if (_burning > TideGame.LightKillsAfter) Game.Dissolve(me);
            else if (Game.WayIntoTheDark(me) is { } out_) brain.MoveTo(out_);
            return;
        }
        _burning = 0;

        if (Game.PreyOf(brain) is { } prey)
        {
            if (Game.CanTouch(me, prey))
            {
                brain.FaceTowards(prey.Agent.X, prey.Agent.Z);
                if (_strike > 0) return;
                _strike = TideGame.StrikeEvery;
                Game.Touch(me, prey);
                return;
            }
            if (_stuck > 0) return; // there was no way a moment ago
            if (Game.StepTowards(me, prey.Agent.Cell) is { } step)
            {
                brain.MoveTo(step);
                return;
            }
            _stuck = 0.5;
            if (Game.DoorBefore(me, prey.Agent.Cell) is { } shut) BeatOn(brain, shut);
            else brain.FaceTowards(prey.Agent.X, prey.Agent.Z);
            return;
        }
        // Nobody in view: towards whoever is nearest, slowly, with long rests.
        if (_wait > 0) return;
        if (brain.Interest is { } heard && Game.StepTowards(me, heard.Cell) is { } there) brain.MoveTo(there);
        else if (Game.NearestTo(me) is { } near && Game.StepTowards(me, near.Agent.Cell) is { } closer) brain.MoveTo(closer);
        else if (Game.NearestTo(me) is { } behind && Game.DoorBefore(me, behind.Agent.Cell) is { } door)
        {
            BeatOn(brain, door);
            return;
        }
        else brain.Face(me.Facing + brain.RandomDouble() * 2 - 1);
        _wait = 0.4 + brain.RandomDouble() * 1.6;
    }

    private void BeatOn(NpcBrain brain, Entity door)
    {
        brain.FaceTowards(door.Cell.X + (door.Axis == Axis.X ? 0 : 0.5), door.Cell.Z + (door.Axis == Axis.Z ? 0 : 0.5));
        if (_strike > 0) return;
        _strike = TideGame.StrikeEvery;
        Game.Beat(brain.Agent, door);
    }
}

/// <summary>The Drowned: when they come out of the water, where, and what light and doors do to them.</summary>
public sealed partial class TideGame
{
    public const double LightKillsAfter = 4, StrikeEvery = 2.4;
    /// <summary>What one has for a turn: four steps, where people have six.</summary>
    public const int DrownedPoints = 8;
    /// <summary>How many there are at most, by the second of the evening. A wrong name brings one more for good.</summary>
    private static readonly (int From, int Most)[] Many = [(0, 0), (80, 1), (240, 2), (480, 3), (720, 4), (960, 5)];
    private const int FarthestStep = 26;

    private NpcArchetype _drowned = null!;
    // Saved, see TideGame.Save.cs.
    private int _nextComes = 80 * 60, _called;
    private readonly List<int> _dissolving = new();

    public int DrownedTeam { get; private set; }
    /// <summary>Those of the Drowned that are in the house now.</summary>
    public IEnumerable<Agent> Drowned => Sim.Agents.Where(a => a.Team == DrownedTeam && a.IsHere());

    private void SetUpDrowned()
    {
        DrownedTeam = Sim.Factions.Define("drowned");
        Sim.Factions.Set(DrownedTeam, Factions.Player, Relation.Hostile);
        _drowned = Npcs.Register(new NpcArchetype
        {
            Name = "tide.drowned",
            // They do not see, they feel warmth: all round, and in the dark as well as in the light.
            Senses = new SenseConfig { FovRadians = Math.Tau, ViewRange = 10, DarkNoticeability = 1, AwarenessGain = 1.6, AwarenessDecay = 0.4, HearingThreshold = 1, MemorySeconds = 10 },
            TurnSeconds = StrikeEvery, ReactionSeconds = 0,
            Behaviours = [new Haunt { Game = this }],
        });
        Sim.AddSystem("tide.drowned", StepPhase.AfterAgents, 40, step =>
        {
            foreach (int id in _dissolving)
                if (Sim.AgentById(id) is { } gone) Sim.Despawn(gone, CarriedThings.PutDown);
            _dissolving.Clear();
            if (step.TimeAdvances) StepDrowned(step);
            if (Sim.Mode == TimeMode.RealTime && Sim.Tick % 6 == 0 && Threatened()) Story.Raise("in_view");
        });
    }

    private void StepDrowned(StepInfo step)
    {
        if (!_options.Drowned || _ebbing) return;
        _nextComes -= step.Elapsed;
        if (!NewSecond(step)) return;
        // The water closes over those it has overtaken; they come up again elsewhere.
        foreach (var d in Drowned.ToArray())
            if (DepthAt(d.Cell) > 1.02) Sim.Despawn(d);
        if (_nextComes > 0) return;
        if (Drowned.Count() >= Most()) _nextComes = 5 * 60;
        else if (Rise(near: null)) _nextComes = (18 + Rules.Chance.Stream("drowned").Next(16)) * 60;
        else _nextComes = 3 * 60;
    }

    private int Most() => _called + Many.Last(m => Seconds >= m.From).Most;

    /// <summary>One more comes out of the water: in the dark, where it stands deep enough, and not within reach of anybody.</summary>
    private bool Rise(Int3? near)
    {
        var places = new List<Int3>();
        // Out of the sea at the front steps too, and to the front door.
        foreach (var bed in _sea)
            if (bed.Z is > 2 and < 9 && bed.X is > 16 and < 24) Consider(bed);
        for (int y = _low.Y; y <= _high.Y; y++)
        for (int z = _low.Z; z <= _high.Z; z++)
        for (int x = _low.X; x <= _high.X; x++)
            Consider(new Int3(x, y, z));

        void Consider(Int3 c)
        {
            if (World.GetFill(c).Amt < 60 || !Nav.IsStandable(World, c, wadeBonus: 114) || IsLit(c)) return;
            if (Sim.Agents.Any(a => a.IsHere() && Math.Abs(a.Cell.Y - c.Y) < 3 && Math.Abs(a.X - c.X) + Math.Abs(a.Z - c.Z) < 6)) return;
            places.Add(c);
        }
        if (places.Count == 0) return false;
        // Mostly on the storey where people are, or it would not matter.
        var floors = Able.Select(m => FloorOf(m.Agent.Cell.Y)).ToHashSet();
        var close = places.Where(p => floors.Contains(FloorOf(p.Y))).ToList();
        if (close.Count > 0) places = close;
        var cell = near is { } n ? places.MinBy(p => (Math.Abs(p.X - n.X) + Math.Abs(p.Z - n.Z) + 6 * Math.Abs(p.Y - n.Y), p.Y, p.Z, p.X)) : places[Rules.Chance.Stream("drowned").Next(places.Count)];
        var one = Sim.Spawn("One of the Drowned", cell);
        one.Team = DrownedTeam;
        one.Speed = 1.25f;
        one.FootstepLoudness = 9;
        one.WadeBonus = 114;
        one.MaxActionPoints = DrownedPoints;
        Npcs.Add(one, _drowned);
        if (Sim.Mode == TimeMode.TurnBased) Sim.JoinTurns(one);
        MakeNoise(cell, 14, one);
        string room = RoomAt(cell);
        Say(room.Length > 0 ? $"Something rises from the water: {room}." : "Something climbs out of the sea at the front steps.");
        return true;
    }

    /// <summary>One of them has been too long in the light.</summary>
    internal void Dissolve(Agent one)
    {
        if (_dissolving.Contains(one.Id)) return;
        _dissolving.Add(one.Id);
        Story.Raise("dissolved", one);
        Say("It cannot bear the light, and comes apart.");
    }

    // ---- where they go ----

    private readonly Dictionary<Int3, Int3> _from = new();
    private readonly PriorityQueue<(Int3 Cell, int Steps), (int Way, int Turn)> _next = new();
    private readonly List<(Int3 Cell, float Cost)> _around = new();

    /// <summary>
    /// Looks through all cells one of them can get to, nearest first, or first those that lie <paramref name="towards"/> a
    /// place, and ends where <paramref name="good"/> says so: true is the goal, null no way through. Its own search, because
    /// the engine's cannot be told to keep out of the light.
    /// </summary>
    private Int3? Search(Agent one, Func<Int3, bool?> good, int farthest = FarthestStep, Int3? towards = null)
    {
        int turn = 0;
        _from.Clear();
        _next.Clear();
        _from[one.Cell] = one.Cell;
        _next.Enqueue((one.Cell, 0), default);
        while (_next.TryDequeue(out var at, out _))
        {
            if (at.Steps >= farthest) continue;
            Nav.Neighbours(World, at.Cell, _around, wadeBonus: one.WadeBonus, mover: one);
            foreach (var (n, _) in _around)
            {
                if (_from.ContainsKey(n)) continue;
                var verdict = good(n);
                if (verdict == null) continue;
                _from[n] = at.Cell;
                if (verdict == true) return n;
                _next.Enqueue((n, at.Steps + 1), (at.Steps + 1 + (towards is { } goal ? Off(n, goal) : 0), ++turn));
            }
        }
        return null;
    }

    /// <summary>The first step of the way the last search found.</summary>
    private Int3 FirstStepTo(Int3 goal, Int3 start)
    {
        while (_from[goal] != start) goal = _from[goal];
        return goal;
    }

    /// <summary>How far one place is from another, roughly, with stairs counted double.</summary>
    private static int Off(Int3 a, Int3 b) => Math.Abs(a.X - b.X) + Math.Abs(a.Z - b.Z) + 4 * Math.Abs(a.Y - b.Y);

    private bool TakenByAnother(Agent one, Int3 cell) => Sim.OccupantOf(cell) is { } other && other != one;

    internal Int3? WayIntoTheDark(Agent one) =>
        Search(one, c => TakenByAnother(one, c) ? null : !IsLit(c), 8) is { } dark ? dark : null;

    /// <summary>The next cell on the way to a place through the dark; to the nearest dark cell to it if it cannot be reached. Null if it is as near as it can get.</summary>
    internal Int3? StepTowards(Agent one, Int3 place)
    {
        var start = one.Cell;
        Int3 best = start;
        int least = Off(start, place);
        if (least <= 1) return null;
        var there = Search(one, c =>
        {
            if (IsLit(c) || TakenByAnother(one, c)) return null;
            int off = Off(c, place);
            if (off < least) (best, least) = (c, off);
            return off <= 1;
        }, towards: place);
        var goal = there ?? best;
        return goal == start ? null : FirstStepTo(goal, start);
    }

    /// <summary>Whom one of them is after: the nearest it is aware of who is on their feet.</summary>
    internal Member? PreyOf(NpcBrain brain) => Able.Concat(_party.Where(m => m.State == MemberState.Frightened && m.Agent.IsHere()))
        .Where(m => brain.PerceptOf(m.Agent) is { Detected: true }).OrderBy(m => IsLit(m.Agent.Cell)).ThenBy(m => brain.DistanceTo(m.Agent)).ThenBy(m => m.Index).FirstOrDefault();

    internal Member? NearestTo(Agent one) => Able.OrderBy(m => Math.Abs(m.Agent.X - one.X) + Math.Abs(m.Agent.Z - one.Z) + 5 * Math.Abs(m.Agent.Y - one.Y)).ThenBy(m => m.Index).FirstOrDefault();

    internal bool CanTouch(Agent one, Member who) => !IsLit(who.Agent.Cell) && Npcs.IsAdjacent(one, who.Agent);

    internal void Touch(Agent one, Member who)
    {
        MakeNoise(who.Agent.Cell, 10, one);
        Unnerve(who, 1);
        Wound(who, 1, $"Cold hands close on {who.First}!");
    }

    /// <summary>
    /// Is one of them after somebody it could get at within a few steps? That is when the game goes on in turns: somebody
    /// in the light, or behind a door, has time to think.
    /// </summary>
    public bool Threatened()
    {
        foreach (var brain in Npcs.Brains)
        {
            if (!brain.Agent.IsHere() || brain.Agent.Team != DrownedTeam) continue;
            foreach (var p in brain.Percepts)
                if (p is { Detected: true, Visible: true } && MemberOf(p.Target) is { Able: true } who && !IsLit(who.Agent.Cell) && InReach(brain.Agent, who)) return true;
        }
        return false;
    }

    private const int ThreatSteps = 9;

    private bool InReach(Agent one, Member who)
    {
        var place = who.Agent.Cell;
        if (Npcs.IsAdjacent(one, who.Agent)) return true;
        return Search(one, c => IsLit(c) ? null : Math.Abs(c.X - place.X) + Math.Abs(c.Z - place.Z) <= 1 && Math.Abs(c.Y - place.Y) <= 1, ThreatSteps, place) != null;
    }
}
