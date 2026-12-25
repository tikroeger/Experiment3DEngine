using Sim.Ai;

namespace Sim;

/// <summary>
/// Agents that are not as solid as others, reached as <see cref="Simulation.Spirits"/>: gives
/// them their body (<see cref="AgentBody"/>), knows what bars their way, lets them vanish and
/// appear, keeps them to what they are bound to and lays them to rest.
///
/// They stay agents in everything else: with orders, turns, a team, a brain, things in their hands. What is
/// different goes through the same functions as for everybody: <see cref="Nav"/> for ways and
/// <see cref="Simulation.NoticeabilityOf(Agent, Agent)"/> for who sees them.
/// </summary>
public sealed class SpiritSim
{
    public const string SystemName = "spirits";
    /// <summary>In <see cref="StepPhase.AfterAgents"/>, before what is seen is looked at (<see cref="SightSim.SystemOrder"/>).</summary>
    public const int SystemOrder = 35;
    /// <summary>How many cells above and below itself a ward bars: a storey, and not the next one.</summary>
    public const int WardReach = 3;

    internal const string StateKey = "spirits";
    internal const int StateVersion = 1;

    private readonly Simulation _sim;

    internal SpiritSim(Simulation sim)
    {
        _sim = sim;
        var store = sim.World.Entities;
        store.Now += (what, e, key) =>
        {
            if (what == World.Event.State)
            {
                if (key is StateKeys.Ward or StateKeys.Mirror) _known = false;
            }
            else if (e.Get(StateKeys.Ward).AsText.Length > 0 || e.Get(StateKeys.Mirror).AsBool) _known = false;
        };
        store.ResetNow += () => _known = false;
        sim.World.Reloaded += () =>
        {
            foreach (var a in sim.AgentList) a.Spirit = null;
            _saved = null;
        };
        sim.World.AttachOptionalState(StateKey, StateVersion, Save, (r, _) =>
        {
            var saved = Read(r);
            sim.NoteSpiritsInFile(saved.Count > 0 ? saved[^1].Id : -1);
            return () =>
            {
                _saved = saved;
                Settle();
            };
        });
        sim.AddSpiritSystem(Step);
    }

    // ---- giving and taking ----

    /// <summary>
    /// Gives an agent a body of its own, or with null makes it as solid as anybody. Its way is looked at anew from its next step on:
    /// one that is no longer possible is given up. Somebody made solid in the middle of a wall stays there until the game puts it somewhere else.
    /// </summary>
    public void SetBody(Agent agent, AgentBody? body)
    {
        ArgumentNullException.ThrowIfNull(agent);
        if (body?.Problem() is { } problem) throw new ArgumentException(problem, nameof(body));
        if (_sim.AgentById(agent.Id) != agent) throw new ArgumentException("The agent is not in this simulation", nameof(agent));
        bool hidden = agent.Spirit?.Hidden ?? false;
        agent.Spirit = body == null ? null : new Spirit(this, agent, Copy(body)) { Hidden = hidden };
        if (!agent.OffTheGround) return;
        _sim.MoversIfAny?.Leave(agent);
        _sim.FallingIfAny?.Forget(agent);
    }

    /// <summary>With lists of its own: what was checked is what stays.</summary>
    private static AgentBody Copy(AgentBody body) => body with { StoppedBy = body.StoppedBy.ToArray(), Seen = body.Seen?.ToArray() };

    /// <summary>
    /// Lets it vanish where it is, for everybody and whatever its body says, or be seen again. It goes on doing what it does, which
    /// <see cref="Simulation.TakeOut"/> would end. False if the agent has no body of its own.
    /// </summary>
    public bool Hide(Agent agent, bool hidden = true)
    {
        if (agent.Spirit is not { } spirit) return false;
        if (spirit.Hidden == hidden) return true;
        spirit.Hidden = hidden;
        using (_sim.World.Telling()) HiddenChanged?.Invoke(agent, hidden);
        return true;
    }

