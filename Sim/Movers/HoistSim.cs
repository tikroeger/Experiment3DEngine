namespace Sim;

// Hoists: movers that hang on a rope over a wheel. What they are is in Hoist.cs; MoverSim moves
// them (MoverSim.Hoists.cs), both ends in one go, and asks here before every tick which way and how
// fast. Everything is counted in whole numbers: weights in grams, ways in units of position, and
// so the work a shaft has to do in grams times units.
//
// Power. After every step of the networks the hoist counts what its node has got (Seen) and has
// so much more work paid for (Paid); each unit of the way up takes its share of that. It asks
// for what keeps about three steps' worth in hand, only while it is called to somewhere it has to be
// lifted to, and goes no faster than what it has got lets it. So all that the shaft has given
// is in what was lifted, or still in Paid.
public sealed class HoistSim
{
    public const string SystemName = "hoists";
    /// <summary>In <see cref="StepPhase.AfterWorld"/>: when the networks have stepped and told of it and ice has formed, before the machines.</summary>
    public const int SystemOrder = -5;

    /// <summary>
    /// The verb for the lever of a brake: lets it go if it is on, and puts it on if it is not. The entity type or the instance says in the value "hoist"
    /// which hoist it belongs to. A game may set terms for it (<see cref="VerbTerms"/>) or register its own handler, as for every verb.
    /// </summary>
    public const string BrakeVerb = "brake";

    /// <summary>
    /// The verb for a crank (<see cref="HoistSpec.Crank"/>): somebody stands there and turns it until the hoist is where it is to go, the slower the heavier. As for
    /// <see cref="BrakeVerb"/> the entity says in "hoist" which one, and may say in "stop" where to (a stop of <see cref="Hoist.Mover"/>); without that
    /// it is where the hoist was called to, or else its next stop. Each go does as much as the seconds of the verb on the entity's type
    /// are worth; terms (<see cref="VerbTerms.Cost"/>) that make it quicker for somebody make them stronger. Where nothing has to be lifted one go lets the cage run.
    /// </summary>
    public const string CrankVerb = "crank";

    /// <summary>What a unit of rotation (or of power) lifts, in grams times metres: 30 kg by a metre. A unit a step is 3 kW.</summary>
    public const long UnitLifts = 30_000;
    private const long UnitWork = UnitLifts * Mover.UnitsPerCell;
    private const long MaxPaid = 1L << 60;
    /// <summary>No difference in weight counts for more: 10,000 tonnes.</summary>
    private const long MostHeavy = 10 * HoistSpec.MaxWeight;
    /// <summary>So many steps' worth of work it keeps in hand while it is lifted.</summary>
    private const int InHand = 3;

    private readonly Simulation _sim;
    private readonly SortedDictionary<string, Hoist> _hoists = new(StringComparer.Ordinal);

    internal HoistSim(Simulation sim)
    {
        _sim = sim;
        sim.World.Reloaded += Reset;
        if (sim.Verbs.Find(new EntityDef(""), BrakeVerb) == null)
            sim.Verbs.BuiltIn(BrakeVerb, static (s, _, lever, _) => LeverOf(s, lever) != null ? Reason.None : Reason.OutOfService, static (s, _, lever, _) =>
            {
                if (LeverOf(s, lever) is { } hoist) s.Hoists.SetBrake(hoist, !hoist.Braked);
            });
        if (sim.Verbs.Find(new EntityDef(""), CrankVerb) == null)
            sim.Verbs.BuiltIn(CrankVerb, static (s, agent, crank, _) => s.Hoists.WhyNoCrank(agent, crank), static (s, agent, crank, _) => s.Hoists.TurnCrank(agent, crank));
    }

    internal void Attach() => _sim.World.AttachOptionalState(StateKey, StateVersion, w => { if (_hoists.Count > 0) Save(w); }, Prepare);

    private static Hoist? LeverOf(Simulation sim, Entity lever) => NamedData.Named(lever.Get("hoist").AsText, sim.Hoists.Find);

