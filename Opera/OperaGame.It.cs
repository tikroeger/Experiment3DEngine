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

public sealed partial class OperaGame
{
    /// <summary>How fast it drifts, in metres a second.</summary>
    private const double DriftSpeed = 3.0;
    private const double SnuffSeconds = 4, WaitSeconds = 5, HomeSeconds = 5;
    /// <summary>For how long a thing may be looked at before it lets go of it.</summary>
    private const double SeenSeconds = 1.2;
    /// <summary>How long what it has begun at a thing stays begun.</summary>
    private const double KeepsSeconds = 45;
    /// <summary>How long the last moment lasts, in which everything can still be saved.</summary>
    public const double LoomSeconds = 16;
    private const int LookEvery = 6;

    private int _itId = -1;
    private double _itX, _itZ;
    private string _target = "";
    private int _targetLamp = -1;
    private int _timer, _seenFor;
    /// <summary>The voice it will throw once it is there, to turn away those who look: from where.</summary>
    private Int3? _throwAt;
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

    public Agent It => Sim.AgentById(_itId)!;
    public Doing Doing { get; private set; }
    /// <summary>The thing it is at work on right now, for all to see who look at the picture: the sign. Null if there is none.</summary>
    public string? Sign => Phase == Phase.Show && Doing == Doing.Work && _seenFor == 0 ? _target : null;
    /// <summary>The lamp it is putting out right now.</summary>
    public Entity? SignLamp => Phase == Phase.Show && Doing == Doing.Snuff && _seenFor == 0 ? World.Entities.Get(_targetLamp) : null;
    /// <summary>How far it is with a thing, 0 to 1.</summary>
    public double ProgressOf(string key) => _begun.TryGetValue(key, out var b) ? Math.Min(1, b.Ticks / (Tonight.WorkSeconds * TicksPerSecond)) : 0;
    /// <summary>Seconds left of the last moment; null if things do not stand that badly.</summary>
    public double? Looming => _loomTicks < 0 ? null : _loomTicks / (double)TicksPerSecond;
    /// <summary>Two things in the hall that stir while It is at home: one is what it is bound to.</summary>
    public IReadOnlyList<string> Stirring => Phase == Phase.Show && Doing == Doing.Home && AtHome ? (string.CompareOrdinal(Heart.Key, _alsoStirs) < 0 ? [Heart.Key, _alsoStirs] : [_alsoStirs, Heart.Key]) : [];
    private bool AtHome
    {
        get
        {
            var c = RelicOf(Heart.Key).Cell;
            return Math.Abs(_itX - c.X - 0.5) < 0.2 && Math.Abs(_itZ - c.Z - 0.5) < 0.2;
        }
    }
    /// <summary>For how long it has been held with all eyes on it, 0 to 1. Only at the gala.</summary>
    public double Held => _bound / (BindSeconds * TicksPerSecond);
    public const double BindSeconds = 3;
    /// <summary>So many eyes it takes.</summary>
    public const int BindEyes = 10;

    private void SetUpIt()
    {
        var agent = Sim.Spawn("It", Marker("it"));
        Sim.Spirits.SetBody(agent, new AgentBody { Walls = true, Floors = true, Things = true, Floats = true, Traceless = true, Seen = [new SeenIf { InMirror = true }] });
        _itId = agent.Id;
        FindThings();
    }

    private void BeginIt()
    {
        var home = RelicOf(Heart.Key).Cell;
        (_itX, _itZ) = (home.X + 0.5, home.Z + 0.5);
        Sim.Teleport(It, home);
        Doing = Doing.Home;
        _timer = 12 * TicksPerSecond;
        (_seenFor, _loomTicks, _bound, _target, _targetLamp, _throwAt) = (0, -1, 0, "", -1, null);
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
        foreach (var a in Sim.Agents) if (IsHere(a) && a.Id != _itId) yield return a;
    }

    private Agent? WhoSees(Int3 cell)
    {
        foreach (var a in Sim.Agents) if (IsHere(a) && a.Id != _itId && Sees(a, cell)) return a;
        return null;
    }

    /// <summary>Who sees a thing right now. The singer does not count for herself: she hears it and dares not turn round.</summary>
    public Agent? WhoSees(string key)
    {
        if (key != Weak.Singer) return WhoSees(PlaceOf(key));
        var singer = Singer;
        foreach (var a in Sim.Agents) if (IsHere(a) && a.Id != _itId && a.Id != _singerId && Sim.Sight.Sees(a, singer)) return a;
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
        if (Phase != Phase.Show) return;
        switch (Doing)
        {
            case Doing.Home:
                if (!DriftTo(RelicOf(Heart.Key).Cell) || _sated) break;
                if (--_timer <= 0) Choose();
                break;
            case Doing.Wait:
                if (--_timer <= 0) Choose();
                break;
            case Doing.Drift:
                if (!DriftTo(_targetLamp >= 0 ? World.Entities.Get(_targetLamp)!.Cell : PlaceOf(_target))) break;
                (_seenFor, _timer) = (0, 0);
                Doing = _targetLamp >= 0 ? Doing.Snuff : Doing.Work;
                if (_throwAt is { } at) ThrowVoice(at);
                if (WatcherOfTarget() == null) TellSign();
                break;
            case Doing.Work: WorkOn(now); break;
            case Doing.Snuff: SnuffOn(now); break;
        }
    }