    /// <summary>Has it vanished (<see cref="Hide"/>)? Seen by a certain viewer or not is <see cref="Simulation.NoticeabilityOf(Agent, Agent)"/>.</summary>
    public bool IsHidden(Agent agent) => agent.Spirit is { Hidden: true };

    /// <summary>Somebody has vanished (true) or shows itself (false).</summary>
    public event Action<Agent, bool>? HiddenChanged;

    /// <summary>
    /// Ends its haunting for good: it leaves the simulation, putting down what it carries, <see cref="Rested"/> is raised, and the scenario
    /// event its tie names. The engine does it when the tie says so; a game may for reasons of its own.
    /// </summary>
    public bool LayToRest(Agent agent)
    {
        var tie = agent.Spirit?.Body.Tie;
        int loads = _sim.World.LoadCount;
        if (!_sim.Despawn(agent)) return false;
        if (_sim.World.LoadCount != loads) return true;
        if (tie?.Raises is { } name) _sim.RaiseForSpirit(name);
        if (_sim.World.LoadCount != loads) return true;
        using (_sim.World.Telling()) Rested?.Invoke(agent);
        return true;
    }

    /// <summary>Somebody was laid to rest. It is not in the simulation any more.</summary>
    public event Action<Agent>? Rested;

    // ---- what stops them ----

    private bool _known;
    private readonly Dictionary<(int X, int Z), List<(int Y, string Ward)>> _wardCells = new();
    private readonly Dictionary<FaceRef, string> _wardFaces = new();
    private readonly List<Entity> _mirrors = new();
    private readonly List<Int3> _cells = new();
    private readonly List<FaceRef> _faces = new();

    /// <summary>Where wards and mirrors are, looked up again after one was put, moved, taken or changed.</summary>
    private void Know()
    {
        if (_known) return;
        _known = true;
        _wardCells.Clear();
        _wardFaces.Clear();
        _mirrors.Clear();
        foreach (var e in _sim.World.Entities.All)
        {
            if (e.Placement == EntityPlacement.Face && e.Axis != Axis.Y && e.Get(StateKeys.Mirror).AsBool) _mirrors.Add(e);
            if (e.Get(StateKeys.Ward).AsText is not { Length: > 0 } ward) continue;
            if (e.Placement == EntityPlacement.Cells)
            {
                _cells.Clear();
                EntityStore.Footprint(e.Def, e.Cell, e.Rotation, _cells);
                foreach (var c in _cells)
                {
                    if (!_wardCells.TryGetValue((c.X, c.Z), out var column)) _wardCells[(c.X, c.Z)] = column = new();
                    column.Add((c.Y, ward));
                }
            }
            else if (e.Placement == EntityPlacement.Face)
            {
                _faces.Clear();
                EntityStore.Faces(e.Def, e.Cell, e.Axis, _faces);
                foreach (var f in _faces) _wardFaces[f] = ward;
            }
        }
    }

    internal bool WardIn(Int3 cell, IReadOnlyList<string> names)
    {
        Know();
        if (_wardCells.Count == 0 || !_wardCells.TryGetValue((cell.X, cell.Z), out var column)) return false;
        for (int i = 0; i < column.Count; i++)
            if (Math.Abs((long)column[i].Y - cell.Y) <= WardReach && Among(names, column[i].Ward)) return true;
        return false;
    }

    internal bool WardOn(FaceRef face, IReadOnlyList<string> names)
    {
        Know();
        if (_wardFaces.Count == 0) return false;
        if (face.Axis == Axis.Y) return _wardFaces.TryGetValue(face, out var flat) && Among(names, flat);
        for (int y = -WardReach; y <= WardReach; y++)
            if (_wardFaces.TryGetValue(face with { Cell = new Int3(face.Cell.X, face.Cell.Y + y, face.Cell.Z) }, out var ward) && Among(names, ward)) return true;
        return false;
    }

