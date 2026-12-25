using Sim;
using Sim.Rules;

namespace Brigade;

// What the player can tell somebody of the crew to do. Every order is given through Order; what it needs of
// time and place is here, what comes of it in FinishTask.
public sealed partial class BrigadeGame
{
    private readonly SortedSet<string> _searched = new(StringComparer.Ordinal);

    /// <summary>Rooms somebody has looked through, by zone.</summary>
    public IReadOnlyCollection<string> Searched => _searched;

    /// <summary>
    /// Tells somebody of the crew to do something, instead of whatever they are at. If it cannot be done the
    /// answer says why, for the player to read, and they go on as before.
    /// </summary>
    public Reason Order(Person who, PersonTask task)
    {
        var why = WhyNot(who, task);
        if (!why.IsNone) return why;
        if (task.Kind == TaskKind.Go && Nav.SnapToStandable(World, task.Cell, 2) is { } cell)
        {
            var mate = WhoStandsAt(who, cell);
            if (mate != null) cell = Beside(who, cell) ?? cell;
            if (mate != null && cell == who.Cell && who.Task.Kind == TaskKind.None && who.Path.Count == 0 && !who.Agent.Moving) return Say($"{mate.Name} stands there, and I am beside them");
            task = task with { Cell = cell };
        }
        if (WayFor(who, task) is not { } way)
        {
            if (task.Kind is TaskKind.Force or TaskKind.Open) return Say("no way to it");
            if (WayFor(who, task, throughLocks: true) is { } locked && FirstLock(who, locked) is { } door)
            {
                // Magda has the axe for that; the others have to be told to break in.
                if (who.Profile!.Axe > 1) return Say($"locked: {DoorPlace(door)}. Send Magda (3), who breaks it in {ForceSeconds:0} seconds, or click the door and I do it, slowly");
                way = locked;
            }
            else return WayFor(who, task, fearless: true) != null ? Say("the fire is in the way") : Say("there is no way");
        }
        if (Dictated(new(who, WishKind.Order, task))) return Reason.None;
        if (who.Task.Kind == TaskKind.Help && Helper == who) Helper = null;
        (who.Task, who.Path, who.Busy, who.Feeling) = (task, way, 0, false);
        if (task.Kind == TaskKind.Help) Helper = who;
        return Reason.None;
    }

    /// <summary>
    /// While this is set orders are looked at as always, and refused if they cannot be done, but then only told here and
    /// not carried out: so a script can have a bot decide and give its orders by mouse, as a player has to. It answers whether the order was taken
    /// down; one that changes nothing need not be.
    /// </summary>
    public Func<Wish, bool>? Dictation { get => _dictation; set => (_dictation, WishTaken) = (value, false); }
    private Func<Wish, bool>? _dictation;
    /// <summary>An order was taken down since <see cref="Dictation"/> was set. Whoever gives orders should wait for what comes of it.</summary>
    public bool WishTaken { get; private set; }

    private bool Dictated(Wish wish)
    {
        if (_dictation == null) return false;
        WishTaken |= _dictation(wish);
        return true;
    }

    private static Reason Say(string text) => Reason.Refused.Saying(text);

    /// <summary>What speaks against it, apart from the way there. For menus, too.</summary>
    public Reason WhyNot(Person who, PersonTask task)
    {
        if (Over) return Say("the call is over");
        if (!who.IsCrew || !who.OnFeet) return Say("I cannot");
        var thing = task.Kind is TaskKind.Take or TaskKind.Help || task.Target < 0 ? null : World.Entities.Get(task.Target);
        bool armsFull = who.Carrying >= 0;
        switch (task.Kind)
        {
            case TaskKind.Open:
                if (thing == null) return Say("it is gone");
                if (thing.IsOpen) return Say("it is open");
                return thing.IsLocked ? Say("it is locked") : Reason.None;
            case TaskKind.Shut:
                if (thing == null) return Say("it is gone");
                return thing.IsOpen ? CanShut(thing) : Say("it is shut");
            case TaskKind.Force:
                return thing == null ? Say("it is gone") : armsFull ? Say("no hand free (G puts down)") : Holder == who ? Say("not with the nozzle in hand (G puts it down)") : Reason.None;
            case TaskKind.Take:
                var other = _people[task.Target];
                if (other == who || other.Out || other.State == PersonState.Carried) return Say(other == who ? "that is me" : other.State == PersonState.Dead ? "too late" : other.State == PersonState.Carried ? "somebody has them already" : "they are out already");
                if (IsCarried(other) && armsFull) return Say("can carry only one");
                return Holder == who ? Say("not with the nozzle in hand (G puts it down)") : Reason.None;
            case TaskKind.Nozzle:
                return Holder != null ? Say($"{Holder.Name} has it") : armsFull ? Say("no hand free (G puts down)") : Reason.None;
            case TaskKind.Help:
                return Holder == null || Holder == who ? Say("nobody has the nozzle") : armsFull ? Say("no hand free (G puts down)") : Reason.None;
            case TaskKind.Hydrant:
                return OnHydrant ? Say("it is connected") : armsFull ? Say("no hand free (G puts down)") : Reason.None;
            case TaskKind.Hatch:
                return Find("skylight") is not { IsOpen: false } ? Say("it is open") : armsFull ? Say("no hand free (G puts down)") : Reason.None;
            case TaskKind.Cut:
                return WallAt(task) == MaterialTable.Air ? Say("nothing to cut") : armsFull ? Say("no hand free (G puts down)") : Reason.None;
            case TaskKind.Jump:
                return thing is { IsOpen: true } ? Reason.None : Say("open the window first");
            default:
                return Reason.None;
        }
    }

