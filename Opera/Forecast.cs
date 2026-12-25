using Sim;
using Sim.Ai;

namespace Opera;

/// <summary>Somebody who will be looking this evening.</summary>
/// <param name="Row">For a guest in the hall the row, from the front; 0 for an usher, -1 for the patron's party.</param>
public sealed record Watcher(Eye Eye, Int3 Cell, int Row, int Price)
{
    public string Name => Row switch { 0 => "an usher", < 0 => "the patron's party", _ => $"a guest in row {Row}" };
}

/// <summary>
/// What will be seen this evening and by whom, before anybody has come: every guest who will take a seat and every usher's post, act by act.
/// It asks the rule by which the show goes (<see cref="Looking"/>) with the light there will be. Changes nothing in the world.
/// </summary>
public sealed class Forecast : IDisposable
{
    private readonly OperaGame _game;
    /// <summary>The gas lamps, which burn all evening, and for each act what is lit in the hall and on the stage. The two together are the light there will be.</summary>
    private readonly LightMap _lamps;
    private readonly LightMap[] _acts = new LightMap[3];
    private readonly Dictionary<int, int> _lampOf = new();
    /// <summary>For pairs of eyes at a place: what lies before them, cell by cell of the floor. Good until something that is in the way changes.</summary>
    private readonly Dictionary<(Int3 Cell, double Facing, bool Usher), byte[]> _views = new();
    private const byte ByLight = 1, Near = 2, Mirrored = 4;

    private readonly byte[][] _light = new byte[3][];
    private List<Watcher> _watchers = new();
    private byte[][] _seen = [];
    private IReadOnlyList<Glass> _mirrors = [];

    internal Forecast(OperaGame game)
    {
        _game = game;
        _lamps = new LightMap(game.World, 0);
        for (int i = 0; i < 3; i++)
        {
            _acts[i] = new LightMap(game.World, OperaGame.Ambient);
            _light[i] = new byte[OperaGame.FloorCells];
        }
    }

    public void Dispose()
    {
        _lamps.Dispose();
        foreach (var map in _acts) map.Dispose();
    }

    /// <summary>Goes up with every new forecast.</summary>
    public int Version { get; private set; }
    /// <summary>Everybody who will look: guests in the order they get their seats, then the patron's party, then the ushers.</summary>
    public IReadOnlyList<Watcher> Watchers => _watchers;
    /// <summary>What the seats will bring in if everybody claps.</summary>
    public int Takings { get; private set; }
    /// <summary>Guests in the hall.</summary>
    public int Guests { get; private set; }

    internal void ForgetViews() => _views.Clear();

    /// <summary>Works it all out anew. What has not changed since the last time is not asked again.</summary>
    internal void Refresh(HouseLight houseLight, IReadOnlyList<(Int3 Cell, double Quality, int Price)> guests, bool patron, IEnumerable<(Int3 Cell, double Facing)> posts)
    {
        var world = _game.World;
        var burning = new HashSet<int>();
        foreach (var e in world.Entities.All)
        {
            if (e.Def.Name != OperaDefs.Lamp || e.Placement != EntityPlacement.Cells) continue;
            burning.Add(e.Id);
            if (!_lampOf.ContainsKey(e.Id)) _lampOf[e.Id] = _lamps.AddLight(e.Cell, OperaDefs.LampRadius, OperaDefs.LampLight);
        }
        foreach (int gone in _lampOf.Keys.Where(id => !burning.Contains(id)).ToList())
        {
            _lamps.RemoveLight(_lampOf[gone]);
            _lampOf.Remove(gone);
        }
        for (int act = 0; act < 3; act++) _rigs[act].Set(_acts[act], houseLight, act);
        for (int act = 0; act < 3; act++)
            for (int i = 0; i < OperaGame.FloorCells; i++)
            {
                var cell = OperaGame.FloorCell(i);
                _light[act][i] = _game.IsInside(cell) ? (byte)Math.Min(255, _acts[act].LightAt(cell) + _lamps.LightAt(cell)) : (byte)0;
            }

        var mirrors = _game.Mirrors();
        if (!mirrors.SequenceEqual(_mirrors))
        {
            _mirrors = mirrors;
            _views.Clear();
        }
        _watchers = new();
        foreach (var (cell, _, price) in guests) _watchers.Add(new(Eye.In(world, cell, OperaGame.ToStage(cell), OperaGame.GuestEyes), cell, OperaGame.RowOf(cell), price));
        Guests = guests.Count;
        Takings = guests.Sum(g => g.Price);
        if (patron)
            foreach (var cell in OperaGame.BoxSeats) _watchers.Add(new(Eye.In(world, cell, OperaGame.ToStage(cell), OperaGame.GuestEyes), cell, -1, 0));
        foreach (var (cell, facing) in posts) _watchers.Add(new(Eye.In(world, cell, facing, OperaGame.StaffEyes), cell, 0, 0));
        _seen = _watchers.Select(ViewOf).ToArray();
        Version++;
    }

    private readonly LightRig[] _rigs = [new(), new(), new()];

    private byte[] ViewOf(Watcher who)
    {
        var key = (who.Cell, who.Eye.Facing, who.Row == 0);
        if (_views.TryGetValue(key, out var view)) return view;
        return _views[key] = Look(who.Eye);
    }