    private static bool Among(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++)
            if (names[i] == name) return true;
        return false;
    }

    internal ushort[] MaterialsNamed(IReadOnlyList<string> names) =>
        names.Select(n => _sim.World.Materials.TryId(n, out ushort id) ? id : MaterialTable.Air).Where(id => id != MaterialTable.Air).ToArray();

    internal int LightAt(Int3 cell) => _sim.LightToSeeBy?.LightAt(cell) ?? 255;

    /// <summary>How far a cell is beyond what a tie allows: 0 within it, more the farther out.</summary>
    internal long Beyond(Tie tie, Int3 cell)
    {
        long beyond = 0;
        if (tie.Zone != null && _sim.World.Zones.TryGet(tie.Zone, out var zone) && !zone.Contains(cell))
        {
            long nearest = long.MaxValue;
            for (int i = 0; i < zone.Boxes.Count; i++)
            {
                var b = zone.Boxes[i];
                nearest = Math.Min(nearest, Squared(cell, new Int3(Math.Clamp(cell.X, b.Min.X, b.Max.X), Math.Clamp(cell.Y, b.Min.Y, b.Max.Y), Math.Clamp(cell.Z, b.Min.Z, b.Max.Z))));
            }
            beyond = nearest;
        }
        if (PlaceOf(tie) is { } place && Squared(cell, place) is var d && d > (long)tie.Reach * tie.Reach) beyond += d - (long)tie.Reach * tie.Reach;
        return beyond;
    }

    private static long Squared(Int3 a, Int3 b)
    {
        long dx = (long)a.X - b.X, dy = (long)a.Y - b.Y, dz = (long)a.Z - b.Z;
        return dx * dx + dy * dy + dz * dz;
    }

    /// <summary>Where the thing is that a tie is to, or null if there is none (any more).</summary>
    private Int3? PlaceOf(Tie tie) => tie.Thing is { } id && _sim.World.Entities.Get(id) is { Placement: not EntityPlacement.None } thing ? _sim.PlaceOf(thing) : null;

    /// <summary>The middle of what an agent is bound to: where its thing is, or the middle of its zone. Null if it is bound to nothing.</summary>
    public Int3? HomeOf(Agent agent)
    {
        if (agent.Spirit?.Body.Tie is not { } tie) return null;
        if (PlaceOf(tie) is { } place) return place;
        if (tie.Zone == null || !_sim.World.Zones.TryGet(tie.Zone, out var zone)) return null;
        var (min, max) = (zone.Bounds.Min, zone.Bounds.Max);
        return new Int3((int)(((long)min.X + max.X) >> 1), min.Y, (int)(((long)min.Z + max.Z) >> 1));
    }

    private readonly List<int> _restless = new();

    private void Step(StepInfo info)
    {
        if (info.Elapsed <= 0 || _sim.Time / Simulation.MaterialInterval == (_sim.Time - info.Elapsed) / Simulation.MaterialInterval) return;
        _restless.Clear();
        foreach (var a in _sim.AgentList)
            if (a.Spirit?.Body.Tie is { } tie && Rests(tie)) _restless.Add(a.Id);
        if (_restless.Count == 0) return;
        int loads = _sim.World.LoadCount;
        // Asked again for each: a handler of the one before may have changed everything.
        for (int i = 0; i < _restless.Count && _sim.World.LoadCount == loads; i++)
            if (_sim.AgentById(_restless[i]) is { Spirit.Body.Tie: { } tie } agent && Rests(tie)) LayToRest(agent);
    }

    private bool Rests(Tie tie)
    {
        if (tie.Thing is not { } id) return false;
        if (_sim.World.Entities.Get(id) is not { } thing) return tie.RestsWithoutIt;
        return tie.RestsIn != null && thing.Placement != EntityPlacement.None && _sim.World.Zones.Contains(tie.RestsIn, _sim.PlaceOf(thing));
    }

    // ---- who sees them ----

    /// <summary>How well a viewer sees somebody in a place directly, as a factor: the best of the circumstances that hold.</summary>
    internal double ShareSeen(Agent viewer, AgentBody body, Int3 at)
    {
        if (body.Seen is not { } when) return 1;
        double best = 0;
        for (int i = 0; i < when.Count; i++)
        {
            var c = when[i];
            if (c.InMirror || c.Strength <= best || !Holds(viewer, c, at)) continue;
            double dx = at.X + 0.5 - viewer.X, dy = at.Y - viewer.Y, dz = at.Z + 0.5 - viewer.Z;
            if (dx * dx + dy * dy + dz * dz <= c.Within * c.Within) best = c.Strength;
        }
        return best;
    }

    private bool Holds(Agent viewer, SeenIf c, Int3 at)
    {
        if (c.MinLight > 0 || c.MaxLight < 255)
        {
            int light = LightAt(at);
            if (light < c.MinLight || light > c.MaxLight) return false;
        }
        if (c.By != null && !_sim.HasTag(viewer, c.By)) return false;
        return c.Through == null || Looks(viewer, c.Through);
    }

    private bool Looks(Agent viewer, string through)
    {
        var held = _sim.World.Entities.HeldBy(viewer);
        for (int i = 0; i < held.Count; i++)
            if (held[i].Get(StateKeys.Reveals).AsText == through && (held[i].Get(StateKeys.On).Kind == EntityValueKind.None || held[i].IsOn)) return true;
        return false;
    }

    internal double Noticeability(Agent viewer, SenseConfig cfg, Agent other, Spirit spirit)
    {
        if (spirit.Hidden || !viewer.Present) return 0;
        double visibility = _sim.VisibilityOf(other);
        double share = ShareSeen(viewer, spirit.Body, other.Cell);
        double n = share > 0 ? _sim.NoticeabilityAt(viewer, cfg, _sim.FeetOf(other)) * share : 0;
        if (spirit.Body.Seen is { } when)
            for (int i = 0; i < when.Count; i++)
                if (when[i].InMirror && Holds(viewer, when[i], other.Cell))
                    n = Math.Max(n, InMirrors(viewer, cfg, other, when[i].Within) * when[i].Strength);
        return n > 0 ? Simulation.Seen(n, visibility) : 0;
    }

    /// <summary>How noticeable somebody's reflection is, in the mirror that shows it best.</summary>
    private double InMirrors(Agent viewer, SenseConfig cfg, Agent other, double within)
    {
        Know();
        double best = 0;
        for (int i = 0; i < _mirrors.Count; i++) best = Math.Max(best, InMirror(_mirrors[i], viewer, cfg, other, within));
        return best;
    }

    /// <summary>
    /// The viewer sees it in the mirror if it would see it, through the mirror as if that were a window, in the
    /// room behind the glass where the reflection seems to stand.
    /// </summary>
    private double InMirror(Entity mirror, Agent viewer, SenseConfig cfg, Agent other, double within)
    {
        bool alongX = mirror.Axis == Axis.X;
        double plane = alongX ? mirror.Cell.X : mirror.Cell.Z;
        var (eye, feet) = (_sim.EyesOf(viewer), _sim.FeetOf(other));
        double mine = (alongX ? eye.X : eye.Z) - plane, its = (alongX ? feet.X : feet.Z) - plane;
        if (mine * its <= 0 || mirror.Side == FaceSide.Positive && mine < 0 || mirror.Side == FaceSide.Negative && mine > 0) return 0;
        _faces.Clear();
        EntityStore.Faces(mirror.Def, mirror.Cell, mirror.Axis, _faces);
        foreach (double height in (ReadOnlySpan<double>)[Perception.EyeHeight, 0.8])
        {
            var point = feet with { Y = feet.Y + height };
            var image = alongX ? point with { X = plane - its } : point with { Z = plane - its };
            double far = eye.DistanceTo(image);
            if (far >= cfg.ViewRange || far > within) continue;
            double t = mine / (mine + its);
            // Where the look meets the glass, a hair before it.
            double hair = mine > 0 ? 0.01 : -0.01;
            double x = eye.X + (image.X - eye.X) * t, y = eye.Y + (image.Y - eye.Y) * t, z = eye.Z + (image.Z - eye.Z) * t;
            var glass = alongX ? new Vec3d(plane + hair, y, z) : new Vec3d(x, y, plane + hair);
            bool within1 = false;
            foreach (var f in _faces)
                within1 |= f.Cell.Y == (int)Math.Floor(y) && (alongX ? f.Cell.Z == (int)Math.Floor(z) : f.Cell.X == (int)Math.Floor(x));
            if (!within1 || !Perception.InViewCone(eye, viewer.Facing, cfg.FovRadians, cfg.ViewRange, glass)) continue;
            if (!Perception.HasLineOfSight(_sim.World, eye, glass) || !Perception.HasLineOfSight(_sim.World, glass, point)) continue;
            byte light = _sim.LightToSeeBy?.LightAt(point.Cell) ?? 255;
            if (light < cfg.MinLight) continue;
            return Perception.Noticeability(far, cfg.ViewRange, light, cfg.DarkNoticeability);
        }
        return 0;
    }

    // ---- saving ----

    internal readonly record struct SavedBody(int Id, bool Hidden, AgentBody Body);

    /// <summary>From the file loaded last, until everything of it is in place: its agents may come after its bodies.</summary>
    private List<SavedBody>? _saved;

    internal void Settle(bool last = false)
    {
        if (_saved == null) return;
        foreach (var s in _saved)
            if (_sim.AgentById(s.Id) is { } agent) agent.Spirit = new Spirit(this, agent, s.Body) { Hidden = s.Hidden };
        if (last) _saved = null;
    }

    private void Save(BinaryWriter w)
    {
        int count = 0;
        foreach (var a in _sim.AgentList)
            if (a.Spirit != null) count++;
        if (count == 0) return;
        w.Write(count);
        foreach (var a in _sim.AgentList)
        {
            if (a.Spirit is not { } spirit) continue;
            var b = spirit.Body;
            w.Write(a.Id);
            w.Write((byte)((spirit.Hidden ? 1 : 0) | (b.Walls ? 2 : 0) | (b.Floors ? 4 : 0) | (b.Things ? 8 : 0) | (b.Floats ? 16 : 0) | (b.Traceless ? 32 : 0)));
            w.Write(b.StoppedBy.Count);
            foreach (string name in b.StoppedBy) w.Write(name);
            w.Write(b.MaxLight ?? -1);
            w.Write(b.Seen?.Count ?? -1);
            foreach (var s in b.Seen ?? [])
            {
                w.Write(s.By ?? ""); w.Write(s.Through ?? ""); w.Write(s.InMirror);
                w.Write((byte)s.MinLight); w.Write((byte)s.MaxLight); w.Write(s.Within); w.Write(s.Strength);
            }
            w.Write(b.Tie != null);
            if (b.Tie is not { } tie) continue;
            w.Write(tie.Thing ?? -1); w.Write(tie.Zone ?? ""); w.Write(tie.Reach);
            w.Write(tie.RestsWithoutIt); w.Write(tie.RestsIn ?? ""); w.Write(tie.Raises ?? "");
        }
    }

    internal static List<SavedBody> Read(BinaryReader r)
    {
        var saved = new List<SavedBody>();
        for (int n = Count(r), last = -1; n > 0; n--)
        {
            int id = r.ReadInt32();
            byte flags = r.ReadByte();
            if (id <= last || flags > 63) throw Damaged();
            last = id;
            var stopped = new List<string>();
            for (int k = Count(r); k > 0; k--) stopped.Add(r.ReadString());
            int light = r.ReadInt32();
            if (light is < -1 or > 255) throw Damaged();
            int clauses = r.ReadInt32();
            if (clauses < -1 || clauses > r.BaseStream.Length) throw Damaged();
            var seen = clauses < 0 ? null : new List<SeenIf>();
            for (int k = clauses; k > 0; k--)
                seen!.Add(new SeenIf
                {
                    By = Text(r), Through = Text(r), InMirror = Flag(r), MinLight = r.ReadByte(), MaxLight = r.ReadByte(), Within = r.ReadDouble(), Strength = r.ReadDouble(),
                });
            Tie? tie = null;
            if (Flag(r))
            {
                int thing = r.ReadInt32();
                if (thing < -1) throw Damaged();
                tie = new Tie { Thing = thing < 0 ? null : thing, Zone = Text(r), Reach = r.ReadInt32(), RestsWithoutIt = Flag(r), RestsIn = Text(r), Raises = Text(r) };
            }
            var body = new AgentBody
            {
                Walls = (flags & 2) != 0, Floors = (flags & 4) != 0, Things = (flags & 8) != 0, Floats = (flags & 16) != 0, Traceless = (flags & 32) != 0,
                StoppedBy = stopped, MaxLight = light < 0 ? null : light, Seen = seen, Tie = tie,
            };
            if (body.Problem() != null) throw Damaged();
            saved.Add(new SavedBody(id, (flags & 1) != 0, body));
        }
        return saved;

        static string? Text(BinaryReader r) => r.ReadString() is { Length: > 0 } text ? text : null;
        static bool Flag(BinaryReader r) => r.ReadByte() is var b && b <= 1 ? b == 1 : throw Damaged();
        static int Count(BinaryReader r) => r.ReadInt32() is var n && n >= 0 && n <= r.BaseStream.Length ? n : throw Damaged();
        static InvalidDataException Damaged() => new("The bodies of agents are damaged");
    }
}

