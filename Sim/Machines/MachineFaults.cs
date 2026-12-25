namespace Sim;

/// <summary>
/// What is wrong with machines, how it comes about, what it does to them and how it is told. Part of <see cref="MachineSim"/>; a game that adds no
/// <see cref="FaultDef"/> has none of it. Reckoned once in every world step after the machines have run, in whole numbers and without any chance.
/// Saved in a block of its own, "machines.faults", only if something is wrong somewhere.
/// </summary>
public sealed class MachineFaults
{
    public const int Most = 1000;
    /// <summary>Seconds there have to be at least between hearing a fault and the machine being broken, however badly it is treated.</summary>
    public const int LeastWarning = 40;
    internal const int StepsPerMinute = 600;
    internal const string StateKey = "machines.faults";
    internal const int StateVersion = 1;
    /// <summary>Fine units in 1 of a fault's 1000.</summary>
    private const long Fine = 1_000_000;
    internal const int Hot = 1_000_000;
    /// <summary>°C from which on what is in a pipe warms a machine through.</summary>
    private const int WarmsFrom = 90;
    /// <summary>Of so many machines that are gone it is remembered what was wrong with them, for the case that one is put back (<see cref="Return"/>).</summary>
    private const int Remembered = 256;

    /// <summary>One fault of one machine. Without a definition it came with a file and the game no longer has it: it is kept, and does nothing.</summary>
    internal sealed class Ail(string name)
    {
        public readonly string Name = name;
        public FaultDef? Def;
        public long Amount;
        /// <summary>How warm the part of the machine is that it is about, 0 to <see cref="Hot"/>. Only for one that a cold start brings on.</summary>
        public int Warm;
        public bool IsBlank => Amount == 0 && Warm == 0;
        public int Value => (int)(Amount / Fine);
    }

    private readonly World _world;
    private readonly MachineSim _machines;
    private readonly Func<NetworkSim> _networks;
    private readonly List<FaultDef> _defs = new();
    private readonly Dictionary<string, FaultDef> _byName = new(StringComparer.Ordinal);
    private readonly List<(int Id, List<(string Name, long Amount, int Warm)> Ails)> _gone = new();
    /// <summary>What a file says, until the machines are brought together with their entities.</summary>
    private SortedDictionary<int, List<(string Name, long Amount, int Warm)>>? _read;
    private readonly List<(Machine Machine, FaultDef Fault, FaultStage Before, FaultStage Now, bool Mended)> _news = new();
    private bool _telling;

    internal MachineFaults(World world, MachineSim machines, Func<NetworkSim> networks)
    {
        (_world, _machines, _networks) = (world, machines, networks);
        world.Reloaded += Clear;
        world.AttachOptionalState(StateKey, StateVersion, Save, (r, _) =>
        {
            var (now, gone) = Read(r);
            return () => { _read = now; _gone.AddRange(gone); };
        });
    }

    /// <summary>A fault has come so far that more can be noticed of it, or has been mended so far that less can. Told once the whole step is done; the last two are the stage before and the one now.</summary>
    public event Action<Machine, FaultDef, FaultStage, FaultStage>? StageChanged;
    /// <summary>
    /// A fault is mended for good, down to 0: by the last unit of the job <see cref="JobNames.Mend"/>, by <see cref="Mend"/>, or with the repair of a machine it had broken. That is later than
    /// <see cref="StageChanged"/> to <see cref="FaultStage.None"/>, which says only that nothing can be noticed any more; whoever stops there hears it again soon. Not told of what heals by itself or is set.
    /// </summary>
    public event Action<Machine, FaultDef>? Mended;
    internal Action<Machine, FaultDef, FaultStage>? StageNoted;

    // ---- definitions ----

    public IReadOnlyList<FaultDef> Defs => _defs;
    public FaultDef? DefOf(string name) => _byName.GetValueOrDefault(name);
    internal bool Any => _defs.Count > 0;

