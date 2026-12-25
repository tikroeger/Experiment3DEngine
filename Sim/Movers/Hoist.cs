namespace Sim;

/// <summary>
/// A rope over a wheel: what hangs on it, and what turns the wheel. On the one end hangs a mover, on the other a second mover, or only a
/// counterweight, or nothing. All weights are in grams.
///
/// Without a <see cref="Node"/> the weight decides: the heavier end goes down as soon as the brake is let go, and it takes nobody's
/// calls. With one, or with a <see cref="Crank"/>, it goes where it is called, like any lift, and what has to be lifted for that is paid for by
/// the shaft, or by whoever turns the crank.
/// </summary>
/// <param name="Name">Unique among the hoists of a simulation.</param>
/// <param name="Mover">The name of a mover that is called on demand and whose path goes straight up or down.</param>
public sealed record HoistSpec(string Name, string Mover)
{
    /// <summary>1000 tonnes: no weight may be more.</summary>
    public const long MaxWeight = 1_000_000_000;
    public const int MaxSpeedPerKg = 100_000;

    /// <summary>
    /// The mover on the other end, or null. Its path is as long, each of its stops lies as far below the top as one of the first one's lies above the
    /// bottom, and there it is while the first is at that one.
    /// </summary>
    public string? Other { get; init; }
    /// <summary>What the first mover weighs itself, without what is on it.</summary>
    public long Weight { get; init; }
    /// <summary>What hangs on the other end besides what is on <see cref="Other"/>: that mover's own weight, or a counterweight.</summary>
    public long Counterweight { get; init; }
    /// <summary>By weight, nothing moves until one end is heavier than the other by more than this. A shaft has to lift as much more. 5 kg if left out.</summary>
    public long Friction { get; init; } = 5_000;
    /// <summary>By weight: for each kg beyond the friction it goes so many mm/s faster, up to the speed of the slower of the two movers.</summary>
    public int SpeedPerKg { get; init; } = 20;
    /// <summary>The name of the network node that turns the wheel (<see cref="NetworkNode.Name"/>), such as a <see cref="PlantKit.Winch"/>. Null: the weight does.</summary>
    public string? Node { get; init; }
    /// <summary>
    /// What somebody turning its crank (<see cref="HoistSim.CrankVerb"/>) lifts in a second, in grams times metres: 15,000 is a strong person, who lifts 60 kg by a
    /// metre in four seconds. 0: it has none. With a <see cref="Node"/> as well it is for when the shaft stands.
    /// </summary>
    public long Crank { get; init; }
    /// <summary>Is the brake on at the start?</summary>
    public bool Braked { get; init; }

    internal void Validate()
    {
        if (string.IsNullOrEmpty(Name) || string.IsNullOrEmpty(Mover)) throw new ArgumentException("A hoist needs a name and a mover");
        if (Other is "" || Other == Mover) throw new ArgumentException($"Hoist '{Name}': the mover on the other end has to be another one");
        if (Node is "") throw new ArgumentException($"Hoist '{Name}': a node needs a name");
        if (Weight is < 0 or > MaxWeight || Counterweight is < 0 or > MaxWeight || Friction is < 0 or > MaxWeight) throw new ArgumentException($"Hoist '{Name}': a weight out of range");
        if (Crank is < 0 or > MaxWeight) throw new ArgumentException($"Hoist '{Name}': the strength at the crank is out of range");
        if (SpeedPerKg is < 1 or > MaxSpeedPerKg) throw new ArgumentException($"Hoist '{Name}': speed out of range");
    }
}

/// <summary>What a hoist is doing; see <see cref="HoistSim.StateOf"/>.</summary>
public enum HoistState : byte
{
    /// <summary>At a stop: nobody calls it, or it is about to leave, or the heavier end is down.</summary>
    Resting,
    Moving,
    /// <summary>The brake is on.</summary>
    Braked,
    /// <summary>One of its movers was stopped with <see cref="MoverSim.Stop"/>.</summary>
    Stopped,
    /// <summary>Something is in the way of one of its movers (<see cref="Mover.BlockedBy"/>), and so both stand.</summary>
    Blocked,
    /// <summary>By weight: both ends weigh about the same.</summary>
    Balanced,
    /// <summary>It is called to where only the shaft or the crank can bring it, and nothing turns that.</summary>
    NoPower,
}

/// <summary>A hoist of a simulation. Made and commanded through <see cref="HoistSim"/>.</summary>
public sealed class Hoist
{
    private readonly HoistSim _hoists;

    internal Hoist(HoistSim hoists, HoistSpec spec)
    {
        (_hoists, Spec, Braked) = (hoists, spec, spec.Braked);
    }