public sealed partial class Simulation
{
    private SpiritSim? _spirits;

    /// <summary>Agents that pass through walls, are seen only by some, are bound to a thing: ghosts and their like. Made at first use.</summary>
    public SpiritSim Spirits => _spirits ??= new SpiritSim(this);

    private void WatchSpirits()
    {
        OnDemand(SpiritSim.StateKey, SpiritSim.StateVersion, () => _spirits != null, () => _ = Spirits,
            (reader, _) => { if (SpiritSim.Read(reader) is { Count: > 0 } saved) NoteSpiritsInFile(saved[^1].Id); });
        // Before any handler of the game's: it is to find the agents as they were saved.
        World.Loaded += () => _spirits?.Settle(last: true);
    }

    internal void NoteSpiritsInFile(int highestId) => _fileSpirits = highestId;
    internal void AddSpiritSystem(Action<StepInfo> run) => AddEngineSystem(SpiritSim.SystemName, StepPhase.AfterAgents, SpiritSim.SystemOrder, rank: 0, run);
    internal Int3? SpiritHome(Agent agent) => agent.Spirit == null ? null : Spirits.HomeOf(agent);
    internal bool TieKeepsFrom(Agent agent, Int3 cell) => agent.Spirit?.Body.Tie is { } tie && Spirits.Beyond(tie, cell) > 0;
    internal int LightSeenAt(Int3 cell) => LightToSeeBy?.LightAt(cell) ?? 255;

    /// <summary>It is there all of a sudden, and seen.</summary>
    internal void Appear(Agent agent, Int3 cell)
    {
        Teleport(agent, cell);
        if (agent.Present) Spirits.Hide(agent, false);
    }

    internal void RaiseForSpirit(string name) => _scenario?.Raise(name);

    private double SpiritNoticeability(Agent viewer, SenseConfig cfg, Agent other, Spirit spirit) => Spirits.Noticeability(viewer, cfg, other, spirit);

    /// <summary>How well a viewer would see somebody in a cell by the circumstances of its body, as a factor; 1 for ordinary people. Without reflections.</summary>
    internal double SeenShare(Agent viewer, Agent who, Int3 at) => who.Spirit is not { } s ? 1 : s.Hidden ? 0 : Spirits.ShareSeen(viewer, s.Body, at);
}
