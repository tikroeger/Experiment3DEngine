namespace Sim.Scenarios;

/// <summary>
/// Notices agents entering and leaving the zones of the world (<see cref="World.Zones"/>).
/// Each step it looks only at agents whose cell changed, by agent id; for one agent the
/// zones it left come first, then those it entered, each by zone name. An agent seen for
/// the first time enters the zones it stands in. A zone that is added, replaced or
/// removed is compared with what was there before, so an agent standing where a zone
/// appears enters it and one standing where a zone goes leaves it. An agent that has left
/// the simulation leaves its zones too, first of all: rules hear of it (<c>count(zone)</c>
/// is lower now), with nobody as the event's agent; <see cref="Left"/>, which would have to
/// name one, is not raised. One that is only taken out (<see cref="Simulation.TakeOut"/>) stays where it is.
/// </summary>
public sealed class ZoneWatch
{
    private readonly Scenario _s;
    private readonly World _world;
    private List<(int Id, Int3 Cell)> _last = new(); // where each agent was at the last look, by id
    /// <summary>A zone as it was when the agents were last looked at.</summary>
    internal sealed record Seen(string Name, IReadOnlyList<Box3> Boxes, Zone? Zone)
    {
        private Zone? _zone = Zone;
        public bool Contains(Int3 cell)
        {
            if (_zone != null) return _zone.Contains(cell);
            for (int i = 0; i < Boxes.Count; i++)
                if (Boxes[i].Contains(cell)) return true;
            return false;
        }
        /// <summary>The zone itself, made anew from its cells if only a save remembers it.</summary>
        public Zone AsZone => _zone ??= new Zone(Name, Boxes);
        public bool Is(Zone zone)
        {
            if (ReferenceEquals(_zone, zone)) return true;
            if (Boxes.Count != zone.Boxes.Count) return false;
            for (int i = 0; i < Boxes.Count; i++)
                if (Boxes[i] != zone.Boxes[i]) return false;
            return true;
        }
    }

    // What was there at the last look: the list the world handed out then, and each zone with its cells.
    private IReadOnlyList<Zone>? _seenList;
    private List<Seen> _seen = new();

    internal ZoneWatch(Scenario s)
    {
        _s = s;
        _world = s.Sim.World;
    }

    public event Action<Zone, Agent>? Entered;
    public event Action<Zone, Agent>? Left;

    /// <summary>Whether the agent's cell is in the named zone right now.</summary>
    public bool IsInside(Agent agent, string zone) => _world.Zones.Contains(zone, agent.Cell);

    /// <summary>How many agents stand in the named zone.</summary>
    public int Count(string zone) => Count(zone, [], 0);

    /// <summary>How many agents carrying all of the tags stand in the named zone.</summary>
    public int Count(string zone, params string[] tags) => Count(zone, tags, 0);

    internal int Count(string zone, string[] tags, int from)
    {
        if (!_world.Zones.TryGet(zone, out var z)) return 0;
        int n = 0;
        var agents = _s.Sim.Agents;
        for (int i = 0; i < agents.Count; i++)
            if (z.Contains(agents[i].Cell) && _s.State.HasAll(agents[i], tags, from)) n++;
        return n;
    }

    /// <summary>Whether the agent stands in any zone that has the tag.</summary>
    public bool IsInsideTagged(Agent agent, string zoneTag)
    {
        var zones = _world.Zones.All;
        for (int i = 0; i < zones.Count; i++)
            if (zones[i].HasTag(zoneTag) && zones[i].Contains(agent.Cell)) return true;
        return false;
    }

    private void Enter(Zone zone, int agent)
    {
        _s.Post(new ScenarioEvent(ScenarioEventKind.RegionEnter, zone.Name, agent), zone);
    }

    private void Leave(Zone zone, int agent)
    {
        _s.Post(new ScenarioEvent(ScenarioEventKind.RegionLeave, zone.Name, agent), zone);
    }