    public string Name => Spec.Name;
    public HoistSpec Spec { get; }
    public Mover Mover { get; private set; } = null!;
    /// <summary>The mover on the other end, if there is one.</summary>
    public Mover? Other { get; private set; }
    /// <summary>Is the brake on? Then nothing moves. See <see cref="HoistSim.Brake"/>.</summary>
    public bool Braked { get; internal set; }
    /// <summary>Does only the weight move it? Then it takes no calls, and no way leads over it.</summary>
    public bool ByWeight => Spec is { Node: null, Crank: 0 };
    /// <summary>False once it was removed, or one of its movers.</summary>
    public bool Alive { get; internal set; } = true;

    /// <summary>Work the shaft or the crank has done and that is not used up yet, in grams times units of position.</summary>
    internal long Paid;
    /// <summary>How fast that lets it go up until the networks step again, in units per tick.</summary>
    internal long Pace;
    /// <summary>The same for what was done at the crank. It holds until that is used up.</summary>
    internal long HandPace;
    /// <summary>The node it has last been turned by, -1 for none, and how many of its cycles are counted.</summary>
    internal int NodeId = -1;
    internal long Seen;
    /// <summary>For how many steps of the world there still counts as being power on the wire. Set in the step only, so that nobody who asks changes anything.</summary>
    internal int PowerLasts;
    /// <summary>How many steps ago there last was some. That is kept while the winch is off or its wire cut, so that it goes on as before when it is not.</summary>
    internal int Without = HoistSim.MostPowerLasts;
    /// <summary>How many steps the slowest of those that fed the wire then takes from one cycle to the next.</summary>
    internal int Every;
    /// <summary>For how many ticks without power what is in the way still counts.</summary>
    internal int BlockLasts;

    /// <summary>Which stop of the other mover goes with one of the first, and the other way round; -1 for a point that is no stop.</summary>
    private int[] _there = Array.Empty<int>(), _back = Array.Empty<int>();

    internal bool Linked => Mover != null;

    internal void Link(Mover mover, Mover? other)
    {
        (Mover, Other) = (mover, other);
        mover.Hoist = this;
        if (other == null) return;
        other.Hoist = this;
        _there = Matching(mover, other);
        _back = Matching(other, mover);
    }

    internal void Unlink()
    {
        Alive = false;
        if (Mover != null) Mover.Hoist = null;
        if (Other != null) Other.Hoist = null;
    }

    /// <summary>The one of the two that has its turn first.</summary>
    internal Mover First => Other is { } other && other.Id < Mover.Id ? other : Mover;
    internal Mover? OtherOf(Mover m) => m == Mover ? Other : Mover;

    /// <summary>Neither braked nor stopped.</summary>
    internal bool Loose => !Braked && Mover.Running && Other is not { Running: false };

    /// <summary>In units per tick.</summary>
    internal long TopSpeed => Math.Min(Mover.Speed, Other?.Speed ?? int.MaxValue) * 60L;

    /// <summary>At a stop, and nothing to do there.</summary>
    internal bool AtRest => Mover is { InGrid: true, Wait: 0 } && Other is null or { InGrid: true, Wait: 0 } && (Braked || !ByWeight && Mover.Requests.Count == 0);

    // ---- paths ----

    private static int Lowest(Mover m) => Math.Min(m.Points[0].Cell.Y, m.Points[^1].Cell.Y);
    private static int Length(Mover m) => Math.Abs(m.Points[^1].Cell.Y - m.Points[0].Cell.Y);
    /// <summary>Which way through its points leads up.</summary>
    internal static int UpIn(Mover m) => Math.Sign(m.Points[^1].Cell.Y - m.Points[0].Cell.Y);
    /// <summary>How high it is above the bottom of its path, in units.</summary>
    internal static long Height(Mover m) => m.Position.Y - Lowest(m) * Mover.UnitsPerCell;

    private static int[] Matching(Mover m, Mover other)
    {
        var to = new int[m.Points.Count];
        for (int i = 0; i < to.Length; i++)
        {
            to[i] = -1;
            if (!m.Points[i].IsStop) continue;
            int y = Lowest(other) + Length(m) - (m.Points[i].Cell.Y - Lowest(m));
            for (int k = 0; k < other.Points.Count; k++)
                if (other.Points[k].IsStop && other.Points[k].Cell.Y == y) to[i] = k;
        }
        return to;
    }