    /// <summary>Every hoist, in order of name.</summary>
    public IReadOnlyCollection<Hoist> All => _hoists.Values;
    public int Count => _hoists.Count;
    public Hoist? Find(string name) => _hoists.GetValueOrDefault(name);

    // ---- adding and removing ----

    /// <summary>
    /// Hangs movers that are there already on a rope. They have to stand at stops that go together (see <see cref="HoistSpec.Other"/>). Throws if the spec
    /// makes no sense, the name is taken, or the movers do not fit; that changes nothing.
    /// </summary>
    public Hoist Add(HoistSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        spec.Validate();
        if (_hoists.ContainsKey(spec.Name)) throw new ArgumentException($"A hoist named '{spec.Name}' already exists");
        if (spec.Node != null && _hoists.Values.Any(h => h.Spec.Node == spec.Node)) throw new ArgumentException($"Hoist '{spec.Name}': the node '{spec.Node}' turns another one");
        var mover = Free(spec.Mover);
        var other = spec.Other != null ? Free(spec.Other) : null;
        if (Hoist.Unfit(mover, other) is { } why) throw new ArgumentException($"Hoist '{spec.Name}': {why}");
        var hoist = new Hoist(this, spec);
        hoist.Link(mover, other);
        if (hoist.ByWeight) mover.Requests.Clear();
        hoist.CallOther(mover);
        _hoists.Add(spec.Name, hoist);
        return hoist;

        Mover Free(string name)
        {
            if (_sim.Movers.Find(name) is not { } m) throw new ArgumentException($"Hoist '{spec.Name}': there is no mover '{name}'");
            if (m.Hoist != null) throw new ArgumentException($"Hoist '{spec.Name}': '{name}' hangs on '{m.Hoist.Name}' already");
            return m.InGrid ? m : throw new ArgumentException($"Hoist '{spec.Name}': '{name}' is not at a stop");
        }
    }

    /// <summary>Takes the rope off. The movers stay and go by themselves from now on, as any that is called on demand; one between two stops goes on to where it was going.</summary>
    public bool Remove(Hoist hoist)
    {
        if (!hoist.Alive || Find(hoist.Name) != hoist) return false;
        if (hoist.Spec.Node is { } name && _sim.NetworksIfAny?.FindNode(name) is { } node) node.Throttle = 0;
        _hoists.Remove(hoist.Name);
        hoist.Unlink();
        return true;
    }

    /// <summary>A mover is taken out: its rope goes with it.</summary>
    internal void Lose(Mover m)
    {
        if (m.Hoist is { } hoist) Remove(hoist);
    }

    // ---- the brake ----

    /// <summary>Puts the brake on: both ends stand at once, wherever they are, and nobody can get on or off between two stops. False if it is on.</summary>
    public bool Brake(Hoist hoist) => SetBrake(hoist, true);

    /// <summary>Lets the brake go. False if it is not on.</summary>
    public bool Release(Hoist hoist) => SetBrake(hoist, false);

    private bool SetBrake(Hoist hoist, bool on)
    {
        if (!hoist.Alive || hoist.Braked == on) return false;
        hoist.Braked = on;
        if (!on || !hoist.Linked) return true;
        hoist.Mover.Velocity = 0;
        hoist.Mover.BlockedBy = null;
        if (hoist.Other is not { } other) return true;
        other.Velocity = 0;
        other.BlockedBy = null;
        return true;
    }

    // ---- the crank ----

    /// <summary>What was done at the crank and not used is worth no more than so many goes: whoever turns it with the cage held up does not store anything.</summary>
    private const int GoesInHand = 2;

    /// <summary>Has whoever is at it brought the hoist there?</summary>
    private static bool Brought(Hoist h, Agent agent, Entity crank) => agent.Work is { UnitsDone: > 0 } job && job.Target.Entity == crank && h.WayToCall() == 0;