    private byte[] Look(Eye eye)
    {
        var view = new byte[OperaGame.FloorCells];
        var mirrors = _game.Mirrors();
        for (int i = 0; i < view.Length; i++)
        {
            var cell = OperaGame.FloorCell(i);
            if (!_game.IsInside(cell)) continue;
            if (Looking.Reaches(_game.World, eye, cell, out bool near)) view[i] = near ? Near : ByLight;
            for (int m = 0; m < mirrors.Count && (view[i] & Mirrored) == 0; m++)
                if (Looking.Reflects(_game.World, eye, mirrors[m], cell)) view[i] |= Mirrored;
        }
        return view;
    }

    /// <summary>For <see cref="LiveSight"/>: what lies before somebody's eyes, if it has been worked out before.</summary>
    internal byte[]? KnownView(Int3 cell, double facing, bool staff) => _views.GetValueOrDefault((cell, facing, staff));
    internal byte[] ViewFrom(Int3 cell, double facing, bool staff)
    {
        if (_views.Count > 6000) _views.Clear();
        return ViewOf(new(Eye.In(_game.World, cell, facing, staff ? OperaGame.StaffEyes : OperaGame.GuestEyes), cell, staff ? 0 : 1, 0));
    }
    internal static bool Shows(byte view, int light, int needed) => GlanceOf(view, light, needed) >= Glance.Seen;

    private static Glance GlanceOf(byte view, int light, int needed) =>
        (view & Near) != 0 || (view & ByLight) != 0 && light >= needed ? Glance.Seen
        : view == 0 ? Glance.None
        : light < needed ? Glance.TooDark
        : Glance.InMirror;

    /// <summary>How one of the watchers will see a cell of the floor in an act (0 to 2).</summary>
    public Glance Sees(int watcher, int act, Int3 cell)
    {
        int i = OperaGame.FloorIndex(cell);
        return i < 0 ? Glance.None : GlanceOf(_seen[watcher][i], _light[act][i], _watchers[watcher].Eye.With.MinLight);
    }

    /// <summary>How many will see a cell in an act.</summary>
    public int CountAt(int act, Int3 cell)
    {
        int n = 0;
        for (int w = 0; w < _watchers.Count; w++) if (Sees(w, act, cell) >= Glance.Seen) n++;
        return n;
    }

    /// <summary>How many look there but will see nothing for want of light.</summary>
    public int DarkAt(int act, Int3 cell)
    {
        int n = 0;
        for (int w = 0; w < _watchers.Count; w++) if (Sees(w, act, cell) == Glance.TooDark) n++;
        return n;
    }

    public int LightAt(int act, Int3 cell) => OperaGame.FloorIndex(cell) is >= 0 and var i ? _light[act][i] : 0;

    public IEnumerable<int> WhoSees(int act, Int3 cell) => Enumerable.Range(0, _watchers.Count).Where(w => Sees(w, act, cell) >= Glance.Seen);

    /// <summary>
    /// What nobody will see in an act as the house is, and somebody would with one more thing in it: for pointing about with it in the hand.
    /// Changes nothing. Taking a panel out is not among them: that has to be tried.
    /// </summary>
    public List<Int3> Adds(int act, string building, Int3 cell, int rotation)
    {
        var added = new List<Int3>();
        if (!_game.IsInside(cell)) return added;
        byte[]? view = null;
        SenseConfig with = OperaGame.GuestEyes;
        switch (building)
        {
            case OperaDefs.Post:
                with = OperaGame.StaffEyes;
                view = ViewOf(new(Eye.In(_game.World, cell, OperaGame.FacingOf(rotation), with), cell, 0, 0));
                break;
            case OperaDefs.Seat:
                view = ViewOf(new(Eye.In(_game.World, cell, OperaGame.ToStage(cell), with), cell, OperaGame.RowOf(cell), 0));
                break;
            case OperaDefs.Mirror:
                AddMirror(act, Glass.On(cell, rotation), added);
                return added;
            case OperaDefs.Lamp:
                int light = _lamps.AddLight(cell, OperaDefs.LampRadius, OperaDefs.LampLight);
                for (int i = 0; i < OperaGame.FloorCells; i++)
                {
                    var c = OperaGame.FloorCell(i);
                    if (!_game.IsInside(c) || CountAt(act, c) > 0) continue;
                    int lit = Math.Min(255, _acts[act].LightAt(c) + _lamps.LightAt(c));
                    for (int w = 0; w < _watchers.Count; w++)
                        if (GlanceOf(_seen[w][i], lit, _watchers[w].Eye.With.MinLight) >= Glance.Seen) { added.Add(c); break; }
                }
                _lamps.RemoveLight(light);
                return added;
        }
        if (view == null) return added;
        for (int i = 0; i < view.Length; i++)
        {
            var c = OperaGame.FloorCell(i);
            if (GlanceOf(view[i], _light[act][i], with.MinLight) >= Glance.Seen && CountAt(act, c) == 0) added.Add(c);
        }
        return added;
    }

    private void AddMirror(int act, Glass glass, List<Int3> added)
    {
        for (int i = 0; i < OperaGame.FloorCells; i++)
        {
            var c = OperaGame.FloorCell(i);
            if (!_game.IsInside(c) || _light[act][i] < OperaGame.StaffEyes.MinLight || CountAt(act, c) > 0) continue;
            foreach (var w in _watchers)
                if (_light[act][i] >= w.Eye.With.MinLight && Looking.Reflects(_game.World, w.Eye, glass, c)) { added.Add(c); break; }
        }
    }
}
