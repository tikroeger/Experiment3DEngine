namespace Sim;

// How a mover moves: speed, the cell step with its examination of what is in the way, what
// it takes along, and going into and out of the grid at stops.
public sealed partial class MoverSim
{
    private const long Unit = Mover.UnitsPerCell;
    /// <summary>A mover that is held up looks again this often, in ticks.</summary>
    private const int RetryTicks = 6;
    /// <summary>How often <see cref="Crushed"/> is raised while a mover presses on something.</summary>
    private const int CrushTicks = 60;
    /// <summary>Fill is shoved aside in portions of this much, so that it piles up evenly.</summary>
    private const int ShovePortion = 64;

    // Scratch, only used within one cell step.
    private readonly HashSet<Int3> _front = new();
    private readonly List<Int3> _frontList = new();
    private readonly List<FaceRef> _sliding = new();
    private readonly List<Entity> _hopping = new();
    private readonly HashSet<int> _with = new();

    private enum StepResult { Done, Wait, Blocked }

    private void StepMover(Mover m)
    {
        if (m.CrushWait > 0) m.CrushWait--;
        if (m.InGrid)
        {
            if (m.Wait > 0) { m.Wait--; return; }
            if (!m.Running || !ChooseNext(m)) return;
            if (m.Retry > 0) { m.Retry--; return; }
            if (WaitsForSteps(m)) return;
            m.Velocity = 0;
        }
        else
        {
            CheckCargo(m);
            if (!m.Running) { Carry(m); return; }
            if (m.Retry > 0) { m.Retry--; Carry(m); return; }
            if (m.BetweenCells && !StillClear(m)) { Carry(m); return; }
            if (m.Docking || (m.Offset == 0 && !ChooseNext(m)))
            {
                m.Docking = true;
                TryDock(m);
                Carry(m);
                return;
            }
        }

        long left = NextVelocity(m);
        while (left > 0)
        {
            if (!m.BetweenCells)
            {
                var result = BeginStep(m);
                if (result != StepResult.Done)
                {
                    m.Velocity = 0;
                    if (result == StepResult.Blocked) m.Retry = RetryTicks;
                    break;
                }
                m.BlockedBy = null;
                m.CrushWait = 0;
                _insisted = 0;
            }
            long take = Math.Min(left, Unit - m.Offset % Unit);
            Advance(m, take);
            left -= take;
            if (m.BetweenCells) continue;

            EndCell(m);
            if (m.Offset > 0) continue;
            if (m.StopsAt(m.At) || !ChooseNext(m))
            {
                m.Velocity = 0;
                m.Docking = true;
                TryDock(m);
                break;
            }
        }
        if (!m.InGrid) Carry(m);
    }

    /// <summary>At a stop and about to leave: does it wait in this tick, because somebody is in the middle of a step onto it or off it?</summary>
    private bool WaitsForSteps(Mover m)
    {
        if (!AnyoneStepping(m)) return false;
        if (m.Hold < m.Spec.MaxHoldTicks) { m.Hold++; return true; }
        CutShort(m);
        if (!StillStepping(m)) return false;
        // The way ahead is kept clear as well, or it would have to wait there next.
        _front.Clear();
        _frontList.Clear();
        _sliding.Clear();
        if (Pushes(m.Spec.OnAgent)) Structure(m, m.BaseCell, m.Direction);
        Insist(m);
        return true;
    }

    /// <summary>It is exactly on cells again, after a step from one to the next.</summary>
    private void EndCell(Mover m)
    {
        m.LastDirection = Array.IndexOf(Directions, m.Direction);
        m.BuiltInto.Clear();
        LetGoOfPushed(m);
        if (m.Offset == m.SegmentLength)
        {
            m.At = m.Toward;
            m.Offset = 0;
        }
        Reclaim(m);
    }

    /// <summary>Settles which point comes next after <see cref="Mover.At"/>. False if there is nowhere to go.</summary>
    private static bool ChooseNext(Mover m)
    {
        if (m.Spec.Schedule == MoverSchedule.OnDemand)
        {
            m.Requests.Remove(m.InGrid ? m.At : -1);
            if (m.Requests.Count == 0 || m.Requests[0] == m.At) return false;
            m.Heading = Math.Sign(m.Requests[0] - m.At);
        }
        int next = m.Next(m.At, m.Heading);
        if (next < 0)
        {
            m.Heading = -m.Heading;
            next = m.Next(m.At, m.Heading);
        }
        m.Toward = next;
        return true;
    }

    /// <summary>Speeds up, keeps going or brakes for the next stop. Whole numbers throughout.</summary>
    /// <param name="most">The top speed in this tick, for one that does not go by <see cref="Mover.Speed"/> alone: a hoist.</param>
    private static long NextVelocity(Mover m, long? most = null)
    {
        long top = most ?? m.Speed * 60L, a = m.Spec.Acceleration;
        if (a == 0) return m.Velocity = top;
        long rest = m.SegmentLength - m.Offset;
        long enough = top * (top + a) / (2 * a) + top;
        int k = m.Toward;
        for (int i = 0; i < m.Points.Count && rest < enough && !m.StopsAt(k); i++)
        {
            int n = m.Next(k, m.Heading);
            if (n < 0) break;
            rest += Mover.Distance(m.Points[k].Cell, m.Points[n].Cell);
            k = n;
        }
        long v = Math.Min(m.Velocity + a, top);
        // The most from which it can still stop in time, losing a each tick: v (v + a) / 2a.
        if (v * (v + a) / (2 * a) > rest)
        {
            long still = (long)((Math.Sqrt((double)a * a + 8.0 * a * rest) - a) / 2);
            while (still > 0 && still * (still + a) / (2 * a) > rest) still--;
            while ((still + 1) * (still + 1 + a) / (2 * a) <= rest) still++;
            v = Math.Max(Math.Min(v, still), Math.Min(a, Math.Max(rest, 1)));
            if (most != null) v = Math.Min(v, top);
        }
        return m.Velocity = v;
    }

    private (int, int) Versions => (World.BuiltVersion, World.Entities.BlockingVersion);

    /// <summary>
    /// Between two cells nothing can get into the way of itself; but a game may put a block, a wall
    /// or a chest there with its own hands, or shut a door. Then the mover stops where it is
    /// until that is gone again. (Building through <see cref="StructureSim"/> is refused there.)
    /// </summary>
    private bool StillClear(Mover m)
    {
        if (m.Looked == Versions) return true;
        _front.Clear();
        _frontList.Clear();
        _sliding.Clear();
        var o = m.BaseCell;
        // A platform slides into a slot in a wall, and so past a solid beside it (see Structure): but not into this one.
        Int3? built = null;
        foreach (var c in m.BuiltInto)
            if (World.GetSolid(c) != MaterialTable.Air && !m.DeckSet.Contains(c - o) && !m.SolidAt.ContainsKey(c - o)) built ??= c;
        if (built is { } block) Hold(m, new MoverBlock(MoverObstacle.Solid, block), crush: false);
        else if (Structure(m, o, m.Direction) is { } wall) Hold(m, wall, crush: false);
        else if (Riders(m, o, m.Direction) is { } hit) Hold(m, hit, CrushesRider(m, hit));
        else
        {
            m.Looked = Versions;
            m.BlockedBy = null;
            m.CrushWait = 0;
            return true;
        }
        m.Velocity = 0;
        m.Retry = RetryTicks;
        return false;
    }

    private void NoteBuilt(Int3 c)
    {
        if (World.Claims is not { } claims || World.PuttingStateInPlace || claims.OwnerOf(c) is not (int id and > 0)) return;
        if (World.GetSolid(c) != MaterialTable.Air && Get(id) is { BetweenCells: true } m && !m.BuiltInto.Contains(c)) m.BuiltInto.Add(c);
    }

    private static bool CrushesRider(Mover m, MoverBlock hit) =>
        hit.Kind is MoverObstacle.Solid or MoverObstacle.Entity && hit.AgentId >= 0 && Crushes(m.Spec.OnAgent);

    // ---- people stepping on and off ----

    /// <summary>Is an agent in the middle of a step onto, off or on the deck?</summary>
    private bool AnyoneStepping(Mover m)
    {
        var o = m.Origin;
        var onto = Awaited(m);
        if (onto.Count == 0) return false;
        var agents = _sim.Agents;
        for (int i = 0; i < agents.Count; i++)
            if (agents[i].Path != null && Sweep.Of(World, agents[i]).Meets(onto, o, up: 1)) return true;
        return false;
    }

    /// <summary>
    /// The deck cells it waits at for whoever is walking there. One that carries nobody goes from under
    /// people, so it need not wait, except for those whose feet are in its half blocks.
    /// </summary>
    private static HashSet<Int3> Awaited(Mover m) => m.Spec.Carries ? m.DeckSet : m.SlabDeck;

    // From the moment a mover insists it waits for nothing but steps that have begun, and no step may begin that it
    // would have to wait for, whoever gave the order and however often. So the wait is over when the longest of those
    // steps is. The one thing let through is a step off the deck or out of its way, for half a second.

    /// <summary>For how many ticks an agent is kept from beginning a step by <see cref="KeepsOut"/> at most: whoever it waits for may have stopped for good in the middle of theirs.</summary>
    private const int MostKeptOut = 300;

