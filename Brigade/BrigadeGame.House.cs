using Sim;
using Sim.Rules;

namespace Brigade;

// The people of the house: what they do by themselves, and what the crew knows of them.
//
// They wake or do not, walk out if there is a way they dare, and otherwise go to the window and call. Children
// hide. Whoever gets out says who is still in there.
public sealed partial class BrigadeGame
{
    /// <summary>How far one sees in clear air inside, in metres.</summary>
    private const int SeesFar = 10;
    /// <summary>How loud somebody calls, see <see cref="Sound"/>.</summary>
    private const double CallLoudness = 26;

    private RandomStream _mind = null!;

    /// <summary>Raised when somebody calls for help, whether the crew hears it or not.</summary>
    public event Action<Person>? Called;

    private void SetUpPeople()
    {
        _mind = Rules.Chance.Stream("minds");
        foreach (var profile in CrewProfile.All)
        {
            var agent = Sim.Spawn(profile.Name, World.Markers[$"crew_{_people.Count + 1}"].Cell);
            var p = new Person(this, agent.Id, profile.Name, PersonKind.Crew) { Profile = profile, ShutsDoors = true, Found = true };
            _people.Add(p);
            SetUpBody(p);
        }
        if (!Options.Residents) return;
        var dice = Rules.Chance.Stream("beds");
        foreach (var s in Setup.People)
        {
            var free = Bearable(s.Room, c => true);
            // Whose room has become an oven while the engine was on its way has gone next door, or out to the landing.
            if (free.Count == 0) free = Bearable(s.Flat, c => RoomAt(c) != null);
            bool fled = free.Count == 0;
            if (fled) free = Bearable(s.Flat[..2] + ".stairwell", c => c.Y == World.Zones[s.Flat].Bounds.Min.Y);
            // And if there is nowhere to be any more, they have run out by themselves and stand with the others. Nobody is left
            // out: a save is loaded into a house that does not burn, and has to find the same people there.
            bool ran = free.Count == 0;
            var agent = Sim.Spawn(s.Name, ran ? MeetingPlace(_people.Count) : free[dice.Next(free.Count)]);
            var p = new Person(this, agent.Id, s.Name, s.Kind)
            {
                Flat = s.Flat, Family = Setup.Families[s.Flat], Found = ran,
                State = ran ? PersonState.Safe : s.Awake || fled ? PersonState.Up : PersonState.Asleep,
            };
            _people.Add(p);
            SetUpBody(p);
        }

        List<Int3> Bearable(string zone, Func<Int3, bool> also) => World.Zones[zone].Cells()
            .Where(c => Nav.IsStandable(World, c) && also(c) && _people.All(o => o.Cell != c) && DangerAt(c) is { Hot: < 60, Flames: 0 }).ToList();
    }

    private bool FireInFlat(string flat) =>
        World.Zones.TryGet(flat, out var zone) && Sim.Fire.Fires.Any(f => zone.Contains(f.Cell));

    /// <summary>Everybody of the house once a second, not all in the same step.</summary>
    private void ThinkForResidents()
    {
        foreach (var p in _people)
        {
            if (p.IsCrew) { Deliver(p); continue; }
            if (p.Out || p.State == PersonState.Carried) continue;
            if (p.State != PersonState.Down && Outside(p.Cell)) { GotOut(p); continue; }
            if ((WorldSteps + p.Id * 3) % 10 != 0) continue;
            if (p.State == PersonState.Asleep) MayWake(p);
            else if (p.State is PersonState.Hiding) MayCall(p, 12);
            else if (p.OnFeet)
            {
                p.Crawls = DangerAt(p.Cell).Smoke > 130 && p.Kind != PersonKind.Old;
                if (p.Leader < 0) Decide(p);
            }
        }
    }

    private void MayWake(Person p)
    {
        int smoke = DangerAt(p.Cell).Smoke;
        int oneIn = smoke > 150 ? 40 : smoke > 25 ? 15 : FireInFlat(p.Flat) ? 25 : 200;
        if (!_mind.Chance(1, oneIn)) return;
        bool scared = smoke > 25 || FireInFlat(p.Flat);
        p.State = p.Kind == PersonKind.Child && scared && _mind.Chance(2, 3) ? PersonState.Hiding : PersonState.Up;
    }

