namespace Sim;

/// <summary>How somebody leaps over a cell (<see cref="Agent.Leap"/>). What cannot be is refused when it is set.</summary>
public sealed record LeapRules
{
    private readonly int _points = 6;
    private readonly float _cost = 4;
    private readonly double _seconds = 0.6, _height = 0.35, _loudness = 2;

    /// <summary>Action points for a leap in turn mode, whatever lies where it ends. (Walking two cells costs 4.)</summary>
    public int Points { get => _points; init => _points = value is >= 1 and <= 10_000 ? value : throw Bad(nameof(Points), value, "1 to 10,000"); }
    /// <summary>What it counts for when a way is chosen in real time, in cells of walking: the higher, the longer a way round is preferred.</summary>
    public float Cost { get => _cost; init => _cost = value is >= 3 and <= Ways.Most ? value : throw Bad(nameof(Cost), value, "3 to 10,000"); }
    /// <summary>How long it takes, at whatever pace they walk.</summary>
    public double Seconds { get => _seconds; init => _seconds = value is >= 0.2 and <= 10 ? value : throw Bad(nameof(Seconds), value, "0.2 to 10"); }
    /// <summary>How far they rise above the straight line, in metres.</summary>
    public double Height { get => _height; init => _height = value is >= 0 and <= 0.5 ? value : throw Bad(nameof(Height), value, "0 to 0.5"); }
    /// <summary>How loud they land, as a factor on their footsteps.</summary>
    public double Loudness { get => _loudness; init => _loudness = Agent.Factor(value, nameof(Loudness)); }

    private static ArgumentOutOfRangeException Bad(string name, object value, string range) => new(name, value, $"Must be {range}");
}

/// <summary>A leap somebody is in the middle of. Where they are is in <see cref="Agent.X"/>, <see cref="Agent.Y"/> and <see cref="Agent.Z"/>, as always.</summary>
/// <param name="From">The cell leapt from; they count as being in it until half way.</param>
/// <param name="Over">The cell crossed.</param>
/// <param name="To">The cell they want to land in.</param>
/// <param name="FromY">The height of their feet when they set out.</param>
/// <param name="Seconds">How long they have been in the air.</param>
/// <param name="Rules">How they leapt, whatever has been set since.</param>
public readonly record struct LeapInProgress(Int3 From, Int3 Over, Int3 To, double FromY, double Seconds, LeapRules Rules)
{
    /// <summary>0 when they set out, 1 when they land.</summary>
    public double Progress => Math.Min(1, Seconds / Rules.Seconds);
}

public static partial class Nav
{
    /// <summary>Where a leap may end, seen from where it begins.</summary>
    internal static readonly Int3[] Leaps =
    {
        new(2, 0, 0), new(-2, 0, 0), new(0, 0, 2), new(0, 0, -2),
        new(2, 1, 0), new(-2, 1, 0), new(0, 1, 2), new(0, 1, -2),
        new(2, -1, 0), new(-2, -1, 0), new(0, -1, 2), new(0, -1, -2),
    };

    /// <summary>With more than this in a cell, in 1/255 of it, nobody leaps out of it or over it.</summary>
    private const int MostFillToLeap = 127;

    /// <summary>Is a step of a way from one cell to the next a leap over the one between them?</summary>
    public static bool IsLeap(Int3 from, Int3 to)
    {
        long dx = Math.Abs((long)to.X - from.X), dy = Math.Abs((long)to.Y - from.Y), dz = Math.Abs((long)to.Z - from.Z);
        return dy <= 1 && (dx == 2 && dz == 0 || dx == 0 && dz == 2);
    }

    /// <summary><see cref="CanStep"/>, or a leap for somebody who can (<see cref="Agent.Leap"/>).</summary>
    internal static bool CanGo(World w, Int3 a, Int3 b, int wadeBonus, Agent mover) =>
        IsLeap(a, b) ? mover.Leap != null && CanLeap(w, a, b, wadeBonus: wadeBonus, mover: mover) : CanStep(w, a, b, wadeBonus: wadeBonus, mover: mover);