    private Reason WhyNoCrank(Agent agent, Entity crank)
    {
        if (LeverOf(_sim, crank) is not { Linked: true, Spec.Crank: > 0 } h || !h.Loose) return Reason.OutOfService;
        if (Brought(h, agent, crank)) return Reason.None;
        if (h.Pace > 0 && h.HandPace == 0) return Reason.NothingToDo; // it goes on what the shaft gave
        if (CrankedTo(h, crank) is not { } to) return Reason.OutOfService;
        if (h.Mover.InGrid && h.Mover.At == to) return Reason.AlreadyDone;
        return _sim.InTurns(agent) && h.Paid > 0 && StateOf(h) == HoistState.Blocked ? Reason.Occupied : Reason.None; // (in real time one waits)
    }

    /// <summary>Which stop of its mover somebody at the crank brings it to; null if that is none of its stops.</summary>
    private static int? CrankedTo(Hoist h, Entity crank)
    {
        var m = h.Mover;
        if (crank.Get("stop").AsText is { Length: > 0 } stop) return m.StopIndex(stop) is >= 0 and var k ? k : null;
        if (h.WayToCall() != 0) return m.Requests.Find(k => !m.InGrid || k != m.At);
        for (int k = 1; k <= m.Points.Count; k++)
            if (m.Points[(m.At + k) % m.Points.Count].IsStop) return (m.At + k) % m.Points.Count;
        return null;
    }

    private void TurnCrank(Agent agent, Entity crank)
    {
        if (LeverOf(_sim, crank) is not { } h || Brought(h, agent, crank) || CrankedTo(h, crank) is not { } to) return;
        if (h.WayToCall() == 0 || crank.Get("stop").AsText.Length > 0) h.SendTo(to); // otherwise it is on its way there
        long lift = Lift(h, Difference(h), h.WayToCall());
        if (lift == 0) return; // it runs down by itself
        long ticks = Math.Clamp((long)Math.Round((crank.Def.Verb(CrankVerb)?.Seconds ?? 0) * 60), 1, 3600);
        long go = h.Spec.Crank * ticks / 60 * Mover.UnitsPerCell;
        h.Paid = Math.Max(h.Paid, Math.Min(h.Paid + go, GoesInHand * go));
        // Used evenly until the next go is done, and a little longer, so that the cage does not stand in between.
        long lasts = Math.Max(1, (long)Math.Ceiling((agent.Work?.Cost?.Seconds is > 0 and < 60 and var s ? s : ticks / 60.0) * 60)) + 2;
        h.HandPace = Math.Clamp(h.Paid / lift / lasts, 1, h.TopSpeed);
        _sim.GoOn();
    }

    // ---- weights ----

    /// <summary>By how many grams the end of <see cref="Hoist.Mover"/> is heavier than the other, with all that is on them; less than 0 if it is lighter.</summary>
    public long Difference(Hoist hoist) => Math.Clamp(
        hoist.Spec.Weight + _sim.Movers.LoadOf(hoist.Mover) - hoist.Spec.Counterweight - (hoist.Other is { } other ? _sim.Movers.LoadOf(other) : 0), -MostHeavy, MostHeavy);

    internal long GramsOf(Agent agent) => _sim.Movers.GramsOf(agent);

    /// <summary>
    /// What the shaft has to lift for the first mover to go up (1) or down (-1): the difference in weight, and the friction. Nothing if that is less than
    /// nothing, and nothing for a mover alone on its rope that is let down on the brake.
    /// </summary>
    private static long Lift(Hoist h, long difference, int way)
    {
        long up = way * difference;
        if (way < 0 && up <= 0 && h.Other == null) return 0;
        return Math.Max(0, up + h.Spec.Friction);
    }

    /// <summary>Could it go that way now, with so many grams more on the end of the first mover?</summary>
    internal bool CanGo(Hoist h, int way, long more) => way == 0 || Lift(h, Difference(h) + more, way) == 0 || Turns(h, out _, out _, out _);

