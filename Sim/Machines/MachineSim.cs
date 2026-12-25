namespace Sim;

/// <summary>An entity as a machine or box of goods: what a view, a panel or a rule can read of it. Kept by <see cref="MachineSim"/>.</summary>
public sealed class Machine
{
    internal readonly Stock In = new(), Out = new(), Taken = new();
    internal MachineType? Type;
    /// <summary>Its entity type, for when the entity itself is gone.</summary>
    internal string TypeName = "";
    internal bool Joined;
    internal Int3 Cell;
    internal int Rotation;
    /// <summary>Per connection: is the piece of pipe in its cell the machine's own?</summary>
    internal bool[] Own = Array.Empty<bool>();
    /// <summary>Per part: did it burst, and has it not been mended yet? Empty if none did. It stays so wherever the machine goes.</summary>
    internal bool[] Lost = Array.Empty<bool>();
    /// <summary>While it is being put elsewhere: the node it had, and what governed that.</summary>
    internal NetworkNode? NodeBefore;
    internal NetworkControl[]? Governed;
    internal NetworkMeter[]? Metered;
    internal int NodeId = -1;
    internal NetworkNode? NodeFound;
    /// <summary>What its media buffers held when it was taken up, until it stands again.</summary>
    internal List<(string Medium, int Units)> Kept = new();
    internal MachineFaults.Ail[] Ails = Array.Empty<MachineFaults.Ail>();
    internal string RunName = "";
    internal ResolvedRecipe? Run, Wanted;
    internal bool SwitchedOn = true;
    internal int LooseIn, LooseOut;
    internal bool Wrecked;
    /// <summary>What it is in the networks, if it is a gauge or a regulator.</summary>
    internal string GaugeName = "";
    internal int ControlId = -1;
    /// <summary>What an arm holds; steps left of the way it is on; and is it on the way back?</summary>
    internal int ArmGood = -1, ArmHas, ArmSteps, Filter = -1;

    private readonly MachineSim _owner;

    internal Machine(MachineSim owner, int id) => (_owner, Id) = (owner, id);

    /// <summary>The entity's id.</summary>
    public int Id { get; }
    /// <summary>The thing itself; null for a moment while it is gone and its goods still look for a place.</summary>
    public Entity? Entity { get; internal set; }
    /// <summary>What it is as a machine; null if the game has not said so (yet) since a file was loaded. It then keeps everything and does nothing.</summary>
    public MachineDef? Def => Type?.Def;

    public MachineStatus Status { get; internal set; } = MachineStatus.Away;
    /// <summary>What it waits for or cannot get rid of: the name of the goods or medium, or "heat"; empty otherwise.</summary>
    public string For { get; internal set; } = "";
    public bool Runs => Status == MachineStatus.Runs;

    /// <summary>The recipe of the run it is in the middle of; null between runs.</summary>
    public Recipe? Running => Run?.Def;
    /// <summary>The recipe the next run will be by; null if none is chosen.</summary>
    public Recipe? Chosen => Wanted?.Def;
    /// <summary>World steps (tenths of a second) the present run has done, of <see cref="Length"/>.</summary>
    public int Progress { get; internal set; }
    /// <summary>Without recipes <see cref="Progress"/> counts the steps it has stood still; after so many it no longer runs.</summary>
    internal const int Rests = 50;
    public int Length => Run?.Steps ?? 0;
    /// <summary>Runs completed since it was made.</summary>
    public long RunsDone { get; internal set; }

    /// <summary>An arm has something in its grip: how many (see <see cref="MachineSim.GoodsAtWork"/> for what).</summary>
    public int Holds => ArmHas;
    /// <summary>Where an arm is: 0 where it takes, 1 where it puts.</summary>
    public double Swing
    {
        get
        {
            if (Type is not { ArmThere: > 0 } type) return 0;
            return ArmHas > 0 ? (type.ArmThere - ArmSteps) / (double)type.ArmThere : ArmSteps / (double)type.ArmBack;
        }
    }

    public int Damage { get; internal set; }
    public bool Broken { get; internal set; }
    /// <summary>
    /// Its connections to pipes and wires; null if it has none or does not stand. After a load the networks
    /// take up what is theirs with the first step or <see cref="NetworkSim.LoadPendingState"/>; it is null until then, too.
    /// </summary>
    public NetworkNode? Node => NodeFound ?? _owner.LookUpNode(this);
    /// <summary>What it shows, if it is a gauge and there is something to read. After a load as with <see cref="Node"/>.</summary>
    public NetworkGauge? Gauge => _owner.FindGauge(this);
    /// <summary>How it regulates, if it is a regulator that has a gauge, a machine and a target. Change it with <see cref="MachineSim.Regulate"/>. After a load as with <see cref="Node"/>.</summary>
    public NetworkControl? Control => _owner.FindControl(this);

    public override string ToString() => $"{Entity?.ToString() ?? "gone#" + Id}: {Status}{(For.Length > 0 ? " " + For : "")}";
}

/// <summary>A <see cref="Recipe"/> with its names looked up.</summary>
internal sealed class ResolvedRecipe(Recipe def)
{
    public readonly Recipe Def = def;
    public readonly int Steps = Math.Max(1, (int)Math.Min(1_000_000_000, Math.Round(def.Seconds * 60 / Simulation.MaterialInterval)));
    public (int Good, int Count)[] In = null!;
    public (int Good, int Count, int Every)[] Out = null!;
    /// <summary>Ports of the machine's node, and units.</summary>
    public (int Port, int Units)[] MediaIn = null!, MediaOut = null!, Drive = null!, Gives = null!;
}

/// <summary>A <see cref="MachineDef"/> with its names looked up.</summary>
internal sealed class MachineType
{
    public required MachineDef Def;
    public required EntityDef Entity;
    public ResolvedRecipe[] Recipes = null!;
    public ushort[] Kinds = null!;
    /// <summary>What it lays when it is put down, for rotation 0: its connections in their order, then a vessel.</summary>
    public (Int3 Cell, ushort Kind, NetworkSides Sides)[] Parts = null!;
    /// <summary>By rotation; null if it has neither connections nor a node of its own.</summary>
    public NetworkNodeDef[]? Nodes;
    public HashSet<int>? Accepts;
    public int IntakeGood = -1, OutletGood = -1;
    /// <summary>World steps an arm takes there and back, and its drive; 0 if it is none.</summary>
    public int ArmThere, ArmBack;
    public (int Port, int Units)[] ArmDrive = Array.Empty<(int, int)>();
    /// <summary>The node works by its own recipe, not by those here.</summary>
    public bool OwnCycle;
}

