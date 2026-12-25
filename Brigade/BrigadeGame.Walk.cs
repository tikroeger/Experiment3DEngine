using Sim;
using Sim.Rules;

namespace Brigade;

// How somebody gets to where they are going: the engine is told one cell at a time, so that doors can be felt,
// opened and shut, the hose follows, and nobody walks on into what has caught fire since they set out.
public sealed partial class BrigadeGame
{
    private const int FeelTicks = 36, UnlockTicks = 40;
    /// <summary>What it takes to break a door with an axe one knows how to use.</summary>
    private const double ForceSeconds = 3;
    private const int HotC = 70, WarmC = 38;

    /// <summary>Every tick, for everybody in order.</summary>
    private void MovePeople()
    {
        foreach (var p in _people)
        {
            if (!p.OnFeet && p.State != PersonState.Safe || p.Agent.Moving || Sim.Falls.IsFalling(p.Agent)) continue;
            if (p.Busy > 0)
            {
                if (--p.Busy > 0) continue;
                if (p.Feeling) FeltNow(p);
                else FinishTask(p);
                continue;
            }
            if (p.Path.Count > 0) { NextStep(p); continue; }
            ShutBehind(p);
            if (p.Task.Kind != TaskKind.None) Arrived(p);
            else if (p.Leader >= 0) FollowLeader(p);
        }
    }

    /// <summary>What is left of one's pace on a flight of steep stairs.</summary>
    private const float OnStairs = 0.6f;

    /// <summary>Metres per second as somebody is now: what they carry, how they go, what they can see.</summary>
    private float SpeedOf(Person p)
    {
        float speed = p.Profile?.Speed ?? p.Kind switch { PersonKind.Child => 1.5f, PersonKind.Old => 1f, _ => 1.7f };
        if (p.Leader >= 0 && p.Kind == PersonKind.Old) speed = 1.2f; // on somebody's arm
        if (p.Crawls) speed *= 0.5f;
        if (p.Carrying >= 0) speed *= _people[p.Carrying].Kind == PersonKind.Child ? 0.8f : 0.6f;
        if (Holder == p) speed *= Helper != null ? 0.85f : 0.6f;
        if (!p.Crawls && DangerAt(p.Cell).Smoke > 90) speed *= 0.6f; // with one hand on the wall
        if (World.GetSolid(p.Cell) != MaterialTable.Air || World.GetSolid(p.Cell + Int3.Down) != MaterialTable.Air && Stairs.Contains(p.Cell) && p.Cell.Y > House.Min.Y) speed *= OnStairs;
        if (Breath(p) < 25) speed *= 0.75f;
        return speed;
    }

    /// <summary>One cell on along the way, if nothing speaks against it.</summary>
    private void NextStep(Person p)
    {
        var next = p.Path[0];
        var courage = CourageOf(p);
        if (DoorBetween(p.Cell, next) is { IsLocked: true, IsOpen: false } locked) { AtLock(p, locked); return; }
        if (!Nav.CanStep(World, p.Cell, next, ignoreFill: true, mover: p.Agent))
        {
            if (IsLeap(p, next) && (Dares(courage, DangerAt(next)) || !Dares(courage, DangerAt(p.Cell)))) Leap(p, next);
            else LostTheWay(p);
            return;
        }
        if (!Dares(courage, DangerAt(next)) && Dares(courage, DangerAt(p.Cell)))
        {
            // It was no way when they set out, or has become none: is there another?
            LostTheWay(p);
            return;
        }
        if (Holder == p && !HoseReaches(next))
        {
            p.Path.Clear();
            p.Task = PersonTask.None;
            Tell("The hose does not reach any farther", p.Cell);
            return;
        }
        if (DoorBetween(p.Cell, next) is { IsOpen: false } door && !ThroughDoor(p, door)) return;
        if (DoorBetween(p.Cell, next) is { } passed) (p.DoorBehind, p.FeltDoor) = (passed.Id, -1);
        else if (p.DoorBehind >= 0) ShutBehind(p);
        p.Path.RemoveAt(0);
        p.Agent.Speed = SpeedOf(p);
        if (!Sim.OrderMove(p.Agent, next)) { LostTheWay(p); return; }
        if (Holder == p) LayHose(next);
    }

    /// <summary>Over a gap in the stairs, or down where there are none any more.</summary>
    private void Leap(Person p, Int3 to)
    {
        int down = p.Cell.Y - to.Y;
        p.Path.RemoveAt(0);
        Sim.Teleport(p.Agent, to);
        if (p.IsCrew) Tell($"{p.Name} leaps over a gap in the stairs", to, bad: true);
        if (down > 1) Hurt(p, 5 * down);
    }

    /// <summary>Before a shut door: feel it, then open it. True when it is open.</summary>
    private bool ThroughDoor(Person p, Entity door)
    {
        // The door they have been told to open is opened, whatever it feels like: that is what the player wants.
        bool told = p.Task.Kind is TaskKind.Open or TaskKind.Force && p.Task.Target == door.Id;
        if (p.IsCrew && !told && door.Def.Name != BrigadeDefs.FrontDoor && p.FeltDoor != door.Id)
        {
            (p.Feeling, p.Busy, p.BusyOf) = (true, FeelTicks, FeelTicks);
            return false;
        }
        door.Set(StateKeys.Open, true);
        return true;
    }

