namespace Sim;

// Movers are saved whole, definition and state, as the state block "simulation.movers" (see
// World.AttachState), so a file brings its movers back by itself.
//
//   int next id
//   int material count, then their names
//   int mover count, then per mover, in order of id: the spec, then where it is and what it is
//     doing, what is on it, and what it has been called to
//   int trip count, then the trips in order of agent
//   what has happened and not been told yet: the events
//   int count, then in order of agent who is on foot in their turn, and where they were sent
//
// A mover that has been taken out is written too, marked as such, while there is still
// something to tell about it.
//
// Reading checks everything against everything within the block and changes nothing. A
// definition goes through the same MoverSpec.Validate as one a game hands in, so neither side
// can hold what the other refuses. Which cells a mover claims follows from where it is.
// The agents and entities it names may be put in place after it (a system created by the very
// load is), so they are not looked up here; one that is not there is let go of by the next step.
public sealed partial class MoverSim
{
    internal const string StateKey = "simulation.movers";
    internal const int StateVersion = 6; // 3: whether it insists on going, and what it keeps clear; 4: trips to a job; 5: trips in turns; 6: rounds at a full mover, and where walks in turns lead

    internal bool Used => _movers.Count > 0 || _nextId > 1;

    /// <summary>As it was before the first mover. Listeners stay.</summary>
    private void Reset()
    {
        foreach (var m in _movers.Values) m.Alive = false;
        _movers.Clear();
        _ids.Clear();
        _byName.Clear();
        _deckAt.Clear();
        _agentOn.Clear();
        _trips.Clear();
        _events.Clear();
        _failed.Clear();
        _sent.Clear();
        Link();
        _nextId = 1;
        _layout++;
        World.SetClaims(null);
    }