    /// <summary>For how many ticks people may still set out off the deck, or out of the way, of a mover that insists.</summary>
    internal const int LeaveTicks = 30;

    /// <summary>Does any mover insist? Nearly always none does, and then a walk costs nothing more.</summary>
    private bool _anyInsists;

    /// <summary>For how long the mover whose turn it is has been insisting so far.</summary>
    private int _insisted;

    /// <summary>It waits for one more tick, and what it has found to be ahead of it is kept clear.</summary>
    private void Insist(Mover m)
    {
        m.Insists = Math.Min(_insisted, LeaveTicks) + 1;
        KeepNothingClear(m);
        m.KeepClear.UnionWith(_front);
        m.KeepClearFaces.AddRange(_sliding);
    }

    private static void KeepNothingClear(Mover m)
    {
        m.KeepClear.Clear();
        m.KeepClearFaces.Clear();
    }

    /// <summary>
    /// Is the agent in the middle of a step? One in the middle of its cell stands there, whatever it has been told to do
    /// next. (Not one that takes turns: nothing holds it back, and its step is paid for.)
    /// </summary>
    private bool Stepping(Agent a) => a.Path != null && a.Held == 0 && (!Simulation.InMiddleOfCell(a) || _sim.TakesTurnsNow(a));

    /// <summary>After it has held the door for long enough: is there anybody it still has to wait for?</summary>
    private bool StillStepping(Mover m)
    {
        var o = m.Origin;
        var deck = Awaited(m);
        var agents = _sim.Agents;
        for (int i = 0; i < agents.Count; i++)
        {
            var a = agents[i];
            if (!a.InTheWay || a.Path is not { } path) continue;
            if (Stepping(a) ? BodyOf(a).Meets(deck, o, up: 1) : _insisted < LeaveTicks && deck.Contains(a.Cell - o) && !deck.Contains(path[a.Next] - o)) return true;
        }
        return false;
    }

    /// <summary>
    /// May an agent in the middle of its cell not set out for the next one, because a mover that would go on now is only
    /// waiting for those who are already walking there? Without this somebody would always be on their way through in a crowd,
    /// and a wall never close. In turns nobody else walks, and a step is paid for.
    /// </summary>
    internal bool KeepsOut(Agent agent, Int3 to)
    {
        if (!_anyInsists || !agent.InTheWay || agent.Cell == to || agent.Held >= MostKeptOut || _sim.TakesTurnsNow(agent)) return false;
        var stand = Sweep.Standing(World, agent);
        var step = Sweep.Step(World, agent, to);
        foreach (int id in _ids)
        {
            var m = _movers[id];
            if (m.Insists == 0 || !m.Running) continue;
            bool mayLeave = m.Insists <= LeaveTicks;
            if (m.InGrid && Awaited(m) is { Count: > 0 } deck && step.Meets(deck, m.Origin)
                && !(mayLeave && deck.Contains(agent.Cell - m.Origin) && !deck.Contains(to - m.Origin))) return true;
            if (InWay(m, step) && !(mayLeave && InWay(m, stand) && !InWay(m, Sweep.Standing(World, to, agent)))) return true;
        }
        return false;
    }

    private static bool InWay(Mover m, Sweep body) => body.Meets(m.KeepClear, Int3.Zero) || body.CutBy(m.KeepClearFaces) != null;

    /// <summary>Would a step take an agent out from before a mover that insists? It was asked to go, or goes by itself.</summary>
    internal bool GetsOutOfTheWay(Agent agent, Int3 to)
    {
        if (!_anyInsists) return false;
        foreach (int id in _ids)
            if (_movers[id] is { Insists: > 0, Running: true } m && InWay(m, Sweep.Standing(World, agent)) && !InWay(m, Sweep.Standing(World, to, agent))) return true;
        return false;
    }

    /// <summary>The cells an agent is in, those of its step included if it is in the middle of one.</summary>
    private Sweep BodyOf(Agent a) => Stepping(a) ? Sweep.Of(World, a) : Sweep.Standing(World, a);

    /// <summary>
    /// The cells an agent's body is in or passes through in the step it is taking, feet to head. An
    /// agent counts as being in the cell it walks to from half way on, when some of it is still
    /// where it came from; and a diagonal step brushes the two cells beside it. One that falls or
    /// is being carried is between two cells as well, and then reaches into three. One who crawls is in one, unless it is about to get up. Nowhere if it is taken out, or has a body that things pass through.
    /// </summary>
    private readonly record struct Sweep(int X0, int Y0, int Z0, int X1, int Y1, int Z1)
    {
        public static Sweep Of(World w, Agent a)
        {
            if (!a.InTheWay) return new Sweep(0, 0, 0, -1, -1, -1);
            return Of(w, a, a.Path is { } path && a.Held == 0 ? path[a.Next] : a.Cell); // (one that is held back stands)
        }

        /// <summary>In the middle of its cell, whatever it is about to do.</summary>
        public static Sweep Standing(World w, Agent a) => !a.InTheWay ? new Sweep(0, 0, 0, -1, -1, -1) : Of(w, a, a.Cell);

        /// <summary>How many cells of a column it is in between two cells, and how high it is.</summary>
        private static (int Cells, double Tall) Body(World w, Agent? a, Int3 from, Int3 to) => Nav.LiesLow(w, from, a) && Nav.LiesLow(w, to, a) ? (0, Simulation.LowBack) : (1, 1.8);

        private static Sweep Of(World w, Agent a, Int3 to)
        {
            var c = a.Cell;
            var (up, tall) = Body(w, a, c, to);
            const double r = 0.3;
            double tx = to.X + 0.5, tz = to.Z + 0.5;
            return new Sweep(
                Math.Min(c.X, Down(Math.Min(a.X, tx) - r)), Math.Min(Math.Min(c.Y, to.Y), Down(a.Y)), Math.Min(c.Z, Down(Math.Min(a.Z, tz) - r)),
                Math.Max(c.X, Down(Math.Max(a.X, tx) + r)), Math.Max(Math.Max(c.Y, to.Y) + up, Down(a.Y + tall)), Math.Max(c.Z, Down(Math.Max(a.Z, tz) + r)));
            static int Down(double v) => (int)Math.Floor(v);
        }

        /// <summary>A whole step from the middle of its cell to that of another: every cell <see cref="Of(Agent)"/> can name on the way.</summary>
        public static Sweep Step(World w, Agent a, Int3 to)
        {
            var from = a.Cell;
            double end = Nav.FeetHeight(w, to), low = Math.Min(a.Y, end), high = Math.Max(a.Y, end);
            var (up, tall) = Body(w, a, from, to);
            return new Sweep(
                Math.Min(from.X, to.X), Math.Min(Math.Min(from.Y, to.Y), (int)Math.Floor(low)), Math.Min(from.Z, to.Z),
                Math.Max(from.X, to.X), Math.Max(Math.Max(from.Y, to.Y) + up, (int)Math.Floor(high + tall)), Math.Max(from.Z, to.Z));
        }

        /// <summary>Somebody in the middle of a cell.</summary>
        public static Sweep Standing(World w, Int3 c, Agent a)
        {
            var (up, tall) = Body(w, a, c, c);
            return new(c.X, c.Y, c.Z, c.X, Math.Max(c.Y + up, (int)Math.Floor(Nav.FeetHeight(w, c) + tall)), c.Z);
        }

        /// <summary>The first of these faces that lies inside the body.</summary>
        public FaceRef? CutBy(List<FaceRef> faces)
        {
            foreach (var f in faces)
                if (Contains(f.Cell) && Contains(f.Opposite)) return f;
            return null;
        }

        public bool Contains(Int3 c) => c.X >= X0 && c.X <= X1 && c.Y >= Y0 && c.Y <= Y1 && c.Z >= Z0 && c.Z <= Z1;

        /// <param name="up">How far up from the feet to look; the whole body if left out.</param>
        public bool Meets(HashSet<Int3> cells, Int3 origin, int up = int.MaxValue)
        {
            for (int y = Y0; y <= Y1 && y - Y0 <= up; y++)
            for (int z = Z0; z <= Z1; z++)
            for (int x = X0; x <= X1; x++)
                if (cells.Contains(new Int3(x, y, z) - origin)) return true;
            return false;
        }
    }

    /// <summary>
    /// It has waited long enough. Whoever takes turns, whom <see cref="KeepsOut"/> does not hold back, stops on the cell they are
    /// stepping onto. All others end their step too, and if they stand on the deck then, they come along with the way they still have to go.
    /// </summary>
    private void CutShort(Mover m)
    {
        var o = m.Origin;
        var agents = _sim.Agents;
        for (int i = 0; i < agents.Count; i++)
        {
            var a = agents[i];
            // (Stepping off frees the deck: let it walk on.)
            if (!a.TakenOut && !a.OffTheGround && a.Path is { } path && path.Count > a.Next + 1 && m.DeckSet.Contains(path[a.Next] - o) && _sim.TakesTurnsNow(a)) _sim.CutToStep(a);
        }
    }