    // ---- the orders by name, for bots, tests and menus ----

    public Reason Go(Person who, Int3 cell) => Order(who, new(TaskKind.Go, cell));
    public Reason Open(Person who, Entity door) => Order(who, new(TaskKind.Open, door.Cell, door.Id));
    public Reason Shut(Person who, Entity door) => Order(who, new(TaskKind.Shut, door.Cell, door.Id));
    public Reason Force(Person who, Entity door) => Order(who, new(TaskKind.Force, door.Cell, door.Id));
    public Reason FeelDoor(Person who, Entity door) => Order(who, new(TaskKind.Feel, door.Cell, door.Id));
    /// <summary>Goes to somebody and leads or carries them; <paramref name="out"/>: and brings them out at once.</summary>
    public Reason Take(Person who, Person other, bool @out = true) => Order(who, new(TaskKind.Take, other.Cell, other.Id, @out ? "out" : ""));
    public Reason Search(Person who, Zone room) => Order(who, new(TaskKind.Search, room.Bounds.Min, Zone: room.Name));
    public Reason TakeNozzle(Person who) => Order(who, new(TaskKind.Nozzle, NozzleCell));
    public Reason HelpWithHose(Person who) => Order(who, new(TaskKind.Help, NozzleCell, Holder?.Id ?? -1));
    public Reason Connect(Person who) => Order(who, new(TaskKind.Hydrant, Find("hydrant_1")!.Cell, Find("hydrant_1")!.Id));
    public Reason OpenHatch(Person who) => Order(who, new(TaskKind.Hatch, World.Entities.All.First(e => e.Def.Name == BrigadeDefs.Skylight).Cell));
    public Reason Cut(Person who, FaceRef wall) => Order(who, new(TaskKind.Cut, wall.Cell, (int)wall.Axis));
    public Reason Jump(Person who, Entity window) => Order(who, new(TaskKind.Jump, window.Cell, window.Id));

    /// <summary>Out of the house by the best way, with whoever they lead.</summary>
    public Reason GoOut(Person who)
    {
        if (!who.OnFeet) return Say("I cannot");
        if (Outside(who.Cell)) // whoever waits at the engine already need not move, whoever else stands there
            return Near(who.Cell, Pump, 2) && who.Task.Kind == TaskKind.None && who.Path.Count == 0 ? Reason.None : Go(who, Pump);
        if (Go(who, Pump).IsNone) return Reason.None;
        // Not all the way to the engine, then at least to the open air.
        return WayOut(who) is { Count: > 0 } way ? Go(who, way[^1]) : Say("there is no way out!");
    }

    public void Halt(Person who)
    {
        if (Dictated(new(who, WishKind.Halt))) return;
        if (Helper == who) Helper = null;
        (who.Task, who.Busy, who.Feeling) = (PersonTask.None, 0, false);
        who.Path.Clear();
        if (Holder == who) SprayAt = null;
    }

    public void SetCrawling(Person who, bool on) { if (who.IsCrew) who.Crawls = on; }
    public void SetShutsDoors(Person who, bool on) { if (who.IsCrew && !Dictated(new(who, on ? WishKind.ShutDoors : WishKind.LeaveDoors))) who.ShutsDoors = on; }

    /// <summary>Lays down whoever is carried, and lets go of those who are led.</summary>
    public void LetGo(Person who)
    {
        if (who.Carrying >= 0) PutDown(who);
        foreach (var p in _people) if (p.Leader == who.Id) p.Leader = -1;
    }

    // ---- where and for how long ----