    /// <summary>
    /// For how many steps of the world a wire on which there was power still counts as having some, a second: longer if what feeds it takes longer
    /// from one cycle to the next. So who shares the wire with others is not told yes and no in turns.
    /// </summary>
    private const int PowerLasts = 10;
    /// <summary>However slow what feeds it is.</summary>
    internal const int MostPowerLasts = 6000;

    /// <summary>
    /// Counts for how long there has been no power, and how long there still counts as being some: as long as the slowest of those takes that fed the wire then, if one so slow
    /// is on it now, and for a second when it is gone. What is on the wire and gives nothing does not count. Whether the winch is on does not matter here, that is asked where it is used (<see cref="Turns"/>). Nothing else may change that.
    /// </summary>
    private void Remember(Hoist h, NetworkNode node)
    {
        int p = DriveOf(node), every = 0, fed = 0;
        bool power = p >= 0 && _sim.Networks.IsWire(node, p) && _sim.Networks.SupplyAt(node, p, out every, out fed) > 0;
        (h.Without, h.Every) = power ? (0, Math.Min(fed, MostPowerLasts)) : (Math.Min(h.Without + 1, MostPowerLasts), h.Every);
        h.PowerLasts = Math.Max(Math.Clamp(h.PowerLasts - 1, 0, PowerLasts), Math.Max(PowerLasts, Math.Min(every, h.Every)) - h.Without);
    }

    /// <summary>The port that drives a node, -1 if none does.</summary>
    private static int DriveOf(NetworkNode node)
    {
        var ports = node.Def.Ports;
        for (int p = 0; p < ports.Count; p++)
            if (ports[p] is { Role: NetworkPortRole.Input, World: false }) return p;
        return -1;
    }

    /// <summary>Does the shaft turn, or is there power on the wire, or was there a moment ago? If so, what share of its full speed the hoist goes at, 0-1000, and what share of what the node asks for it gets.</summary>
    private bool Turns(Hoist h, out NetworkNode node, out int speed, out (int Of, int Gets) share)
    {
        (node, speed, share) = (null!, 1000, (1, 1));
        if (h.Spec.Node == null || _sim.NetworksIfAny is not { } nets || nets.FindNode(h.Spec.Node) is not { } found) return false;
        node = found;
        int p = DriveOf(node);
        if (p < 0 || !node.Enabled || node.Opening == 0) return false;
        var port = node.Def.Ports[p];
        int reading = nets.SupplyAt(node, p, out _, out _);
        if (reading == 0 && h.PowerLasts > 0 && h.NodeId == node.Id && nets.IsWire(node, p)) reading = 1000;
        if (reading <= 0 || reading < port.From) return false;
        if (port.Full <= 0) return true;
        speed = (int)Math.Clamp(1000L * reading / port.Full, 1, 1000);
        if (port.Full <= port.From || reading >= port.Full) return true;
        share = (port.Full - port.From, reading - port.From);
        return share.Gets > 0;
    }

    /// <summary>What a hoist is doing, for a view or a text.</summary>
    public HoistState StateOf(Hoist h)
    {
        if (!h.Linked) return HoistState.Resting;
        if (h.Braked) return HoistState.Braked;
        if (!h.Loose) return HoistState.Stopped;
        if (h.Mover.BlockedBy != null || h.Other?.BlockedBy != null) return HoistState.Blocked;
        if (h.Mover.Moving) return HoistState.Moving;
        long difference = Difference(h);
        if (h.ByWeight) return Math.Abs(difference) <= h.Spec.Friction ? HoistState.Balanced : HoistState.Resting;
        return CanGo(h, h.WayToCall(), 0) ? HoistState.Resting : HoistState.NoPower;
    }

    // ---- the step ----