/// <summary>Everything ever made, used and exchanged with the loose materials of the world, per kind of goods.</summary>
/// <param name="Made">Made by recipes.</param>
/// <param name="Used">Used up by recipes.</param>
/// <param name="TakenIn">Counted out of loose material by hoppers.</param>
/// <param name="PouredOut">Turned back into loose material by chutes.</param>
public readonly record struct GoodsLedger(long Made, long Used, long TakenIn, long PouredOut);

/// <summary>
/// Machines and boxes of counted goods. An entity whose type has a <see cref="MachineDef"/> here is one
/// as soon as it is in the world: it joins the pipes, wires and shafts that meet its
/// connections, works by its recipe in every world step (ten a second), and leaves the networks when
/// it is taken up or gone. What it is doing is in its <see cref="Machine"/>.
///
/// Whole numbers only, everything in order of id. Goods never vanish: what a machine held
/// when it went lies where it stood. The state is saved as the block "machines", only if there is any.
/// </summary>
public sealed partial class MachineSim
{
    private readonly World _world;
    private readonly MaterialSim _materials;
    private readonly Func<NetworkSim> _networks;
    private readonly Func<BeltSim?> _belts;
    private readonly Dictionary<string, MachineType> _types = new(StringComparer.Ordinal);
    private readonly List<MachineDef> _defs = new();
    private readonly List<Machine> _all = new(); // ascending id
    private readonly Dictionary<int, Machine> _byId = new();
    /// <summary>Entities that something has happened to since they were last looked at.</summary>
    private readonly SortedSet<int> _stale = new();
    private readonly List<Machine> _homeless = new(); // gone, with goods that found no place yet
    private readonly SortedDictionary<int, long[]> _ledger = new();
    private readonly List<(Machine Machine, MachineStatus Status, string For)> _news = new();
    private readonly SortedDictionary<int, int> _madeNow = new();
    private readonly List<NetworkSegment> _torn = new();
    /// <summary>After a load, or a new definition: records and entities have to be brought together again.</summary>
    private bool _unbound = true;

    internal MachineSim(World world, MaterialSim materials, Func<NetworkSim> networks, Func<BeltSim?> belts)
    {
        (_world, _materials, _networks, _belts) = (world, materials, networks, belts);
        world.Reloaded += Clear;
        world.AttachOptionalState(StateKey, StateVersion, Save, Prepare);
        Faults = new MachineFaults(world, this, networks);
        var store = world.Entities;
        store.Now += (what, e, key) =>
        {
            if (what == World.Event.State && key != StateKeys.On && key != StateKeys.Recipe && key != StateKeys.Filter && (key == null || !InstrumentKeys.Matters(key))) return;
            if (_types.ContainsKey(e.Def.Name) || _byId.ContainsKey(e.Id)) _stale.Add(e.Id);
        };
        store.HoldsMore = e => _byId.TryGetValue(e.Id, out var m) && !IsBlank(m);
        store.Added += _ => Refresh();
        store.Moved += _ => Refresh();
        store.Removed += _ => Refresh();
        store.StateChanged += (_, _) => Refresh();
    }

    /// <summary>What can go wrong with them, and what has.</summary>
    public MachineFaults Faults { get; }
    internal List<Machine> Records => _all;
    /// <summary>Has all of them looked at again before the next answer: something was defined.</summary>
    internal void Rebind() => _unbound = true;

    /// <summary>A machine is doing something else than before: runs, waits for something else, is blocked, broken, switched off. Told once the whole step is done.</summary>
    public event Action<Machine>? StatusChanged;
    /// <summary>Goods were made in this world step, by all machines together: the kind, how many, and how many ever.</summary>
    public event Action<EntityDef, int, long>? Made;

    /// <summary>For the scenario, which keeps what it is told in a queue that is saved: before the events.</summary>
    internal Action<Machine>? StatusNoted;
    internal Action<EntityDef, long>? MadeNoted;

    // ---- definitions ----

    /// <summary>The definitions, in the order they were added.</summary>
    public IReadOnlyList<MachineDef> Defs => _defs;

    public MachineDef? DefOf(string entityType) => _types.GetValueOrDefault(entityType)?.Def;