    /// <summary>It leaves, now: whoever stands on the deck and was about to walk on comes along, and does so at the next stop. Whoever was about to step onto it looks again.</summary>
    private void TakeAlong(Mover m)
    {
        var deck = Awaited(m);
        if (deck.Count == 0) return;
        var o = m.Origin;
        var agents = _sim.Agents;
        for (int i = 0; i < agents.Count; i++)
        {
            var a = agents[i];
            if (a.TakenOut || a.OffTheGround || a.Path is not { } path || Stepping(a)) continue;
            if (!deck.Contains(a.Cell - o))
            {
                if (a.Held == 0 && path[a.Next] != a.Cell && Sweep.Step(World, a, path[a.Next]).Meets(deck, o)) a.Held = 1;
            }
            else if (m.Spec.Carries && _agentOn.GetValueOrDefault(a.Id) == m.Id)
            {
                var goal = a.Goal;
                Simulation.StayPut(a);
                if (goal is { } g && (a.Work != null || g != a.Cell)) CarryOnLater(a, g);
            }
            else if (a.Held == 0) a.Held = 1; // it stays, on what is left there
        }
    }

    // ---- what is in the way ----

    private bool OwnSolid(Mover m, Int3 cell, Int3 o) => m.InGrid && m.SolidAt.ContainsKey(cell - o);

    private bool ForeignSolid(Mover m, Int3 cell, Int3 o) => World.GetSolid(cell) != MaterialTable.Air && !OwnSolid(m, cell, o);

    /// <summary>A thin wall or floor of the world or of another mover, not (only) of the mover itself.</summary>
    private bool ForeignFace(Mover m, FaceRef f, Int3 o) =>
        World.GetFace(f.Cell, f.Axis) != MaterialTable.Air
        && !(m.InGrid && m.FaceAt.TryGetValue(new FaceRef(f.Cell - o, f.Axis), out int i) && m.FaceState[i] == Mover.Owned
            && SharesFace(m, f, out _) == null);

    /// <summary>Another mover standing at a stop close enough to have parts in the same places.</summary>
    private static bool Meets(Mover m, Int3 o, Mover other)
    {
        if (other == m || !other.InGrid) return false;
        var by = other.Points[other.At].Cell - o;
        int most = m.Reach + other.Reach;
        return Math.Abs((long)by.X) <= most && Math.Abs((long)by.Y) <= most && Math.Abs((long)by.Z) <= most;
    }

    /// <summary>The first other mover at a stop that has a wall or floor of its body on a face of the world.</summary>
    private Mover? SharesFace(Mover m, FaceRef f, out int index)
    {
        foreach (var other in _movers.Values)
            if (Meets(m, f.Cell, other) && other.FaceAt.TryGetValue(new FaceRef(f.Cell - other.Points[other.At].Cell, f.Axis), out index)) return other;
        index = -1;
        return null;
    }

    /// <summary>
    /// Another mover at a stop that has its floor where this one would have its own: they would be
    /// in one place. Side by side two may share a wall, and one may stand on the roof of another.
    /// </summary>
    private MoverBlock? InPlaceOfAnother(Mover m, Int3 at)
    {
        foreach (var other in _movers.Values)
        {
            if (!Meets(m, at, other)) continue;
            var by = at - other.Points[other.At].Cell;
            foreach (var (f, _) in m.FaceAt)
                if (f.Axis == Axis.Y && other.FaceAt.ContainsKey(new FaceRef(f.Cell + by, Axis.Y)) && Roof(m, f.Cell) == Roof(other, f.Cell + by))
                    return new MoverBlock(MoverObstacle.Mover, at + f.Cell);
        }
        return null;

        // Is there more of the body below?
        static bool Roof(Mover m, Int3 k)
        {
            for (int y = k.Y - 1; y >= -MoverBody.MaxOffset; y--)
                if (m.FaceAt.ContainsKey(new FaceRef(k with { Y = y }, Axis.Y)) || m.SolidAt.ContainsKey(k with { Y = y })) return true;
            return false;
        }
    }

    /// <summary>A belt is fixed where it lies: a mover stops in front of it, and does not run it over. (A gate that slides along itself shuts over one.)</summary>
    private bool BeltIn(Int3 cell) => _sim.BeltsIfAny?.Has(cell) == true;

    /// <summary>A shut door or a window on a face that does not belong to the mover.</summary>
    private Entity? ShutOn(Mover m, FaceRef f)
    {
        foreach (var e in World.Entities.OnFace(f.Cell, f.Axis))
            if (e.Def.BlocksMovement && e.Blocking && !m.Attached.Contains(e.Id)) return e;
        return null;
    }

    private MoverBlock? OtherMover(Mover m, Int3 cell)
    {
        int owner = World.Claims?.OwnerOf(cell) ?? 0;
        return owner != 0 && owner != m.Id ? new MoverBlock(MoverObstacle.Mover, cell) : null;
    }

    private void Ahead(Int3 cell)
    {
        if (_front.Add(cell)) _frontList.Add(cell);
    }

    /// <summary>
    /// The body is exactly on cells and wants to go one on. Examines everything in the way,
    /// deals with it as the rules say, and if the way is free takes the step's cells.
    /// </summary>
    private StepResult BeginStep(Mover m)
    {
        var result = TryStep(m);
        if (result == StepResult.Done) return result;
        LetGoOfPushed(m);
        if (m.InGrid) m.Entities.Clear();
        return result;
    }

    private StepResult TryStep(Mover m)
    {
        var result = Examine(m);
        if (result != StepResult.Done) return result;
        var o = m.BaseCell;
        var d = m.Direction;
        bool leaving = m.InGrid;
        string? stop = m.CurrentStop;
        if (leaving)
        {
            TakeAlong(m);
            TakeOutOfGrid(m, withFill: true);
        }
        SetClaims(m, claimed: false);
        CollectClaims(m, o, step: true);
        ClaimCells(m);
        foreach (var (cell, mat, amt) in _loads) Load(m, cell, cell - o - d, mat, amt);
        if (leaving) Leave(m, stop!);
        m.Looked = Versions;
        return StepResult.Done;
    }

    /// <summary>The part of a step that comes before it is taken: is the way free, or can it be cleared? The body stays where it is.</summary>
    private StepResult Examine(Mover m)
    {
        var o = m.BaseCell;
        var d = m.Direction;
        if (m.InGrid) NoticeBroken(m);
        if (m.SolidAt.Count + m.FaceAt.Count == 0) return StepResult.Wait; // nothing left of it
        PickUp(m, o);

        _front.Clear();
        _frontList.Clear();
        _sliding.Clear();
        if (Structure(m, o, d) is { } wall) return Hold(m, wall, crush: false);
        if (Riders(m, o, d) is { } hit) return Hold(m, hit, CrushesRider(m, hit));
        var result = Obstacles(m, o, d);
        if (result != StepResult.Done) return result;

        return ClearFill(m, o, d) is { } fill ? Hold(m, fill, crush: false) : StepResult.Done;
    }

    private void Leave(Mover m, string stop)
    {
        m.Hold = 0;
        Note(m, MoverEventKind.Departed, stop);
    }

    private static bool Crushes(MoverRule rule) => rule is MoverRule.Crush or MoverRule.PushOrCrush;
    private static bool Pushes(MoverRule rule) => rule is MoverRule.Push or MoverRule.PushOrCrush;

    private StepResult Hold(Mover m, MoverBlock block, bool crush)
    {
        var before = m.BlockedBy;
        bool same = before is { } b && b.Kind == block.Kind && b.AgentId == block.AgentId && b.EntityId == block.EntityId && b.Rider == block.Rider;
        m.BlockedBy = block;
        if (!same)
        {
            if (before != null || m.Hoist == null) m.CrushWait = 0; // (one that hung without power a while has forgotten what was there, not when it last pressed)
            Note(m, MoverEventKind.Blocked, block: block);
        }
        if (crush && m.CrushWait == 0)
        {
            m.CrushWait = CrushTicks;
            Note(m, MoverEventKind.Crushed, block: block);
        }
        return StepResult.Blocked;
    }

