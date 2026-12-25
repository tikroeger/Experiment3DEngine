namespace Sim;

/// <summary>
/// Living light, reached as <see cref="Simulation.LightPlays"/>. A lamp whose state value "play"
/// (<see cref="StateKeys.Play"/>) names a <see cref="LightPlay"/> follows it from the moment the
/// value was set or the lamp was switched on or, for a torch, lit. A level can write it (<c>play=flicker</c>), so can a rule, and
/// <see cref="Play"/> and <see cref="PlayRow"/> do it with a delay.
///
/// The light map keeps the field of a lamp as it is in full strength and takes the share off when it is
/// asked, so a flickering lamp costs no more than a steady one, <see cref="LightMap.Version"/> stands
/// still, and NPCs, conditions and views all see the same. A view that draws lamps asks <see cref="ShareOf"/>
/// every frame. Time is <see cref="Simulation.Time"/>: while a player thinks, lights stand still
/// for the rules; a view may let them go on with <see cref="ShareAt"/>.
///
/// Plays are the game's rules and so not saved, but when each lamp began its play is. A play nobody has
/// registered burns steadily.
/// </summary>
public sealed class LightPlays
{
    internal const string StateKey = "lights.plays";
    internal const int StateVersion = 1;

    /// <summary>What a light of the map asks for its share.</summary>
    internal sealed class Playing(LightPlays all, int lamp, string play, long start)
    {
        public readonly int Lamp = lamp;
        public readonly string Name = play;
        public readonly long Start = start;
        public LightPlay? Play = all._plays.GetValueOrDefault(play);
        public int Share => Play?.ShareAt(all._sim.Time - Start, Lamp) ?? 256;
    }

    private readonly Simulation _sim;
    private readonly Dictionary<string, LightPlay> _plays = new(StringComparer.Ordinal);
    private readonly SortedDictionary<int, Playing> _playing = new();
    private long _delay; // for the play being set just now

    internal LightPlays(Simulation sim)
    {
        _sim = sim;
        foreach (var play in LightPlay.BuiltIn) _plays[play.Name] = play;
        sim.World.Reloaded += () => _starts = null;
        sim.World.AttachOptionalState(StateKey, StateVersion, Save, (r, _) =>
        {
            var saved = Read(r);
            return () => Restore(saved);
        });
        Reset();
    }

    /// <summary>Every play lamps can name, by name.</summary>
    public IEnumerable<LightPlay> All => _plays.Values.OrderBy(p => p.Name, StringComparer.Ordinal);
    public LightPlay? Find(string name) => _plays.GetValueOrDefault(name);

    /// <summary>Adds a play, or replaces the one of that name; lamps that name it follow it at once.</summary>
    public void Register(LightPlay play)
    {
        ArgumentNullException.ThrowIfNull(play);
        if (play.Problem() is { } problem) throw new ArgumentException(problem, nameof(play));
        _plays[play.Name] = play;
        foreach (var p in _playing.Values)
            if (p.Name == play.Name) p.Play = play;
    }

    /// <summary>
    /// Lets a lamp follow a play, beginning now or after some ticks; "" ends whatever it follows. Until it begins the lamp is
    /// as at the start of the play. Following one already, it begins again. False if the thing gives no light at all.
    /// </summary>
    public bool Play(Entity lamp, string play, long delay = 0)
    {
        ArgumentNullException.ThrowIfNull(lamp);
        ArgumentNullException.ThrowIfNull(play);
        if (delay is < 0 or > Scenarios.ScenarioClock.MaxDuration) throw new ArgumentOutOfRangeException(nameof(delay), delay, "Must be a length of time");
        if (!lamp.Alive || !Simulation.GivesLight(lamp.Def)) return false;
        if (play == lamp.Get(StateKeys.Play).AsText)
        {
            if (play.Length > 0) Begin(lamp, play, delay);
            return true;
        }
        _delay = delay;
        try { lamp.Set(StateKeys.Play, play); }
        finally { _delay = 0; }
        return true;
    }