    private List<Int3>? WayFor(Person who, PersonTask task, bool throughLocks = false, bool fearless = false)
    {
        Func<Int3, bool> goal;
        switch (task.Kind)
        {
            case TaskKind.Go: goal = c => c == task.Cell; break;
            case TaskKind.Take:
                var other = _people[task.Target].Cell;
                goal = c => c == other || Near(c, other, 1) && (Nav.CanStep(World, c, other, ignoreFill: true) || !World.WallBetween(c, other) && DoorBetween(c, other) == null && c.X == other.X != (c.Z == other.Z));
                break;
            case TaskKind.Search: var room = World.Zones[task.Zone]; goal = room.Contains; break;
            case TaskKind.Nozzle: goal = c => c == NozzleCell || Near(c, NozzleCell, 1) && Nav.CanStep(World, c, NozzleCell, ignoreFill: true); break;
            case TaskKind.Help: var at = Holder?.Cell ?? NozzleCell; goal = c => Near(c, at, 1); break;
            case TaskKind.Hatch: goal = c => c.Y == task.Cell.Y - 3 && Near(c with { Y = task.Cell.Y }, task.Cell, 1); break;
            case TaskKind.Cut:
                var face = new FaceRef(task.Cell, (Axis)task.Target);
                Int3 a = face.Cell, b = face.Opposite;
                goal = c => c == a || c == b || c == a + Int3.Down || c == b + Int3.Down;
                break;
            default:
                if (World.Entities.Get(task.Target) is not { } thing) return null;
                var spots = Sim.InteractionSpots(thing);
                goal = spots.Contains;
                break;
        }
        return FindWay(who, goal, task.Kind == TaskKind.Search ? null : task.Cell, throughLocks, fearless);
    }

    /// <summary>Who else of the crew stands in a cell, or is on the way to stand there; null if it is free. Two in one cell could not be told apart.</summary>
    public Person? WhoStandsAt(Person who, Int3 cell) => Crew.FirstOrDefault(c => c != who && c.OnFeet
        && (c.Path.Count > 0 ? c.Task.Kind == TaskKind.Go && c.Path[^1] == cell : (c.Agent.Moving ? c.Agent.Goal ?? c.Cell : c.Cell) == cell));

    /// <summary>The nearest free cell to one that is taken, on the same side of every door and wall; null if there is none within three steps.</summary>
    private Int3? Beside(Person who, Int3 taken)
    {
        var seen = new List<Int3> { taken };
        var around = new List<(Int3 Cell, float Cost)>();
        for (int i = 0; i < seen.Count; i++)
        {
            Nav.Neighbours(World, seen[i], around, ignoreFill: true, mover: who.Agent);
            foreach (var (next, _) in around)
            {
                if (seen.Contains(next) || !Near(next, taken, 3) || DoorBetween(seen[i], next) != null || !Dares(Courage.Crew, DangerAt(next))) continue;
                if (WhoStandsAt(who, next) == null) return next;
                seen.Add(next);
            }
        }
        return null;
    }

    private Entity? FirstLock(Person who, List<Int3> way)
    {
        var at = who.Cell;
        foreach (var next in way)
        {
            if (DoorBetween(at, next) is { IsLocked: true } door) return door;
            at = next;
        }
        return null;
    }

    private ushort WallAt(PersonTask task) => World.GetFace(task.Cell, (Axis)Math.Clamp(task.Target, 0, 2)) is var mat && mat != MaterialTable.Air && World.Materials[mat].HitPoints > 0 ? mat : MaterialTable.Air;

    /// <summary>They are where it can be done. Begins with it, or ends it if nothing is left to do.</summary>
    private void Arrived(Person p)
    {
        if (!p.IsCrew) { p.Task = PersonTask.None; return; }
        var task = p.Task;
        if (task.Kind == TaskKind.Take)
        {
            // Whoever is to be fetched may have walked on.
            if (WayFor(p, task) is { Count: > 0 } further) { p.Path = further; return; }
        }
        if (task.Kind == TaskKind.Help) { KeepAtHose(p); return; }
        if (!WhyNot(p, task).IsNone) { p.Task = PersonTask.None; return; }
        double seconds = SecondsFor(p, task);
        if (seconds <= 0) { FinishTask(p); return; }
        p.Busy = p.BusyOf = (int)(seconds * RulesKit.TicksPerSecond);
    }

    private double SecondsFor(Person p, PersonTask task)
    {
        double axe = p.Profile!.Axe;
        switch (task.Kind)
        {
            case TaskKind.Open or TaskKind.Shut: return 0.3;
            case TaskKind.Feel: return 0.6;
            case TaskKind.Force: return World.Entities.Get(task.Target) is { } e && IsWindow(e) ? 0.8 : ForceSeconds * axe;
            case TaskKind.Cut: return 4 * axe;
            case TaskKind.Hatch: return 3 * Math.Min(axe, 2);
            case TaskKind.Hydrant: return 18; // hoses to lay out, a cover to lift
            case TaskKind.Nozzle: return 0.6;
            case TaskKind.Jump: return 1;
            case TaskKind.Take: return _people[task.Target].State switch { PersonState.Asleep => 8, PersonState.Hiding => 5, PersonState.Down => 3, _ => 0.6 };
            case TaskKind.Search: return 18 * p.Profile.Search * (1 + DangerAt(p.Cell).Smoke / 130.0);
            default: return 0;
        }
    }