    /// <summary>What the body itself would run into; also collects the cells it sweeps.</summary>
    private MoverBlock? Structure(Mover m, Int3 o, Int3 d)
    {
        var next = o + d;
        bool up = d.X + d.Y + d.Z > 0;
        var axis = d.X != 0 ? Axis.X : d.Y != 0 ? Axis.Y : Axis.Z;
        int direction = Array.IndexOf(Directions, d);
        if (InPlaceOfAnother(m, next) is { } taken) return taken;

        foreach (var c in m.Body.Cells)
        {
            if (!m.SolidAt.ContainsKey(c.Offset) || m.SolidAt.ContainsKey(c.Offset + d)) continue;
            var t = next + c.Offset;
            if (ForeignSolid(m, t, o) || BeltIn(t)) return new MoverBlock(MoverObstacle.Solid, t);
            var f = FaceRef.Between(t - d, t);
            if (ForeignFace(m, f, o)) return new MoverBlock(MoverObstacle.Solid, t);
            if (ShutOn(m, f) is { } door) return new MoverBlock(MoverObstacle.Entity, t, EntityId: door.Id);
            if (OtherMover(m, t) is { } other) return other;
            Ahead(t);
        }
        for (int i = 0; i < m.Body.Faces.Count; i++)
        {
            if (m.FaceState[i] == Mover.Broken) continue;
            var f = m.Body.Faces[i];
            if (f.Axis != axis)
            {
                _sliding.Add(new FaceRef(next + f.Offset, f.Axis));
                continue;
            }
            var at = o + f.Offset;
            var t = up ? at : at + d;
            if (m.SolidAt.ContainsKey(t - o)) continue; // a skin on one of its own cells
            if (ForeignSolid(m, t, o) || BeltIn(t)) return new MoverBlock(MoverObstacle.Solid, t);
            // A wall or floor of the world where this one is: it came up against it from this
            // side and cannot go through. (Resting on a floor it may well be lifted off it.)
            var plane = new FaceRef(at, f.Axis);
            if (m.LastDirection == direction && ForeignFace(m, plane, o)) return new MoverBlock(MoverObstacle.Solid, t);
            if (ShutOn(m, plane) is { } door) return new MoverBlock(MoverObstacle.Entity, t, EntityId: door.Id);
            if (OtherMover(m, t) is { } other) return other;
            Ahead(t);
        }
        // The edge of a platform pushes what stands in front of it at the height of its deck.
        if (m.Spec.Carries && d.Y == 0)
            foreach (var k in m.Deck)
            {
                if (m.DeckSet.Contains(k + d) || m.SolidAt.ContainsKey(k + d)) continue;
                var t = next + k;
                if (World.IsFullSolid(t)) continue; // slides into a slot in the wall; a rider would not (see Riders)
                if (MoverAtStop(t) is { } above && above != m) continue; // passes right under a platform, and what is there stands on that
                if (BeltIn(t)) return new MoverBlock(MoverObstacle.Solid, t);
                if (OtherMover(m, t) is { } other) return other;
                Ahead(t);
            }
        // And so does a chest fixed to its outside.
        foreach (int id in m.Attached)
            if (World.Entities.Get(id) is { Placement: EntityPlacement.Cells, Def: { BlocksMovement: true, FaceMounted: false } } e)
                foreach (var c in World.Entities.CellsOf(e))
                    if (!m.DeckSet.Contains(c - m.Origin) && !m.SolidAt.ContainsKey(c - m.Origin)) Ahead(c - m.Origin + next);
        return null;
    }

    /// <summary>What is on the deck is on the mover from here on. (At a stop: from the moment it wants to leave.)</summary>
    private void PickUp(Mover m, Int3 o)
    {
        if (m.InGrid) m.Entities.Clear();
        var store = World.Entities;
        foreach (int id in m.Attached.ToArray())
        {
            if (store.Get(id) is { Placement: EntityPlacement.Cells or EntityPlacement.Face } e && (m.InGrid ? Beside(m, e, o) : Near(e.Cell - o)))
            {
                if (m.InGrid) m.Entities.Add(new Mover.Thing { Id = id, Offset = e.Cell - o });
            }
            else m.Attached.Remove(id); // taken off, or gone
        }
        if (!m.Spec.Carries) return;

        // Who has got off since it was last looked at stays behind.
        for (int i = m.InGrid ? m.Agents.Count - 1 : -1; i >= 0; i--)
            if (_sim.MoverAgent(m.Agents[i].Id) is not { } on1 || !Boards(on1) || !m.DeckSet.Contains(on1.Cell - o)) DropAgent(m, m.Agents[i].Id);

        var agents = _sim.Agents;
        for (int i = 0; i < agents.Count; i++)
        {
            var a = agents[i];
            var offset = a.Cell - o;
            if (!Boards(a) || a.TakenOut || a.OffTheGround || !m.DeckSet.Contains(offset) || (MoverAtStop(a.Cell) ?? m) != m || _sim.FallingIfAny?.IsFalling(a) == true) continue;
            if (!_agentOn.TryGetValue(a.Id, out int on)) SeatAgent(m, a, offset);
            else if (on == m.Id) Reseat(m, a);
        }

        // At a stop whoever is about to walk on counts as well: see TakeAlong.
        bool Boards(Agent a) => a.Path == null || (m.InGrid && !Stepping(a));

        if (store.Count == 0) return;
        _with.Clear();
        foreach (var t in m.Entities) _with.Add(t.Id);
        ListStanding(m, o, _with, _standing);
        foreach (var e in _standing) m.Entities.Add(new Mover.Thing { Id = e.Id, Offset = e.Cell - o });
        _standing.Clear();
        m.Entities.Sort(static (a, b) => a.Id.CompareTo(b.Id));
    }

    private readonly List<Entity> _standing = new();
    private readonly HashSet<Int3> _standingOn = new();
    private readonly List<Int3> _standingLook = new();

    /// <summary>Entities standing on the deck with all of their feet, and those standing on them, without those <paramref name="with"/> it already; they are added to these.</summary>
    private void ListStanding(Mover m, Int3 o, HashSet<int> with, List<Entity> into)
    {
        into.Clear();
        var store = World.Entities;
        var (on2, look) = (_standingOn, _standingLook);
        on2.Clear();
        look.Clear();
        foreach (var k in m.Deck)
            if ((MoverAtStop(o + k) ?? m) == m && on2.Add(o + k)) look.Add(o + k); // or it stands on a platform that rests on this one
        for (int i = 0; i < look.Count; i++)
            foreach (var e in store.At(look[i]))
            {
                if (with.Contains(e.Id) || !FallSim.StandsIn(e, look[i]) || AttachedTo(e.Id) != null || CarriedByOther(m, e)) continue; // (as with agents: who has it keeps it, such as a thin floor that slides over this one)
                var cells = store.CellsOf(e);
                if (!cells.TrueForAll(c => !FallSim.StandsIn(e, c) || on2.Contains(c))) continue;
                with.Add(e.Id);
                into.Add(e);
                if (!e.Def.BlocksMovement || e.Def.FaceMounted) continue;
                int top = cells.Max(c => c.Y);
                foreach (var c in cells)
                    if ((e.Def.Shape == null ? c.Y == top : !cells.Contains(c + Int3.Up)) && on2.Add(c + Int3.Up)) look.Add(c + Int3.Up);
            }
    }

    /// <summary>What those riding on it would run into.</summary>
    private MoverBlock? Riders(Mover m, Int3 o, Int3 d)
    {
        var store = World.Entities;
        _with.Clear();
        foreach (var t in m.Entities) _with.Add(t.Id);
        // Counted from the cell the body comes from: past the middle they count as being in the next already.
        var back = o - m.Origin;
        foreach (var t in m.Agents)
            if (_sim.MoverAgent(t.Id) is not null && NoRoom(m, o, o + t.Offset, d, m.SlabDeck.Contains(t.Offset)) is { } b)
                return b with { AgentId = t.Id, Rider = true };
        foreach (var t in m.Entities)
        {
            if (store.Get(t.Id) is not { } e) continue;
            if (NoRoom(m, o, e, d, back) is { } b) return b.EntityId >= 0 ? b with { Rider = true } : b with { EntityId = t.Id, Rider = true };
        }
        foreach (var (offset, _, _) in m.Fill)
        {
            var t = o + offset + d;
            if (!World.IsFullSolid(t)) continue;
            return new MoverBlock(MoverObstacle.Solid, t);
        }
        return null;
    }

    /// <summary>What keeps an agent with its feet in a cell from being moved one cell over, structure and entities that stay behind.</summary>
    private MoverBlock? NoRoom(Mover m, Int3 o, Int3 feet, Int3 d, bool onSlab, Agent? who = null)
    {
        int tall = onSlab ? 3 : Nav.LiesLow(World, feet, who) || d.Y == 0 && Nav.LiesLow(World, feet + d, who) ? 1 : 2; // (into a low place one ducks)
        for (int k = 0; k < tall; k++)
        {
            var from = new Int3(feet.X, feet.Y + k, feet.Z);
            var to = from + d;
            if (d.Y > 0 && k < tall - 1) continue; // where the body is already
            if (d.Y < 0 && k > 0) break;
            if (ForeignSolid(m, to, o)) return new MoverBlock(MoverObstacle.Solid, to);
            var f = FaceRef.Between(from, to);
            if (ForeignFace(m, f, o)) return new MoverBlock(MoverObstacle.Solid, to);
            if (ShutOn(m, f) is { } door) return new MoverBlock(MoverObstacle.Entity, to, EntityId: door.Id);
            if (d.Y == 0 && k > 0 && ForeignFace(m, new FaceRef(to, Axis.Y), o)) return new MoverBlock(MoverObstacle.Solid, to);
            if (OtherMover(m, to) is { } other) return other;
            foreach (var e in World.Entities.At(to))
                if (e.Def.BlocksMovement && !e.Def.FaceMounted && e.Blocking && !_with.Contains(e.Id))
                    return new MoverBlock(MoverObstacle.Entity, to, EntityId: e.Id);
        }
        return null;
    }