    /// <summary>
    /// For the next tick: which way the first mover goes (1 up, -1 down, 0 if the hoist stands), how many units at most, and what of the paid work each
    /// of them takes. Changes no more than where the movers are under way to.
    /// </summary>
    internal int Drive(Hoist h, out long top, out long lift)
    {
        (top, lift) = (0, 0);
        if (!h.Loose) return 0;
        int way;
        if (h.ByWeight)
        {
            long heavier = Difference(h), rest = Math.Abs(heavier) - h.Spec.Friction;
            if (rest <= 0) return 0;
            way = heavier > 0 ? -1 : 1;
            int end = way == Hoist.UpIn(h.Mover) ? h.Mover.Points.Count - 1 : 0;
            if (Hoist.WayTo(h.Mover, end) == 0) return 0; // down already
            h.SendTo(end);
            top = Math.Clamp(rest * h.Spec.SpeedPerKg / 1000 * 60, 60, h.TopSpeed);
            return way;
        }
        way = h.WayToCall();
        if (way == 0) return 0;
        top = h.TopSpeed;
        lift = Lift(h, Difference(h), way);
        if (lift > 0) top = Math.Min(top, Math.Min(Math.Max(h.Pace, h.HandPace), h.Paid / lift));
        return way;
    }

    /// <summary>After every step of the world: what the shafts have given, and what is wanted of them next.</summary>
    internal void Step()
    {
        List<Exception>? errors = null; // the game's function for what people weigh may fail
        foreach (var h in _hoists.Values)
        {
            if (h.Spec.Node == null || !h.Linked) continue;
            try { Settle(h); }
            catch (Exception e) { World.Note(e, ref errors); }
        }
        World.Throw(errors);
    }

    private void Settle(Hoist h)
    {
        h.Pace = 0;
        var node = _sim.NetworksIfAny?.FindNode(h.Spec.Node!);
        if (h.NodeId >= 0 && h.NodeId != node?.Id && _sim.NetworksIfAny?.NodeById(h.NodeId) is { } before)
        {
            // It is called something else now: what it has still given counts, and it is to give no more.
            h.Paid = Math.Min(MaxPaid, h.Paid + Math.Clamp(before.TotalCycles - h.Seen, 0, MaxPaid / UnitWork) * UnitWork);
            before.Throttle = 0;
        }
        if (node == null)
        {
            (h.NodeId, h.Seen, h.PowerLasts, h.Without, h.Every) = (-1, 0, 0, MostPowerLasts, 0);
            return;
        }
        if (h.NodeId != node.Id) (h.NodeId, h.Seen, h.PowerLasts, h.Without, h.Every) = (node.Id, node.TotalCycles, 0, MostPowerLasts, 0);
        Remember(h, node);
        long got = Math.Clamp(node.TotalCycles - h.Seen, 0, MaxPaid / UnitWork);
        h.Seen = node.TotalCycles;
        h.Paid = Math.Min(MaxPaid, h.Paid + got * UnitWork);
        if (got > 0) h.HandPace = 0; // nobody turns the crank against the shaft

        int ask = 0;
        try
        {
            int way = h.Loose ? h.WayToCall() : 0;
            if (way == 0 || Lift(h, Difference(h), way) is not (> 0 and var lift) || !Turns(h, out _, out int speed, out var share)) return;
            long full = Math.Max(1, h.TopSpeed * speed / 1000), perTick = lift * full;
            h.Pace = Math.Min(full, h.Paid / (lift * Simulation.MaterialInterval));
            long wants = InHand * Simulation.MaterialInterval * perTick - h.Paid;
            if (wants <= 0) return;
            long units = (wants + UnitWork - 1) / UnitWork;
            ask = (int)Math.Min(node.Def.MaxCycles, (Math.Min(units, int.MaxValue) * share.Of + share.Gets - 1) / share.Gets);
        }
        finally { if (node.Throttle != ask) node.Throttle = ask; }
    }