    /// <summary>
    /// Makes a fault known. The machines it befalls have to be there already. Like all definitions not saved: a game adds the same ones at every start, before the first step.
    /// </summary>
    public FaultDef Add(FaultDef def)
    {
        if (def.Name.Length == 0 || _byName.ContainsKey(def.Name)) throw new ArgumentException($"There is a fault '{def.Name}' already, or it has no name");
        if (def.HeardAt < 1 || def.SeenAt < def.HeardAt || def.SeenAt > Most || def.Slows is < 0 or > 1000 || def.Drags is < 0 or > 100_000 || def.Wastes is < 0 or > 1000 || def.Chokes is < 0 or > 1000 || !(def.Heals is >= 0 and < 100_000) || def.Leaks is < 0 or > 100_000 || def.MendPerUnit < 1)
            throw new ArgumentException($"Fault '{def.Name}' has a number out of range");
        if (def.On.Count == 0) throw new ArgumentException($"Fault '{def.Name}' befalls no machine");
        foreach (string type in def.On)
        {
            var node = (_machines.DefOf(type) ?? throw new ArgumentException($"Fault '{def.Name}': there is no machine '{type}'")).Node;
            foreach (var cause in def.Causes)
                if (cause.Kind is FaultCauseKind.Reading or FaultCauseKind.ColdStart && (node == null || cause.Port < 0 || cause.Port >= node.Ports.Count || node.Ports[cause.Port].World))
                    throw new ArgumentException($"Fault '{def.Name}': '{type}' has no port {cause.Port} on a pipe, shaft or wire");
            if (def.Wastes > 0 && node is not ({ Expansion: not null } or { Fire: not null } or { Link: not null }) || def.Chokes > 0 && node?.Fire == null)
                throw new ArgumentException($"Fault '{def.Name}': '{type}' is no engine, fire or heater that could waste something, or no fire that could choke");
            if (def.Leaks > 0 && (node == null || def.LeakPort < 0 || def.LeakPort >= node.Ports.Count || node.Ports[def.LeakPort].World))
                throw new ArgumentException($"Fault '{def.Name}': '{type}' has no port {def.LeakPort} on a pipe that could leak");
        }
        foreach (var cause in def.Causes)
        {
            if (!(cause.Minutes > 0) || cause.From is < 0 or > Most || cause.UpTo is < 1 or > Most || cause.Warms is < 1 or > 10_000) throw new ArgumentException($"Fault '{def.Name}' has a cause that takes no possible time, or none of its course");
        }
        if (!def.Sudden && Warning(def) is var seconds && seconds < LeastWarning)
            throw new ArgumentException($"Fault '{def.Name}' could go from heard to broken in {seconds:0} seconds, and a player needs {LeastWarning}: make its causes slower, let them end earlier (UpTo), or say that it is Sudden");
        _defs.Add(def);
        _byName.Add(def.Name, def);
        _machines.Rebind();
        return def;
    }

    /// <summary>Seconds from where a fault can be heard to where the machine is broken, if everything that can bring it on does so at once. Infinite if it never gets there by itself.</summary>
    public static double Warning(FaultDef def)
    {
        double seconds = 0;
        for (int at = def.HeardAt; at < Most;)
        {
            int next = Most;
            double perMinute = 0;
            foreach (var cause in def.Causes)
            {
                if (cause.From <= at && at < cause.UpTo) perMinute += Most / cause.Minutes;
                foreach (int edge in new[] { cause.From, cause.UpTo })
                    if (edge > at) next = Math.Min(next, edge);
            }
            if (perMinute == 0) return double.PositiveInfinity;
            seconds += (next - at) / perMinute * 60;
            at = next;
        }
        return seconds;
    }

    // ---- asking and setting ----

    /// <summary>What a machine has, and what it could have, in the order the faults were defined; also those that are at 0.</summary>
    public IReadOnlyList<MachineFault> Of(Entity machine) =>
        _machines.Of(machine) is { } m ? m.Ails.Where(a => a.Def != null).Select(a => new MachineFault(a.Def!, a.Value)).ToArray() : Array.Empty<MachineFault>();

    /// <summary>How far a fault of a machine has come, 0–1000. 0 as well for one it cannot have. Takes no memory: for views and sounds, every frame.</summary>
    public int Value(Entity machine, string fault) => _machines.Of(machine) is { } m ? Value(m, fault) : 0;

