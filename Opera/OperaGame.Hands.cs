using Sim;
using Sim.Ai;
using Sim.Levels;

namespace Opera;

public enum HandTask : byte { Idle, Walk, Tend, Relight, Calm }

/// <summary>One of the three who can be sent about during the show.</summary>
public sealed class Hand
{
    public required int Index { get; init; }
    public required string Name { get; init; }
    public required string First { get; init; }
    public int AgentId { get; internal set; }
    public HandTask Task { get; internal set; }
    /// <summary>For <see cref="HandTask.Tend"/>: the thing.</summary>
    public string Thing { get; internal set; } = "";
    /// <summary>For <see cref="HandTask.Relight"/>: the lamp.</summary>
    public int LampId { get; internal set; } = -1;
    public Int3 Target { get; internal set; }
    /// <summary>For <see cref="HandTask.Tend"/>: the order was to put it right. Whoever was sent to watch a thing and comes too late only stands there.</summary>
    public bool Mends { get; internal set; }
    /// <summary>Ticks of work done there.</summary>
    public int Done { get; internal set; }
    /// <summary>The way to look when there and not at work.</summary>
    internal double Looks;
    internal bool HasLook;
}

public sealed partial class OperaGame
{
    public const double MendSeconds = 8, RelightSeconds = 1.5, CalmSeconds = 3;
    public const double CalmReach = 4.5;

    private readonly Hand[] _hands =
    [
        new() { Index = 0, First = "Odalys", Name = "Odalys Brandt, director" },
        new() { Index = 1, First = "Tam", Name = "Tam Wickley, stagehand" },
        new() { Index = 2, First = "Posy", Name = "Posy Harrow, stagehand" },
    ];
    public IReadOnlyList<Hand> Hands => _hands;
    public Agent AgentOf(Hand hand) => Sim.AgentById(hand.AgentId)!;

    private void SetUpHands()
    {
        foreach (var hand in _hands)
        {
            var agent = Sim.Spawn(hand.First, Marker($"hand{hand.Index + 1}"));
            agent.Speed = hand.Index == 0 ? 3.4f : 3.8f;
            Npcs.Add(agent, StaffKind).Control = BrainControl.External;
            hand.AgentId = agent.Id;
        }
        var singer = Sim.Spawn("Ilaria", Marker("singer_room"));
        singer.Speed = 2.6f;
        Npcs.Add(singer, StaffKind).Control = BrainControl.External;
        _singerId = singer.Id;
        PlaceHands();
    }

    /// <summary>To where they stand when an evening begins.</summary>
    private void PlaceHands()
    {
        foreach (var hand in _hands)
        {
            var marker = World.Markers[$"hand{hand.Index + 1}"];
            Sim.Teleport(AgentOf(hand), marker.Cell);
            (hand.Task, hand.HasLook) = (HandTask.Idle, true);
            hand.Looks = Facing.ToRadians(marker.Facing ?? 0);
            Npcs.BrainOf(AgentOf(hand))!.Face(hand.Looks);
        }
        Sim.Teleport(Singer, Marker("singer_room"));
    }

    // ---- orders ----

    private Reason Send(Hand hand, HandTask task, Int3 to, Int3 target, Reason? else_ = null)
    {
        if (Phase != Phase.Show) return new Reason("no show").Saying("They wait for the evening");
        var result = Sim.OrderMove(AgentOf(hand), to);
        if (!result) return else_ ?? new Reason("no way").Saying($"{hand.First} finds no way there");
        (hand.Task, hand.Target, hand.Done, hand.HasLook, hand.Thing, hand.LampId, hand.Mends) = (task, target, 0, false, "", -1, false);
        return Reason.None;
    }

    /// <summary>Sends somebody to a place, to look the way given, or at whatever is worth it there.</summary>
    public Reason SendTo(Hand hand, Int3 cell, double? facing = null)
    {
        var why = Send(hand, HandTask.Walk, cell, cell);
        if (why.IsNone && facing is { } f) (hand.HasLook, hand.Looks) = (true, f);
        return why;
    }

