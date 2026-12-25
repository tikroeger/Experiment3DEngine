using Sim;
using Sim.Ai;

namespace Opera;

/// <summary>What It is doing.</summary>
public enum Doing : byte
{
    /// <summary>With what it is bound to.</summary>
    Home,
    /// <summary>On its way, through walls.</summary>
    Drift,
    /// <summary>At a thing, for as long as nobody sees that.</summary>
    Work,
    /// <summary>At a lamp, to put it out.</summary>
    Snuff,
    /// <summary>Nothing to be had: it waits.</summary>
    Wait,
}

/// <summary>It, in one of the places where it is. From the third evening on it is strong enough to be in two at once, at the gala in three.</summary>
public sealed class Shade
{
    public required int Index { get; init; }
    public int AgentId { get; internal set; }
    internal double X, Z;
    public Doing Doing { get; internal set; }
    /// <summary>The thing it is after, "" for none.</summary>
    public string Target { get; internal set; } = "";
    /// <summary>Or the lamp, -1 for none.</summary>
    public int Lamp { get; internal set; } = -1;
    internal int Timer, SeenFor;
    /// <summary>The voice it will throw once it is there, to turn away those who look: from where.</summary>
    internal Int3? ThrowAt;
}

public sealed partial class OperaGame
{
    /// <summary>How fast it drifts, in metres a second.</summary>
    private const double DriftSpeed = 3.0;
    private const double SnuffSeconds = 4, WaitSeconds = 5;
    /// <summary>For how long a thing may be looked at before it lets go of it.</summary>
    private const double SeenSeconds = 1.2;
    /// <summary>How long what it has begun at a thing stays begun.</summary>
    private const double KeepsSeconds = 45;
    /// <summary>How long the last moment lasts, in which everything can still be saved.</summary>
    public const double LoomSeconds = 18;
    private const int LookEvery = 6;
    /// <summary>So long before a deed is done one can see that it is coming, never less and never more: before that there is nothing to see.</summary>
    public const double SignSeconds = 5;

    private readonly Shade[] _shades = [new() { Index = 0 }, new() { Index = 1 }, new() { Index = 2 }];
    private long _voiceNext, _glimpseNext;
    private sealed class Begun
    {
        public int Ticks;
        public long Last, NotBefore;
    }
    private readonly SortedDictionary<string, Begun> _begun = new(StringComparer.Ordinal);
    private int _loomTicks = -1;
    private int _bound;

    /// <summary>What it is out for this evening.</summary>
    public Plot Purpose { get; private set; } = Plot.All[0];
    /// <summary>What it may be out for, by what was found in the morning. One of them is true.</summary>
    public IReadOnlyList<string> Suspected { get; private set; } = [];
    /// <summary>What was found in the morning.</summary>
    public IReadOnlyList<string> Hints { get; private set; } = [];
    /// <summary>What it is bound to. For the player to find out.</summary>
    public Relic Heart { get; private set; } = Relic.All[0];
    /// <summary>What it is known not to be bound to.</summary>
    public IReadOnlyList<string> RuledOut => _ruledOut;
    private readonly List<string> _ruledOut = new();
    /// <summary>The thing in the hall that stirs beside the true one, while it is at home.</summary>
    private string _alsoStirs = "";