    /// <summary>
    /// Makes an entity type a machine. The type, the goods it deals in and the kinds of its connections
    /// (in <see cref="Simulation.Networks"/>' catalog) have to be known already. Like all definitions these
    /// are not saved: a game adds the same ones again after making the simulation, before the first
    /// step; entities already in the world become machines then.
    /// </summary>
    public MachineDef Add(MachineDef def)
    {
        var defs = _world.EntityDefs;
        if (_types.ContainsKey(def.Name)) throw new ArgumentException($"Machine '{def.Name}' already exists");
        if (!defs.TryGet(def.Name, out var entity)) throw new ArgumentException($"Machine '{def.Name}': there is no entity type of that name");
        if (entity.FaceMounted) throw new ArgumentException($"Machine '{def.Name}' is mounted on a face; machines stand in cells");
        if (def.HoldsRuns < 1 || def.KeepsRuns < 1 || def.Slots < 0 || def.HitPoints < 0 || def.RepairPerUnit < 1) throw new ArgumentException($"Machine '{def.Name}' has a number out of range");
        if (def.Slots > 0 && def.Recipes.Count > 0) throw new ArgumentException($"Machine '{def.Name}' has recipes and slots: it is a machine or a box");
        var type = new MachineType { Def = def, Entity = entity };

        type.Kinds = new ushort[def.Connections.Count];
        for (int i = 0; i < type.Kinds.Length; i++)
        {
            var c = def.Connections[i];
            if (!_networks().Catalog.TryKindId(c.Kind, out type.Kinds[i])) throw new ArgumentException($"Machine '{def.Name}': the networks know no kind '{c.Kind}'");
            if (!EntityStore.Covers(entity, c.Cell)) throw new ArgumentException($"Machine '{def.Name}': the connection for '{c.Kind}' lies outside its footprint");
            for (int k = 0; k < i; k++)
                if (def.Connections[k].Kind == c.Kind && def.Connections[k].Cell == c.Cell)
                    throw new ArgumentException($"Machine '{def.Name}' has two connections for '{c.Kind}' in one cell; one with several sides does that");
        }
        type.Parts = def.Connections.Select((c, i) => (c.Cell, type.Kinds[i], c.Sides)).ToArray();
        if (def.Vessel != null)
        {
            if (!_networks().Catalog.TryKindId(def.Vessel, out ushort vessel)) throw new ArgumentException($"Machine '{def.Name}': the networks know no kind '{def.Vessel}'");
            var filled = new List<Int3>();
            if (def.VesselCells is { } some) filled.AddRange(some);
            else EntityStore.Footprint(entity, default, 0, filled);
            if (filled.Count == 0 || filled.Distinct().Count() != filled.Count || filled.Exists(c => !EntityStore.Covers(entity, c)))
                throw new ArgumentException($"Machine '{def.Name}' is filled with '{def.Vessel}' in no cell, in one twice or in one that is not its own");
            var cells = filled.Select(c => (c, vessel, NetworkSides.All));
            if (type.Kinds.Contains(vessel)) throw new ArgumentException($"Machine '{def.Name}' is filled with '{def.Vessel}' and has a connection of that kind too");
            type.Parts = type.Parts.Concat(cells).ToArray();
        }
        else if (def.VesselCells != null) throw new ArgumentException($"Machine '{def.Name}' says where it is filled and not with what");
        var ports = PortsOf(def, type);
        type.Recipes = def.Recipes.Select(r => Resolve(def, r, ports)).ToArray();
        for (int i = 0; i < type.Recipes.Length; i++)
            for (int k = 0; k < i; k++)
                if (type.Recipes[k].Def.Name == type.Recipes[i].Def.Name) throw new ArgumentException($"Machine '{def.Name}' has two recipes called '{type.Recipes[i].Def.Name}'");
        if (def.Arm is { } arm)
        {
            if (def.Slots > 0 || def.Recipes.Count > 0 || def.Node != null || def.Intake != null || def.Outlet != null) throw new ArgumentException($"Machine '{def.Name}' is an arm; it can be nothing else besides");
            if (arm.Count < 1 || !(arm.Seconds >= 0) || arm.From == arm.To) throw new ArgumentException($"Machine '{def.Name}' is an arm that moves nothing");
            int steps = Math.Max(2, (int)Math.Min(1_000_000, Math.Round(arm.Seconds * 60 / Simulation.MaterialInterval)));
            (type.ArmBack, type.ArmThere) = (steps / 2, steps - steps / 2);
            type.ArmDrive = Media(def.Name, arm.Drive, NetworkPortRole.Input, ports);
        }
        if ((def.Reads != null || def.Regulates) && (def.Reads != null && def.Regulates || def.Slots > 0 || def.Recipes.Count > 0 || def.Node != null || def.Arm != null || def.Vessel != null || def.Connections.Count > 0 || def.Intake != null || def.Outlet != null))
            throw new ArgumentException($"Machine '{def.Name}' is a gauge or a regulator; it can be nothing else besides");
        if (def.Accepts.Count > 0) type.Accepts = def.Accepts.Select(g => Good(def.Name, g)).ToHashSet();
        if (def.Intake != null) type.IntakeGood = BulkGood(def, def.Intake);
        if (def.Outlet != null) type.OutletGood = BulkGood(def, def.Outlet);
        if (ports.Count > 0)
        {
            var node = def.Node ?? new NetworkNodeDef("machine " + def.Name, 0, ports.ToArray());
            type.OwnCycle = def.Node != null;
            type.Nodes = new NetworkNodeDef[4];
            for (int r = 0; r < 4; r++)
            {
                var laid = ports.Select(p => p with { Offset = Turning.Cell(p.Offset, entity.Size, r) }).ToArray();
                string name = def.Node != null ? $"machine {def.Name}" : node.Name;
                type.Nodes[r] = _networks().Catalog.AddNode(node.Relaid($"{name}@{r * 90}", laid, Turning.Cell(node.HeatOffset, entity.Size, r)));
            }
        }
        _types.Add(def.Name, type);
        _defs.Add(def);
        _unbound = true;
        return def;
    }

    private int Good(string who, string name)
    {
        int good = _world.EntityDefs.IndexOf(name);
        if (good < 0) throw new ArgumentException($"'{who}' deals in '{name}', but there is no such entity type");
        if (!_world.EntityDefs.All[good].Carriable) throw new ArgumentException($"'{who}' deals in '{name}', which cannot be carried");
        return good;
    }

    private int BulkGood(MachineDef def, BulkPort port)
    {
        int good = Good(def.Name, port.Good);
        if (_world.EntityDefs.All[good].Bulk is not { } bulk || !_world.Materials.TryId(bulk, out ushort mat) || _world.Materials[mat].Kind is not (MaterialKind.Granular or MaterialKind.Liquid))
            throw new ArgumentException($"Machine '{def.Name}': '{port.Good}' is not a measure of a material that lies about loose (EntityDef.Bulk)");
        if (port.UnitsPerStep < 1) throw new ArgumentException($"Machine '{def.Name}' moves no '{port.Good}'");
        return good;
    }

    /// <summary>The ports of a machine's node, laid for rotation 0: those of a node of its own put where the connections say, or one for each connection.</summary>
    private List<NetworkPortDef> PortsOf(MachineDef def, MachineType type)
    {
        var ports = new List<NetworkPortDef>();
        if (def.Node != null)
        {
            ports.AddRange(def.Node.Ports);
            foreach (var c in def.Connections)
            {
                if (c.Port < 0 || c.Port >= ports.Count) throw new ArgumentException($"Machine '{def.Name}': the connection for '{c.Kind}' has to say which port of its node it is");
                ports[c.Port] = ports[c.Port] with { Offset = c.Cell };
            }
            return ports;
        }
        var catalog = _networks;
        for (int i = 0; i < def.Connections.Count; i++)
        {
            var c = def.Connections[i];
            string medium = catalog().Catalog.Kinds[type.Kinds[i]].Medium;
            if (ports.Exists(p => p.Medium == medium && (p.Role == c.Role || p.Role == NetworkPortRole.Storage || c.Role == NetworkPortRole.Storage)))
                throw new ArgumentException($"Machine '{def.Name}' has two connections that take or give '{medium}'; one connection can have several sides");
            int most = 1;
            if (def.Arm is { } arm && c.Role != NetworkPortRole.Output) most = Math.Max(most, 2 * Sum(arm.Drive, medium));
            foreach (var r in def.Recipes)
            {
                var (once, always) = c.Role == NetworkPortRole.Output ? (r.MediaOut, r.Gives) : (r.MediaIn, r.Drive);
                most = Math.Max(most, 2 * (Sum(once, medium) + Sum(always, medium)));
            }
            int buffer = c.Buffer > 0 ? c.Buffer : most;
            ports.Add(c.Role == NetworkPortRole.Storage ? NetworkPortDef.Store(medium, buffer) with { Offset = c.Cell }
                : new NetworkPortDef(c.Role, medium, 1) { Capacity = buffer, Offset = c.Cell });
        }
        return ports;

        static int Sum(IReadOnlyList<MediumAmount> list, string medium) => list.Where(m => m.Medium == medium).Sum(m => m.Units);
    }