    internal void Tell(in ScenarioEvent e, Zone? zone)
    {
        // The agent may be gone by the time its event is handled; so may the zone (after a load it is looked up).
        if (_s.AgentById(e.Agent) is not { } agent) return;
        if (zone == null && !_world.Zones.TryGet(e.Name, out zone))
        {
            // From a save: an event about a zone that was removed while the event waited.
            if (!_gone.TryGetValue(e.Name, out var gone)) return;
            zone = gone.AsZone;
        }
        int epoch = _s.Epoch;
        if (e.Kind == ScenarioEventKind.RegionEnter)
            foreach (var hear in Delegate.EnumerateInvocationList(Entered))
            {
                try { hear(zone, agent); }
                catch (Exception x) { _s.Caught(x); }
                if (epoch != _s.Epoch) return;
            }
        else
            foreach (var hear in Delegate.EnumerateInvocationList(Left))
            {
                try { hear(zone, agent); }
                catch (Exception x) { _s.Caught(x); }
                if (epoch != _s.Epoch) return;
            }
    }

    /// <summary>Forgets every agent and zone it has seen, as before the first step.</summary>
    internal void Reset()
    {
        _last = new();
        _gone.Clear();
        _seen = new();
        _seenList = null;
    }

    internal void Track()
    {
        var zones = _world.Zones.All;
        var agents = _s.Sim.Agents;
        ForgetLeft(agents);
        if (!ReferenceEquals(zones, _seenList))
        {
            ZonesChanged(zones);
            _seenList = zones;
        }

        // Both lists are by id, and everybody in _last is there: the two run side by side.
        for (int i = 0; i < agents.Count; i++)
        {
            int agent = agents[i].Id;
            var cell = agents[i].Cell;
            if (i >= _last.Count || _last[i].Id != agent)
            {
                _last.Insert(i, (agent, cell));
                for (int z = 0; z < zones.Count; z++)
                    if (zones[z].Contains(cell)) Enter(zones[z], agent);
                continue;
            }
            var old = _last[i].Cell;
            if (cell == old) continue;
            _last[i] = (agent, cell);
            // Only zones near where it was or is can be concerned; in order of name, as everywhere.
            if (!ReferenceEquals(_indexed, zones)) BuildIndex(zones);
            _near.Clear();
            _near.AddRange(_wide);
            long from = Bucket(old), to = Bucket(cell);
            if (_buckets.TryGetValue(from, out var a)) _near.AddRange(a);
            if (to != from && _buckets.TryGetValue(to, out var b)) _near.AddRange(b);
            _near.Sort();
            _entered.Clear();
            int before = -1;
            for (int n = 0; n < _near.Count; n++)
            {
                int z = _near[n];
                if (z == before) continue;
                before = z;
                bool was = zones[z].Contains(old), isIn = zones[z].Contains(cell);
                if (was && !isIn) Leave(zones[z], agent);
                else if (!was && isIn) _entered.Add(z);
            }
            for (int n = 0; n < _entered.Count; n++) Enter(zones[_entered[n]], agent);
        }
    }

    /// <summary>Whoever has left the simulation leaves the zones it was last seen in.</summary>
    private void ForgetLeft(IReadOnlyList<Agent> agents)
    {
        int kept = 0;
        for (int i = 0, a = 0; i < _last.Count; i++)
        {
            var (id, cell) = _last[i];
            while (a < agents.Count && agents[a].Id < id) a++;
            if (a < agents.Count && agents[a].Id == id)
            {
                _last[kept++] = _last[i];
                continue;
            }
            for (int z = 0; z < _seen.Count; z++)
                if (_seen[z].Contains(cell)) Leave(_seen[z].AsZone, id);
        }
        if (kept < _last.Count) _last.RemoveRange(kept, _last.Count - kept);
    }

    // Zones by the 8 x 8 columns their bounds touch, so that a moving agent is tested against
    // the few zones around it and not against all of them. Indices are positions in the list
    // of all zones, which is by name.
    private const int BucketBits = 3, MaxBucketsPerZone = 1024;
    private readonly Dictionary<long, List<int>> _buckets = new();
    private readonly List<int> _wide = new(), _near = new(), _entered = new();
    private IReadOnlyList<Zone>? _indexed;

    private static long Bucket(Int3 cell) => Bucket(cell.X >> BucketBits, cell.Z >> BucketBits);
    private static long Bucket(int bx, int bz) => ((long)bx << 32) | (uint)bz;