    public int Value(Machine m, string fault)
    {
        foreach (var a in m.Ails)
            if (a.Name == fault) return a.Def == null ? 0 : a.Value;
        return 0;
    }

    /// <summary>How far a machine is warmed through where a cold start would harm it, 0–1000: until 1000 it wants to be treated gently. 1000 for one that does not mind.</summary>
    public int Warmth(Entity machine)
    {
        int least = Hot;
        if (_machines.Of(machine) is { } m)
            foreach (var a in m.Ails)
                if (a.Def is { } def && MindsCold(def)) least = Math.Min(least, a.Warm);
        return least / (Hot / 1000);
    }

    private static bool MindsCold(FaultDef def)
    {
        foreach (var cause in def.Causes) if (cause.Kind == FaultCauseKind.ColdStart) return true;
        return false;
    }

    /// <summary>Sets a fault of a machine: for a level that begins with one, a rule, a repair of the game's own. False if the machine cannot have it.</summary>
    public bool Set(Entity machine, string fault, int value)
    {
        if (_machines.Of(machine) is not { } m || Find(m, fault) is not { } ail) return false;
        Change(m, ail, Math.Clamp(value, 0, Most) * Fine);
        Apply(m);
        Tell();
        return true;
    }

    /// <summary>Takes something off a fault; returns how much there was to take.</summary>
    public int Mend(Entity machine, string fault, int amount)
    {
        if (_machines.Of(machine) is not { } m || Find(m, fault) is not { } ail || ail.Amount == 0) return 0;
        int before = Math.Max(1, ail.Value), off = Math.Clamp(amount, 0, before);
        Change(m, ail, (before - off) * Fine);
        if (ail.Amount == 0) _news.Add((m, ail.Def!, FaultStage.None, FaultStage.None, true));
        Apply(m);
        Tell();
        return off;
    }

    /// <summary>The worst fault of a machine that can be noticed, or null.</summary>
    public MachineFault? Worst(Entity machine)
    {
        MachineFault? worst = null;
        if (_machines.Of(machine) is { } m)
            foreach (var a in m.Ails)
                if (a.Def is { } def && a.Value >= def.HeardAt && !(worst?.Value >= a.Value)) worst = new(def, a.Value);
        return worst;
    }

    /// <summary>Why a fault cannot be mended as things are.</summary>
    internal Reason WhyNotMend(Machine m, string fault)
    {
        if (Find(m, fault) is not { } ail || ail.Amount == 0) return Reason.NothingToDo;
        var def = ail.Def!;
        if (def.MendStanding && Pace(m) > 0) return MachineReason.Running;
        if (def.MendBelow >= 0 && m.Joined && m.Node is { } node && _networks().Reading(node, def.LeakPort) > def.MendBelow) return node.Parts?[def.LeakPort].Part == FluidPart.Heat ? MachineReason.TooHot : MachineReason.UnderPressure;
        return Reason.None;
    }

    private static Ail? Find(Machine m, string fault)
    {
        foreach (var a in m.Ails)
            if (a.Name == fault) return a.Def == null ? null : a;
        return null;
    }

    // ---- the step ----

    /// <summary>After the machines have run, before anything is told.</summary>
    internal void Step(Machine m)
    {
        if (!m.Joined || m.Broken || m.Ails.Length == 0) return;
        bool changed = false;
        foreach (var ail in m.Ails)
        {
            if (ail.Def is not { Causes.Count: > 0 } def) continue;
            foreach (var cause in def.Causes)
                if (cause.Kind == FaultCauseKind.ColdStart) { WarmUp(m, ail, cause); break; }
            if (ail.Amount >= Most * Fine) continue;
            long now = ail.Amount;
            foreach (var cause in def.Causes)
            {
                if (ail.Value < cause.From || ail.Value >= cause.UpTo || Acts(m, ail, cause) is not (> 0 and var share)) continue;
                long more = Math.Max(1, (long)(Most * Fine / (cause.Minutes * StepsPerMinute))) * share / 1000;
                now = Math.Max(now, Math.Min(now + more, cause.UpTo * Fine));
            }
            if (now == ail.Amount && now > 0 && def.Heals > 0 && !AnyActs(m, ail, def))
                now = Math.Max(0, now - Math.Max(1, (long)(Most * Fine / (def.Heals * StepsPerMinute))));
            if (now == ail.Amount) continue;
            changed |= now / Fine != ail.Value;
            Change(m, ail, now);
        }
        if (changed) Apply(m);
    }