    private ResolvedRecipe Resolve(MachineDef def, Recipe r, List<NetworkPortDef> ports)
    {
        string who = $"{def.Name}: {r.Name}";
        if (r.Name.Length == 0) throw new ArgumentException($"Machine '{def.Name}' has a recipe without a name");
        if (def.Node != null) throw new ArgumentException($"Machine '{def.Name}' has a node with a recipe of its own; it cannot have others besides");
        if (!(r.Seconds >= 0)) throw new ArgumentException($"Recipe '{who}' takes no possible time");
        foreach (var g in r.In) if (g.Count < 1) throw new ArgumentException($"Recipe '{who}' uses no '{g.Good}'");
        foreach (var g in r.Out) if (g.Count < 1 || g.Every < 1) throw new ArgumentException($"Recipe '{who}' makes no '{g.Good}'");
        if (r.In.DistinctBy(g => g.Good).Count() < r.In.Count) throw new ArgumentException($"Recipe '{who}' lists an ingredient twice");
        return new ResolvedRecipe(r)
        {
            In = r.In.Select(g => (Good(who, g.Good), g.Count)).ToArray(),
            Out = r.Out.Select(g => (Good(who, g.Good), g.Count, g.Every)).ToArray(),
            MediaIn = Media(who, r.MediaIn, NetworkPortRole.Input, ports), Drive = Media(who, r.Drive, NetworkPortRole.Input, ports),
            MediaOut = Media(who, r.MediaOut, NetworkPortRole.Output, ports), Gives = Media(who, r.Gives, NetworkPortRole.Output, ports),
        };
    }

    private static (int, int)[] Media(string who, IReadOnlyList<MediumAmount> list, NetworkPortRole role, List<NetworkPortDef> ports) => list.Select(m =>
        {
            int port = ports.FindIndex(p => p.Medium == m.Medium && (p.Role == role || p.Role == NetworkPortRole.Storage));
            if (port < 0 || m.Units < 1) throw new ArgumentException($"'{who}' needs a connection that {(role == NetworkPortRole.Input ? "takes" : "gives")} '{m.Medium}', and at least one unit of it");
            long together = list.Where(o => o.Medium == m.Medium).Sum(o => (long)o.Units);
            if (together > (ports[port].Role == NetworkPortRole.Storage ? ports[port].Amount : ports[port].Capacity))
                throw new ArgumentException($"'{who}' moves more '{m.Medium}' at once than its connection has room for");
            return (port, m.Units);
        }).ToArray();

    // ---- machines ----

    /// <summary>Every machine and box, in order of id.</summary>
    public IReadOnlyList<Machine> All
    {
        get { Refresh(); return _all; }
    }

    /// <summary>The machine an entity is, or null.</summary>
    public Machine? Of(Entity entity)
    {
        Refresh();
        return _byId.GetValueOrDefault(entity.Id) is { } m && m.Entity == entity ? m : null;
    }

    private Machine Require(Entity entity) => Of(entity) ?? throw new ArgumentException($"{entity} is not a machine", nameof(entity));

    /// <summary>Has a machine work by one of its recipes from its next run on; the same as setting its "recipe" state.</summary>
    public void Choose(Entity machine, string recipe)
    {
        if (Require(machine).Type is { } type && !Array.Exists(type.Recipes, r => r.Def.Name == recipe))
            throw new ArgumentException($"{machine} has no recipe '{recipe}'", nameof(recipe));
        machine.Set(StateKeys.Recipe, recipe);
    }

    /// <summary>Switches a machine on or off; the same as setting its "on" state. One without that state is on.</summary>
    public void Switch(Entity machine, bool on) => machine.Set(StateKeys.On, on);

    /// <summary>Breaks off the run a machine is in the middle of. The goods that went into it are back among its ingredients; media are not.</summary>
    public void Abort(Entity machine) => Abort(Require(machine));

    private static void Abort(Machine m)
    {
        for (int i = 0; i < m.Taken.Kinds; i++) m.In.Add(m.Taken[i].Good, m.Taken[i].Count);
        m.Taken.Clear();
        m.Run = null;
        m.RunName = "";
        m.Progress = 0;
    }

    // ---- goods in and out ----

    /// <summary>How many of a kind of goods a machine or box would take in now: ingredients of the chosen recipe, or what a box has slots for.</summary>
    public int RoomFor(Entity machine, EntityDef good) => Of(machine) is { } m ? RoomFor(m, _world.EntityDefs.IndexOf(good.Name)) : 0;

    internal int RoomFor(Machine m, int good)
    {
        if (m.Type is not { } type || good < 0) return 0;
        if (type.Def.Slots > 0)
            return (type.Accepts == null || type.Accepts.Contains(good)) && _world.EntityDefs.All[good].Carriable ? m.Out.Room(_world.EntityDefs, good, type.Def.Slots) : 0;
        if (m.Wanted is not { } recipe) return 0;
        foreach (var (g, count) in recipe.In)
            if (g == good) return (int)Math.Clamp((long)type.Def.HoldsRuns * count - m.In.Of(good), 0, EntityStore.MaxCount);
        return 0;
    }

    /// <summary>
    /// Puts goods into a machine or box out of nowhere, or out of somewhere the caller takes them
    /// from; returns how many it took. Agents do this with the job <see cref="JobNames.Load"/>.
    /// </summary>
    public int Put(Entity machine, EntityDef good, int count) =>
        Of(machine) is { } m ? Put(m, _world.EntityDefs.IndexOf(good.Name), count) : 0;

    internal int Put(Machine m, int good, int count)
    {
        int n = Math.Clamp(count, 0, RoomFor(m, good));
        if (n > 0) (m.Def!.Slots > 0 ? m.Out : m.In).Add(good, n);
        return n;
    }

    /// <summary>Takes goods out of a machine or box: what it has made or stores, and then its ingredients. Returns how many there were. They are the caller's then.</summary>
    public int Take(Entity machine, EntityDef good, int count) =>
        Of(machine) is { } m ? Take(m, _world.EntityDefs.IndexOf(good.Name), count) : 0;

    private static int Take(Machine m, int good, int count)
    {
        if (count <= 0) return 0;
        int made = Math.Min(count, m.Out.Of(good)), left = Math.Min(count - made, m.In.Of(good));
        m.Out.Add(good, -made);
        m.In.Add(good, -left);
        return made + left;
    }