    private void BuildIndex(IReadOnlyList<Zone> zones)
    {
        _indexed = zones;
        _buckets.Clear();
        _wide.Clear();
        for (int z = 0; z < zones.Count; z++)
        {
            var b = zones[z].Bounds;
            long x0 = b.Min.X >> BucketBits, x1 = b.Max.X >> BucketBits, z0 = b.Min.Z >> BucketBits, z1 = b.Max.Z >> BucketBits;
            if ((x1 - x0 + 1) * (z1 - z0 + 1) > MaxBucketsPerZone)
            {
                _wide.Add(z); // very large: simply tested every time
                continue;
            }
            for (long bx = x0; bx <= x1; bx++)
            for (long bz = z0; bz <= z1; bz++)
            {
                long key = Bucket((int)bx, (int)bz);
                if (!_buckets.TryGetValue(key, out var list)) _buckets[key] = list = new List<int>();
                list.Add(z);
            }
        }
    }

    /// <summary>Both lists are by name. Agents already known, where they were last seen, leave and enter what changed under them.</summary>
    private void ZonesChanged(IReadOnlyList<Zone> now)
    {
        var before = _seen;
        var next = new List<Seen>(now.Count);
        int i = 0, j = 0;
        while (i < before.Count || j < now.Count)
        {
            int order = i >= before.Count ? 1 : j >= now.Count ? -1 : StringComparer.Ordinal.Compare(before[i].Name, now[j].Name);
            Seen? old = order <= 0 ? before[i++] : null;
            Zone? cur = order >= 0 ? now[j++] : null;
            if (cur != null) next.Add(new Seen(cur.Name, cur.Boxes, cur));
            if (old != null && cur != null && old.Is(cur)) continue;
            foreach (var (agent, cell) in _last)
            {
                bool was = old != null && old.Contains(cell), isIn = cur != null && cur.Contains(cell);
                if (was && !isIn) Leave(old!.AsZone, agent);
                else if (!was && isIn) Enter(cur!, agent);
            }
        }
        _seen = next;
    }

    internal void Write(BinaryWriter w)
    {
        w.Write(_last.Count);
        foreach (var (id, cell) in _last)
        {
            w.Write(id);
            w.Write(cell.X); w.Write(cell.Y); w.Write(cell.Z);
        }
        w.Write(_seen.Count);
        foreach (var zone in _seen)
        {
            w.Write(zone.Name);
            w.Write(zone.Boxes.Count);
            foreach (var box in zone.Boxes)
            {
                w.Write(box.Min.X); w.Write(box.Min.Y); w.Write(box.Min.Z);
                w.Write(box.Max.X); w.Write(box.Max.Y); w.Write(box.Max.Z);
            }
        }
    }

    // Zones removed while an event about them waited, from a save; kept until those events are told.
    private readonly SortedDictionary<string, Seen> _gone = new(StringComparer.Ordinal);
    internal void ForgetGone() { if (_gone.Count > 0) _gone.Clear(); }

    internal void WriteGone(BinaryWriter w, Zone? current, Queue<Scenario.Waiting> waiting)
    {
        var gone = new SortedDictionary<string, Seen>(_gone, StringComparer.Ordinal);
        void Note(Zone? z) { if (z != null && !_world.Zones.Has(z.Name)) gone[z.Name] = new Seen(z.Name, z.Boxes, z); }
        Note(current);
        foreach (var q in waiting) Note(q.Subject as Zone);
        w.Write(gone.Count);
        foreach (var zone in gone.Values) Write(w, zone);
    }

    private static void Write(BinaryWriter w, Seen zone)
    {
        w.Write(zone.Name);
        w.Write(zone.Boxes.Count);
        foreach (var box in zone.Boxes)
        {
            w.Write(box.Min.X); w.Write(box.Min.Y); w.Write(box.Min.Z);
            w.Write(box.Max.X); w.Write(box.Max.Y); w.Write(box.Max.Z);
        }
    }

    internal void Restore(List<(int Id, Int3 Cell)> last, List<Seen> seen, List<Seen> gone)
    {
        _gone.Clear();
        foreach (var zone in gone) _gone[zone.Name] = zone;
        _last = last;
        _seen = seen;
        _seenList = null;
    }
}

/// <summary>Says whether one cell is as it should be. Registered by name with <see cref="ProbeSet.RegisterEvaluator"/>.</summary>
public delegate bool CellTest(World world, Int3 cell, Probe probe);