    private bool DriftTo(Int3 cell)
    {
        double dx = cell.X + 0.5 - _itX, dz = cell.Z + 0.5 - _itZ, far = Math.Sqrt(dx * dx + dz * dz), step = DriftSpeed / TicksPerSecond;
        if (far > step) (_itX, _itZ) = (_itX + dx / far * step, _itZ + dz / far * step);
        else (_itX, _itZ) = (cell.X + 0.5, cell.Z + 0.5);
        var at = new Int3((int)Math.Floor(_itX), FloorY, (int)Math.Floor(_itZ));
        if (It.Cell != at) Sim.Teleport(It, at);
        return far <= step;
    }

    private Agent? WatcherOfTarget() => _targetLamp >= 0 ? WhoSees(World.Entities.Get(_targetLamp)!.Cell) : WhoSees(_target);

    private void TellSign() => Tell(NewsKind.Sign, _targetLamp >= 0 ? "A lamp flickers." : Capital(Weak.Of(_target).Sign) + ".", _targetLamp >= 0 ? World.Entities.Get(_targetLamp)!.Cell : PlaceOf(_target));

    private Begun At(string key) => _begun.TryGetValue(key, out var b) ? b : _begun[key] = new();

    /// <summary>One look at whether anybody looks. False: it is seen, and holds still or lets go.</summary>
    private bool Unseen(long now)
    {
        if (now % LookEvery != 0) return _seenFor == 0;
        if (WatcherOfTarget() is not { } who)
        {
            if (_seenFor > 0) TellSign();
            _seenFor = 0;
            return true;
        }
        _seenFor += LookEvery;
        if (_seenFor < SeenSeconds * TicksPerSecond) return false;
        // Nobody has noticed anything if it had not begun.
        bool begun = _targetLamp >= 0 ? _timer > 30 : At(_target).Ticks > 30;
        var cell = _targetLamp >= 0 ? World.Entities.Get(_targetLamp)!.Cell : PlaceOf(_target);
        if (_targetLamp < 0) At(_target).NotBefore = now + 10 * TicksPerSecond;
        if (begun)
        {
            _bill!.Foiled++;
            Tell(NewsKind.DrivenOff, $"{Capital(NameOf(who))} looks at {(_targetLamp >= 0 ? "the lamp" : Weak.Of(_target).Name)}. It lets go.", cell);
        }
        Rest(3);
        return false;
    }

    private void Rest(double seconds, bool home = false)
    {
        Doing = home ? Doing.Home : Doing.Wait;
        if (home) StirAnother();
        _timer = (int)(seconds * TicksPerSecond);
        (_seenFor, _targetLamp, _target, _throwAt) = (0, -1, "", null);
    }

    private void WorkOn(long now)
    {
        if (_target == Weak.Singer && !DriftTo(Singer.Cell)) { } // it keeps behind her
        var b = At(_target);
        if (!Unseen(now)) return;
        if (now - b.Last > KeepsSeconds * TicksPerSecond) b.Ticks = 0;
        b.Last = now;
        if (++b.Ticks < Tonight.WorkSeconds * TicksPerSecond) return;
        var weak = Weak.Of(_target);
        var cell = PlaceOf(_target);
        var why = Explain(cell, _target);
        b.Ticks = 0;
        SetBroken(_target, true);
        _bill!.Deeds++;
        Applause = Math.Max(0, Applause - 2);
        Tell(NewsKind.Deed, $"{weak.Done}.", cell, why);
        Rest(Tonight.RestSeconds, home: true);
        CheckLooming();
    }

    private void SnuffOn(long now)
    {
        if (!Unseen(now)) return;
        if (++_timer < SnuffSeconds * TicksPerSecond) return;
        var lamp = World.Entities.Get(_targetLamp)!;
        var why = Explain(lamp.Cell, null);
        lamp.Set(StateKeys.On, false);
        Applause = Math.Max(0, Applause - 1);
        _bill!.Snuffed++;
        Tell(NewsKind.Deed, "A lamp has gone out.", lamp.Cell, why);
        Frighten(lamp.Cell, 4);
        Rest(1);
    }

    private void ThrowVoice(Int3 at)
    {
        _throwAt = null;
        _voiceNext = Sim.Time + (long)(Tonight.VoiceSeconds * TicksPerSecond);
        Bang(at, $"Something falls over in {RoomAt(at)}. Heads turn.");
    }

    // ---- what it will do next ----