    /// <summary>How many of a kind a machine or box holds; those in the run under way are not counted.</summary>
    public int CountOf(Entity machine, EntityDef good) =>
        Of(machine) is { } m && _world.EntityDefs.IndexOf(good.Name) is var g ? m.Out.Of(g) + m.In.Of(g) : 0;

    /// <summary>What a machine has ready to be taken away, or a box holds.</summary>
    public void GoodsOut(Machine m, List<GoodsAmount> into) => List(m.Out, into);
    /// <summary>The ingredients waiting in a machine.</summary>
    public void GoodsIn(Machine m, List<GoodsAmount> into) => List(m.In, into);
    /// <summary>What went into the run under way, or is in the grip of an arm.</summary>
    public void GoodsAtWork(Machine m, List<GoodsAmount> into)
    {
        List(m.Taken, into);
        if (m.ArmHas > 0) into.Add(new(_world.EntityDefs.All[m.ArmGood].Name, m.ArmHas));
    }

    private void List(Stock stock, List<GoodsAmount> into)
    {
        for (int i = 0; i < stock.Kinds; i++) into.Add(new(_world.EntityDefs.All[stock[i].Good].Name, stock[i].Count));
    }

    /// <summary>What has been made and used of a kind of goods since the world began.</summary>
    public GoodsLedger Ledger(EntityDef good) =>
        _ledger.TryGetValue(_world.EntityDefs.IndexOf(good.Name), out var l) ? new(l[0], l[1], l[2], l[3]) : default;

    private void Book(int good, int column, long count)
    {
        if (!_ledger.TryGetValue(good, out var l)) _ledger[good] = l = new long[4];
        l[column] = Math.Min(MaxLedger, l[column] + count);
    }

    /// <summary>All of a kind that machines and boxes hold, the runs under way included.</summary>
    public long Held(EntityDef good)
    {
        Refresh();
        int g = _world.EntityDefs.IndexOf(good.Name);
        long sum = 0;
        foreach (var m in _all) sum += m.In.Of(g) + m.Out.Of(g) + m.Taken.Of(g) + (m.ArmGood == g ? m.ArmHas : 0);
        return sum;
    }

    /// <summary>Is a machine like one just made, so that nothing is lost if it is only counted?</summary>
    private bool IsBlank(Machine m)
    {
        if (m.In.Kinds + m.Out.Kinds + m.Taken.Kinds + m.Kept.Count > 0 || m.LooseIn + m.LooseOut + m.Damage + m.ArmHas > 0 || m.RunName.Length > 0) return false;
        if (Array.Exists(m.Ails, a => a.Amount > 0)) return false; // (warm alone does not count: a lamp that has just been put out goes on the stack)
        if (m.Type is { } type && Array.Exists(type.Recipes, r => Array.Exists(r.Out, o => m.RunsDone % o.Every != 0))) return false; // on the way to a by-product
        if (m.NodeFound == null && m.NodeId >= 0)
        {
            _ = _networks().Nodes; // a file is read then, if the game has defined all it names; until then nobody can say what is in the machine
            if (_networks().HasPendingState) return false;
            FindNode(m);
        }
        if (m.NodeFound is { } node)
            for (int p = 0; p < node.PortCount; p++)
                if (node.Level(p) > 0) return false;
        if (m.Type != null && Array.Exists(m.Own, own => own))
        {
            _ = _networks().Nodes; // as above
            if (_networks().HasPendingState) return false;
            for (int i = 0; i < m.Own.Length && i < m.Type.Parts.Length; i++)
                if (IsLost(m, i)) return false; // burst, and nobody has looked yet
        }
        return true;
    }

    // ---- damage ----

    /// <summary>
    /// Damages a machine. At its <see cref="MachineDef.HitPoints"/> it is broken, or gone if it is of a kind that
    /// falls apart. Returns true if that happened now.
    /// </summary>
    public bool Hit(Entity machine, int amount)
    {
        var m = Require(machine);
        if (m.Def is not { HitPoints: > 0 } def || amount <= 0 || m.Broken) return false;
        m.Damage = (int)Math.Min(def.HitPoints, (long)m.Damage + amount);
        if (m.Damage < def.HitPoints) return false;
        if (def.FallsApart) Destroy(machine);
        else
        {
            m.Broken = true;
            Enable(m);
            Tell(m);
        }
        return true;
    }

    /// <summary>Broken by a fault of its own, within a step: told with the rest of it.</summary>
    internal void BreakBy(Machine m)
    {
        if (m.Broken || m.Def is not { HitPoints: > 0 } def) return;
        m.Damage = def.HitPoints;
        m.Broken = true;
        Enable(m);
        SetStatus(m, MachineStatus.Broken);
    }

    /// <summary>
    /// Takes damage off a machine; a broken one works again once all of it is gone. Returns how much there was to mend: 0 for one whose
    /// definition the game no longer has, as nobody knows what it is made of. It stays as it is until there is one again.
    /// </summary>
    public int Mend(Entity machine, int amount)
    {
        var m = Require(machine);
        if (m.Type == null) return 0;
        int mended = Math.Clamp(amount, 0, m.Damage);
        m.Damage -= mended;
        if (m.Damage > 0 || !m.Broken) return mended;
        m.Broken = false;
        m.Lost = Array.Empty<bool>();
        if (m.Joined && m.Own.Length > 0)
        {
            _networks().LoadPendingState();
            LayParts(m);
        }
        Enable(m);
        Tell(m);
        Faults.Repaired(m);
        return mended;
    }

    /// <summary>What a machine has suffered, also if a piece of it has only just burst. Null if nothing. Changes nothing.</summary>
    internal MachineWear? WearOf(Entity machine)
    {
        if (Of(machine) is not { Def.HitPoints: > 0 } m) return null;
        var lost = m.Lost;
        if (Array.Exists(m.Own, own => own))
        {
            _ = _networks().Nodes; // a file is read then
            if (!_networks().HasPendingState)
                for (int i = 0; i < m.Own.Length && i < m.Type!.Parts.Length; i++)
                    if (IsLost(m, i))
                    {
                        if (lost == m.Lost) lost = m.Lost.Length > 0 ? (bool[])m.Lost.Clone() : new bool[m.Own.Length];
                        lost[i] = true;
                    }
        }
        bool burst = lost != m.Lost && !m.Broken;
        int damage = burst ? m.Def!.HitPoints : m.Damage;
        return damage == 0 ? null : new MachineWear(damage, m.Broken || burst, lost);
    }