    private void Save(BinaryWriter w)
    {
        var materials = new SortedSet<ushort>();
        var movers = new SortedDictionary<int, Mover>(_movers);
        foreach (var e in _events) movers.TryAdd(e.Mover.Id, e.Mover);
        foreach (var m in movers.Values)
        {
            foreach (var c in m.Body.Cells) materials.Add(c.Material);
            foreach (var f in m.Body.Faces) materials.Add(f.Material);
            foreach (var f in m.Fill) materials.Add(f.Material);
        }
        // By name, in order of name: the numbers may differ in the program that reads this.
        var names = materials.Select(id => World.Materials[id].Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        int Index(ushort id) => names.BinarySearch(World.Materials[id].Name, StringComparer.Ordinal);

        w.Write(_nextId);
        w.Write(names.Count);
        foreach (string n in names) w.Write(n);

        w.Write(movers.Count);
        foreach (var m in movers.Values)
        {
            var s = m.Spec;
            w.Write(m.Id);
            w.Write(m.Alive);
            w.Write(s.Name);
            w.Write(m.Body.Cells.Count);
            foreach (var c in m.Body.Cells) { Write(w, c.Offset); w.Write(Index(c.Material)); w.Write((byte)c.Shape); }
            w.Write(m.Body.Faces.Count);
            foreach (var f in m.Body.Faces) { Write(w, f.Offset); w.Write((byte)f.Axis); w.Write(Index(f.Material)); }
            w.Write(s.Points.Count);
            foreach (var p in s.Points) { Write(w, p.Cell); w.Write(p.Stop != null); if (p.Stop != null) w.Write(p.Stop); w.Write(p.WaitTicks); }
            w.Write((byte)s.Schedule);
            w.Write(s.Speed); w.Write(s.Acceleration); w.Write(s.Start);
            w.Write(s.Running); w.Write(s.Carries); w.Write(s.Rideable);
            w.Write((byte)s.OnAgent); w.Write((byte)s.OnEntity);
            w.Write(s.FillLimit); w.Write(s.ShoveReach); w.Write(s.MaxHoldTicks);

            w.Write(m.CellState);
            w.Write(m.FaceState);
            w.Write(m.At); w.Write(m.Toward); w.Write((sbyte)m.Heading);
            w.Write(m.Offset); w.Write(m.Velocity);
            w.Write((byte)m.LastDirection);
            w.Write(m.InGrid); w.Write(m.Docking); w.Write(m.Running);
            w.Write(m.Speed);
            w.Write(m.BetweenCells && m.Looked == Versions);
            w.Write(m.BuiltInto.Count);
            foreach (var c in m.BuiltInto) Write(w, c);
            w.Write(m.Wait); w.Write(m.Hold); w.Write(m.Retry); w.Write(m.CrushWait);
            w.Write((byte)m.Insists);
            if (m.Insists > 0)
            {
                var clear = new List<Int3>(m.KeepClear);
                clear.Sort(Compare);
                w.Write(clear.Count);
                foreach (var c in clear) Write(w, c);
                w.Write(m.KeepClearFaces.Count);
                foreach (var f in m.KeepClearFaces) { Write(w, f.Cell); w.Write((byte)f.Axis); }
            }
            w.Write(m.BlockedBy != null);
            if (m.BlockedBy is { } b) Write(w, b);
            w.Write(m.Requests.Count);
            foreach (int k in m.Requests) w.Write(k);
            // What it pushes is with it from one cell to the next only.
            bool Kept(Mover.Thing t) => !t.Pushed || m.BetweenCells;
            Things(m.Agents, Kept);
            Things(m.Entities, Kept);
            w.Write(m.Attached.Count);
            foreach (int id in m.Attached) w.Write(id);
            w.Write(m.Fill.Count);
            foreach (var (offset, mat, amt) in m.Fill) { Write(w, offset); w.Write(Index(mat)); w.Write(amt); }
        }

        w.Write(_trips.Count);
        foreach (var t in _trips.Values)
        {
            w.Write(t.Agent); w.Write(t.Mover); w.Write(t.From); w.Write(t.To);
            Write(w, t.Goal); Write(w, t.Landing);
            w.Write((byte)t.Stage); w.Write(t.Waited); w.Write(t.Replans);
            w.Write(t.Again); w.Write(t.Job != null || t.ForWork);
            w.Write(t.DoneRound); w.Write(t.Paid); w.Write(t.Tries); w.Write(t.Idle);
            w.Write(t.Full); w.Write(t.FullRound);
        }

        w.Write(_events.Count);
        foreach (var e in _events)
        {
            w.Write((byte)e.Kind);
            w.Write(e.General);
            w.Write(e.Mover.Id);
            if (e.Kind is MoverEventKind.Departed or MoverEventKind.Arrived) w.Write(e.Stop!);
            else if (e.Kind is MoverEventKind.RiderOn or MoverEventKind.RiderOff) w.Write(e.AgentId);
            else Write(w, e.Block!.Value);
        }
        // Not of a job the agent has no more: its end has been told, and the file would take the next one for it.
        var failed = _failed.Where(f => !f.ForWork || (f.Job != null && _sim.AgentById(f.Agent)?.Work == f.Job)).ToList();
        w.Write(failed.Count);
        foreach (var f in failed) { w.Write(f.Agent); Write(w, f.Goal); w.Write(f.Why.Name ?? ""); w.Write(f.ForWork); }

        var sent = new SortedDictionary<int, Int3>();
        foreach (var a in _sim.Agents) if (a is { Path: not null, SentTo: { } to }) sent.Add(a.Id, to);
        w.Write(sent.Count);
        foreach (var (id, to) in sent) { w.Write(id); Write(w, to); }

        void Things(List<Mover.Thing> list, Func<Mover.Thing, bool> Kept)
        {
            w.Write(list.Count(Kept));
            foreach (var t in list.Where(Kept)) { w.Write(t.Id); Write(w, t.Offset); w.Write(t.Pushed); }
        }
    }

    private static InvalidDataException Damaged(string what) => new($"World file has a damaged mover block: {what}");

    /// <summary>For a file that comes before anybody has used movers.</summary>
    /// <returns>The movers that are there, in order of id.</returns>
    internal static List<Mover> Check(MaterialTable table, BinaryReader r, int version) => Read(table, r, version).Movers.FindAll(m => m.Alive);

    private Action Prepare(BinaryReader r, int version)
    {
        var state = Read(World.Materials, r, version);
        _sim.FileMovers = state.Movers.FindAll(m => m.Alive); // for the hoists of the same file
        return () => Restore(state);
    }

    private sealed record Saved(int NextId, List<Mover> Movers, HashSet<int> Looked, List<Trip> Trips, List<Told> Events, List<GivenUp> Failed, List<(int Agent, Int3 To)> Sent);

    private static Saved Read(MaterialTable table, BinaryReader r, int version)
    {
        int nextId = r.ReadInt32();
        if (nextId < 1) throw Damaged("next id");
        var materials = new ushort[ReadCount(r)];
        for (int i = 0; i < materials.Length; i++)
        {
            string name = r.ReadString();
            if (!table.TryId(name, out materials[i])) throw Damaged($"unknown material '{name}'");
        }

        var movers = new List<Mover>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var agents = new HashSet<int>();
        var attached = new HashSet<int>();
        var looked = new HashSet<int>();
        for (int n = ReadCount(r); n > 0; n--)
        {
            int id = r.ReadInt32();
            if (id < 1 || id >= nextId || (movers.Count > 0 && id <= movers[^1].Id)) throw Damaged("ids out of order");
            var m = ReadMover(r, version, id, table, materials, agents, attached, out bool sees);
            if (sees) looked.Add(id);
            if (m.Alive && !names.Add(m.Name)) throw Damaged("two movers of one name");
            movers.Add(m);
        }
        KeepOnOne(movers);

        var trips = new List<Trip>();
        for (int n = ReadCount(r); n > 0; n--)
        {
            var t = new Trip { Agent = r.ReadInt32(), Mover = r.ReadInt32(), From = r.ReadInt32(), To = r.ReadInt32(), Goal = ReadInt3(r), Landing = ReadInt3(r) };
            byte stage = r.ReadByte();
            t.Stage = (TripStage)stage;
            t.Waited = r.ReadInt32();
            t.Replans = r.ReadInt32();
            if (t.Agent < 0 || (trips.Count > 0 && t.Agent <= trips[^1].Agent) || stage > (byte)(version >= 5 ? TripStage.GoingOn : TripStage.Riding)) throw Damaged("trip");
            if (t.Waited < 0 || t.Waited > MaxTripWait + 1 || t.Replans < 0 || t.Replans > MaxReplans) throw Damaged("trip");
            if (version >= 4)
            {
                t.Again = r.ReadInt32();
                if (t.Again is < 0 or > AskAgain) throw Damaged("trip");
                t.ForWork = Flag(r);
            }
            if (version >= 5)
            {
                t.DoneRound = r.ReadInt32();
                t.Paid = Flag(r);
                t.Tries = r.ReadInt32();
                t.Idle = r.ReadInt32();
                if (t.DoneRound < 0 || t.Idle < 0 || t.Tries is < 0 or > MostTries) throw Damaged("trip");
            }
            if (version >= 6)
            {
                (t.Full, t.FullRound) = (r.ReadInt32(), r.ReadInt32());
                if (t.Full < 0 || t.FullRound < 0) throw Damaged("trip");
            }
            // A mover that has been taken out in the meantime is noticed on the next tick.
            if (t.Mover < 1 || t.Mover >= nextId || t.From < -1 || t.To < -1) throw Damaged("trip on no mover");
            if (movers.Find(m => m.Id == t.Mover) is { Alive: true } mover)
            {
                if (t.From >= mover.Points.Count || t.To >= mover.Points.Count) throw Damaged("trip to no stop");
                if ((t.From >= 0 && !mover.Points[t.From].IsStop) || (t.To >= 0 && !mover.Points[t.To].IsStop)) throw Damaged("trip to no stop");
            }
            if (t.Stage is not (TripStage.Riding or TripStage.GoingOn) && (t.From < 0 || t.To < 0)) throw Damaged("trip from nowhere");
            trips.Add(t);
        }

        if (version < 2) SkipOldNews(r);
        var events = new List<Told>();
        for (int n = ReadCount(r); n > 0; n--)
        {
            byte kind = r.ReadByte();
            bool general = Flag(r);
            int id = r.ReadInt32();
            if (movers.Find(m => m.Id == id) is not { } mover) throw Damaged("news of no mover");
            var e = new Told((MoverEventKind)kind, mover, null, -1, null, general);
            switch (e.Kind)
            {
                case MoverEventKind.Departed or MoverEventKind.Arrived:
                    e = e with { Stop = r.ReadString() };
                    if (mover.StopIndex(e.Stop) < 0) throw Damaged("news of no stop");
                    break;
                case MoverEventKind.RiderOn or MoverEventKind.RiderOff:
                    e = e with { AgentId = r.ReadInt32() };
                    if (e.AgentId < 0) throw Damaged("news of nobody");
                    break;
                case MoverEventKind.Blocked or MoverEventKind.Crushed:
                    e = e with { Block = ReadBlock(r) };
                    break;
                default: throw Damaged("news of an unknown kind");
            }
            events.Add(e);
        }
        var failed = new List<GivenUp>();
        for (int n = ReadCount(r); n > 0; n--)
        {
            int agent = r.ReadInt32();
            var goal = ReadInt3(r);
            string why = r.ReadString();
            if (agent < 0) throw Damaged("news of nobody");
            failed.Add(new GivenUp { Agent = agent, Goal = goal, Why = why.Length > 0 ? new Reason(why) : Reason.None, ForWork = version >= 4 && Flag(r) });
        }
        var sent = new List<(int Agent, Int3 To)>();
        for (int n = version >= 6 ? ReadCount(r) : 0; n > 0; n--)
        {
            int agent = r.ReadInt32();
            if (agent < 0 || (sent.Count > 0 && agent <= sent[^1].Agent)) throw Damaged("where somebody was sent");
            sent.Add((agent, ReadInt3(r)));
        }
        return new Saved(nextId, movers, looked, trips, events, failed, sent);
    }

    private static void Write(BinaryWriter w, MoverBlock b)
    {
        w.Write((byte)b.Kind);
        Write(w, b.Cell);
        w.Write(b.AgentId);
        w.Write(b.EntityId);
        w.Write(b.Rider);
    }

    private static MoverBlock ReadBlock(BinaryReader r)
    {
        byte kind = r.ReadByte();
        if (kind > (byte)MoverObstacle.Mover) throw Damaged("obstacle");
        return new MoverBlock((MoverObstacle)kind, ReadInt3(r), r.ReadInt32(), r.ReadInt32(), Flag(r));
    }

    private static Mover ReadMover(BinaryReader r, int version, int id, MaterialTable table, ushort[] materials, HashSet<int> agents, HashSet<int> attached, out bool looked)
    {
        ushort Material()
        {
            int i = r.ReadInt32();
            return i >= 0 && i < materials.Length ? materials[i] : throw Damaged("material");
        }

        bool alive = Flag(r);
        string name = r.ReadString();
        var cells = new MoverCell[ReadCount(r)];
        for (int i = 0; i < cells.Length; i++) cells[i] = new MoverCell(ReadInt3(r), Material(), (CellShape)r.ReadByte());
        var faces = new MoverFace[ReadCount(r)];
        for (int i = 0; i < faces.Length; i++)
        {
            var offset = ReadInt3(r);
            var axis = (Axis)r.ReadByte();
            faces[i] = new MoverFace(offset, axis, Material());
        }
        var points = new MoverPoint[ReadCount(r)];
        for (int i = 0; i < points.Length; i++)
        {
            var cell = ReadInt3(r);
            string? stop = Flag(r) ? r.ReadString() : null;
            points[i] = new MoverPoint(cell, stop, r.ReadInt32());
        }
        MoverSpec spec;
        try
        {
            spec = new MoverSpec(name, new MoverBody(cells, faces), Array.AsReadOnly(points))
            {
                Schedule = (MoverSchedule)r.ReadByte(),
                Speed = r.ReadInt32(), Acceleration = r.ReadInt32(), Start = r.ReadInt32(),
                Running = Flag(r), Carries = Flag(r), Rideable = Flag(r),
                OnAgent = (MoverRule)r.ReadByte(), OnEntity = (MoverRule)r.ReadByte(),
                FillLimit = r.ReadInt32(), ShoveReach = r.ReadInt32(), MaxHoldTicks = r.ReadInt32(),
            };
            spec.Validate(table);
        }
        catch (ArgumentException ex) { throw Damaged(ex.Message); }

        var m = new Mover(id, spec) { Alive = alive };
        for (int i = 0; i < m.CellState.Length; i++)
            if ((m.CellState[i] = r.ReadByte()) is not (Mover.Whole or Mover.Broken)) throw Damaged("state of a cell");
        for (int i = 0; i < m.FaceState.Length; i++)
            if ((m.FaceState[i] = r.ReadByte()) > Mover.Broken) throw Damaged("state of a face");
        m.RefreshShape();
        m.At = r.ReadInt32();
        m.Toward = r.ReadInt32();
        m.Heading = r.ReadSByte();
        m.Offset = r.ReadInt64();
        m.Velocity = r.ReadInt64();
        m.LastDirection = r.ReadByte();
        m.InGrid = Flag(r);
        m.Docking = Flag(r);
        m.Running = Flag(r);
        m.Speed = r.ReadInt32();
        if (m.At < 0 || m.At >= points.Length || m.Toward < 0 || m.Toward >= points.Length) throw Damaged("place on the path");
        if (m.Heading is not (1 or -1) || m.LastDirection >= Directions.Length) throw Damaged("direction");
        if (m.Speed is < 1 or > MoverSpec.MaxSpeed || m.Velocity < 0 || m.Velocity > m.Speed * 60L) throw Damaged("speed");
        if (m.Offset != 0 && (m.Next(m.At, m.Heading) != m.Toward || m.Offset < 0 || m.Offset >= m.SegmentLength)) throw Damaged("place on the path");
        if ((m.InGrid || m.Docking) && (m.Offset != 0 || !points[m.At].IsStop || m.Velocity != 0 || m.InGrid == m.Docking)) throw Damaged("at a stop that is none");
        if (!m.InGrid && Array.IndexOf(m.FaceState, Mover.Owned) >= 0) throw Damaged("state of a face");

        looked = Flag(r);
        if (looked && !m.BetweenCells) throw Damaged("what it has seen");
        for (int n = ReadCount(r); n > 0; n--)
        {
            var c = ReadInt3(r);
            if (!m.BetweenCells || m.BuiltInto.Contains(c)) throw Damaged("what was built into it");
            m.BuiltInto.Add(c);
        }
        m.Wait = r.ReadInt32();
        m.Hold = r.ReadInt32();
        m.Retry = r.ReadInt32();
        m.CrushWait = r.ReadInt32();
        if (m.Wait is < 0 or > MoverSpec.MaxWaitTicks || m.Hold < 0 || m.Hold > spec.MaxHoldTicks || m.Retry is < 0 or > RetryTicks || m.CrushWait is < 0 or > CrushTicks)
            throw Damaged("time");
        m.Insists = version >= 3 ? r.ReadByte() : 0;
        if (m.Insists > LeaveTicks + 1 || (m.Insists > 0 && m.BetweenCells)) throw Damaged("what it waits for");
        if (m.Insists > 0)
        {
            Int3? last = null;
            for (int n = ReadCount(r); n > 0; n--)
            {
                var c = ReadInt3(r);
                if (last is { } before && Compare(before, c) >= 0) throw Damaged("what it waits for");
                m.KeepClear.Add(c);
                last = c;
            }
            for (int n = ReadCount(r); n > 0; n--)
            {
                var c = ReadInt3(r);
                byte axis = r.ReadByte();
                if (axis > (byte)Axis.Z) throw Damaged("what it waits for");
                m.KeepClearFaces.Add(new FaceRef(c, (Axis)axis));
            }
        }
        if (Flag(r))
            m.BlockedBy = ReadBlock(r);
        for (int n = ReadCount(r); n > 0; n--)
        {
            int k = r.ReadInt32();
            if (k < 0 || k >= points.Length || !points[k].IsStop || m.Requests.Contains(k) || spec.Schedule != MoverSchedule.OnDemand) throw Damaged("call to no stop");
            m.Requests.Add(k);
        }
        if (alive && !m.InGrid && spec.Schedule == MoverSchedule.OnDemand && m.Requests.Count == 0) throw Damaged("under way to nowhere");
        Things(m.Agents, agents, 0);
        Things(m.Entities, null, 1);
        for (int n = ReadCount(r); n > 0; n--)
        {
            int e = r.ReadInt32();
            if (e < 1 || !attached.Add(e)) throw Damaged("what is fixed to it");
            m.Attached.Add(e);
        }
        for (int n = ReadCount(r); n > 0; n--)
        {
            var offset = ReadInt3(r);
            ushort mat = Material();
            byte amt = r.ReadByte();
            if (m.InGrid || amt == 0 || table[mat].Kind is not (MaterialKind.Granular or MaterialKind.Liquid)) throw Damaged("fill it carries");
            if (!Near(offset) || (m.Fill.Count > 0 && Compare(m.Fill[^1].Offset, offset) >= 0)) throw Damaged("fill it carries");
            m.Fill.Add((offset, mat, amt));
        }
        if (!alive && (m.InGrid || m.Running || m.Agents.Count + m.Entities.Count + m.Attached.Count + m.Fill.Count > 0)) throw Damaged("one that is gone is not");
        return m;

        void Things(List<Mover.Thing> into, HashSet<int>? seen, int least)
        {
            for (int n = ReadCount(r); n > 0; n--)
            {
                var t = new Mover.Thing { Id = r.ReadInt32(), Offset = ReadInt3(r), Pushed = Flag(r) };
                if (t.Id < least || seen?.Add(t.Id) == false || !Near(t.Offset)) throw Damaged("what is on it");
                if (into.Count > 0 && t.Id <= into[^1].Id) throw Damaged("what is on it");
                if (t.Pushed && !m.BetweenCells) throw Damaged("what it pushes");
                if (m.InGrid && least == 1) throw Damaged("what is on it");
                into.Add(t);
            }
        }
    }

    /// <summary>
    /// A thing is on one mover at a time. There are files from before that was so: a thin floor that slid over a lift with something on it, and the
    /// lift set out, and both had it. The one it is fixed to keeps it, or else the first; the other goes on without it.
    /// </summary>
    private static void KeepOnOne(List<Mover> movers)
    {
        var on = new Dictionary<int, Mover>();
        foreach (var m in movers)
            for (int i = m.Entities.Count - 1; i >= 0; i--)
            {
                int id = m.Entities[i].Id;
                if (on.TryAdd(id, m)) continue;
                if (!m.Attached.Contains(id)) m.Entities.RemoveAt(i);
                else
                {
                    on[id].Entities.RemoveAll(t => t.Id == id);
                    on[id] = m;
                }
            }
    }

    /// <summary>How far from its origin a mover may take things along: far more than what lies on it or is pushed by it can be.</summary>
    private const int MaxReach = 100_000_000;
    private static bool Near(Int3 o) => Math.Abs((long)o.X) <= MaxReach && Math.Abs((long)o.Y) <= MaxReach && Math.Abs((long)o.Z) <= MaxReach;

    /// <summary>Second phase of loading. Raises nothing: whoever listens hears of a load from the world.</summary>
    private void Restore(Saved state)
    {
        Reset();
        _nextId = state.NextId;
        foreach (var m in state.Movers)
        {
            if (!m.Alive) continue;
            _movers.Add(m.Id, m);
            _ids.Add(m.Id);
            _byName.Add(m.Name, m);
            foreach (var t in m.Agents) _agentOn[t.Id] = m.Id;
            if (m.InGrid) SetDeck(m, true);
            else
            {
                CollectClaims(m, m.BaseCell, step: m.BetweenCells);
                ClaimCells(m, quiet: true);
                if (state.Looked.Contains(m.Id)) m.Looked = Versions;
            }
        }
        _anyInsists = state.Movers.Exists(m => m.Alive && m.Insists > 0);
        foreach (var t in state.Trips) _trips.Add(t.Agent, t);
        foreach (var e in state.Events) _events.Enqueue(e);
        foreach (var f in state.Failed) _failed.Enqueue(f);
        _sent.AddRange(state.Sent);
        Link();
        _sim.HoistsIfAny?.Link();
        // The lamps were put up before the bodies were there.
        if (World.Claims != null) _sim.LightsIfAny?.InvalidateAll();
    }

    /// <summary>Version 1 kept what was to be told about entities here; now the world does that, and it is over before anybody can save.</summary>
    internal static void SkipOldNews(BinaryReader r)
    {
        for (int n = ReadCount(r); n > 0; n--) ReadInt3(r);
        for (int n = ReadCount(r); n > 0; n--) r.ReadInt32();
    }

    /// <summary>No list in the block has an element of less than a byte: more than is left is nonsense.</summary>
    internal static int ReadCount(BinaryReader r)
    {
        int n = r.ReadInt32();
        return n >= 0 && n <= r.BaseStream.Length - r.BaseStream.Position ? n : throw Damaged("a count");
    }

    private static bool Flag(BinaryReader r) => r.ReadByte() switch { 0 => false, 1 => true, _ => throw Damaged("a flag") };

    internal static void Write(BinaryWriter w, Int3 c) { w.Write(c.X); w.Write(c.Y); w.Write(c.Z); }
    internal static Int3 ReadInt3(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
}