    /// <summary>
    /// Lets every lamp rules know by a name (<see cref="Scenarios.Scenario.HandleOf"/>) follow a play, one after the
    /// other: the nearest to <paramref name="from"/> first (in the order they were made if there is no such place), each <paramref name="apart"/> ticks after the one before. So the light goes
    /// out along a corridor towards whoever stands at its end. Returns how many lamps there were.
    /// </summary>
    public int PlayRow(string lamps, string play, Int3? from, long apart)
    {
        if (apart is < 0 or > Scenarios.ScenarioClock.MaxDuration) throw new ArgumentOutOfRangeException(nameof(apart), apart, "Must be a length of time");
        var row = new List<(long Far, int Id)>();
        foreach (var e in _sim.World.Entities.All)
        {
            if (!Simulation.GivesLight(e.Def) || Scenarios.Scenario.HandleOf(e) != lamps) continue;
            var at = from == null ? default : _sim.PlaceOf(e);
            var start = from ?? default;
            long dx = (long)at.X - start.X, dy = (long)at.Y - start.Y, dz = (long)at.Z - start.Z;
            row.Add((dx * dx + dy * dy + dz * dz, e.Id));
        }
        row.Sort();
        int loads = _sim.World.LoadCount;
        // Told together at the end: a save made on being told of the first then holds the whole row.
        _sim.World.InOneGo(() =>
        {
            for (int i = 0; i < row.Count; i++)
                if (_sim.World.LoadCount == loads && _sim.World.Entities.Get(row[i].Id) is { } lamp)
                    Play(lamp, play, Math.Min(i * apart, Scenarios.ScenarioClock.MaxDuration));
        });
        return row.Count;
    }

    /// <summary>The share of its full strength (0 to 256) a lamp has now by its play. That it is switched off is another matter (<see cref="Simulation.Shines"/>).</summary>
    public int ShareOf(Entity lamp) => _playing.TryGetValue(lamp.Id, out var p) ? p.Share : 256;

    /// <summary>The same for another time than now, for a view that goes on while the game's time stands still.</summary>
    public int ShareAt(Entity lamp, long time) => _playing.TryGetValue(lamp.Id, out var p) ? p.Play?.ShareAt(time - p.Start, p.Lamp) ?? 256 : 256;

    /// <summary>When the play a lamp follows began or will begin (<see cref="Simulation.Time"/>), or null if it follows none.</summary>
    public long? BeganAt(Entity lamp) => _playing.TryGetValue(lamp.Id, out var p) ? p.Start : null;

    internal Playing? Of(Entity lamp) => _playing.GetValueOrDefault(lamp.Id);

    /// <summary>Its state has changed, or it has come into being: the play it names now begins.</summary>
    internal void Begin(Entity lamp)
    {
        string play = lamp.Alive ? lamp.Get(StateKeys.Play).AsText : "";
        if (play.Length > 0) Begin(lamp, play, _delay);
        else if (_playing.Remove(lamp.Id)) _sim.FollowPlay(lamp, null);
    }

    private void Begin(Entity lamp, string play, long delay)
    {
        var p = _playing[lamp.Id] = new Playing(this, lamp.Id, play, _sim.Time + delay);
        _sim.FollowPlay(lamp, p);
    }

    /// <summary>What the file loaded last says of when plays began. It may come before the lamps it is about, or after them.</summary>
    private Dictionary<int, long>? _starts;

    /// <summary>All entities are others. A lamp whose play no file says anything of began it with the world.</summary>
    internal void Reset()
    {
        _playing.Clear();
        foreach (var e in _sim.World.Entities.All)
            if (Simulation.GivesLight(e.Def) && e.Get(StateKeys.Play).AsText is { Length: > 0 } play)
                _playing[e.Id] = new Playing(this, e.Id, play, _starts?.GetValueOrDefault(e.Id) ?? 0);
    }

    private void Save(BinaryWriter w)
    {
        if (_playing.Count == 0) return;
        w.Write(_playing.Count);
        foreach (var p in _playing.Values)
        {
            w.Write(p.Lamp);
            w.Write(p.Start);
        }
    }