    /// <summary>How fast a machine goes, 0–1000: one on a shaft as fast as that turns, whatever it has to do there. For bearings, and for what one hears.</summary>
    public int Pace(Entity machine) => _machines.Of(machine) is { } m ? Pace(m) : 0;

    private int Pace(Machine m)
    {
        if (m.NodeFound is not { } node || m.Type is not { OwnCycle: true }) return m.Runs ? 1000 : 0;
        if (_networks().TurnsAt(node) is { } turns) return turns;
        if (node.Def.Link != null) return 0;
        return node.Def.Rises > 0 || node.Def.Falls > 0 || node.Def.Period > 1 ? node.Speed : node.Satisfied;
    }

    private bool AnyActs(Machine m, Ail ail, FaultDef def)
    {
        foreach (var cause in def.Causes)
            if (Acts(m, ail, cause) > 0) return true;
        return false;
    }

    /// <summary>How strongly a cause acts on a machine just now, 0–1000.</summary>
    private int Acts(Machine m, Ail ail, FaultCause cause)
    {
        switch (cause.Kind)
        {
            case FaultCauseKind.Always: return 1000;
            case FaultCauseKind.Running: return Pace(m);
            case FaultCauseKind.Standing: return Pace(m) == 0 ? 1000 : 0;
            case FaultCauseKind.Loaded: return Past(cause, m.NodeFound?.Satisfied ?? 0);
            case FaultCauseKind.Slipping: return m.NodeFound?.Slips ?? 0;
            case FaultCauseKind.RunningEmpty: return (int)((long)(m.NodeFound?.RunsEmpty ?? 0) * Pace(m) / 1000);
        }
        if (m.NodeFound is not { } node) return 0;
        if (cause.Kind == FaultCauseKind.ColdStart)
        {
            if (ail.Warm >= Hot || !IsHot(node, cause.Port)) return 0;
            return (int)((long)Past(cause, node.Def.Link != null ? node.Enabled ? node.Opening : 0 : Pace(m)) * (Hot - ail.Warm) / Hot);
        }
        return _networks().ReadingOf(node, cause.Port, cause.Quantity) is { } reading ? Past(cause, reading) : 0;
    }

    private static int Past(FaultCause cause, int reading)
    {
        long past = cause.Full >= cause.At ? (long)reading - cause.At : (long)cause.At - reading;
        return past <= 0 ? 0 : (int)Math.Min(1000, past * 1000 / Math.Max(1, Math.Abs((long)cause.Full - cause.At)));
    }

    private bool IsHot(NetworkNode node, int port) => _networks().ReadingOf(node, port, NetworkQuantity.Temperature) >= WarmsFrom;

    private void WarmUp(Machine m, Ail ail, FaultCause cause)
    {
        bool hot = m.NodeFound is { } node && IsHot(node, cause.Port);
        if (hot && ail.Warm < Hot) ail.Warm = Math.Min(Hot, ail.Warm + Math.Max(1, Hot / (cause.Warms * 10)));
        else if (!hot && ail.Warm > 0) ail.Warm = Math.Max(0, ail.Warm - Math.Max(1, Hot / (cause.Warms * 40)));
    }

    private void Change(Machine m, Ail ail, long amount)
    {
        var before = ail.Def!.StageAt(ail.Value);
        ail.Amount = amount;
        var now = ail.Def.StageAt(ail.Value);
        if (now == before) return;
        if (now == FaultStage.Broken && ail.Def.Breaks) _machines.BreakBy(m);
        _news.Add((m, ail.Def, before, now, false));
        if (m.Entity != null) StageNoted?.Invoke(m, ail.Def, now);
    }