    /// <summary>One that has just been put there is as worn as this. For the change that made it, before anybody is told.</summary>
    internal void Wear(Entity machine, MachineWear wear)
    {
        if (!_types.TryGetValue(machine.Def.Name, out var type) || type.Def.HitPoints == 0) return;
        var m = Known(machine)!;
        m.Damage = Math.Min(wear.Damage, type.Def.HitPoints);
        m.Broken = wear.Broken;
        m.Lost = (bool[])wear.Lost.Clone();
        _stale.Add(m.Id);
    }

    /// <summary>Destroys a machine: pipes that were joined to it are left with open ends, and what it held lies where it stood.</summary>
    public void Destroy(Entity machine)
    {
        Require(machine).Wrecked = true;
        _world.Entities.Remove(machine);
    }

    // ---- coming, going and moving ----

    /// <summary>
    /// Brings machines in line with what has become of their entities. Done as soon as the change is told,
    /// at the start of a step, and before any answer is given, so nobody sees a machine that has moved without its pipes.
    /// </summary>
    internal void Refresh()
    {
        if ((_stale.Count == 0 && !_unbound && !_unwired) || !_world.IsWhole || _world.BeingLoaded) return;
        int loads = _world.LoadCount;
        _world.BeginChange();
        try
        {
            if (_unbound) Bind();
            // First all of them leave, then they settle: of two that move at once none may take the other's pieces, about to go, for somebody else's.
            foreach (int id in _stale)
                if (_byId.GetValueOrDefault(id) is { Joined: true } m && _world.Entities.Get(id) is var e && (e == null || (m.Type != null && !StandsAsBefore(m, e)))) Depart(m);
            while (_stale.Count > 0)
            {
                int id = _stale.Min;
                _stale.Remove(id);
                Look(id);
                _unwired = true;
            }
            Wire();
        }
        finally { _world.EndChange(); }
        while (_torn.Count > 0 && _world.LoadCount == loads)
        {
            var gone = _torn[0];
            _torn.RemoveAt(0);
            _networks().TellDestroyed(gone);
        }
        if (_world.LoadCount == loads) TellNews();
    }

    /// <summary>After a load or a new definition: finds the entity and the type of every record, and what does not agree.</summary>
    private void Bind()
    {
        _unbound = false;
        _unwired = true;
        var store = _world.Entities;
        foreach (var m in _all)
        {
            var e = m.Entity = store.Get(m.Id);
            m.Type = _types.GetValueOrDefault(m.TypeName);
            Faults.Fit(m);
            if (e == null) { _stale.Add(m.Id); continue; }
            if (m.Type == null) continue;
            ReadState(m);
            if (Array.Exists(m.Ails, a => a.Amount > 0))
            {
                // Before the networks take their next step: their nodes do not keep it themselves.
                _networks().LoadPendingState();
                FindNode(m);
                Faults.Apply(m);
            }
            if (m.Run == null && m.RunName.Length > 0 && (m.Run = Array.Find(m.Type.Recipes, r => r.Def.Name == m.RunName)) == null) Abort(m); // not made here any more
            bool stands = e.Placement == EntityPlacement.Cells;
            if (stands != m.Joined || (stands && (e.Cell != m.Cell || e.Rotation != m.Rotation || m.Own.Length != m.Type.Parts.Length))) _stale.Add(m.Id);
        }
        Faults.AllFitted();
        if (_types.Count == 0) return;
        foreach (var e in store.All)
            if (!_byId.ContainsKey(e.Id) && _types.ContainsKey(e.Def.Name)) _stale.Add(e.Id);
    }

    private void Look(int id)
    {
        var e = _world.Entities.Get(id);
        var m = _byId.GetValueOrDefault(id);
        if (e == null)
        {
            if (m == null) return;
            if (m.Joined) Depart(m);
            m.NodeBefore = null;
            m.Governed = null;
            m.Metered = null;
            m.Entity = null;
            m.Status = MachineStatus.Away;
            Unwire(m);
            Abort(m);
            if (m.ArmHas > 0) m.Out.Add(m.ArmGood, m.ArmHas);
            (m.ArmGood, m.ArmHas, m.ArmSteps) = (-1, 0, 0);
            if (!Spill(m)) { if (!_homeless.Contains(m)) _homeless.Add(m); }
            else Forget(m);
            return;
        }
        if (m == null)
        {
            if (!_types.TryGetValue(e.Def.Name, out var type)) return;
            m = Note(e, type);
        }
        if (m.Type == null) return;
        ReadState(m);
        bool stands = e.Placement == EntityPlacement.Cells;
        if (m.Joined && StandsAsBefore(m, e))
        {
            Enable(m);
            NameNode(m);
            return;
        }
        if (m.Joined) Depart(m);
        var (before, governed, metered) = (m.NodeBefore, m.Governed, m.Metered);
        (m.NodeBefore, m.Governed, m.Metered) = (null, null, null);
        if (!stands)
        {
            SetStatus(m, MachineStatus.Away);
            return;
        }
        Join(m, e);
        if (before != null && m.NodeFound is { } node)
        {
            _networks().SetPriority(node, before.Priority);
            node.Throttle = before.Throttle;
            node.Opening = before.Opening;
            node.Name ??= before.Name;
            _networks().HandOn(governed!, node);
            _networks().HandOn(metered!, node);
        }
        Faults.Apply(m);
        if (m.Broken) SetStatus(m, MachineStatus.Broken);
        else if (m.Status == MachineStatus.Away) SetStatus(m, MachineStatus.Idle);
    }

    /// <summary>The machine an entity is or, as it has only just been put there, will be once the change is made.</summary>
    internal Machine? Known(Entity e) => _byId.GetValueOrDefault(e.Id) ?? (_types.TryGetValue(e.Def.Name, out var type) ? Note(e, type) : null);

    private Machine Note(Entity e, MachineType type)
    {
        var m = new Machine(this, e.Id) { Type = type, TypeName = e.Def.Name, Entity = e };
        _byId.Add(e.Id, m);
        Faults.Fit(m);
        int at = _all.Count;
        while (at > 0 && _all[at - 1].Id > e.Id) at--;
        _all.Insert(at, m);
        return m;
    }

    private static bool StandsAsBefore(Machine m, Entity? e) =>
        e is { Placement: EntityPlacement.Cells } && m.Cell == e.Cell && m.Rotation == e.Rotation && m.Own.Length == m.Type!.Parts.Length;