    /// <summary>
    /// Sends somebody to a thing: to keep an eye on it, or, if it is broken when the order is given, to put it right. There is one spare part an
    /// evening, and what it is used for is decided by an order, never by somebody who only came too late.
    /// </summary>
    public Reason SendToThing(Hand hand, string key)
    {
        if (key == Weak.Singer && Act > 0 && !_singerScared && RoomAt(Singer.Cell) == RoomAt(Marker("singer_mark"))) return new Reason("on stage").Saying("Ilaria is on the stage, where everybody sees her");
        if (SpotBy(PlaceOf(key), AgentOf(hand).Cell) is not { } spot) return new Reason("no way").Saying($"{hand.First} finds no way there");
        var why = Send(hand, HandTask.Tend, spot, PlaceOf(key));
        if (why.IsNone) (hand.Thing, hand.Mends) = (key, IsBroken(key));
        return why;
    }

    /// <summary>Sends somebody to light a lamp again.</summary>
    public Reason SendToLamp(Hand hand, Entity lamp)
    {
        if (SpotBy(lamp.Cell, AgentOf(hand).Cell) is not { } spot) return new Reason("no way").Saying($"{hand.First} finds no way there");
        var why = Send(hand, HandTask.Relight, spot, lamp.Cell);
        if (why.IsNone) hand.LampId = lamp.Id;
        return why;
    }

    /// <summary>Sends somebody to speak calmly to the guests about a place.</summary>
    public Reason SendToCalm(Hand hand, Int3 cell) =>
        SpotBy(cell, AgentOf(hand).Cell) is { } spot ? Send(hand, HandTask.Calm, spot, cell) : new Reason("no way").Saying($"{hand.First} finds no way there");

    private static readonly Int3[] Beside = [new(0, 0, 1), new(1, 0, 0), new(-1, 0, 0), new(0, 0, -1), new(0, 0, 0)];

    /// <summary>The nearest place beside a cell from which one can reach it.</summary>
    private Int3? SpotBy(Int3 cell, Int3 from)
    {
        Int3? best = null;
        double nearest = double.MaxValue;
        foreach (var d in Beside)
        {
            var c = cell + d;
            if (!IsInside(c) || !Nav.IsStandable(World, c) || !Perception.HasLineOfSight(World, Vec3d.CentreOf(c), Vec3d.CentreOf(cell))) continue;
            double far = Math.Abs(c.X - from.X) + Math.Abs(c.Z - from.Z) + (d == default ? 3 : 0);
            if (far < nearest) (best, nearest) = (c, far);
        }
        return best;
    }

    // ---- what they do ----

    private void StepHands()
    {
        long now = Sim.Time;
        foreach (var hand in _hands)
        {
            var agent = AgentOf(hand);
            if (hand.Task == HandTask.Tend && hand.Thing == Weak.Singer) FollowSinger(hand, agent);
            if (agent.Moving) continue;
            bool at = IsThere(hand);
            if (hand.Task != HandTask.Idle && hand.Task != HandTask.Walk && at)
            {
                Npcs.BrainOf(agent)!.FaceCell(hand.Target);
                (hand.Looks, hand.HasLook) = (agent.Facing, true);
                if (WorkAt(hand)) continue;
            }
            if (hand.Task == HandTask.Walk)
            {
                hand.Task = HandTask.Idle;
                if (!hand.HasLook) (hand.Looks, hand.HasLook) = (WorthLooking(agent), true);
            }
            double facing = now < _noise.StaffUntil && Hears(agent) ? Towards(agent, _noise.Cell) : hand.Looks;
            if (agent.Facing != facing) Npcs.BrainOf(agent)!.Face(facing);
        }
        if (!Singer.Moving)
        {
            double facing = Act > 0 ? 0 : Math.PI;
            if (Singer.Facing != facing) Npcs.BrainOf(Singer)!.Face(facing);
        }
    }

    /// <summary>Has somebody got to where the work is?</summary>
    public bool IsThere(Hand hand) => AgentOf(hand) is { Moving: false } a && Math.Abs(a.Cell.X - hand.Target.X) + Math.Abs(a.Cell.Z - hand.Target.Z) <= 2;