    private MoverBlock? NoRoom(Mover m, Int3 o, Entity e, Int3 d, Int3 back = default)
    {
        if (e.Placement == EntityPlacement.Face)
        {
            // A door or a lamp is as flat as the wall it is on: that must not pass through a block, or slide along inside one.
            bool Solid(Int3 c) => World.IsFullSolid(c) && !OwnSolid(m, c, o);
            foreach (var at in World.Entities.FacesOf(e))
            {
                var f = new FaceRef(at.Cell + back, at.Axis);
                var to = new FaceRef(f.Cell + d, f.Axis);
                bool through = f.Cell + d == f.Opposite || f.Opposite + d == f.Cell;
                if (!through) { if (Solid(to.Cell) && Solid(to.Opposite)) return new MoverBlock(MoverObstacle.Solid, to.Cell); }
                else if (Solid(f.Opposite + d == f.Cell ? f.Cell : f.Opposite)) return new MoverBlock(MoverObstacle.Solid, f.Opposite + d == f.Cell ? f.Cell : f.Opposite);
            }
            return null;
        }
        var cells = World.Entities.CellsOf(e);
        if (back != Int3.Zero) for (int i = 0; i < cells.Count; i++) cells[i] += back;
        bool bulky = e.Def.BlocksMovement && !e.Def.FaceMounted;
        foreach (var c in cells)
        {
            var to = c + d;
            if (cells.Contains(to)) continue;
            if (World.IsFullSolid(to) && !OwnSolid(m, to, o)) return new MoverBlock(MoverObstacle.Solid, to);
            var f = FaceRef.Between(c, to);
            if (ForeignFace(m, f, o)) return new MoverBlock(MoverObstacle.Solid, to);
            if (ShutOn(m, f) is { } door) return new MoverBlock(MoverObstacle.Entity, to, EntityId: door.Id);
            if (OtherMover(m, to) is { } other) return other;
            if (!bulky) continue;
            foreach (var x in World.Entities.At(to))
                if (x != e && x.Def.BlocksMovement && !x.Def.FaceMounted && !_with.Contains(x.Id))
                    return new MoverBlock(MoverObstacle.Entity, to, EntityId: x.Id);
        }
        return null;
    }

    /// <summary>Agents and entities in the cells ahead: waits for, pushes or presses on them.</summary>
    private StepResult Obstacles(Mover m, Int3 o, Int3 d)
    {
        // A body on the way also looks at the cells it is in: somebody may have been put there.
        if (!m.InGrid)
            foreach (var c in m.Body.Cells)
                if (m.SolidAt.ContainsKey(c.Offset)) Ahead(o + c.Offset);

        var store = World.Entities;
        if (store.Count > 0)
        {
            // Entities first: the cells they are pushed into are added to those in front.
            for (int i = 0; i < _frontList.Count; i++)
                foreach (var e in store.At(_frontList[i]))
                    if (!_with.Contains(e.Id))
                    {
                        var result = PushEntity(m, o, d, e, _frontList[i]);
                        if (result != StepResult.Done) return result;
                    }
            foreach (var f in _sliding)
                foreach (var e in store.At(f.Cell))
                    if (!_with.Contains(e.Id) && store.At(f.Opposite).Contains(e))
                        return Hold(m, new MoverBlock(MoverObstacle.Entity, f.Cell, EntityId: e.Id), Crushes(m.Spec.OnEntity));
        }

        var agents = _sim.Agents;
        bool walking = false;
        for (int i = 0; i < agents.Count; i++)
        {
            var a = agents[i];
            if (_agentOn.TryGetValue(a.Id, out int on) && on == m.Id && m.Agents.Exists(t => t.Id == a.Id)) continue;
            var body = BodyOf(a);
            bool inFront = body.Meets(_front, Int3.Zero);
            var pinched = inFront ? default(FaceRef?) : body.CutBy(_sliding);
            if (!inFront && pinched == null)
            {
                // About to step in front of it: that one looks first whether it still can.
                if (a.Held == 0 && a.Path is { } way && !Stepping(a) && way[a.Next] != a.Cell && Sweep.Step(World, a, way[a.Next]) is var step
                    && (step.Meets(_front, Int3.Zero) || step.CutBy(_sliding) != null)) a.Held = 1;
                continue;
            }
            if (_sim.FallingIfAny?.IsFalling(a) == true) return StepResult.Wait; // it will be past in a moment
            var block = new MoverBlock(MoverObstacle.Agent, pinched?.Cell ?? a.Cell, a.Id);
            if (m.Spec.OnAgent == MoverRule.Stop) return Hold(m, block, crush: false);
            if (m.Spec.OnAgent == MoverRule.Crush) return Hold(m, block, crush: true);
            // Whoever climbs down before it is getting out of its way already: they go on, slow as that is.
            if (World.Climbs != null && d.Y < 0 && a.Held == 0 && a.Path is { } down
                && (a.InClimb is { } climb ? climb.To == climb.From + d : _insisted < LeaveTicks && down[a.Next] == a.Cell + d))
            {
                walking = true;
                continue;
            }
            // Pushing starts from a standstill in the middle of a cell.
            if (a.Path != null)
            {
                // One in the middle of its cell stands there, and is dealt with at once: by the next tick it may have been
                // told to walk again, and then the mover would wait for it for ever. Unless it is about to get out of the way.
                if (Stepping(a) || (a.Held == 0 && _insisted < LeaveTicks && Sweep.Standing(World, a.Path[a.Next], a) is var there
                    && !there.Meets(_front, Int3.Zero) && there.CutBy(_sliding) == null)) _sim.CutToStep(a);
                else Simulation.StayPut(a);
                EndTrip(a, Reason.Cancelled);
                walking |= a.Path != null;
            }
            if (walking) continue; // once these have ended their step
            if (d.Y == 0 && inFront && NoRoom(m, o, a.Cell, d, onSlab: false, a) == null)
            {
                if (_agentOn.TryGetValue(a.Id, out int elsewhere) && Get(elsewhere) is { } other)
                {
                    if (!other.InGrid) return Hold(m, block, crush: false); // rides past on another mover
                    DropAgent(other, a.Id);
                }
                _sim.EndJobQuietly(a);
                m.Agents.Add(new Mover.Thing { Id = a.Id, Offset = a.Cell - o, Pushed = true });
                m.Agents.Sort(static (x, y) => x.Id.CompareTo(y.Id));
                _agentOn[a.Id] = m.Id;
                continue;
            }
            if (!StepAside(m, o, d, a)) return Hold(m, block, crush: m.Spec.OnAgent == MoverRule.PushOrCrush);
            _insisted = 0; // it was told to, and has to get out in time
            walking = true;
        }
        if (!walking) return StepResult.Done;
        Insist(m);
        return StepResult.Wait;
    }

    private bool InFront(Int3 feet, Int3 head) => _front.Contains(feet) || _front.Contains(head);

    /// <summary>The way ahead is closed to it, or the mover comes from above: an agent makes room to the side.</summary>
    private bool StepAside(Mover m, Int3 o, Int3 d, Agent a)
    {
        Int3? taken = null;
        foreach (var s in Sideways)
        {
            if (s == d || s + d == Int3.Zero) continue;
            var to = a.Cell + s;
            var head = Nav.HeadIn(World, to, a);
            if (InFront(to, head) || World.ClaimedByMover(to) || World.ClaimedByMover(head)) continue;
            if (NoRoom(m, o, a.Cell, s, onSlab: false, a) != null || !Nav.IsStandable(World, to, ignoreFill: true, mover: a.Crawl != null ? a : null)) continue;
            if (_sim.IsOccupied(to, a)) { taken ??= to; continue; } // only if there is no other place
            _sim.ForceStep(a, to);
            return true;
        }
        if (taken is not { } place) return false;
        _sim.ForceStep(a, place);
        return true;
    }

    private StepResult PushEntity(Mover m, Int3 o, Int3 d, Entity e, Int3 at)
    {
        var block = new MoverBlock(MoverObstacle.Entity, at, EntityId: e.Id);
        if (!Pushes(m.Spec.OnEntity)) return Hold(m, block, Crushes(m.Spec.OnEntity));
        bool stuck = d.Y != 0 || AttachedTo(e.Id) != null || CarriedByOther(m, e);
        if (!stuck)
        {
            // Other entities in the way of this one get pushed with it; anything else stops it.
            var b = NoRoom(m, o, e, d);
            if (b is { Kind: MoverObstacle.Entity } next && World.Entities.Get(next.EntityId) is { Placement: EntityPlacement.Cells } further && _with.Count < 64)
            {
                _with.Add(e.Id);
                var result = PushEntity(m, o, d, further, next.Cell);
                if (result != StepResult.Done) return result;
                b = NoRoom(m, o, e, d);
            }
            stuck = b != null;
        }
        if (stuck) return Hold(m, block, crush: m.Spec.OnEntity == MoverRule.PushOrCrush);
        _with.Add(e.Id);
        if (!m.Entities.Exists(t => t.Id == e.Id))
        {
            m.Entities.Add(new Mover.Thing { Id = e.Id, Offset = e.Cell - o, Pushed = true });
            m.Entities.Sort(static (x, y) => x.Id.CompareTo(y.Id));
        }
        if (e.Def.BlocksMovement && !e.Def.FaceMounted)
            foreach (var c in World.Entities.CellsOf(e)) Ahead(c + d); // agents there are pushed too
        return StepResult.Done;
    }

    /// <summary>Does another mover on its way carry a thing or push it? It is on one at a time.</summary>
    private bool CarriedByOther(Mover m, Entity e)
    {
        foreach (var other in _movers.Values)
            if (other != m && !other.InGrid && other.Entities.Exists(t => t.Id == e.Id)) return true;
        return false;
    }

    // ---- fill ----

    // What goes onto the deck when the step is taken: from which cell, and how much.
    private readonly List<(Int3 Cell, ushort Material, byte Amount)> _loads = new();