    /// <summary>Somebody awake and alone: out if they dare, otherwise to the window.</summary>
    private void Decide(Person p)
    {
        if (p.Path.Count > 0) return;
        // Neither a child nor an old man goes down those stairs alone.
        if (p.Kind == PersonKind.Adult && WayOut(p) is { Count: > 0 } way)
        {
            p.Waits = false;
            p.Path = way;
            foreach (var o in _people)
                if (!o.IsCrew && o.Flat == p.Flat && o != p && o.OnFeet && o.Leader < 0 && o.Kind != PersonKind.Adult && Near(o.Cell, p.Cell, 6)) o.Leader = p.Id;
            return;
        }
        MayCall(p, 6);
        var here = DangerAt(p.Cell);
        if (p.Waits && here.Smoke < 90 && here.Hot < 60 && here.Flames == 0) return;
        p.Waits = true;
        // To the window that is best to be at, or at least to where it is less bad.
        if (FindWay(p, c => AtWindow(c) && c != p.Cell && DangerAt(c) is { Hot: < 60, Flames: 0, Smoke: < 90 }) is { Count: > 0 } there) p.Path = there;
        else if (!Dares(Courage.Alone, here) && FindWay(p, c => Dares(Courage.Alone, DangerAt(c))) is { Count: > 0 } away) p.Path = away;
    }

    /// <summary>Beside a window to the street, where one can be seen from there?</summary>
    public bool AtWindow(Int3 cell) => WindowAt(cell) != null && cell.Z == House.Max.Z;

    /// <summary>The window somebody in a cell stands at, or null.</summary>
    public Entity? WindowAt(Int3 cell)
    {
        if (!House.Contains(cell) || cell.Z != House.Max.Z && cell.Z != House.Min.Z) return null;
        var outside = new Int3(cell.X, cell.Y + 1, cell.Z == House.Max.Z ? cell.Z + 1 : cell.Z - 1);
        foreach (var e in World.Entities.Between(cell + Int3.Up, outside)) if (IsWindow(e)) return e;
        return null;
    }

    private void MayCall(Person p, int everySeconds)
    {
        if (p.CalledAt >= 0 && Sim.Tick - p.CalledAt < everySeconds * RulesKit.TicksPerSecond || Breath(p) < 15) return;
        p.CalledAt = Sim.Tick;
        Called?.Invoke(p);
        bool window = AtWindow(p.Cell) && _people.Any(c => c.IsCrew && c.OnFeet && Outside(c.Cell));
        if (window) { Discover(p); return; }
        if (p.Found || Sim.Tick - p.HeardAt < 25 * RulesKit.TicksPerSecond && p.HeardAt >= 0) return;
        double loud = p.State == PersonState.Hiding ? CallLoudness * 0.6 : CallLoudness;
        foreach (var c in _people)
        {
            if (!c.IsCrew || !c.OnFeet || Sound.HearingAt(World, p.Cell + Int3.Up, loud, c.Cell + Int3.Up) <= 0) continue;
            p.HeardAt = Sim.Tick;
            if (p.Reported)
            {
                // It is known who is missing, so a voice is enough to know who it is, and from which room.
                if (p.SaidAt == SaidPlace(p.Cell)) return;
                p.SaidAt = SaidPlace(p.Cell);
                Tell($"{c.Name} hears {p.FullName}: {PlaceLabel(p.Cell)}", p.SaidAt.Value);
                return;
            }
            Tell($"{c.Name} hears {(p.Kind == PersonKind.Child ? "a child" : "a voice")}: {FloorOf(p.Cell)}", new Int3(House.Min.X + 7, p.Cell.Y, p.Cell.Z));
            return;
        }
    }

    private string FloorOf(Int3 cell) => CallSetup.FlatLabel($"s{(cell.Y - 1) / 3 + 1}.left").Split(',')[0];