    /// <summary>
    /// Can one leap from a cell to one two cells further, straight on, over what is between? The body has to pass above it, with no
    /// wall and nothing shut or standing in the way; what is below does not matter. Up or down as far as two steps of a stair go.
    /// The room above the head is that at half way; where the ends differ in height, a head may brush an edge by some centimetres on the arc.
    ///
    /// One with a body of its own (<see cref="AgentBody"/>) leaps where people can, but neither to nor over what it does not go into
    /// (<see cref="Bars"/>). One that floats does not leap: nothing there is a gap to it.
    /// </summary>
    public static bool CanLeap(World w, Int3 a, Int3 b, bool ignoreFill = false, int wadeBonus = 0, Agent? mover = null)
    {
        if (mover?.OffTheGround == true) return false;
        if (!IsLeap(a, b) || !IsStandable(w, a, ignoreFill: true) || !IsStandable(w, b, ignoreFill, wadeBonus)) return false;
        if (w.Climbs != null && (IsPerch(w, a) || IsPerch(w, b))) return false;
        if (!ignoreFill && w.GetFill(a).Amt > MostFillToLeap) return false;
        float from = FeetHeight(w, a), to = FeetHeight(w, b);
        if (Math.Abs(to - from) > 2 * MaxStep + 0.001f) return false;
        var over = Over(a, b, from, to, out int high);
        // Whoever goes up or down has to clear what is above the lower end as well.
        var lower = from <= to ? a : b;
        for (int y = lower.Y + 1; y <= high; y++)
            if (!BodyFits(w, lower with { Y = y })) return false;
        return PassesOver(w, a, over, from, to, ignoreFill) && PassesInto(w, over, b, over.Y, high)
            && !Bars(w, a, b, over, from, to, mover);
    }

    /// <summary>Is there something on a leap that keeps this body from it: what stops it, where it ends, between, or on a threshold; light, or what it is bound to?</summary>
    internal static bool Bars(World w, Int3 a, Int3 b, Int3 over, float from, float to, Agent? mover)
    {
        if (mover?.Spirit is not { } s) return false;
        int high = (int)MathF.Floor((from + to) / 2 + 1.99f);
        if (s.BarredFrom(w, b) || s.BarredFrom(w, over) || s.Refuses(a, b) || s.Refuses(a, over)) return true;
        for (int y = over.Y; y < high; y++) // (each looks at two levels)
            if (s.BarredBetween(w, a with { Y = y }, over with { Y = y }) || s.BarredBetween(w, over with { Y = y }, b with { Y = y })) return true;
        return false;
    }

    /// <summary>The cell between the ends of a leap, on the level the feet are on half way, and the highest level the body reaches into there.</summary>
    internal static Int3 Over(Int3 a, Int3 b, float from, float to, out int high)
    {
        float feet = (from + to) / 2;
        high = (int)MathF.Floor(feet + 1.99f);
        return new(a.X + (b.X - a.X) / 2, (int)MathF.Floor(feet + 0.001f), a.Z + (b.Z - a.Z) / 2);
    }

    /// <summary>The first half: out of the one cell and above the other.</summary>
    internal static bool PassesOver(World w, Int3 a, Int3 over, float from, float to, bool ignoreFill = false)
    {
        float feet = (from + to) / 2;
        int high = (int)MathF.Floor(feet + 1.99f);
        // A half block just under the feet is in nobody's way.
        if (w.GetSolid(over) != MaterialTable.Air && !(IsSlab(w, over) && feet >= over.Y + 0.499f)) return false;
        if (w.Blockers is { } blockers && blockers.BlocksCellMovement(over)) return false;
        if (!ignoreFill && w.GetFill(over).Amt > MostFillToLeap) return false;
        for (int y = over.Y + 1; y <= high; y++)
            if (!BodyFits(w, over with { Y = y }) || !ignoreFill && w.GetFill(over with { Y = y }).Amt > 0) return false;
        return PassesInto(w, a, over, over.Y, high);
    }

    /// <summary>Is there room for a body in a cell? What it would stand on does not matter, nor does snow or water.</summary>
    internal static bool HasRoom(World w, Int3 c) =>
        !w.IsFullSolid(c) && !(w.Blockers is { } blockers && blockers.BlocksCellMovement(c)) && BodyFits(w, c + Int3.Up)
        && (!IsSlab(w, c) || BodyFits(w, c + Int3.Up + Int3.Up));