    // ---- saving ----
    //
    // The block "simulation.hoists", only written if there are any: int count, then in order of name the spec, whether the brake is on, and of
    // one with a node the work in hand, the pace, the node's id and its cycles so far, for how many steps there is still power and for how many ticks
    // what is in the way counts without, and (since version 3) how many steps ago there last was power and how many what fed it takes for a cycle; of one with a crank (since version 2) what somebody lifts with it,
    // before the brake, and at the end the work in hand and those ticks, if there is no node, and the pace of the crank. Where the movers are is in their own
    // block; whether the two agree is checked when both have been read (Simulation.CheckHoists), before the world is touched.

    internal const string StateKey = "simulation.hoists";
    internal const int StateVersion = 3;

    private void Reset()
    {
        foreach (var h in _hoists.Values) h.Unlink();
        _hoists.Clear();
    }

    private void Save(BinaryWriter w)
    {
        w.Write(_hoists.Count);
        foreach (var h in _hoists.Values)
        {
            var s = h.Spec;
            w.Write(s.Name); w.Write(s.Mover);
            w.Write(s.Other != null); if (s.Other != null) w.Write(s.Other);
            w.Write(s.Weight); w.Write(s.Counterweight); w.Write(s.Friction); w.Write(s.SpeedPerKg);
            w.Write(s.Braked);
            w.Write(s.Node != null); if (s.Node != null) w.Write(s.Node);
            w.Write(s.Crank);
            w.Write(h.Braked);
            if (s.Node != null)
            {
                w.Write(h.Paid); w.Write(h.Pace); w.Write(h.NodeId); w.Write(h.Seen);
                w.Write(h.PowerLasts); w.Write(h.BlockLasts); w.Write(h.Without); w.Write(h.Every);
            }
            if (s.Crank == 0) continue;
            if (s.Node == null) { w.Write(h.Paid); w.Write(h.BlockLasts); }
            w.Write(h.HandPace);
        }
    }

    internal sealed record Saved(HoistSpec Spec, bool Braked, long Paid, long Pace, int NodeId, long Seen, int PowerLasts, int BlockLasts, long HandPace, int Without, int Every);

    internal static InvalidDataException Damaged(string what) => new($"World file has a damaged hoist block: {what}");

    internal static List<Saved> Read(BinaryReader r, int version)
    {
        var all = new List<Saved>();
        var nodes = new HashSet<string>(StringComparer.Ordinal);
        var movers = new HashSet<string>(StringComparer.Ordinal);
        int count = r.ReadInt32();
        if (count < 1 || count > r.BaseStream.Length - r.BaseStream.Position) throw Damaged("a count");
        for (; count > 0; count--)
        {
            var spec = new HoistSpec(r.ReadString(), r.ReadString())
            {
                Other = Flag() ? r.ReadString() : null,
                Weight = r.ReadInt64(), Counterweight = r.ReadInt64(), Friction = r.ReadInt64(), SpeedPerKg = r.ReadInt32(),
                Braked = Flag(), Node = Flag() ? r.ReadString() : null, Crank = version >= 2 ? r.ReadInt64() : 0,
            };
            try { spec.Validate(); }
            catch (ArgumentException e) { throw Damaged(e.Message); }
            if (all.Count > 0 && StringComparer.Ordinal.Compare(all[^1].Spec.Name, spec.Name) >= 0) throw Damaged("names out of order");
            if (!movers.Add(spec.Mover) || spec.Other != null && !movers.Add(spec.Other)) throw Damaged("a mover on two ropes");
            if (spec.Node != null && !nodes.Add(spec.Node)) throw Damaged("a node that turns two of them");
            var saved = new Saved(spec, Flag(), 0, 0, -1, 0, 0, 0, 0, MostPowerLasts, 0);
            if (spec.Node != null) saved = saved with { Paid = r.ReadInt64(), Pace = r.ReadInt64(), NodeId = r.ReadInt32(), Seen = r.ReadInt64(), PowerLasts = r.ReadInt32(), BlockLasts = r.ReadInt32() };
            // (Before, only how long it still lasts was kept. That goes on from there.)
            if (spec.Node != null) saved = version >= 3 ? saved with { Without = r.ReadInt32(), Every = r.ReadInt32() } : saved with { Without = saved.PowerLasts > 0 ? 0 : MostPowerLasts, Every = saved.PowerLasts };
            else if (spec.Crank > 0) saved = saved with { Paid = r.ReadInt64(), BlockLasts = r.ReadInt32() };
            if (spec.Crank > 0) saved = saved with { HandPace = r.ReadInt64() };
            if (saved.Paid is < 0 or > MaxPaid || saved.Pace is < 0 or > MoverSpec.MaxSpeed * 60L || saved.HandPace is < 0 or > MoverSpec.MaxSpeed * 60L || saved.NodeId < -1 || saved.Seen < 0) throw Damaged("what the shaft or the crank has done");
            if (saved.PowerLasts is < 0 or > MostPowerLasts || saved.BlockLasts is < 0 or > MoverSim.BlockLasts || saved.Without is < 0 or > MostPowerLasts || saved.Every is < 0 or > MostPowerLasts) throw Damaged("how long there is still power");
            all.Add(saved);
        }
        if (r.BaseStream.Position != r.BaseStream.Length) throw Damaged("more than there should be");
        return all;

        bool Flag() => r.ReadByte() switch { 0 => false, 1 => true, _ => throw Damaged("a flag") };
    }