    /// <summary>Why these movers cannot hang on one rope as they are, or null if they can.</summary>
    internal static string? Unfit(Mover mover, Mover? other)
    {
        if ((Straight(mover) ?? (other != null ? Straight(other) : null)) is { } crooked) return crooked;
        if (other == null) return null;
        if (Length(mover) != Length(other)) return $"the paths of '{mover.Name}' and '{other.Name}' are not equally long";
        if (Matching(mover, other).Where((k, i) => k < 0 && mover.Points[i].IsStop).Any() || Matching(other, mover).Where((k, i) => k < 0 && other.Points[i].IsStop).Any())
            return $"'{mover.Name}' and '{other.Name}' have no stops that go together";
        if (Height(mover) + Height(other) != Length(mover) * Mover.UnitsPerCell) return $"'{other.Name}' is not as far below the top as '{mover.Name}' is above the bottom";
        return null;

        static string? Straight(Mover m)
        {
            if (m.Spec.Schedule != MoverSchedule.OnDemand) return $"'{m.Name}' goes by a schedule";
            int up = UpIn(m);
            for (int i = 1; i < m.Points.Count; i++)
                if (Mover.Unit(m.Points[i - 1].Cell, m.Points[i].Cell) != new Int3(0, up, 0) || up == 0) return $"the path of '{m.Name}' does not go straight up or down";
            return m.Points.Count < 2 ? $"'{m.Name}' goes nowhere" : null;
        }
    }

    // ---- calls ----
    //
    // Both movers always have the same calls, each to its own stops. So each is under way to somewhere by its own account
    // too, and goes on by itself when the rope is taken off.
    //
    // At a stop the one may have its place there while the other has not: something stands where that belongs, or it was turned
    // round there. A call to this very stop then means nothing to the first, and the second keeps it. That does not count as a
    // difference, and is made up for when they leave.

    /// <summary>The other mover gets the calls this one has.</summary>
    internal void CallOther(Mover m)
    {
        if (OtherOf(m) is not { } other) return;
        var to = m == Mover ? _there : _back;
        other.Requests.Clear();
        if (other.Docking) other.Requests.Add(other.At); // it is there but for what stands in its place
        foreach (int k in m.Requests)
            if (!(other.InGrid && other.At == to[k]) && !other.Requests.Contains(to[k])) other.Requests.Add(to[k]);
    }

    /// <summary>They have both left a stop: what only one of them was called to there, both are.</summary>
    internal void AgreeOnCalls()
    {
        if (Other is not { } other) return;
        foreach (int k in other.Requests)
            if (!Mover.Requests.Contains(_back[k])) Mover.Requests.Add(_back[k]);
        CallOther(Mover);
    }

    /// <summary>Do both have the same calls? (One that has its place at the stop already has forgotten that call.)</summary>
    internal bool SameCalls()
    {
        if (Other is not { } other) return true;
        var a = Mover.Requests.Where(k => k != Mover.At || Mover.Offset != 0).Select(k => _there[k]);
        return a.SequenceEqual(other.Requests.Where(k => k != other.At || other.Offset != 0));
    }

    /// <summary>By weight: under way to the end where the weight takes it.</summary>
    internal void SendTo(int point)
    {
        if (Mover.Requests.Count == 1 && Mover.Requests[0] == point) return;
        Mover.Requests.Clear();
        Mover.Requests.Add(point);
        CallOther(Mover);
    }

    /// <summary>Which way the first mover has to go for the next call: 1 up, -1 down, 0 if there is none or it is there.</summary>
    internal int WayToCall()
    {
        foreach (int k in Mover.Requests)
            if (!Mover.InGrid || k != Mover.At) return WayTo(Mover, k);
        return 0;
    }

    internal static int WayTo(Mover m, int point) => Math.Sign(m.Points[point].Cell.Y * Mover.UnitsPerCell - m.Position.Y);

    // ---- what a lift is asked ----

    /// <summary>Can it come to a stop now, for somebody who calls it?</summary>
    internal bool Comes(Mover m, string stop) => !ByWeight && Loose && m.StopIndex(stop) is >= 0 and var k && _hoists.CanGo(this, Of(m, WayTo(m, k)), 0);

    /// <summary>Can it come to one stop now and take somebody on to another?</summary>
    internal bool Takes(Mover m, Agent agent, int from, int to)
    {
        if (ByWeight || !Loose || !_hoists.CanGo(this, Of(m, WayTo(m, from)), 0)) return false;
        long more = m.Agents.Exists(t => t.Id == agent.Id) ? 0 : _hoists.GramsOf(agent);
        return _hoists.CanGo(this, Of(m, Math.Sign(m.Points[to].Cell.Y - m.Points[from].Cell.Y)), Of(m, 1) * more);
    }

    private int Of(Mover m, int way) => m == Mover ? way : -way;

    public override string ToString() => Name;
}