    /// <summary>It, wherever it is this evening.</summary>
    public IEnumerable<Shade> Shades => _shades.Take(Tonight.Places);
    public Agent AgentOf(Shade s) => Sim.AgentById(s.AgentId)!;
    private bool IsIt(Agent a)
    {
        foreach (var s in _shades) if (s.AgentId == a.Id) return true;
        return false;
    }
    /// <summary>The things it is at work on right now, for all to see who look at the picture: the signs.</summary>
    public IEnumerable<string> Signs => Phase != Phase.Show ? [] : Shades.Where(ShowsItself).Select(s => s.Target);
    private bool ShowsItself(Shade s) => s.Doing == Doing.Work && s.SeenFor == 0 && At(s.Target).Ticks >= SignAt;
    private int SignAt => (int)((Tonight.WorkSeconds - SignSeconds) * TicksPerSecond);
    /// <summary>The lamps it is putting out right now.</summary>
    public IEnumerable<Entity> SignLamps => Phase != Phase.Show ? [] : Shades.Where(s => s.Doing == Doing.Snuff && s.SeenFor == 0).Select(s => World.Entities.Get(s.Lamp)!);
    /// <summary>How far it is with a thing, 0 to 1.</summary>
    public double ProgressOf(string key) => _begun.TryGetValue(key, out var b) ? Math.Min(1, b.Ticks / (Tonight.WorkSeconds * TicksPerSecond)) : 0;
    /// <summary>Seconds left of the last moment; null if things do not stand that badly.</summary>
    public double? Looming => _loomTicks < 0 ? null : _loomTicks / (double)TicksPerSecond;
    /// <summary>Two things in the hall that stir while It is at home: one is what it is bound to.</summary>
    public IReadOnlyList<string> Stirring => Phase == Phase.Show && Shades.Any(AtHome) ? (string.CompareOrdinal(Heart.Key, _alsoStirs) < 0 ? [Heart.Key, _alsoStirs] : [_alsoStirs, Heart.Key]) : [];
    private bool AtHome(Shade s)
    {
        var c = RelicOf(Heart.Key).Cell;
        return s.Doing == Doing.Home && Math.Abs(s.X - c.X - 0.5) < 0.2 && Math.Abs(s.Z - c.Z - 0.5) < 0.2;
    }
    /// <summary>For how long it has been held with all eyes on it, 0 to 1. Only in the last act of the gala.</summary>
    public double Held => _bound / (BindSeconds * TicksPerSecond);
    public const double BindSeconds = 3;
    /// <summary>So many eyes it takes.</summary>
    public const int BindEyes = 10;

    private void SetUpIt()
    {
        foreach (var s in _shades)
        {
            var agent = Sim.Spawn("It", Marker("it"));
            Sim.Spirits.SetBody(agent, new AgentBody { Walls = true, Floors = true, Things = true, Floats = true, Traceless = true, Seen = [new SeenIf { InMirror = true }] });
            s.AgentId = agent.Id;
        }
        FindThings();
    }

    private void BeginIt()
    {
        var home = RelicOf(Heart.Key).Cell;
        foreach (var s in _shades)
        {
            (s.X, s.Z) = (home.X + 0.5, home.Z + 0.5);
            Sim.Teleport(AgentOf(s), home);
            (s.Doing, s.Timer, s.SeenFor, s.Target, s.Lamp, s.ThrowAt) = (Doing.Home, (12 + 7 * s.Index) * TicksPerSecond, 0, "", -1, null);
        }
        (_loomTicks, _bound) = (-1, 0);
        _voiceNext = Sim.Time + 25 * TicksPerSecond;
        _glimpseNext = 0;
        _begun.Clear();
        StirAnother();
    }

    private void StirAnother()
    {
        var others = Relic.All.Where(r => r != Heart).ToArray();
        _alsoStirs = others[Npcs.NextRandom(others.Length)].Key;
    }

    // ---- who sees what ----

    /// <summary>Everybody who has eyes in the house, It and those who left apart.</summary>
    private IEnumerable<Agent> Eyes()
    {
        foreach (var a in Sim.Agents) if (IsHere(a) && !IsIt(a)) yield return a;
    }

    private Agent? WhoSees(Int3 cell)
    {
        foreach (var a in Sim.Agents) if (IsHere(a) && !IsIt(a) && Sees(a, cell)) return a;
        return null;
    }

    /// <summary>Who sees a thing right now. The singer does not count for herself: she hears it and dares not turn round.</summary>
    public Agent? WhoSees(string key)
    {
        if (key != Weak.Singer) return WhoSees(PlaceOf(key));
        var singer = Singer;
        foreach (var a in Sim.Agents) if (IsHere(a) && !IsIt(a) && a.Id != _singerId && Sim.Sight.Sees(a, singer)) return a;
        return null;
    }