    /// <summary>The second half: does the body still get into the cell it is to land in? Whether there is a floor is another matter.</summary>
    internal static bool PassesDown(World w, Int3 over, Int3 b) =>
        !w.IsFullSolid(b) && !(w.Blockers is { } blockers && blockers.BlocksCellMovement(b)) && BodyFits(w, b + Int3.Up)
        && PassesInto(w, over, b, Math.Max(over.Y, b.Y), Math.Max(over.Y, b.Y) + 1);

    /// <summary>Nothing on the faces between two columns side by side, from one level to another.</summary>
    private static bool PassesInto(World w, Int3 a, Int3 b, int low, int high)
    {
        var axis = a.X != b.X ? Axis.X : Axis.Z;
        for (int y = low; y <= high; y++)
        {
            if (w.WallBetween(new Int3(a.X, y, a.Z), new Int3(b.X, y, b.Z))) return false;
            if (w.Blockers != null && w.Entities.FaceBlocksMovement(new Int3(Math.Max(a.X, b.X), y, Math.Max(a.Z, b.Z)), axis)) return false;
        }
        return true;
    }
}

public sealed partial class Simulation
{
    /// <summary>Somebody has landed after a leap, with the cells it went from and to. They may be on their way on already.</summary>
    public event Action<Agent, Int3, Int3>? Leapt;

    /// <summary>
    /// A tick of a leap, or the beginning of one. False if there is none after all, and no time has passed.
    ///
    /// In the air nobody can turn round. If something comes in the way of the first half they come down where they
    /// were; if the far side is shut, in the gap, or where they were if that is shut too. If it is only the floor that is gone there, they get there and fall (<see cref="FallSim"/>).
    /// </summary>
    private bool StepLeap(Agent agent, Int3 target)
    {
        if (agent.InLeap is not { } leap)
        {
            if (!(agent.Speed > 0)) return true;
            if (!InMiddleOfCell(agent))
            {
                // Thrown out of its step before: first back to where one can leap from.
                double dx = agent.Cell.X + 0.5 - agent.X, dz = agent.Cell.Z + 0.5 - agent.Z, far = Math.Sqrt(dx * dx + dz * dz), step = agent.Speed * TickSeconds;
                if (far > step) (agent.X, agent.Z) = (agent.X + dx * step / far, agent.Z + dz * step / far);
                else Place(agent, agent.Cell);
                return true;
            }
            if (!Nav.CanGo(World, agent.Cell, target, agent.WadeBonus, agent))
            {
                GoAnotherWay(agent);
                return false;
            }
            float from = Nav.FeetHeight(World, agent.Cell);
            leap = new(agent.Cell, Nav.Over(agent.Cell, target, from, Nav.FeetHeight(World, target), out _), target, from, 0, agent.Leap!);
            agent.Facing = Math.Atan2(target.X - agent.Cell.X, target.Z - agent.Cell.Z);
        }

        leap = leap with { Seconds = leap.Seconds + TickSeconds };
        double t = leap.Progress;
        float feet = Nav.FeetHeight(World, target);
        if (t < 0.5 && (!Nav.PassesOver(World, leap.From, leap.Over, (float)leap.FromY, feet) || Nav.Bars(World, leap.From, leap.To, leap.Over, (float)leap.FromY, feet, agent)))
        {
            agent.InLeap = null;
            TurnBack(agent);
            return true;
        }
        if (t is >= 0.5 and < 0.75 && !Nav.PassesDown(World, leap.Over, leap.To))
        {
            agent.InLeap = null;
            // Down into the gap; if that is shut as well, back to where they came from. If all of it is, they stay where they are.
            if (Nav.HasRoom(World, leap.Over)) agent.Cell = leap.Over;
            else Place(agent, Nav.HasRoom(World, leap.From) ? leap.From : leap.To);
            TurnBack(agent);
            return true;
        }

        agent.X = leap.From.X + 0.5 + (leap.To.X - leap.From.X) * t;
        agent.Z = leap.From.Z + 0.5 + (leap.To.Z - leap.From.Z) * t;
        agent.Y = leap.FromY + (feet - leap.FromY) * t + 4 * leap.Rules.Height * t * (1 - t);
        agent.Cell = t < 0.5 ? leap.From : leap.To;
        if (t < 1)
        {
            agent.InLeap = leap;
            return true;
        }

        agent.InLeap = null;
        Place(agent, leap.To);
        bool landed = Nav.IsStandable(World, leap.To, ignoreFill: true);
        int loads = World.LoadCount;
        Advance(agent);
        if (!landed || World.LoadCount != loads || agent.Gone) return true;
        _npcs?.Landed(agent, leap.Rules.Loudness);
        if (World.LoadCount == loads) using (World.Telling()) Leapt?.Invoke(agent, leap.From, leap.To);
        return true;
    }