    /// <summary>Hands on to the machine's node what all its faults do together.</summary>
    internal void Apply(Machine m)
    {
        if (m.Ails.Length == 0 || m.NodeFound is not { } node) return;
        long slowed = 0, drag = 0, leak = 0, wasted = 0, choked = 0;
        int port = 0;
        foreach (var a in m.Ails)
        {
            if (a.Def is not { } def || a.Amount == 0) continue;
            slowed += def.Slows * (long)a.Value / Most;
            drag += def.Drags * (long)a.Value;
            wasted += def.Wastes * (long)a.Value / Most;
            choked += def.Chokes * (long)a.Value / Most;
            if (def.Leaks == 0) continue;
            leak += def.Leaks * (long)a.Value;
            port = def.LeakPort;
        }
        _networks().SetAiling(node, (int)Math.Min(slowed, 1000), (int)Math.Min(drag, int.MaxValue), (int)Math.Min(leak, int.MaxValue), port, (int)Math.Min(wasted, 1000), (int)Math.Min(choked, 1000));
    }

    // ---- machines coming and going ----

    /// <summary>Gives a machine a place for each fault it can have; what it has stays.</summary>
    internal void Fit(Machine m)
    {
        if (_defs.Count == 0 && _read == null && m.Ails.Length == 0) return;
        var had = m.Ails.ToList();
        if (_read != null && _read.Remove(m.Id, out var read)) had = read.Select(f => new Ail(f.Name) { Amount = f.Amount, Warm = f.Warm }).ToList();
        var ails = new List<Ail>();
        foreach (var def in _defs)
        {
            if (!def.On.Contains(m.TypeName)) continue;
            int at = had.FindIndex(a => a.Name == def.Name);
            var ail = at >= 0 ? had[at] : new Ail(def.Name);
            if (at >= 0) had.RemoveAt(at);
            ail.Def = def;
            ails.Add(ail);
        }
        foreach (var strange in had.Where(a => !a.IsBlank))
        {
            strange.Def = null;
            ails.Add(strange);
        }
        m.Ails = ails.Count == 0 ? Array.Empty<Ail>() : ails.ToArray();
    }

    /// <summary>All machines of a file have been looked at: what it says of others is of none.</summary>
    internal void AllFitted() => _read = null;

    /// <summary>A broken machine was repaired: with it what had broken it.</summary>
    internal void Repaired(Machine m)
    {
        foreach (var ail in m.Ails)
        {
            if (ail.Def is not { Breaks: true } || ail.Amount < Most * Fine) continue;
            Change(m, ail, 0);
            _news.Add((m, ail.Def, FaultStage.None, FaultStage.None, true));
        }
        Apply(m);
        Tell();
    }

    internal void Gone(Machine m)
    {
        var ails = m.Ails.Where(a => !a.IsBlank).Select(a => (a.Name, a.Amount, a.Warm)).ToList();
        if (ails.Count == 0) return;
        _gone.Add((m.Id, ails));
        if (_gone.Count > Remembered) _gone.RemoveAt(0);
    }

    /// <summary>A machine that was taken away stands there again, as a new entity: it has what the old one had. For the change that puts it there, before anybody is told. (Or taking it down and undoing that would mend it.)</summary>
    internal void Return(int old, Entity again)
    {
        int at = _gone.FindIndex(g => g.Id == old);
        if (at < 0 || _machines.Known(again) is not { } m) return;
        var ails = _gone[at].Ails;
        _gone.RemoveAt(at);
        foreach (var (name, amount, _) in ails) // (it is cold)
            if (Find(m, name) is { } ail) ail.Amount = amount;
            else m.Ails = m.Ails.Append(new Ail(name) { Amount = amount }).ToArray();
        Apply(m);
    }

    private void Clear()
    {
        _gone.Clear();
        _news.Clear();
        _read = null;
    }

    // ---- telling ----