    public string NameOf(Agent a)
    {
        if (a.Id == _singerId) return "Ilaria";
        foreach (var h in _hands) if (h.AgentId == a.Id) return h.First;
        foreach (var g in _guests) if (g.AgentId == a.Id) return g.Patron ? "Alderman Quill's party" : $"a guest in row {RowOf(g.Seat)}";
        return "an usher";
    }
    private static string Capital(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    // ---- its step ----

    private void StepIt()
    {
        if (Part == Part.Curtain) return;
        long now = Sim.Time;
        if (_loomTicks >= 0 && --_loomTicks < 0)
        {
            Happens();
            return;
        }
        if (now % 30 == 0) LookForGlimpses(now);
        StepBinding();
        foreach (var s in _shades)
        {
            if (Phase != Phase.Show || s.Index >= Tonight.Places) return;
            Step(s, now);
        }
    }

    private void Step(Shade s, long now)
    {
        switch (s.Doing)
        {
            case Doing.Home:
                if (!DriftTo(s, RelicOf(Heart.Key).Cell) || _sated || !_haunted) break;
                if (--s.Timer <= 0) Choose(s);
                break;
            case Doing.Wait:
                if (--s.Timer <= 0) Choose(s);
                break;
            case Doing.Drift:
                if (!DriftTo(s, PlaceOf(s))) break;
                (s.SeenFor, s.Timer) = (0, 0);
                s.Doing = s.Lamp >= 0 ? Doing.Snuff : Doing.Work;
                bool calls = s.ThrowAt != null;
                if (s.ThrowAt is { } at) ThrowVoice(s, at);
                if (s.Lamp < 0)
                {
                    var b = At(s.Target);
                    if (now - b.Last > KeepsSeconds * TicksPerSecond) b.Ticks = 0;
                    // However far it had got before: there is always a sign for so long.
                    // While heads are turned it does what it had time to prepare: only the sign is left of the work.
                    b.Ticks = calls ? SignAt - 1 : Math.Min(b.Ticks, SignAt - 1);
                    b.Last = now;
                }
                if (s.Lamp >= 0 && WatcherOf(s) == null) TellSign(s);
                break;
            case Doing.Work: WorkOn(s, now); break;
            case Doing.Snuff: SnuffOn(s, now); break;
        }
    }

    private Int3 PlaceOf(Shade s) => s.Lamp >= 0 ? World.Entities.Get(s.Lamp)!.Cell : PlaceOf(s.Target);

    private bool DriftTo(Shade s, Int3 cell)
    {
        double dx = cell.X + 0.5 - s.X, dz = cell.Z + 0.5 - s.Z, far = Math.Sqrt(dx * dx + dz * dz), step = DriftSpeed / TicksPerSecond;
        if (far > step) (s.X, s.Z) = (s.X + dx / far * step, s.Z + dz / far * step);
        else (s.X, s.Z) = (cell.X + 0.5, cell.Z + 0.5);
        var at = new Int3((int)Math.Floor(s.X), FloorY, (int)Math.Floor(s.Z));
        if (AgentOf(s).Cell != at) Sim.Teleport(AgentOf(s), at);
        return far <= step;
    }

    private Agent? WatcherOf(Shade s) => s.Lamp >= 0 ? WhoSees(PlaceOf(s)) : WhoSees(s.Target);

    private void TellSign(Shade s) => Tell(NewsKind.Sign, s.Lamp >= 0 ? "A lamp flickers." : Capital(Weak.Of(s.Target).Sign) + ".", PlaceOf(s));

    private Begun At(string key) => _begun.TryGetValue(key, out var b) ? b : _begun[key] = new();

    /// <summary>One look at whether anybody looks. False: it is seen, and holds still or lets go.</summary>
    private bool Unseen(Shade s, long now)
    {
        if (now % LookEvery != 0) return s.SeenFor == 0;
        if (WatcherOf(s) is not { } who)
        {
            if (s.SeenFor > 0 && (s.Lamp >= 0 || ShowsItself(s) || At(s.Target).Ticks >= SignAt)) TellSign(s);
            s.SeenFor = 0;
            return true;
        }
        s.SeenFor += LookEvery;
        if (s.SeenFor < SeenSeconds * TicksPerSecond) return false;
        // Nobody has noticed anything if it had not begun.
        bool begun = s.Lamp >= 0 ? s.Timer > 30 : At(s.Target).Ticks > SignAt;
        var cell = s.Lamp >= 0 ? World.Entities.Get(s.Lamp)!.Cell : PlaceOf(s.Target);
        if (s.Lamp < 0) At(s.Target).NotBefore = now + 10 * TicksPerSecond;
        if (begun)
        {
            _bill!.Foiled++;
            Tell(NewsKind.DrivenOff, $"{Capital(NameOf(who))} looks at {(s.Lamp >= 0 ? "the lamp" : Weak.Of(s.Target).Name)}. It lets go.", cell);
        }
        Rest(s, 3);
        return false;
    }

    private void Rest(Shade s, double seconds, bool home = false)
    {
        s.Doing = home ? Doing.Home : Doing.Wait;
        if (home) StirAnother();
        s.Timer = (int)(seconds * TicksPerSecond);
        (s.SeenFor, s.Lamp, s.Target, s.ThrowAt) = (0, -1, "", null);
    }

    private void WorkOn(Shade s, long now)
    {
        if (s.Target == Weak.Singer && !DriftTo(s, Singer.Cell)) { } // it keeps behind her
        var b = At(s.Target);
        if (!Unseen(s, now)) return;
        b.Last = now;
        if (++b.Ticks == SignAt) TellSign(s);
        if (b.Ticks < Tonight.WorkSeconds * TicksPerSecond) return;
        // It looks round now and then; at the very moment it looks once more.
        if (WatcherOf(s) != null)
        {
            b.Ticks--;
            return;
        }
        var weak = Weak.Of(s.Target);
        var cell = PlaceOf(s.Target);
        var why = Explain(cell, s.Target);
        b.Ticks = 0;
        SetBroken(s.Target, true);
        _bill!.Deeds++;
        Applause = Math.Max(0, Applause - 2);
        Tell(NewsKind.Deed, $"{weak.Done}.", cell, why);
        Rest(s, Tonight.RestSeconds, home: true);
        CheckLooming();
    }

    private void SnuffOn(Shade s, long now)
    {
        if (!Unseen(s, now)) return;
        if (++s.Timer < SnuffSeconds * TicksPerSecond) return;
        if (WatcherOf(s) != null)
        {
            s.Timer--;
            return;
        }
        var lamp = World.Entities.Get(s.Lamp)!;
        var why = Explain(lamp.Cell, null);
        lamp.Set(StateKeys.On, false);
        Applause = Math.Max(0, Applause - 1);
        _bill!.Snuffed++;
        Tell(NewsKind.Deed, "A lamp has gone out.", lamp.Cell, why);
        Frighten(lamp.Cell, 4);
        Rest(s, 1);
    }

    private void ThrowVoice(Shade s, Int3 at)
    {
        s.ThrowAt = null;
        _voiceNext = Sim.Time + (long)(Tonight.VoiceSeconds * TicksPerSecond);
        Bang(at, $"Something falls over in {RoomAt(at)}. Heads turn.");
    }

    // ---- what it will do next ----

    private void Choose(Shade s)
    {
        if (_loomTicks >= 0)
        {
            Rest(s, 2);
            return;
        }
        long now = Sim.Time;
        string? best = null;
        double least = double.MaxValue;
        var watched = new List<string>();
        foreach (string key in Purpose.Things)
        {
            if (IsBroken(key) || Shades.Any(o => o != s && o.Target == key) || _begun.TryGetValue(key, out var b) && now < b.NotBefore) continue;
            if (key == Weak.Singer && World.Zones.Contains("stage", Singer.Cell)) continue;
            var cell = PlaceOf(key);
            if (WhoSees(key) != null)
            {
                watched.Add(key);
                continue;
            }
            double dx = cell.X + 0.5 - s.X, dz = cell.Z + 0.5 - s.Z, cost = Math.Sqrt(dx * dx + dz * dz) + Npcs.NextRandom(600) / 100.0;
            if (cost < least) (best, least) = (key, cost);
        }
        if (best != null)
        {
            Go(s, best, null);
            return;
        }
        // Where the fewest look a noise is most likely to turn them all away.
        foreach (string key in watched.OrderBy(k => k == Weak.Singer ? 0 : Eyes().Count(a => Sees(a, PlaceOf(k)))).ToArray())
        {
            if (now >= _voiceNext && key != Weak.Singer && WhereToCall(PlaceOf(key)) is { } at)
            {
                Go(s, key, at);
                return;
            }
            if (key != Weak.Singer && LampToPutOut(PlaceOf(key)) is { } lamp)
            {
                (s.Doing, s.Lamp, s.Target, s.ThrowAt) = (Doing.Drift, lamp.Id, "", null);
                return;
            }
        }
        // Nothing to be had. Mischief: any lamp nobody sees. What is dark now, nobody will see later.
        if (Npcs.NextRandom(3) == 0)
        {
            var lamps = World.Entities.All.Where(e => e.Def.Name == OperaDefs.Lamp && e.IsOn && !Shades.Any(o => o.Lamp == e.Id) && WhoSees(e.Cell) == null).ToArray();
            if (lamps.Length > 0)
            {
                (s.Doing, s.Lamp, s.Target, s.ThrowAt) = (Doing.Drift, lamps[Npcs.NextRandom(lamps.Length)].Id, "", null);
                return;
            }
        }
        Rest(s, WaitSeconds);
    }

    private void Go(Shade s, string key, Int3? call) => (s.Doing, s.Target, s.Lamp, s.ThrowAt) = (Doing.Drift, key, -1, call);

    private static readonly string[] CallsFrom = ["singer_room", "door", "hand1", "hand2", "hand3"];

    /// <summary>A place nobody sees, from which a noise would turn away everybody who looks at this cell now.</summary>
    private Int3? WhereToCall(Int3 cell)
    {
        var lookers = Eyes().Where(a => Sees(a, cell)).ToArray();
        int reach = NoiseReach;
        int light = Sim.Lights.LightAt(cell);
        // Best close behind them: that frightens them as well.
        foreach (var at in CallsFrom.Select(Marker).Concat(_things.Values.Select(id => World.Entities.Get(id)!.Cell)).OrderBy(c => lookers.Sum(a => Vec3d.CentreOf(a.Cell).DistanceTo(Vec3d.CentreOf(c)))).ThenBy(FloorIndex))
        {
            if (!lookers.All(a => Near(a, at, reach) && Looking.At(World, Mirrors(), Eye.Of(Sim, a) with { Facing = Towards(a, at) }, cell, light) < Glance.Seen)) continue;
            if (WhoSees(at) == null) return at;
        }
        return null;
    }

    /// <summary>A lamp nobody sees, without which nobody would see this cell.</summary>
    private Entity? LampToPutOut(Int3 cell)
    {
        int light = Sim.Lights.LightAt(cell);
        var lookers = Eyes().Where(a => Sees(a, cell)).Select(a => Eye.Of(Sim, a)).ToArray();
        foreach (var lamp in World.Entities.All)
        {
            if (lamp.Def.Name != OperaDefs.Lamp || !lamp.IsOn) continue;
            double far = Vec3d.CentreOf(lamp.Cell).DistanceTo(Vec3d.CentreOf(cell));
            int gives = (int)Math.Round(OperaDefs.LampLight * (1 - far / OperaDefs.LampRadius));
            if (gives <= 0 || !Perception.HasLineOfSight(World, Vec3d.CentreOf(lamp.Cell), Vec3d.CentreOf(cell))) continue;
            int left = Math.Max(0, light - gives);
            if (lookers.Any(e => Looking.At(World, Mirrors(), e, cell, left) >= Glance.Seen)) continue;
            if (WhoSees(lamp.Cell) == null) return lamp;
        }
        return null;
    }

    // ---- why it could ----

    /// <summary>
    /// Why nobody saw it: too dark, turned round for a noise, or no eyes that way at all. Always one of the three, worked out from
    /// the same rule by which nobody saw it.
    /// </summary>
    private Why Explain(Int3 cell, string? key)
    {
        var dark = new List<Missed>();
        var turned = new List<Missed>();
        int light = Sim.Lights.LightAt(cell);
        foreach (var a in Eyes())
        {
            if (key == Weak.Singer && a.Id == _singerId) continue;
            var eye = Eye.Of(Sim, a);
            var glance = Looking.At(World, Mirrors(), eye, cell, light);
            if (glance == Glance.TooDark) dark.Add(new(a.Id, eye.At, MissedBy.TooDark));
            else if (UsualFacing(a) is { } usual && Math.Abs(Math.IEEERemainder(usual - a.Facing, 2 * Math.PI)) > 0.05
                && Looking.At(World, Mirrors(), eye with { Facing = usual }, cell, light) >= Glance.Seen) turned.Add(new(a.Id, eye.At, MissedBy.TurnedAway));
        }
        if (turned.Count > 0) return new($"{People(turned.Count)} would have seen it, but {(turned.Count == 1 ? "had" : "all had")} turned round for the noise.", cell, turned);
        if (dark.Count > 0) return new($"{People(dark.Count)} {(dark.Count == 1 ? "was" : "were")} looking that way, but it is too dark there.", cell, dark);
        var nearest = Eyes().Where(a => a.Id != _singerId || key != Weak.Singer).OrderBy(a => Vec3d.CentreOf(a.Cell).DistanceTo(Vec3d.CentreOf(cell))).ThenBy(a => a.Id).Take(3).ToArray();
        bool wall = nearest.Length > 0 && !Perception.CanSeeCell(World, Perception.EyePosition(nearest[0]), cell);
        return new(nearest.Length == 0 ? "Nobody was there." : wall ? $"Nobody looks that way. {Capital(NameOf(nearest[0]))} was nearest, with a wall between."
            : $"Nobody looks that way. {Capital(NameOf(nearest[0]))} was nearest, and faced the other way.",
            cell, nearest.Select(a => new Missed(a.Id, Perception.EyePosition(a), MissedBy.Elsewhere)).ToArray());

        static string People(int n) => n == 1 ? "One person" : $"{n} people";
    }

    private double? UsualFacing(Agent a)
    {
        foreach (var g in _guests) if (g.AgentId == a.Id) return g.Seated ? UsualGaze(g) : null;
        foreach (var u in _ushers) if (u.AgentId == a.Id) return u.Leaving ? null : u.Facing;
        foreach (var h in _hands) if (h.AgentId == a.Id && h.HasLook && !a.Moving) return h.Looks;
        return null;
    }

    // ---- the last moment ----

    public int DoneCount => Purpose.Things.Count(IsBroken);

    private void CheckLooming()
    {
        bool all = DoneCount >= Plot.Enough;
        if (_sated || all == _loomTicks >= 0) return;
        if (all)
        {
            _loomTicks = (int)(LoomSeconds * TicksPerSecond);
            Tell(NewsKind.Looms, $"{Purpose.Looms}! " + (CanAvert ? "Put one of the things right before it is too late." : "There is no spare part left to put anything right."));
            return;
        }
        _loomTicks = -1;
        Applause = Math.Min(100, Applause + 3);
        Tell(NewsKind.Averted, "That was close. It draws back.");
        foreach (var s in Shades) Rest(s, 6, home: true);
    }

    private void Happens()
    {
        Tell(NewsKind.Happened, Purpose.Happens);
        _bill!.Purposed = true;
        switch (Purpose.Key)
        {
            case "chandelier": End(Ending.Chandelier); return;
            case "singer": End(Ending.SingerGone); return;
            case "box": _patronLost = true; Applause = Math.Max(0, Applause - 20); break;
            default: Applause = Math.Max(0, Applause - 45); break;
        }
        if (Purpose.Key == "box")
            foreach (var g in _guests)
                if (g.Patron && !g.Leaving)
                {
                    g.Leaving = true;
                    Sim.OrderMove(Sim.AgentById(g.AgentId)!, Marker("door"));
                }
        // It has what it wanted; the rest of the evening is quiet.
        _sated = true;
        foreach (var s in Shades) Rest(s, 1000, home: true);
    }

    private bool _sated;

    // ---- seeing It ----

    /// <summary>In a mirror one sees it itself. That is worth knowing the next morning, and it does not like it.</summary>
    private void LookForGlimpses(long now)
    {
        if (now < _glimpseNext || Mirrors().Count == 0) return;
        foreach (var s in Shades)
        {
            if (s.Doing == Doing.Home) continue;
            var it = AgentOf(s);
            foreach (var a in Eyes())
            {
                if (!Sim.Sight.Sees(a, it)) continue;
                _glimpseNext = now + 20 * TicksPerSecond;
                _bill!.Glimpsed++;
                Tell(NewsKind.Glimpse, $"{Capital(NameOf(a))} has seen something in the mirror, in {RoomAt(it.Cell)}!", it.Cell);
                Rest(s, 6);
                return;
            }
        }
    }

    /// <summary>In the last act of the gala it can be laid to rest.</summary>
    public bool CanBind => EveningIndex == Evening.All.Count - 1 && Part == Part.ActThree;

    /// <summary>In the last act of the gala: with it at home, all eyes on what it is bound to, for three seconds.</summary>
    private void StepBinding()
    {
        if (!CanBind || _lime.Light == 0 || !Shades.Any(AtHome))
        {
            _bound = 0;
            return;
        }
        var home = RelicOf(Heart.Key).Cell;
        if (Math.Abs(home.X - _lime.Cell.X) > 1 || Math.Abs(home.Z - _lime.Cell.Z) > 1) return;
        foreach (var s in Shades) if (s.Doing == Doing.Home) s.Timer = Math.Max(s.Timer, 2); // it cannot leave while they look
        if (Sim.Time % LookEvery == 0) _eyesOnIt = Eyes().Count(a => Sees(a, home));
        if (_eyesOnIt < BindEyes) return;
        if (++_bound < BindSeconds * TicksPerSecond) return;
        Tell(NewsKind.Rested, $"Every eye in the house is on {Heart.Name}. Something sighs, and then the house is only a house.", home);
        End(Ending.LaidToRest);
    }

    private int _eyesOnIt;
}