    private const string LeapsKey = "simulation.leaps";

    private void AttachLeaps()
    {
        World.Reloaded += () =>
        {
            foreach (var a in _agents) (a.Leap, a.InLeap) = (null, null);
        };
        World.AttachOptionalState(LeapsKey, 1,
            w =>
            {
                int count = 0;
                foreach (var a in _agents) if (a.Leap != null || a.InLeap != null) count++;
                if (count == 0) return;
                w.Write(count);
                foreach (var a in _agents)
                {
                    if (a.Leap == null && a.InLeap == null) continue;
                    w.Write(a.Id);
                    w.Write((byte)((a.Leap != null ? 1 : 0) | (a.InLeap != null ? 2 : 0)));
                    if (a.Leap != null) WriteRules(w, a.Leap);
                    if (a.InLeap is not { } leap) continue;
                    WriteRules(w, leap.Rules);
                    Write(w, leap.From);
                    Write(w, leap.Over);
                    Write(w, leap.To);
                    w.Write(leap.FromY);
                    w.Write(leap.Seconds);
                }
            },
            (r, _) =>
            {
                var read = new List<(int Agent, LeapRules? Rules, LeapInProgress? Leap)>();
                for (int n = ReadCount(r, 1); n > 0; n--)
                {
                    int id = r.ReadInt32();
                    int flags = r.ReadByte();
                    if (id < 0 || read.Count > 0 && id <= read[^1].Agent || flags is < 1 or > 3) throw Damaged("who can leap");
                    var rules = (flags & 1) != 0 ? ReadRules(r) : null;
                    LeapInProgress? leap = null;
                    if ((flags & 2) != 0)
                    {
                        var how = ReadRules(r);
                        var going = new LeapInProgress(ReadInt3(r), ReadInt3(r), ReadInt3(r), r.ReadDouble(), r.ReadDouble(), how);
                        if (!Nav.IsLeap(going.From, going.To) || going.Over != Nav.Over(going.From, going.To, 0, 0, out _) with { Y = going.Over.Y } || Math.Abs((long)going.Over.Y - going.From.Y) > 1
                            || !(going.FromY >= going.From.Y && going.FromY < going.From.Y + 1.0) || !(going.Seconds > 0 && going.Seconds < how.Seconds)) throw Damaged("a leap");
                        leap = going;
                    }
                    read.Add((id, rules, leap));
                }
                // The agents are in place by now: their key comes first.
                return () =>
                {
                    foreach (var (id, rules, leap) in read)
                    {
                        if (AgentById(id) is not { } agent) continue;
                        agent.Leap = rules;
                        if (leap is { } going && agent.Path is { } path && path[agent.Next] == going.To && (agent.Cell == going.From || agent.Cell == going.To)) agent.InLeap = going;
                    }
                };
            });

        static void WriteRules(BinaryWriter w, LeapRules rules)
        {
            w.Write(rules.Points); w.Write(rules.Cost); w.Write(rules.Seconds); w.Write(rules.Height); w.Write(rules.Loudness);
        }

        static LeapRules ReadRules(BinaryReader r)
        {
            try { return new LeapRules { Points = r.ReadInt32(), Cost = r.ReadSingle(), Seconds = r.ReadDouble(), Height = r.ReadDouble(), Loudness = r.ReadDouble() }; }
            catch (ArgumentOutOfRangeException) { throw Damaged("how somebody leaps"); }
        }
    }
}