    /// <summary>
    /// Clears the cells of the next step of fill before anything else is done. If that fails, the
    /// body has not been touched: one at a stop stays in the grid, keeping the damage it has, and
    /// nobody hears of a try that came to nothing.
    /// </summary>
    private MoverBlock? ClearFill(Mover m, Int3 o, Int3 d)
    {
        _loads.Clear();
        bool leaving = m.InGrid;
        if (leaving)
        {
            SetDeck(m, false); // where another deck is as well, what lies there is that one's
            foreach (var (offset, mat, amt) in OnDeck(m)) m.Fill.Add((offset, mat, amt));
        }
        World.Claims?.Release(m);
        CollectClaims(m, o, step: true);
        MoverBlock? block = null;
        if (AnyFill(m, o))
        {
            // Nothing may be shoved to where the body is going, so it holds its cells meanwhile.
            ClaimCells(m, quiet: true);
            block = ShoveFill(m, o, d);
            World.Claims?.Release(m);
        }
        if (leaving)
        {
            m.Fill.Clear();
            m.ClaimedCells.Clear();
            m.ClaimedOpaque.Clear();
            m.ClaimedHalfBlocks.Clear();
            m.ClaimedFaces.Clear();
            SetDeck(m, true);
        }
        else
        {
            CollectClaims(m, m.BaseCell, step: m.BetweenCells);
            ClaimCells(m, quiet: true);
        }
        if (World.Claims is { Empty: true }) World.SetClaims(null);
        return block;
    }

    private bool AnyFill(Mover m, Int3 o)
    {
        foreach (var t in m.ClaimedCells)
            if (World.GetFill(t).Amt > 0 && !GoesAlong(m, t - o)) return true;
        return false;
    }

    /// <summary>Fill that still lies in the grid, on the deck of a mover at a stop, and will leave with it.</summary>
    private static bool GoesAlong(Mover m, Int3 offset)
    {
        if (!m.InGrid) return false;
        foreach (var f in m.Fill) if (f.Offset == offset) return true;
        return false;
    }

    /// <summary>
    /// Clears the snow, sand or water out of the cells of the next step: onto the deck where that
    /// is where it ends up, otherwise to the sides, or ahead. Not a unit is lost: what finds no
    /// place stays where it is, and the mover does not go there.
    /// </summary>
    private MoverBlock? ShoveFill(Mover m, Int3 o, Int3 d)
    {
        var next = o + d;
        // More than it may push is seen before anything is pushed.
        if (d.Y == 0)
            foreach (var t in m.ClaimedCells)
                if (World.GetFill(t).Amt > m.Spec.FillLimit && !GoesAlong(m, t - o) && !UnderPlatform(t)) return new MoverBlock(MoverObstacle.Fill, t);
        int count = m.ClaimedCells.Count;
        for (int i = 0; i < count && i < m.ClaimedCells.Count; i++)
        {
            var t = m.ClaimedCells[i];
            var (mat, amt) = World.GetFill(t);
            if (amt == 0 || GoesAlong(m, t - o)) continue;
            if (d.Y == 0 && UnderPlatform(t)) continue;
            if (d.Y != 0 && m.Spec.Carries && m.DeckSet.Contains(t - next) && Loads(m, t - next, mat, amt))
            {
                _loads.Add((t, mat, amt));
                continue;
            }
            // A platform or a cabin that merely comes past at the height of the deck shoves too.
            if (!Shove(m, t, d, mat, amt)) return new MoverBlock(MoverObstacle.Fill, t);
        }
        return null;

        bool UnderPlatform(Int3 t) => MoverAtStop(t) != null && !m.SolidAt.ContainsKey(t - next); // lies on a platform right above
    }

    /// <summary>Is there room on the deck for all of it?</summary>
    private static bool Loads(Mover m, Int3 offset, ushort mat, byte amt)
    {
        int at = m.Fill.FindIndex(f => f.Offset == offset);
        return at < 0 || m.Fill[at].Material == mat && m.Fill[at].Amount + amt <= 255;
    }

    /// <summary>Takes fill in a cell onto the deck there, where it <see cref="Loads"/>.</summary>
    private void Load(Mover m, Int3 cell, Int3 offset, ushort mat, byte amt)
    {
        int at = m.Fill.FindIndex(f => f.Offset == offset);
        if (at >= 0)
        {
            m.Fill[at] = (offset, mat, (byte)(m.Fill[at].Amount + amt));
            m.Version++;
        }
        else InsertFill(m, offset, mat, amt);
        World.SetFill(cell, MaterialTable.Air, 0);
    }

    private static void InsertFill(Mover m, Int3 offset, ushort mat, byte amt)
    {
        int at = m.Fill.Count;
        while (at > 0 && Compare(m.Fill[at - 1].Offset, offset) > 0) at--;
        m.Fill.Insert(at, (offset, mat, amt));
        m.Version++;
    }