/// <summary>
/// A standing question about the cells of a zone: how many of them are not yet as they
/// should be ("no more than 40 snow on any cell of the path", "the pit is flooded")?
/// The answer is kept up to date from the world's change notices, cell by cell, so
/// asking is free and a step in which nothing in the zone changed costs nothing.
/// </summary>
public sealed class Probe
{
    internal readonly Dictionary<Int3, bool> Ok = new();
    internal readonly List<Int3> Dirty = new();
    internal bool Rebuild = true;
    internal Box3 Bounds;
    internal int LeftNow;
    internal long Reported = -1, ReportedTotal = -1;
    /// <summary>Its zone and its test were there at the last count.</summary>
    internal bool Exists;
    internal ProbeSet? Owner;

    public Probe(string name, string zone, string test)
    {
        Name = name;
        Zone = zone;
        Test = test;
    }

    public string Name { get; }
    /// <summary>Name of the zone whose cells are looked at.</summary>
    public string Zone { get; }
    /// <summary>Name of the registered test a cell has to pass.</summary>
    public string Test { get; }
    /// <summary>For the fill tests: only this fill material counts; null for any.</summary>
    public string? Material { get; init; }
    /// <summary>The amount the test compares with, for the fill tests in 1/255 of a cell.</summary>
    public long Limit { get; init; }
    /// <summary>The material's id in the world's table, or null if none was named or it is unknown.</summary>
    public ushort? MaterialId { get; internal set; }

    /// <summary>Cells of the zone.</summary>
    public int Total { get { Owner?.Flush(this); return Ok.Count; } }
    /// <summary>Cells that do not pass the test.</summary>
    public int Left { get { Owner?.Flush(this); return LeftNow; } }
    /// <summary>Cells that pass.</summary>
    public int Done => Total - Left;
    /// <summary>Every cell passes (and there is at least one). Never while its zone does not exist.</summary>
    public bool Met => Total > 0 && Left == 0 && Exists;
}

/// <summary>The probes of a scenario and the cell tests they can use.</summary>
public sealed class ProbeSet
{
    private readonly Scenario _s;
    private readonly World _world;
    private readonly List<Probe> _probes = new();
    private readonly Dictionary<string, Probe> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CellTest> _tests = new(StringComparer.Ordinal);
    private bool _listening;

    internal ProbeSet(Scenario s)
    {
        _s = s;
        _world = s.Sim.World;
        // Fill amount of the probe's material (any fill if none is named), in 1/255 of a cell.
        _tests["fill_below"] = (w, c, p) => Fill(w, c, p) < p.Limit;
        _tests["fill_at_least"] = (w, c, p) => Fill(w, c, p) >= p.Limit;
        _tests["empty"] = (w, c, _) => w.IsEmpty(c);
        _tests["solid"] = (w, c, _) => w.IsFullSolid(c);
    }

    private static int Fill(World w, Int3 c, Probe p)
    {
        var (mat, amt) = w.GetFill(c);
        return p.Material == null || mat == p.MaterialId ? amt : 0;
    }

    /// <summary>All probes, by name.</summary>
    public IReadOnlyList<Probe> All => _probes;
    public Probe this[string name] => _byName.TryGetValue(name, out var p) ? p : throw new KeyNotFoundException($"No probe '{name}'");
    public Probe? Find(string name) => _byName.GetValueOrDefault(name);
    public bool HasEvaluator(string name) => _tests.ContainsKey(name);
    public IEnumerable<string> Evaluators => _tests.Keys.Order(StringComparer.Ordinal);

    /// <summary>
    /// Adds a test under a name. Built in: "fill_below" and "fill_at_least" (amount of fill,
    /// of one material if the probe names one, against its limit), "empty", "solid".
    /// A test must depend only on the cell it is asked about, or changes elsewhere go unnoticed.
    /// </summary>
    public void RegisterEvaluator(string name, CellTest test) => _tests[name] = test;

    public Probe Add(Probe probe)
    {
        if (Scenario.NameProblem(probe.Name, "probe") is { } problem) throw new ArgumentException(problem);
        if (_byName.ContainsKey(probe.Name)) throw new ArgumentException($"There is already a probe '{probe.Name}'");
        if (!_tests.ContainsKey(probe.Test)) throw new ArgumentException($"Probe '{probe.Name}': no cell test '{probe.Test}' is registered");
        probe.Owner = this;
        int at = _probes.Count;
        while (at > 0 && StringComparer.Ordinal.Compare(_probes[at - 1].Name, probe.Name) > 0) at--;
        _probes.Insert(at, probe);
        _byName[probe.Name] = probe;
        if (!_listening)
        {
            _listening = true;
            _world.ChangedNow += OnCellChanged; // only takes note
            _world.Reloaded += RebuildAll;
            _world.Zones.Changed += OnZoneChanged;
        }
        _s.ClaimPending(probe);
        return probe;
    }