    /// <summary>Who lives here unlocks it, who has the axe breaks it, anybody else stops.</summary>
    private void AtLock(Person p, Entity door)
    {
        if (p.IsCrew && p.Profile!.Axe > 1) { StopBeforeDoor(p, $"locked, {DoorPlace(door)}"); return; }
        int ticks = p.IsCrew ? (int)(ForceSeconds * p.Profile!.Axe * RulesKit.TicksPerSecond) : UnlockTicks;
        (p.Busy, p.BusyOf, p.Feeling) = (ticks, ticks, true);
    }

    private void StopBeforeDoor(Person p, string why)
    {
        p.Path.Clear();
        p.Task = PersonTask.None;
        Tell($"{p.Name}: {why}", p.Cell, bad: true);
    }

    /// <summary>The next door on the way has been felt, unlocked or broken. Hot: stop, and let the player decide.</summary>
    private void FeltNow(Person p)
    {
        p.Feeling = false;
        if (p.Path.Count == 0 || DoorBetween(p.Cell, p.Path[0]) is not { } door) return;
        if (door.IsLocked)
        {
            door.Set(StateKeys.Locked, false);
            if (p.IsCrew) Smash(door);
            return;
        }
        p.FeltDoor = door.Id;
        if (p.IsCrew && Feel(p, door) == "hot") StopBeforeDoor(p, $"This door is HOT: {DoorPlace(door)}. Send me again if I am to go in");
    }

    /// <summary>What a hand on a door tells about the other side: "cold", "warm" or "hot". Written on the door, for everybody to see.</summary>
    public string Feel(Person p, Entity door)
    {
        var face = new FaceRef(door.Cell, door.Axis);
        bool here = Beside(p.Cell, face.Cell) <= Beside(p.Cell, face.Opposite);
        var other = here ? face.Opposite : face.Cell;
        float hot = Math.Max(World.GetTemperature(other), World.GetTemperature(other + Int3.Up));
        string felt = Sim.Fire.IsBurning(door) || hot >= HotC ? "hot" : hot >= WarmC || World.GetGas(other + Int3.Up, _smoke) > 60 ? "warm" : "cold";
        door.Set(BrigadeKeys.Felt, felt);
        door.Set(BrigadeKeys.FeltAt, Sim.Tick);
        return felt;

        static int Beside(Int3 a, Int3 b) => Math.Abs(a.X - b.X) + Math.Abs(a.Z - b.Z) + Math.Abs(a.Y - b.Y);
    }

    public string DoorPlace(Entity door)
    {
        string name = door.Get(BrigadeKeys.Name).AsText;
        if (door.Def.Name == BrigadeDefs.FrontDoor || name.Length < 4) return Label(door);
        string flat = name[3..].StartsWith("left", StringComparison.Ordinal) ? name[..3] + "left" : name[..3] + "right";
        return door.Def.Name == BrigadeDefs.FlatDoor ? CallSetup.FlatLabel(flat) : $"{Label(door)}, {CallSetup.FlatLabel(flat)}";
    }

    /// <summary>Shuts the door somebody has just come through, if they are to and it can be.</summary>
    private void ShutBehind(Person p)
    {
        if (p.DoorBehind < 0) return;
        var door = World.Entities.Get(p.DoorBehind);
        bool wants = p.Leader >= 0 ? _people[p.Leader].ShutsDoors : p.ShutsDoors;
        // The last of a group shuts it: those who are led come behind.
        if (_people.Any(o => o.Leader == p.Id && o.OnFeet)) wants = false;
        p.DoorBehind = -1;
        if (door is { IsOpen: true } && wants && CanShut(door).IsNone) door.Set(StateKeys.Open, false);
    }

    /// <summary>Why a door cannot be shut now.</summary>
    public Reason CanShut(Entity door)
    {
        if (door.Get(BrigadeKeys.Broken).AsBool) return new Reason("broken").Saying("it is broken");
        var face = new FaceRef(door.Cell, door.Axis);
        return HoseRuns(face.Cell, face.Opposite) ? new Reason("hose").Saying("the hose runs through it") : Reason.None;
    }

    /// <summary>The way has become impossible. Looks for another once; if there is none, stops and says so.</summary>
    private void LostTheWay(Person p)
    {
        p.Path.Clear();
        var task = p.Task;
        if (p.IsCrew)
        {
            if (task.Kind != TaskKind.None && WayFor(p, task) is { } other && (other.Count == 0 || DangerAt(other[0]) is var d && Dares(Courage.Crew, d))) { p.Path = other; return; }
            p.Task = PersonTask.None;
            Tell($"{p.Name}: No way through here!", p.Cell, bad: true);
        }
        else p.Task = PersonTask.None; // thinks again by themselves
    }

    /// <summary>Somebody who is led stays close behind.</summary>
    private void FollowLeader(Person p)
    {
        var leader = _people[p.Leader];
        if (!leader.OnFeet) { p.Leader = -1; return; }
        if ((Sim.Tick + p.Id) % 12 != 0) return;
        var at = leader.Cell;
        if (Near(p.Cell, at, 1)) return;
        if (FindWay(p, c => Near(c, at, 1), at) is { Count: > 0 } way) p.Path = way.Take(3).ToList();
    }

    internal static bool Near(Int3 a, Int3 b, int within) => Math.Abs(a.X - b.X) <= within && Math.Abs(a.Z - b.Z) <= within && Math.Abs(a.Y - b.Y) <= 1;
}