    internal static List<(int Lamp, long Start)> Read(BinaryReader r)
    {
        var starts = new List<(int, long)>();
        for (int n = r.ReadInt32(), last = -1; n != 0; n--)
        {
            int lamp = r.ReadInt32();
            if (n < 0 || lamp <= last) throw new InvalidDataException("The plays of the lights are damaged");
            starts.Add((lamp, r.ReadInt64()));
            last = lamp;
        }
        foreach (var (_, start) in starts)
            if (start is < 0 or > long.MaxValue / 2) throw new InvalidDataException("The plays of the lights are damaged");
        return starts;
    }

    private void Restore(List<(int Lamp, long Start)> starts)
    {
        _starts = starts.ToDictionary(s => s.Lamp, s => s.Start);
        Reset();
        foreach (var p in _playing.Values)
            if (_sim.World.Entities.Get(p.Lamp) is { } lamp) _sim.FollowPlay(lamp, p);
    }
}

public sealed partial class Simulation
{
    private LightPlays? _lightPlays;

    /// <summary>Lights that flicker, die down, go out and come back. Made at first use, or by the first lamp that names a play.</summary>
    public LightPlays LightPlays
    {
        get
        {
            if (_lightPlays == null)
            {
                _lightPlays = new LightPlays(this);
                foreach (var e in World.Entities.All) FollowPlay(e, _lightPlays.Of(e));
            }
            return _lightPlays;
        }
    }

    /// <summary>All entities are others, or are there for the first time.</summary>
    private void FindLightPlays()
    {
        if (_lightPlays != null) _lightPlays.Reset();
        else
            foreach (var e in World.Entities.All)
                if (GivesLight(e.Def) && e.Get(StateKeys.Play).AsText.Length > 0)
                {
                    _ = LightPlays;
                    return;
                }
    }

    private void WatchLightPlays() =>
        OnDemand(LightPlays.StateKey, LightPlays.StateVersion, () => _lightPlays != null, () => _ = LightPlays, static (reader, _) => LightPlays.Read(reader));

    internal static bool GivesLight(EntityDef def) => def.IsLamp;

    /// <summary>Where a thing is: its own cell, or that of who carries it or what holds it, or where it flies.</summary>
    internal Int3 PlaceOf(Entity e)
    {
        for (int i = 0; i < 16 && e.Placement == EntityPlacement.Contained && World.Entities.Get(e.HolderId) is { } holder; i++) e = holder;
        if (FlyingIn(e) is { } passing) return passing;
        return e.Placement == EntityPlacement.Held && AgentById(e.HolderId) is { } bearer ? bearer.Cell : e.Cell;
    }

    /// <summary>The cell a thing in flight is passing; null if it does not fly.</summary>
    internal Int3? FlyingIn(Entity e) => e.Placement == EntityPlacement.None ? _flights?.CellOf(e.Id) : null;

    /// <summary>Something about a lamp has changed; before its light is worked out anew.</summary>
    private void LampNews(World.Event what, Entity e, string? key)
    {
        if (!GivesLight(e.Def)) return;
        if (what == World.Event.Added || what == World.Event.State && key is StateKeys.Play or StateKeys.On)
        {
            if (_lightPlays != null || e.Get(StateKeys.Play).AsText.Length > 0) LightPlays.Begin(e);
        }
        else if (what == World.Event.Removed) _lightPlays?.Begin(e);
    }

    /// <summary>A thing that shines as it burns has caught fire or gone out. Lit, it is as a lamp switched on: its play begins again.</summary>
    private void BurningLampChanged(Entity e)
    {
        if (Fire.IsBurning(e) && e.Get(StateKeys.Play).AsText.Length > 0) LightPlays.Begin(e);
        RefreshEffects(e);
    }

    /// <summary>Lets the light of a lamp, if it shines, follow what the lamp follows.</summary>
    internal void FollowPlay(Entity e, LightPlays.Playing? play)
    {
        if (_effects.TryGetValue(e.Id, out var effect) && effect.Light != 0) _lights?.Follow(effect.Light, play);
    }
}