    /// <summary>All of it to everybody, also if somebody fails; nothing more once a file was loaded.</summary>
    internal void Tell()
    {
        if (_news.Count == 0 || !_world.IsWhole || _telling) return;
        int loads = _world.LoadCount;
        List<Exception>? errors = null;
        _telling = true;
        try
        {
            using var nobody = _world.As(null);
            for (int i = 0; i < _news.Count && _world.LoadCount == loads; i++) // a handler may add to it
            {
                if (i > World.MaxAnswers) throw new InvalidOperationException($"Handlers of faults set each other off without end; the last was '{_news[i].Fault.Name}' of {_news[i].Machine}");
                var (m, fault, before, now, mended) = _news[i];
                if (m.Entity == null) continue;
                try
                {
                    if (mended) Mended?.Invoke(m, fault);
                    else StageChanged?.Invoke(m, fault, before, now);
                }
                catch (Exception e) { World.Note(e, ref errors); }
            }
        }
        finally
        {
            _telling = false;
            if (_world.LoadCount == loads) _news.Clear();
        }
        World.Throw(errors);
    }

    // ---- saving ----
    //
    //   int count, machines in order of id: int id, int count, faults in order of the names: string name, long amount, int how warm
    //   int count, machines that are gone, oldest first: the same

    private void Save(BinaryWriter w)
    {
        var all = new SortedDictionary<int, List<(string Name, long Amount, int Warm)>>();
        if (_read != null) foreach (var (id, ails) in _read) all[id] = ails; // read and not looked at yet
        foreach (var m in _machines.Records)
            if (Array.Exists(m.Ails, a => !a.IsBlank)) all[m.Id] = m.Ails.Where(a => !a.IsBlank).Select(a => (a.Name, a.Amount, a.Warm)).ToList();
        if (all.Count + _gone.Count == 0) return;
        w.Write(all.Count);
        foreach (var (id, ails) in all) WriteOne(id, ails);
        w.Write(_gone.Count);
        foreach (var (id, ails) in _gone) WriteOne(id, ails);

        void WriteOne(int id, List<(string Name, long Amount, int Warm)> ails)
        {
            w.Write(id);
            w.Write(ails.Count);
            foreach (var (name, amount, warm) in ails.OrderBy(a => a.Name, StringComparer.Ordinal))
            {
                w.Write(name);
                w.Write(amount);
                w.Write(warm);
            }
        }
    }

    internal static void Check(BinaryReader r) => Read(r); // only looked at

    private static (SortedDictionary<int, List<(string, long, int)>> Now, List<(int, List<(string, long, int)>)> Gone) Read(BinaryReader r)
    {
        var now = new SortedDictionary<int, List<(string, long, int)>>();
        for (int n = SaveCheck.Count(r, 21), last = 0; n > 0; n--)
        {
            var (id, ails) = One();
            Require(id > last, "machines out of order");
            now.Add(last = id, ails);
        }
        var gone = new List<(int, List<(string, long, int)>)>();
        for (int n = SaveCheck.Count(r, 21); n > 0; n--) gone.Add(One());
        Require(gone.Count <= Remembered, "too many machines that are gone");
        return (now, gone);

        (int, List<(string, long, int)>) One()
        {
            int id = r.ReadInt32();
            var ails = new List<(string, long, int)>();
            string before = "";
            for (int k = SaveCheck.Count(r, 13); k > 0; k--)
            {
                string name = r.ReadString();
                long amount = r.ReadInt64();
                int warm = r.ReadInt32();
                Require(string.CompareOrdinal(name, before) > 0 && amount is >= 0 and <= Most * Fine && warm is >= 0 and <= Hot && amount + warm > 0, "a fault");
                ails.Add((before = name, amount, warm));
            }
            Require(id > 0 && ails.Count > 0, "a machine without a fault");
            return (id, ails);
        }

        static void Require(bool ok, string what)
        {
            if (!ok) throw new InvalidDataException($"World file has a damaged block of faults: {what}");
        }
    }
}

/// <summary>Why something cannot be done to a machine as it is now.</summary>
public static class MachineReason
{
    /// <summary>It has to stand still for that.</summary>
    public static readonly Reason Running = new("it runs");
    /// <summary>There is pressure on it.</summary>
    public static readonly Reason UnderPressure = new("under pressure");
    public static readonly Reason TooHot = new("too hot");
}