    /// <summary>
    /// Takes the pieces and the node of a machine away from where it stood. If it only goes elsewhere, what of it has burst is noticed
    /// before, as afterwards nobody could tell, and its node keeps how it is set, its name and what governs it.
    /// </summary>
    private void Depart(Machine m)
    {
        bool gone = _world.Entities.Get(m.Id) == null;
        if (!gone && m.Type != null && (m.NodeId >= 0 || m.Own.Length > 0))
        {
            _networks().LoadPendingState(); // right after a load the networks may not have read theirs yet
            FindNode(m);
            LookForLost(m);
            if ((m.NodeBefore = m.NodeFound) is { } node) (m.Governed, m.Metered) = (_networks().ControlsOf(node), _networks().MetersOf(node));
        }
        Leave(m, gone);
    }

    /// <summary>Levers, gauges' controls and levels find the node by the name the entity has for rules.</summary>
    private static void NameNode(Machine m)
    {
        if (m.NodeFound is { } node && m.Entity!.Get(Scenarios.Scenario.EntityNameKey).AsText is { Length: > 0 } name && node.Name != name) node.Name = name;
    }

    private void Forget(Machine m)
    {
        Faults.Gone(m);
        _byId.Remove(m.Id);
        _all.Remove(m);
        _homeless.Remove(m);
    }

    private void ReadState(Machine m)
    {
        var e = m.Entity!;
        m.SwitchedOn = e.Get(StateKeys.On).Kind == EntityValueKind.None || e.IsOn;
        string filter = m.Type!.ArmThere > 0 ? e.Get(StateKeys.Filter).AsText : "";
        m.Filter = filter.Length > 0 ? _world.EntityDefs.IndexOf(filter) is >= 0 and var good ? good : -2 : -1; // of what there is not, nothing
        var recipes = m.Type.Recipes;
        string chosen = e.Get(StateKeys.Recipe).AsText;
        m.Wanted = chosen.Length > 0 ? Array.Find(recipes, r => r.Def.Name == chosen) : recipes.Length == 1 ? recipes[0] : null;
    }

    /// <summary>Is a piece of pipe the end of a machine's connection, laid with it and gone with it, and nobody else's to take away?</summary>
    public bool IsConnection(Int3 cell, ushort kind)
    {
        Refresh();
        foreach (var e in _world.Entities.At(cell))
            if (_byId.TryGetValue(e.Id, out var m) && m.Entity == e && m.Type != null)
                for (int i = 0; i < m.Own.Length; i++)
                    if (m.Own[i] && m.Type.Parts[i].Kind == kind && PartCell(m, i) == cell) return true;
        return false;
    }

    /// <summary>
    /// All cells of the vessel that a piece belongs to, as far as they are laid, in the order of its parts; null if it is part of none. Goes by where the pieces
    /// were laid and not by where the entity is now, for the networks ask in the middle of their step, and by the definition also right after a load.
    /// </summary>
    internal List<Int3>? VesselWith(Int3 cell, ushort kind)
    {
        foreach (var m in _all)
        {
            if (!m.Joined || (m.Type ?? _types.GetValueOrDefault(m.TypeName)) is not { Def.Vessel: { } vessel } type || m.Own.Length != type.Parts.Length) continue;
            if (!_networks().Catalog.TryKindId(vessel, out ushort holds) || holds != kind) continue;
            List<Int3>? cells = null;
            bool here = false;
            for (int i = 0; i < m.Own.Length; i++)
            {
                if (!m.Own[i] || type.Parts[i].Kind != kind) continue;
                var at = m.Cell + Turning.Cell(type.Parts[i].Cell, type.Entity.Size, m.Rotation);
                (cells ??= new()).Add(at);
                here |= at == cell;
            }
            if (here) return cells;
        }
        return null;
    }

    /// <summary>
    /// The cells of what has burst, for whoever shows it or has it do something: all of a boiler, that goes as a whole and is told once, and otherwise the one of the news.
    /// </summary>
    public IReadOnlyList<Int3> CellsOf(NetworkAlarm burst)
    {
        if (_networks().Catalog.Kinds[burst.Kind].Blast > 0)
            foreach (var m in _all)
            {
                if (m is not { Joined: true, Type: { Def.Vessel: not null } type }) continue;
                var cells = Enumerable.Range(0, type.Parts.Length).Where(i => type.Parts[i].Kind == burst.Kind).Select(i => PartCell(m, i)).ToList();
                if (cells.Contains(burst.Cell)) return cells;
            }
        return new[] { burst.Cell };
    }

    private static Int3 PartCell(Machine m, int part) => m.Cell + Turning.Cell(m.Type!.Parts[part].Cell, m.Type.Entity.Size, m.Rotation);

    /// <summary>Lays those of its own pieces that are not there, but for what has burst.</summary>
    private void LayParts(Machine m)
    {
        for (int i = 0; i < m.Own.Length; i++)
            if (!m.Own[i] && !(m.Lost.Length > 0 && m.Lost[i])) m.Own[i] = _networks().AddSegment(PartCell(m, i), m.Type!.Parts[i].Kind, Turning.Sides(m.Type.Parts[i].Sides, m.Rotation));
    }

    private bool IsLost(Machine m, int part) => m.Own[part] && !_networks().TryGetSegment(PartCell(m, part), m.Type!.Parts[part].Kind, out _);

    /// <summary>Has a piece of its own burst or been broken? Then it is out of order.</summary>
    private void LookForLost(Machine m)
    {
        if (m.Own.Length != m.Type!.Parts.Length) return; // the game has changed what it is made of
        bool lost = false;
        for (int i = 0; i < m.Own.Length; i++)
            if (IsLost(m, i))
            {
                m.Own[i] = false;
                lost = true;
                if (m.Def!.HitPoints == 0) continue; // nothing breaks it, and nobody could mend it: it has all of them again once it is put elsewhere
                if (m.Lost.Length == 0) m.Lost = new bool[m.Own.Length];
                m.Lost[i] = true;
            }
        if (!lost || m.Broken || m.Def!.HitPoints == 0) return;
        m.Damage = m.Def.HitPoints;
        m.Broken = true;
        Enable(m);
    }