    private Action Prepare(BinaryReader r, int version)
    {
        var state = Read(r, version);
        _sim.FileHoists = state;
        return () =>
        {
            Reset();
            foreach (var s in state)
                _hoists.Add(s.Spec.Name, new Hoist(this, s.Spec)
                {
                    Braked = s.Braked, Paid = s.Paid, Pace = s.Pace, NodeId = s.NodeId, Seen = s.Seen, PowerLasts = s.PowerLasts, BlockLasts = s.BlockLasts, HandPace = s.HandPace, Without = s.Without, Every = s.Every,
                });
            Link();
        };
    }

    /// <summary>After loading, hoists and movers come in one order or the other: each finds its movers when both are there.</summary>
    internal void Link()
    {
        foreach (var h in _hoists.Values)
        {
            if (h.Linked || _sim.MoversIfAny is not { } all || all.Find(h.Spec.Mover) is not { Hoist: null } mover) continue;
            var other = h.Spec.Other != null ? all.Find(h.Spec.Other) : null;
            if ((other == null) == (h.Spec.Other == null) && other?.Hoist == null && Hoist.Unfit(mover, other) == null) h.Link(mover, other);
        }
    }

    /// <summary>One whose movers are not there or do not fit, in a file that was read before there was a simulation to check it, is let go of.</summary>
    internal void DropUnlinked()
    {
        List<string>? lost = null;
        foreach (var h in _hoists.Values)
            if (!h.Linked || !h.SameCalls()) (lost ??= new()).Add(h.Name);
        if (lost == null) return;
        foreach (string name in lost)
        {
            _hoists[name].Unlink();
            _hoists.Remove(name);
        }
    }

    /// <summary>What a file says of hoists against what it says of movers. Throws <see cref="InvalidDataException"/> if they do not go together.</summary>
    internal static void Check(List<Saved> hoists, List<Mover>? movers)
    {
        foreach (var s in hoists)
        {
            var mover = movers?.Find(m => m.Name == s.Spec.Mover) ?? throw Damaged($"no mover '{s.Spec.Mover}'");
            var other = s.Spec.Other != null ? movers.Find(m => m.Name == s.Spec.Other) ?? throw Damaged($"no mover '{s.Spec.Other}'") : null;
            if (Hoist.Unfit(mover, other) is { } why) throw Damaged(why);
            var h = new Hoist(null!, s.Spec);
            h.Link(mover, other);
            bool same = h.SameCalls();
            h.Unlink(); // these movers may be the ones that are put in place
            if (!same) throw Damaged("two movers on one rope that are called to different stops");
        }
    }
}