    private void GotOut(Person p)
    {
        p.State = PersonState.Safe;
        Remember($"{p.FullName} {(p.Leader is >= 0 and < 4 ? $"was led out by {_people[p.Leader].Name}" : "walked out")}", p.Cell);
        p.Leader = -1;
        p.Task = PersonTask.None;
        p.Crawls = false;
        Discover(p, quietly: true);
        foreach (var o in _people)
        {
            if (o.IsCrew || o == p || o.Flat != p.Flat || o.Out || o.Reported || Outside(o.Cell) || o.State == PersonState.Up && RoomAt(o.Cell) == null) continue; // who comes down the stairs is not missing
            if (o.Leader >= 0) continue;
            (o.Reported, o.SaidAt) = (true, SaidPlace(o.Cell));
            Tell($"{p.FullName}: \"{(o.Kind == PersonKind.Child ? "The child is" : $"{o.Name} is")} still in there! {Capital(PlaceLabel(o.Cell))}\"", o.Cell, bad: true);
        }
        // Over to the others, at the far end of the street.
        p.Path = FindWay(p, MeetingPlace(p.Id)) ?? new();
    }

    /// <summary>What a cell comes to when somebody tells of it: the middle of the room, on its floor.</summary>
    private Int3 SaidPlace(Int3 cell) => RoomAt(cell) is { Bounds: var b } ? new((b.Min.X + b.Max.X) / 2, b.Min.Y, (b.Min.Z + b.Max.Z) / 2) : cell;

    private Int3 MeetingPlace(int id) => Nav.SnapToStandable(World, new Int3(Pump.X + 7 + id % 4, 1, Pump.Z + 3 + id / 4 % 4), 3) ?? Pump;

    /// <summary>Whoever is carried out is laid down a few steps from the house.</summary>
    private void Deliver(Person carrier)
    {
        if (carrier.Carrying < 0 || !Outside(carrier.Cell) || carrier.Agent.Moving) return;
        var c = carrier.Cell;
        if (c.Z <= House.Max.Z + 2 && c.Z >= House.Min.Z - 1 && carrier.Path.Count > 0) return;
        var other = _people[carrier.Carrying];
        PutDown(carrier);
        if (other.IsCrew) return;
        other.State = PersonState.Safe;
        Tell($"{other.FullName} is out, and alive", c);
        Remember($"{other.FullName} was carried out by {carrier.Name}", c);
    }

    // ---- who sees whom ----

    /// <summary>What the crew sees of the people in the house now, three times a second.</summary>
    private void LookAround()
    {
        if (WorldSteps % 3 != 0) return;
        foreach (var p in _people)
        {
            if (p.IsCrew || p.Out && p.State != PersonState.Dead || p.State == PersonState.Hiding) continue;
            foreach (var c in _people)
            {
                if (!c.IsCrew || !c.OnFeet || !Sees(c, p.State == PersonState.Carried ? _people[p.Leader].Cell : p.Cell)) continue;
                p.SeenAt = WorldSteps;
                if (p.State != PersonState.Dead || !p.Found) Discover(p);
                break;
            }
        }
    }

    /// <summary>Does somebody of the crew see this person, or did a moment ago?</summary>
    public bool InSight(Person p) => p.SeenAt >= 0 && WorldSteps - p.SeenAt < 12;

    public bool Sees(Person who, Int3 cell)
    {
        var eye = who.Cell + Int3.Up;
        int dx = cell.X - eye.X, dy = cell.Y - who.Cell.Y, dz = cell.Z - eye.Z;
        if (Math.Abs(dy) > 2) return false;
        double far = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        int smoke = Math.Max(DangerAt(who.Cell).Smoke, DangerAt(cell).Smoke);
        // At arm's length one finds somebody in any smoke.
        if (far > Math.Max(1.5, SeesFar * (1 - smoke / 230.0))) return false;
        return Perception.CanSeeCell(World, Perception.EyePosition(World, who.Cell), cell) || Perception.CanSeeCell(World, Perception.EyePosition(World, who.Cell), cell + Int3.Up);
    }

    private void Discover(Person p, bool quietly = false)
    {
        if (p.Found) return;
        p.Found = true;
        if (quietly) return;
        string how = p.State switch
        {
            PersonState.Down => "unconscious",
            PersonState.Asleep => "fast asleep",
            PersonState.Hiding => "hiding",
            PersonState.Dead => "dead",
            _ => p.Waits ? "calling for help" : "on their feet",
        };
        Tell($"Found: {p.FullName}, {how}, {PlaceLabel(p.Cell)}", p.Cell);
    }
}