    internal static int Compare(Int3 a, Int3 b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.X.CompareTo(b.X);

    private bool Shove(Mover m, Int3 from, Int3 d, ushort mat, int amt)
    {
        Span<Int3> spots = stackalloc Int3[4 * MoverSpec.MaxShoveReach];
        while (amt > 0)
        {
            int portion = Math.Min(amt, ShovePortion);
            // To the sides first, lowest pile first; ahead only when neither side takes it.
            bool placed = false;
            for (int pass = 0; pass < 2 && !placed; pass++)
            {
                int n = 0;
                foreach (var s in Sideways)
                {
                    bool ahead = s == d;
                    if (s + d == Int3.Zero || ahead != (pass == 1)) continue;
                    Reachable(m, from, s, spots, ref n);
                }
                while (n > 0 && !placed)
                {
                    int best = 0;
                    for (int i = 1; i < n; i++) if (Pile(spots[i]) < Pile(spots[best])) best = i;
                    var c = spots[best];
                    if (_sim.Materials.DepositThrown(c, c.X, c.Z, 2, mat, portion))
                    {
                        amt -= portion;
                        World.SetFill(from, mat, (byte)amt);
                        placed = true;
                    }
                    else spots[best] = spots[--n];
                }
            }
            if (!placed) return World.Materials[mat].Kind == MaterialKind.Liquid && Displace(m, from, mat, amt);
        }
        return true;
    }

    /// <summary>How many cells of a body of liquid are looked at for one with room.</summary>
    private const int DisplaceSearch = 4096;
    private readonly List<Int3> _displaced = new();
    private readonly HashSet<Int3> _displacedSeen = new();

    /// <summary>
    /// Liquid that finds no room beside the body, because that is under liquid too: it gets past the body, and comes up at the nearest place
    /// that hangs together with it and has room. False if there is none, as in a tank that is full; the rest then stays where it is.
    /// </summary>
    private bool Displace(Mover m, Int3 from, ushort mat, int amt)
    {
        _displaced.Clear();
        _displacedSeen.Clear();
        _displaced.Add(from);
        _displacedSeen.Add(from);
        for (int head = 0; head < _displaced.Count && head < DisplaceSearch; head++)
        {
            var c = _displaced[head];
            for (int k = 0; k < 6; k++)
            {
                var to = c + (k == 0 ? Int3.Up : k == 5 ? Int3.Down : Sideways[k - 1]);
                if (_displacedSeen.Contains(to) || Shut(m, c, to)) continue;
                _displacedSeen.Add(to);
                int owner = World.Claims?.OwnerOf(to) ?? 0;
                if (owner != 0 && owner != m.Id) continue;
                var (there, has) = World.GetFill(to);
                if (has > 0 && there != mat) continue;
                bool own = owner == m.Id || m.ClaimedCells.Contains(to);
                if (!own && has < 255 && (has > 0 || to.Y > c.Y))
                {
                    int fits = Math.Min(amt, 255 - has);
                    World.SetFill(to, mat, (byte)(has + fits));
                    amt -= fits;
                    World.SetFill(from, mat, (byte)amt);
                    if (amt == 0) return true;
                    has += (byte)fits;
                }
                if (own || has > 0) _displaced.Add(to);
            }
        }
        return false;
    }

    /// <summary>Does anything but the mover itself keep fill from passing between two cells?</summary>
    private bool Shut(Mover m, Int3 a, Int3 b)
    {
        if (World.IsFullSolid(b) && !(m.InGrid && m.SolidAt.ContainsKey(b - m.Origin))) return true;
        var face = FaceRef.Between(a, b);
        bool own = m.InGrid && m.FaceAt.TryGetValue(new FaceRef(face.Cell - m.Origin, face.Axis), out int i) && m.FaceState[i] == Mover.Owned && SharesFace(m, face, out _) == null;
        if (!own && World.GetFace(face.Cell, face.Axis) != MaterialTable.Air) return true;
        if (face.Axis == Axis.Y && World.GetSolid(face.Cell) != MaterialTable.Air && !World.IsFullSolid(face.Cell)) return true;
        return ShutOn(m, face) != null;
    }

    /// <summary>The columns beside the body, within reach, that nothing solid cuts off from a cell.</summary>
    private void Reachable(Mover m, Int3 from, Int3 s, Span<Int3> into, ref int n)
    {
        var c = from;
        int outside = 0;
        for (int k = 0; k < 2 * MoverBody.MaxOffset && outside < m.Spec.ShoveReach; k++)
        {
            var to = c + s;
            if (World.IsFullSolid(to) && !OfBody(to) || World.WallBetween(c, to) && !OfBodyFace(FaceRef.Between(c, to)) || ShutOn(m, FaceRef.Between(c, to)) != null) return;
            c = to;
            int owner = World.Claims?.OwnerOf(c) ?? 0;
            if (owner == m.Id) continue;
            if (owner != 0) return;
            into[n++] = c;
            outside++;
        }

        // At a stop the body is still in the grid, and will not be there when the fill lies where it is put.
        bool OfBody(Int3 at) => m.InGrid && m.SolidAt.ContainsKey(at - m.Origin);
        bool OfBodyFace(FaceRef at) =>
            m.InGrid && m.FaceAt.TryGetValue(new FaceRef(at.Cell - m.Origin, at.Axis), out int i) && m.FaceState[i] == Mover.Owned && SharesFace(m, at, out _) == null;
    }

    private int Pile(Int3 c)
    {
        int pile = 0;
        for (int y = c.Y - 1; y <= c.Y + 2; y++)
        {
            var cell = new Int3(c.X, y, c.Z);
            pile += World.IsFullSolid(cell) ? 255 : World.GetFill(cell).Amt;
        }
        return pile;
    }

    /// <summary>
    /// Puts fill down in a cell, on top of what is there, and beside it if there is no room.
    /// Quietly; the cells are noted.
    /// </summary>
    private void PutFill(Int3 cell, ushort mat, int amt)
    {
        for (int ring = 0; amt > 0 && ring <= 16; ring++)
        {
            for (int dz = -ring; dz <= ring && amt > 0; dz++)
            for (int dx = -ring; dx <= ring && amt > 0; dx++)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != ring) continue;
                for (int dy = 0; dy < 64 && amt > 0; dy++)
                {
                    var t = new Int3(cell.X + dx, cell.Y + dy, cell.Z + dz);
                    if (World.IsFullSolid(t) || (dy > 0 && World.HasFloorIn(t))) break;
                    if (World.ClaimedByMover(t)) break;
                    var (there, has) = World.GetFill(t);
                    if (has > 0 && there != mat) continue;
                    int fits = Math.Min(amt, 255 - has);
                    if (fits == 0) continue;
                    World.SetFill(t, mat, (byte)(has + fits));
                    amt -= fits;
                }
            }
        }
        // Everything around is packed solid: up, through whatever is there, until there is room.
        for (var t = cell; amt > 0; t += Int3.Up)
        {
            var (there, has) = World.GetFill(t);
            if (World.IsFullSolid(t) || World.ClaimedByMover(t) || (has > 0 && there != mat) || has == 255) continue;
            int fits = Math.Min(amt, 255 - has);
            World.SetFill(t, mat, (byte)(has + fits));
            amt -= fits;
        }
    }

    // ---- the step itself ----

    /// <summary>Moves the body on by less than a cell. When it passes the middle, what goes along changes cells.</summary>
    private void Advance(Mover m, long units)
    {
        var before = m.Origin;
        m.Offset += units;
        var after = m.Origin;
        if (after != before) Hop(m, after - before);
    }

    private void Hop(Mover m, Int3 by)
    {
        SetClaims(m, claimed: false);
        CollectClaims(m, m.BaseCell, step: m.BetweenCells);
        ClaimCells(m);
        foreach (var t in m.Agents)
        {
            if (_sim.MoverAgent(t.Id) is not { } a) continue;
            a.Cell += by;
            if (!t.Pushed) _sim.Npcs?.Carried(a, by); // who is pushed along has to step
        }
        if (m.Entities.Count == 0) return;
        _hopping.Clear();
        foreach (var t in m.Entities)
            if (World.Entities.Get(t.Id) is { } e) _hopping.Add(e);
        World.Entities.Hop(_hopping, by);
        _hopping.Clear();
    }

    /// <summary>Lets go of agents and entities that are not where the mover left them: taken off by the game, or gone.</summary>
    private void CheckCargo(Mover m)
    {
        var o = m.Origin;
        for (int i = m.Agents.Count - 1; i >= 0; i--)
        {
            var t = m.Agents[i];
            if (_sim.MoverAgent(t.Id) is { } a && a.Cell == o + t.Offset && _sim.FallingIfAny?.IsFalling(a) != true)
            {
                if (a.Path != null) _sim.DropPath(a);
                continue;
            }
            if (t.Pushed) { m.Agents.RemoveAt(i); _agentOn.Remove(t.Id); }
            else DropAgent(m, t.Id);
        }
        for (int i = m.Entities.Count - 1; i >= 0; i--)
        {
            var t = m.Entities[i];
            if (World.Entities.Get(t.Id) is { Placement: EntityPlacement.Cells or EntityPlacement.Face } e && e.Cell == o + t.Offset) continue;
            m.Entities.RemoveAt(i);
            m.Attached.Remove(t.Id);
        }
    }

    /// <summary>Puts those on it exactly where the body is.</summary>
    private void Carry(Mover m)
    {
        if (m.Agents.Count == 0) return;
        var p = m.Position;
        foreach (var t in m.Agents)
        {
            if (_sim.MoverAgent(t.Id) is not { } a) continue;
            a.X = (p.X + t.Offset.X * Unit) / (double)Unit + 0.5;
            a.Y = (p.Y + t.Offset.Y * Unit + (m.SlabDeck.Contains(t.Offset) ? Unit / 2 : 0)) / (double)Unit;
            a.Z = (p.Z + t.Offset.Z * Unit) / (double)Unit + 0.5;
        }
    }

    /// <summary>What was pushed along stays where it is; the next cell step takes it up again if need be.</summary>
    private void LetGoOfPushed(Mover m)
    {
        for (int i = m.Agents.Count - 1; i >= 0; i--)
        {
            if (!m.Agents[i].Pushed) continue;
            int id = m.Agents[i].Id;
            m.Agents.RemoveAt(i);
            _agentOn.Remove(id);
            if (_sim.MoverAgent(id) is not { } a) continue;
            // The mover was taken away half way: it walks to the middle of its cell by itself.
            if (m.BetweenCells) _sim.ForceStep(a, a.Cell);
            else _sim.Centre(a);
        }
        m.Entities.RemoveAll(static t => t.Pushed);
    }

    // ---- claims ----

    private void SetClaims(Mover m, bool claimed)
    {
        if (m.ClaimedCells.Count + m.ClaimedOpaque.Count + m.ClaimedFaces.Count > 0)
        {
            World.Claims?.Release(m);
            Report(m);
        }
        m.ClaimedCells.Clear();
        m.ClaimedOpaque.Clear();
        m.ClaimedHalfBlocks.Clear();
        m.ClaimedFaces.Clear();
        if (claimed)
        {
            CollectClaims(m, m.BaseCell, step: m.BetweenCells);
            ClaimCells(m);
        }
        else if (World.Claims is { Empty: true }) World.SetClaims(null);
    }

    /// <summary>Works out anew which cells it holds, after it has moved on.</summary>
    private void Reclaim(Mover m) => SetClaims(m, claimed: true);

    private void ClaimCells(Mover m, bool quiet = false)
    {
        if (m.ClaimedCells.Count + m.ClaimedOpaque.Count + m.ClaimedFaces.Count == 0) return;
        if (World.Claims == null) World.SetClaims(new MoverClaims(World.Entities));
        World.Claims!.Take(m);
        if (!quiet) Report(m);
    }

    /// <summary>Light, sight and resting fill around the cells have to be looked at again.</summary>
    private void Report(Mover m)
    {
        foreach (var c in m.ClaimedCells) World.Tell(World.Event.Blocking, c);
        foreach (var (f, _) in m.ClaimedFaces) { World.Tell(World.Event.Blocking, f.Cell); World.Tell(World.Event.Blocking, f.Opposite); }
    }

    /// <summary>The cells a body on the way is in: those around where it is now and, during a step, those it is moving into.</summary>
    private static void CollectClaims(Mover m, Int3 o, bool step)
    {
        m.ClaimedCells.Clear();
        m.ClaimedOpaque.Clear();
        m.ClaimedHalfBlocks.Clear();
        m.ClaimedFaces.Clear();
        var d = step ? m.Direction : Int3.Zero;
        var taken = new HashSet<Int3>();
        void Take(Int3 c) { if (taken.Add(c)) m.ClaimedCells.Add(c); }
        for (int k = 0; k < (step ? 2 : 1); k++)
        {
            var at = k == 0 ? o : o + d;
            foreach (var c in m.Body.Cells) if (m.SolidAt.ContainsKey(c.Offset)) Take(at + c.Offset);
            if (m.Spec.Carries) foreach (var c in m.Deck) Take(at + c);
            foreach (var f in m.Fill) Take(at + f.Offset);
        }
        var origin = m.Origin;
        foreach (var c in m.Body.Cells)
        {
            if (!m.SolidAt.ContainsKey(c.Offset)) continue;
            if (c.Shape == CellShape.Full) m.ClaimedOpaque.Add(origin + c.Offset);
            else m.ClaimedHalfBlocks.Add((origin + c.Offset, c.Material));
        }
        var axis = d.X != 0 ? Axis.X : d.Y != 0 ? Axis.Y : Axis.Z;
        bool up = d.X + d.Y + d.Z > 0;
        for (int i = 0; i < m.Body.Faces.Count; i++)
        {
            if (m.FaceState[i] == Mover.Broken) continue;
            var f = m.Body.Faces[i];
            m.ClaimedFaces.Add((new FaceRef(origin + f.Offset, f.Axis), f.Material));
            if (step && f.Axis == axis) Take(up ? o + f.Offset : o + d + f.Offset);
        }
    }

    // ---- into and out of the grid ----

    private void SetDeck(Mover m, bool there)
    {
        if (!m.Spec.Carries) return;
        var o = m.Points[m.At].Cell;
        foreach (var k in m.Deck)
        {
            var c = o + k;
            int id = _deckAt.GetValueOrDefault(c);
            if (there)
            {
                if (id == 0 || Carries(m, _movers[id], c)) _deckAt[c] = m.Id;
                continue;
            }
            if (id != m.Id) continue;
            Mover? next = null;
            foreach (var other in _movers.Values)
                if (Meets(m, o, other) && other.Spec.Carries && other.DeckSet.Contains(c - other.Points[other.At].Cell) && (next == null || Carries(other, next, c))) next = other;
            if (next != null) _deckAt[c] = next.Id;
            else _deckAt.Remove(c);
        }
    }

    /// <summary>
    /// Of two movers at stops that both have a deck in a cell, the one carries what is there whose
    /// floor is higher: a platform resting on a block, not the block. If they are level, the older
    /// one; so it does not depend on which came first, and is the same after a load.
    /// </summary>
    private static bool Carries(Mover m, Mover rather, Int3 c)
    {
        int a = Height(m), b = Height(rather);
        return a != b ? a > b : m.Id < rather.Id;

        int Height(Mover x)
        {
            var k = c - x.Points[x.At].Cell;
            return x.SlabDeck.Contains(k) ? 2 : x.FaceAt.ContainsKey(new FaceRef(k, Axis.Y)) ? 1 : 0;
        }
    }

    /// <summary>What has been dug, broken or built over while the body stood in the grid is not part of it any more.</summary>
    private void NoticeBroken(Mover m)
    {
        var o = m.Points[m.At].Cell;
        bool changed = false;
        for (int i = 0; i < m.CellState.Length; i++)
        {
            if (m.CellState[i] == Mover.Broken) continue;
            var c = m.Body.Cells[i];
            if (World.GetSolid(o + c.Offset) == c.Material && World.GetShape(o + c.Offset) == c.Shape) continue;
            m.CellState[i] = Mover.Broken;
            changed = true;
        }
        for (int i = 0; i < m.FaceState.Length; i++)
        {
            if (m.FaceState[i] == Mover.Broken) continue;
            var f = m.Body.Faces[i];
            ushort there = World.GetFace(o + f.Offset, f.Axis);
            // One that another mover or the world shares with it is gone when nothing is there any more.
            if (m.FaceState[i] == Mover.Owned ? there == f.Material : there != MaterialTable.Air) continue;
            m.FaceState[i] = Mover.Broken;
            changed = true;
        }
        if (!changed) return;
        m.Version++;
        SetDeck(m, false);
        m.RefreshShape();
        SetDeck(m, true);
        _layout++;
    }

    /// <summary>What lies on the deck of a mover at a stop and leaves with it, by offset. (Its deck is no longer noted as being there.)</summary>
    private List<(Int3 Offset, ushort Material, byte Amount)> OnDeck(Mover m)
    {
        _onDeck.Clear();
        if (!m.Spec.Carries) return _onDeck;
        var o = m.Points[m.At].Cell;
        foreach (var k in m.Deck)
        {
            if (MoverAtStop(o + k) != null) continue;
            for (var c = o + k; ; c += Int3.Up)
            {
                var (mat, amt) = World.GetFill(c);
                if (amt == 0 || _onDeck.Exists(f => f.Offset == c - o)) break;
                if (c != o + k && World.HasFloorIn(c)) break; // lies on the ceiling of the cabin or of the world
                if (c != o + k && World.Materials[mat].Kind == MaterialKind.Liquid && !RoofOver(m, k)) break; // it is under water, and does not lift all that stands over it
                _onDeck.Add((c - o, mat, amt));
            }
        }
        return _onDeck;
    }

    private static bool RoofOver(Mover m, Int3 k)
    {
        for (int y = k.Y + 1; y <= MoverBody.MaxOffset; y++)
            if (m.FaceAt.ContainsKey(new FaceRef(k with { Y = y }, Axis.Y)) || m.SolidAt.ContainsKey(k with { Y = y })) return true;
        return false;
    }

    private readonly List<(Int3 Offset, ushort Material, byte Amount)> _onDeck = new();

    private void TakeOutOfGrid(Mover m, bool withFill)
    {
        var o = m.Points[m.At].Cell;
        SetDeck(m, false); // where another deck is as well, that has it now
        if (withFill)
            foreach (var (offset, mat, amt) in OnDeck(m))
            {
                InsertFill(m, offset, mat, amt);
                World.SetFill(o + offset, MaterialTable.Air, 0);
            }
        foreach (var c in m.Body.Cells)
        {
            if (!m.SolidAt.ContainsKey(c.Offset)) continue;
            World.SetSolid(o + c.Offset, MaterialTable.Air);
        }
        for (int i = 0; i < m.FaceState.Length; i++)
        {
            if (m.FaceState[i] != Mover.Owned) continue;
            var f = m.Body.Faces[i];
            m.FaceState[i] = Mover.Whole;
            // A wall between two cabins stays with the one that stays.
            if (SharesFace(m, new FaceRef(o + f.Offset, f.Axis), out int shared) is { } other)
            {
                other.FaceState[shared] = Mover.Owned;
                World.SetFace(o + f.Offset, f.Axis, other.Body.Faces[shared].Material);
            }
            else World.SetFace(o + f.Offset, f.Axis, MaterialTable.Air);
        }
        m.InGrid = false;
    }

    private void TryDock(Mover m)
    {
        LetGoOfPushed(m);
        var o = m.Points[m.At].Cell;
        PickUp(m, o);
        if (Jammed(m, o) is { } block)
        {
            Hold(m, block, crush: block.Kind == MoverObstacle.Agent && Crushes(m.Spec.OnAgent) || block.Kind == MoverObstacle.Entity && Crushes(m.Spec.OnEntity));
            m.Retry = RetryTicks;
            return;
        }
        PutIntoGrid(m);
        m.Requests.Remove(m.At);
        m.Wait = m.WaitAt(m.At);
        m.Hold = m.Retry = 0;
        if (m.Hoist == null) m.CrushWait = 0; // (one on a rope counts on: a brake may have brought it here)
        m.BlockedBy = null;
        Note(m, MoverEventKind.Arrived, m.Points[m.At].Stop);
    }

    /// <summary>Something the game put where the body is about to become solid.</summary>
    private MoverBlock? Jammed(Mover m, Int3 o)
    {
        _with.Clear();
        foreach (var t in m.Entities) _with.Add(t.Id);
        if (InPlaceOfAnother(m, o) is { } taken) return taken;
        foreach (var c in m.Body.Cells)
        {
            if (!m.SolidAt.ContainsKey(c.Offset)) continue;
            var at = o + c.Offset;
            if (World.GetSolid(at) != MaterialTable.Air) return new MoverBlock(MoverObstacle.Solid, at);
            if (OtherMover(m, at) is { } other) return other;
            foreach (var e in World.Entities.At(at))
                if (!_with.Contains(e.Id) && e.Def.BlocksMovement && !e.Def.FaceMounted) return new MoverBlock(MoverObstacle.Entity, at, EntityId: e.Id);
            if (c.Shape != CellShape.Full) continue;
            foreach (var a in _sim.Agents)
                if (Touches(a, at) && !m.Agents.Exists(t => t.Id == a.Id)) return new MoverBlock(MoverObstacle.Agent, at, a.Id);
        }
        return null;
    }

    private void PutIntoGrid(Mover m)
    {
        SetClaims(m, claimed: false);
        var o = m.Points[m.At].Cell;
        m.Offset = 0;
        m.Velocity = 0;
        m.Docking = false;
        List<(Int3, ushort, byte)>? displaced = null;
        foreach (var c in m.Body.Cells)
        {
            if (!m.SolidAt.ContainsKey(c.Offset)) continue;
            var at = o + c.Offset;
            var (mat, amt) = World.GetFill(at);
            if (amt > 0 && c.Shape == CellShape.Full)
            {
                (displaced ??= new()).Add((at, mat, amt)); // only if the game filled a claimed cell itself
                World.SetFill(at, MaterialTable.Air, 0);
            }
            World.SetSolid(at, c.Material, c.Shape);
        }
        for (int i = 0; i < m.FaceState.Length; i++)
        {
            if (m.FaceState[i] == Mover.Broken) continue;
            var f = m.Body.Faces[i];
            if (World.GetFace(o + f.Offset, f.Axis) != MaterialTable.Air) { m.FaceState[i] = Mover.Whole; continue; }
            World.SetFace(o + f.Offset, f.Axis, f.Material);
            m.FaceState[i] = Mover.Owned;
        }
        m.InGrid = true;
        SetDeck(m, true);
        foreach (var (offset, mat, amt) in m.Fill) PutFill(o + offset, mat, amt);
        if (m.Fill.Count > 0) m.Version++;
        m.Fill.Clear();
        if (displaced != null)
            foreach (var (at, mat, amt) in displaced)
            {
                var top = at;
                while (World.IsFullSolid(top)) top += Int3.Up;
                PutFill(top, mat, amt);
            }
        m.Entities.Clear();
        Carry(m);
    }
}