    private void Join(Machine m, Entity e)
    {
        var type = m.Type!;
        m.Joined = true;
        m.Cell = e.Cell;
        m.Rotation = e.Rotation;
        m.Own = new bool[type.Parts.Length];
        if (m.Lost.Length > 0 && m.Lost.Length != m.Own.Length) Array.Resize(ref m.Lost, m.Own.Length); // the game has changed what it is made of
        if (type.Nodes == null && type.Parts.Length == 0) return;
        var nets = _networks();
        nets.LoadPendingState();
        LayParts(m);
        if (type.Nodes == null) return;
        var node = m.NodeFound = nets.AddNode(type.Nodes[e.Rotation], e.Cell);
        m.NodeId = node.Id;
        node.Opening = type.Def.Opening;
        foreach (var (medium, units) in m.Kept)
            for (int p = 0, left = units; p < node.PortCount && left > 0; p++)
                if (node.Def.Ports[p].Medium == medium) left -= node.Add(p, left);
        m.Kept.Clear();
        Enable(m);
        NameNode(m);
    }

    private void Leave(Machine m, bool gone)
    {
        m.Joined = false;
        if (m.NodeId < 0 && !Array.Exists(m.Own, own => own))
        {
            m.Own = Array.Empty<bool>();
            return;
        }
        var nets = _networks();
        // (If the game has yet to define the machine it has yet to define its pipes: they are not read before.)
        if (m.Type != null) nets.LoadPendingState();
        if (!nets.HasPendingState) FindNode(m);
        if (m.NodeFound is { } node)
        {
            if (!gone)
                for (int p = 0; p < node.PortCount; p++)
                    if (node.Level(p) > 0) m.Kept.Add((node.Def.Ports[p].Medium, node.Remove(p, node.Level(p))));
            nets.RemoveNode(node);
        }
        m.NodeFound = null;
        m.NodeId = -1;
        // (Where the parts of a machine are that the game no longer defines, nobody can say.)
        for (int i = 0; m.Type != null && i < m.Own.Length && i < m.Type.Parts.Length; i++)
        {
            if (!m.Own[i]) continue;
            var cell = PartCell(m, i);
            if (!m.Wrecked) nets.RemoveSegment(cell, m.Type.Parts[i].Kind);
            else if (nets.TearOut(cell, m.Type.Parts[i].Kind, out var torn)) _torn.Add(torn);
        }
        m.Own = Array.Empty<bool>();
    }

    internal NetworkNode? LookUpNode(Machine m)
    {
        if (m.NodeId >= 0 && !_networks().HasPendingState) FindNode(m);
        return m.NodeFound;
    }

    /// <summary>The node of a machine that came with a file, once the networks have read theirs. (One they had to drop is laid anew.)</summary>
    private void FindNode(Machine m)
    {
        if (m.NodeFound != null || m.NodeId < 0) return;
        var nodes = _networks().Nodes;
        int low = 0, high = nodes.Count - 1;
        while (low <= high)
        {
            int mid = (low + high) / 2;
            if (nodes[mid].Id == m.NodeId) { m.NodeFound = nodes[mid]; return; }
            if (nodes[mid].Id < m.NodeId) low = mid + 1; else high = mid - 1;
        }
        m.NodeId = -1;
    }

    private void Enable(Machine m)
    {
        if (m.NodeFound == null && m.NodeId >= 0)
        {
            _networks().LoadPendingState(); // an edit, like any other to pipes that came with a file
            FindNode(m);
        }
        if (m.NodeFound is { } node) node.Enabled = m.SwitchedOn && !m.Broken;
    }

    /// <summary>Puts down what a machine that is gone held, in and around where it stood. False if some of it found no place; it stays in the record then.</summary>
    private bool Spill(Machine m)
    {
        var defs = _world.EntityDefs;
        var size = m.Type == null ? new Int3(1, 1, 1) : EntityStore.Turned(m.Type.Entity, m.Rotation);
        foreach (var stock in new[] { m.In, m.Out })
            for (int i = stock.Kinds - 1; i >= 0; i--)
            {
                var (good, count) = stock[i];
                int left = count;
                for (int ring = 0; ring <= 1 && left > 0; ring++)
                    for (int z = -ring; z < size.Z + ring && left > 0; z++)
                        for (int x = -ring; x < size.X + ring && left > 0; x++)
                            left -= _world.Entities.SpawnGoods(defs.All[good], m.Cell + new Int3(x, FootLevel(m), z), left);
                stock.Add(good, left - count);
            }
        // What was not yet, or no longer, a whole one of the goods lies there loose as it was.
        if (m.LooseIn > 0 && m.Type is { IntakeGood: >= 0 } hopper) m.LooseIn -= PourAround(m, hopper.IntakeGood, m.LooseIn, size);
        if (m.LooseOut > 0 && m.Type is { OutletGood: >= 0 } chute) m.LooseOut -= PourAround(m, chute.OutletGood, m.LooseOut, size);
        return m.In.Kinds + m.Out.Kinds == 0 && (m.Type == null || m.LooseIn + m.LooseOut == 0);
    }

    /// <summary>Pours loose material out where a machine stood, or beside it. Returns how much found a place.</summary>
    private int PourAround(Machine m, int good, int units, Int3 size)
    {
        ushort mat = _world.Materials.Id(_world.EntityDefs.All[good].Bulk!);
        int left = units;
        for (int ring = 0; ring <= 1; ring++)
            for (int z = -ring; z < size.Z + ring; z++)
                for (int x = -ring; x < size.X + ring; x++)
                    for (int n = Math.Min(left, byte.MaxValue); n > 0; n /= 2)
                        while (n <= left && _materials.Deposit(m.Cell.X + x, m.Cell.Z + z, m.Cell.Y + FootLevel(m), mat, n)) left -= n;
        return units - left;
    }

    private static int FootLevel(Machine m) => m.Type == null ? 0 : EntityStore.FootLevel(m.Type.Entity);

    // ---- telling ----

    private void SetStatus(Machine m, MachineStatus status, string what = "")
    {
        if (m.Status == status && m.For == what) return;
        m.Status = status;
        m.For = what;
        _news.Add((m, status, what));
        if (m.Entity != null) StatusNoted?.Invoke(m);
    }

    /// <summary>Works out anew what a machine that was damaged or mended is, and tells it.</summary>
    private void Tell(Machine m)
    {
        SetStatus(m, m.Broken ? MachineStatus.Broken : m.SwitchedOn ? MachineStatus.Idle : MachineStatus.Off);
        TellNews();
    }

    /// <summary>All of it to everybody, also if somebody fails; nothing more once a file was loaded.</summary>
    private void TellNews()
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
                if (i > World.MaxAnswers) throw new InvalidOperationException($"Handlers of machines set each other off without end; the last was {_news[i].Machine}");
                var m = _news[i].Machine;
                // What has changed again meanwhile is told by the later piece of news.
                if (m.Entity == null || m.Status != _news[i].Status || m.For != _news[i].For) continue;
                try { StatusChanged?.Invoke(m); }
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

    private bool _telling;
}