    private void FinishTask(Person p)
    {
        var task = p.Task;
        p.Task = PersonTask.None;
        if (!p.IsCrew || !WhyNot(p, task).IsNone) return;
        var thing = task.Kind == TaskKind.Take || task.Target < 0 ? null : World.Entities.Get(task.Target);
        switch (task.Kind)
        {
            case TaskKind.Open: thing!.Set(StateKeys.Open, true); break;
            case TaskKind.Shut: thing!.Set(StateKeys.Open, false); break;
            case TaskKind.Feel: Tell($"{p.Name}: the door is {Feel(p, thing!)} ({DoorPlace(thing!)})", p.Cell); break;
            case TaskKind.Force:
                thing!.Set(StateKeys.Locked, false);
                Smash(thing);
                break;
            case TaskKind.Cut: Sim.Structure.Break(Piece.Face(task.Cell, (Axis)task.Target)); break;
            case TaskKind.Hatch:
                Find("skylight")!.Set(StateKeys.Open, true);
                Tell("The hatch is open: the stairs can breathe", p.Cell);
                break;
            case TaskKind.Hydrant:
                OnHydrant = true;
                Tell("Water from the hydrant!", p.Cell);
                break;
            case TaskKind.Nozzle: TakeUpNozzle(p); break;
            case TaskKind.Take: TakeAlong(p, _people[task.Target], task.Zone == "out"); break;
            case TaskKind.Search: FinishSearch(p, World.Zones[task.Zone]); break;
            case TaskKind.Jump: JumpOut(p, thing!); break;
        }
    }

    /// <summary>Children and those who cannot walk are carried, everybody else walks at one's hand.</summary>
    private static bool IsCarried(Person p) => p.State == PersonState.Down || p.Kind == PersonKind.Child;

    private void TakeAlong(Person p, Person other, bool bringOut)
    {
        other.Task = PersonTask.None;
        other.Path.Clear();
        other.Waits = false;
        Discover(other);
        if (IsCarried(other))
        {
            other.State = PersonState.Carried;
            other.Leader = p.Id;
            p.Carrying = other.Id;
            Sim.TakeOut(other.Agent);
        }
        else
        {
            if (other.State is PersonState.Asleep or PersonState.Hiding) other.State = PersonState.Up;
            if (!other.IsCrew) other.Leader = p.Id;
        }
        if (bringOut && GoOut(p) is { IsNone: false } why) Tell($"{p.Name}: {why.Text}", p.Cell, bad: true);
    }

    private void PutDown(Person p)
    {
        var other = _people[p.Carrying];
        p.Carrying = -1;
        other.Leader = -1;
        other.State = other.Kind == PersonKind.Child && Health(other) > 0 ? PersonState.Up : PersonState.Down;
        Sim.BringBack(other.Agent, p.Cell);
    }

    private void FinishSearch(Person p, Zone room)
    {
        _searched.Add(room.Name);
        int found = 0;
        foreach (var other in _people)
        {
            if (other.IsCrew || other.Out || !room.Contains(other.Cell) || other.State == PersonState.Carried) continue;
            found++;
            Discover(other);
            other.SeenAt = WorldSteps;
            if (other.State == PersonState.Hiding) other.State = PersonState.Up;
        }
        // Whoever was said to be in here and is not: from now on nobody knows where.
        foreach (var other in _people) if (other.OnlySaid && other.SaidAt is { } said && room.Contains(said)) other.SaidAt = null;
        if (found == 0) Tell($"{p.Name}: nobody in the {PlaceLabel(p.Cell)}", p.Cell);
    }

    /// <summary>Into the sheet: it works, and it hurts. The more so the higher.</summary>
    private void JumpOut(Person p, Entity window)
    {
        var face = new FaceRef(window.Cell, window.Axis);
        var beyond = House.Contains(face.Cell) ? face.Opposite : face.Cell;
        var ground = Nav.SnapToStandable(World, new Int3(beyond.X, House.Min.Y, beyond.Z), 3) ?? Pump;
        int hurt = 14 * ((p.Cell.Y - House.Min.Y) / 3);
        if (Holder == p) DropNozzle();
        foreach (var other in _people.Where(o => o.Leader == p.Id && o.OnFeet && Near(o.Cell, p.Cell, 2)).Append(p).ToArray())
        {
            Sim.Teleport(other.Agent, ground);
            other.Path.Clear();
            Hurt(other, hurt);
        }
        if (p.Carrying >= 0) Hurt(_people[p.Carrying], hurt);
        Tell($"{p.Name} has jumped into the sheet", ground);
    }
}