    private void Choose()
    {
        if (_loomTicks >= 0)
        {
            Rest(2);
            return;
        }
        long now = Sim.Time;
        string? best = null;
        double least = double.MaxValue;
        var watched = new List<string>();
        foreach (string key in Purpose.Things)
        {
            if (IsBroken(key) || _begun.TryGetValue(key, out var b) && now < b.NotBefore) continue;
            if (key == Weak.Singer && World.Zones.Contains("stage", Singer.Cell)) continue;
            var cell = PlaceOf(key);
            if (WhoSees(key) != null)
            {
                watched.Add(key);
                continue;
            }
            double dx = cell.X + 0.5 - _itX, dz = cell.Z + 0.5 - _itZ, cost = Math.Sqrt(dx * dx + dz * dz) + Npcs.NextRandom(600) / 100.0;
            if (cost < least) (best, least) = (key, cost);
        }
        if (best != null)
        {
            Go(best, null);
            return;
        }
        foreach (string key in watched)
        {
            if (now >= _voiceNext && key != Weak.Singer && WhereToCall(PlaceOf(key)) is { } at)
            {
                Go(key, at);
                return;
            }
            if (key != Weak.Singer && LampToPutOut(PlaceOf(key)) is { } lamp)
            {
                (Doing, _targetLamp, _target, _throwAt) = (Doing.Drift, lamp.Id, "", null);
                return;
            }
        }
        // Nothing to be had. Mischief: any lamp nobody sees. What is dark now, nobody will see later.
        if (Npcs.NextRandom(3) == 0)
        {
            var lamps = World.Entities.All.Where(e => e.Def.Name == OperaDefs.Lamp && e.IsOn && WhoSees(e.Cell) == null).ToArray();
            if (lamps.Length > 0)
            {
                (Doing, _targetLamp, _target, _throwAt) = (Doing.Drift, lamps[Npcs.NextRandom(lamps.Length)].Id, "", null);
                return;
            }
        }
        Rest(WaitSeconds);
    }

    private void Go(string key, Int3? call) => (Doing, _target, _targetLamp, _throwAt) = (Doing.Drift, key, -1, call);

    private static readonly string[] CallsFrom = ["singer_room", "door", "hand1", "hand2", "hand3"];

    /// <summary>A place nobody sees, from which a noise would turn away everybody who looks at this cell now.</summary>
    private Int3? WhereToCall(Int3 cell)
    {
        var lookers = Eyes().Where(a => Sees(a, cell)).ToArray();
        int reach = NoiseReach;
        int light = Sim.Lights.LightAt(cell);
        foreach (var at in CallsFrom.Select(Marker).Concat(_things.Values.Select(id => World.Entities.Get(id)!.Cell).OrderBy(FloorIndex)))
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
        foreach (var (id, facing) in _ushers) if (id == a.Id) return facing;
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
            Tell(NewsKind.Looms, $"{Purpose.Looms}! Put one of the things right before it is too late.");
            return;
        }
        _loomTicks = -1;
        Applause = Math.Min(100, Applause + 3);
        Tell(NewsKind.Averted, "That was close. It draws back.");
        Rest(6, home: true);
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
        Rest(1000, home: true);
    }

    private bool _sated;

    // ---- seeing It ----

    /// <summary>In a mirror one sees it itself. That is worth knowing the next morning, and it does not like it.</summary>
    private void LookForGlimpses(long now)
    {
        if (now < _glimpseNext || Mirrors().Count == 0 || Doing == Doing.Home) return;
        foreach (var a in Eyes())
        {
            if (!Sim.Sight.Sees(a, It)) continue;
            _glimpseNext = now + 20 * TicksPerSecond;
            _bill!.Glimpsed++;
            Tell(NewsKind.Glimpse, $"{Capital(NameOf(a))} has seen something in the mirror, in {RoomAt(It.Cell)}!", It.Cell);
            Rest(6);
            return;
        }
    }

    /// <summary>At the gala: with it at home, all eyes on what it is bound to, for three seconds.</summary>
    private void StepBinding()
    {
        if (EveningIndex != Evening.All.Count - 1 || _lime.Light == 0 || Doing != Doing.Home || !AtHome) 
        {
            _bound = 0;
            return;
        }
        var home = RelicOf(Heart.Key).Cell;
        if (Math.Abs(home.X - _lime.Cell.X) > 1 || Math.Abs(home.Z - _lime.Cell.Z) > 1) return;
        _timer = Math.Max(_timer, 2); // it cannot leave while they look
        if (Sim.Time % LookEvery == 0) _eyesOnIt = Eyes().Count(a => Sees(a, home));
        if (_eyesOnIt < BindEyes) return;
        if (++_bound < BindSeconds * TicksPerSecond) return;
        Tell(NewsKind.Rested, $"Every eye in the house is on {Heart.Name}. Something sighs, and then the house is only a house.", home);
        End(Ending.LaidToRest);
    }

    private int _eyesOnIt;
}