    /// <summary>True while there is something to do, which keeps them from turning round for a noise.</summary>
    private bool WorkAt(Hand hand)
    {
        double seconds;
        switch (hand.Task)
        {
            case HandTask.Tend when IsMending(hand): seconds = MendSeconds; break;
            case HandTask.Relight when World.Entities.Get(hand.LampId) is { IsOn: false }: seconds = RelightSeconds; break;
            case HandTask.Calm: seconds = CalmSeconds; break;
            default: return false; // it is all right: keep an eye on it
        }
        if (++hand.Done < seconds * TicksPerSecond) return true;
        hand.Done = 0;
        switch (hand.Task)
        {
            case HandTask.Tend:
                SetBroken(hand.Thing, false);
                hand.Mends = false;
                if (hand.Thing != Weak.Singer) Spares--;
                _bill!.Repairs += hand.Thing == Weak.Singer ? 0 : RepairCosts;
                Tell(NewsKind.Mended, $"{hand.First}: {Weak.Of(hand.Thing).Mended}.", PlaceOf(hand.Thing));
                CheckLooming();
                break;
            case HandTask.Relight:
                World.Entities.Get(hand.LampId)!.Set(StateKeys.On, true);
                Tell(NewsKind.Mended, $"{hand.First} has lit the lamp again.", hand.Target);
                break;
            default:
                foreach (var g in _guests) if (!g.Leaving && Near(Sim.AgentById(g.AgentId)!, hand.Target, CalmReach)) g.Fright = 0;
                foreach (var u in _ushers) if (!u.Leaving && Near(Sim.AgentById(u.AgentId)!, hand.Target, CalmReach)) u.Fright = 0;
                Tell(NewsKind.Mended, $"{hand.First} has calmed them down.", hand.Target);
                hand.Task = HandTask.Idle;
                break;
        }
        return true;
    }

    public const int RepairCosts = 5;

    /// <summary>What It has done stays done until the morning, but for as many things as there are spare parts for: one each evening.</summary>
    public int Spares { get; private set; }
    public const int SparesEachEvening = 1;
    /// <summary>Can this be put right tonight? Ilaria needs no spare part, only somebody who stays with her for a while.</summary>
    public bool CanMend(string key) => key == Weak.Singer || Spares > 0;

    /// <summary>Has somebody been sent to put right what is broken, and can it be done?</summary>
    public bool IsMending(Hand hand) => hand.Task == HandTask.Tend && IsBroken(hand.Thing) && CanMend(hand.Thing) && (hand.Mends || hand.Thing == Weak.Singer);

    /// <summary>Is there anything that could still keep It from what it is out for: something done that can be put right?</summary>
    public bool CanAvert => Purpose.Things.Any(k => IsBroken(k) && CanMend(k));

    private void FollowSinger(Hand hand, Agent agent)
    {
        hand.Target = Singer.Cell;
        // On the stage she needs nobody: whoever came along waits in the wing.
        if (World.Zones.Contains("stage", Singer.Cell) && !_singerScared) return;
        int far = Math.Abs(agent.Cell.X - Singer.Cell.X) + Math.Abs(agent.Cell.Z - Singer.Cell.Z);
        if (far > 2 && Sim.Time % 20 == 0 && SpotBy(Singer.Cell, agent.Cell) is { } spot) Sim.OrderMove(agent, spot);
    }

    /// <summary>Whoever is told only where to stand looks at the nearest thing in play, or at the stage.</summary>
    private double WorthLooking(Agent agent)
    {
        double best = 8.5, facing = Heading(agent.X, agent.Z, Focus.X, Focus.Z);
        foreach (string key in InPlay)
        {
            if (key == Weak.Singer) continue;
            var cell = PlaceOf(key);
            double far = Math.Sqrt((cell.X + 0.5 - agent.X) * (cell.X + 0.5 - agent.X) + (cell.Z + 0.5 - agent.Z) * (cell.Z + 0.5 - agent.Z));
            if (far >= best || far < 0.1 || !Perception.CanSeeCell(World, Perception.EyePosition(agent), cell)) continue;
            (best, facing) = (far, Towards(agent, cell));
        }
        return facing;
    }
}