    private void OnCellChanged(Int3 cell)
    {
        for (int i = 0; i < _probes.Count; i++)
        {
            var p = _probes[i];
            if (!p.Rebuild && p.Bounds.Contains(cell) && p.Ok.ContainsKey(cell)) p.Dirty.Add(cell);
        }
    }

    private void OnZoneChanged(string zone)
    {
        foreach (var p in _probes)
            if (p.Zone == zone) p.Rebuild = true;
    }

    /// <summary>Every probe as before its first report.</summary>
    internal void Reset()
    {
        foreach (var p in _probes) { p.Rebuild = true; p.Reported = p.ReportedTotal = -1; }
    }

    internal void RebuildAll()
    {
        foreach (var p in _probes) p.Rebuild = true;
    }

    /// <summary>Brings a probe's count up to date with the world.</summary>
    internal void Flush(Probe p)
    {
        // (A cell test is the game's code; if it loads a file, the count starts over with what was loaded.)
        int epoch = _s.Epoch;
        if (p.Rebuild)
        {
            // Rebuild stays set until the count is whole: a cell test that throws leaves nothing half counted.
            p.Ok.Clear();
            p.Dirty.Clear();
            p.LeftNow = 0;
            p.Bounds = default;
            p.Exists = false;
            p.MaterialId = p.Material != null && _world.Materials.TryId(p.Material, out ushort id) ? id : null;
            if (!_world.Zones.TryGet(p.Zone, out var zone) || !_tests.TryGetValue(p.Test, out var test))
            {
                p.Rebuild = false;
                return;
            }
            p.Bounds = zone.Bounds;
            foreach (var box in zone.Boxes)
            for (int y = box.Min.Y; y <= box.Max.Y; y++)
            for (int z = box.Min.Z; z <= box.Max.Z; z++)
            for (int x = box.Min.X; x <= box.Max.X; x++)
            {
                var cell = new Int3(x, y, z);
                if (p.Ok.ContainsKey(cell)) continue; // boxes may overlap
                bool ok = test(_world, cell, p);
                if (epoch != _s.Epoch) return;
                p.Ok[cell] = ok;
                if (!ok) p.LeftNow++;
            }
            p.Exists = true;
            p.Rebuild = false;
            return;
        }
        if (p.Dirty.Count == 0) return;
        var again = _tests[p.Test];
        for (int i = 0; i < p.Dirty.Count; i++)
        {
            var cell = p.Dirty[i];
            bool ok = again(_world, cell, p);
            if (epoch != _s.Epoch) return;
            if (p.Ok[cell] == ok) continue;
            p.Ok[cell] = ok;
            p.LeftNow += ok ? -1 : 1;
        }
        p.Dirty.Clear();
    }

    /// <summary>
    /// Reports every probe whose count, or whose number of cells, differs from what was last
    /// reported. The first count is reported with -1 as the old one. A probe whose zone does
    /// not exist reports nothing, and starts over when the zone is there (again).
    /// </summary>
    internal void Update()
    {
        int epoch = _s.Epoch;
        for (int i = 0; i < _probes.Count; i++)
        {
            var p = _probes[i];
            if (!p.Rebuild && p.Dirty.Count == 0 && (p.Exists ? p.Reported == p.LeftNow && p.ReportedTotal == p.Ok.Count : p.Reported == -1)) continue;
            try { Flush(p); }
            catch (Exception x)
            {
                // A cell test of the game's that throws: the others still get their turn.
                _s.Caught(x);
                if (epoch != _s.Epoch) return;
                continue;
            }
            if (epoch != _s.Epoch) return;
            if (!p.Exists)
            {
                p.Reported = p.ReportedTotal = -1;
                continue;
            }
            if (p.Reported == p.LeftNow && p.ReportedTotal == p.Ok.Count) continue;
            long old = p.Reported;
            p.Reported = p.LeftNow;
            p.ReportedTotal = p.Ok.Count;
            _s.Post(new ScenarioEvent(ScenarioEventKind.Probe, p.Name, Value: p.LeftNow, Old: old));
        }
    }
}
