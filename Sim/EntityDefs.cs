using System.Globalization;

namespace Sim;

public enum EntityValueKind : byte { None, Bool, Number, Text }

/// <summary>
/// One value in an entity's property bag: a flag, a number or a text. The default value
/// (kind None) stands for "not set" and reads as false, 0 and "".
/// </summary>
public readonly record struct EntityValue
{
    private readonly double _number;
    private readonly string? _text;

    private EntityValue(EntityValueKind kind, double number, string? text)
    {
        Kind = kind;
        _number = number;
        _text = text;
    }

    public EntityValueKind Kind { get; }

    public bool AsBool => Kind switch
    {
        EntityValueKind.Bool or EntityValueKind.Number => _number != 0,
        EntityValueKind.Text => !string.IsNullOrEmpty(_text),
        _ => false,
    };

    public double AsNumber => Kind is EntityValueKind.Bool or EntityValueKind.Number ? _number : 0;

    public string AsText => Kind switch
    {
        EntityValueKind.Text => _text ?? "",
        EntityValueKind.Bool => _number != 0 ? "true" : "false",
        EntityValueKind.Number => _number.ToString("R", CultureInfo.InvariantCulture),
        _ => "",
    };

    public static EntityValue Of(bool value) => new(EntityValueKind.Bool, value ? 1 : 0, null);
    public static EntityValue Of(double value) => new(EntityValueKind.Number, value, null);
    public static EntityValue Of(string value) => new(EntityValueKind.Text, 0, value);

    public static implicit operator EntityValue(bool value) => Of(value);
    public static implicit operator EntityValue(int value) => Of(value);
    public static implicit operator EntityValue(double value) => Of(value);
    public static implicit operator EntityValue(string value) => Of(value);

    public override string ToString() => AsText;
}

/// <summary>The verbs the foundation knows how to carry out. Games add their own names freely.</summary>
public static class VerbNames
{
    public const string Open = "open";
    public const string Close = "close";
    public const string Lock = "lock";
    public const string Unlock = "unlock";
    /// <summary>Pick the target up, from the world or out of a container.</summary>
    public const string Take = "take";
    /// <summary>Put a carried item (the "with" of the interaction) into the target container.</summary>
    public const string Put = "put";
    /// <summary>No built-in effect: a game registers what using a type of thing does.</summary>
    public const string Use = "use";
    /// <summary>Flip the "on" flag.</summary>
    public const string Toggle = "toggle";
    /// <summary>Put goods in hand (the "with" of the interaction) into a machine or box of counted goods.</summary>
    public const string Load = "load";
    /// <summary>Take as many of the first goods a machine or box gives out as one can carry.</summary>
    public const string Unload = "unload";
    /// <summary>Set something rolling, away from oneself (<see cref="EntityDef.Rolls"/>). See <see cref="Simulation.PushSpeed"/>.</summary>
    public const string Push = "push";
    /// <summary>Make the traps that hang on a thing harmless, if one knows of them. See <see cref="TrapSim.Disarming"/>.</summary>
    public const string Disarm = "disarm";
}

/// <summary>Names of the state values the foundation itself reads.</summary>
public static class StateKeys
{
    public const string Open = "open";
    public const string Locked = "locked";
    public const string On = "on";
    /// <summary>Text naming the key that fits a lock; on a key item, the lock it fits.</summary>
    public const string Key = "key";
    /// <summary>How many a stack counts; see <see cref="EntityStore.CountOf"/>.</summary>
    public const string Count = "count";
    /// <summary>Which of its recipes a machine works by; see <see cref="Machine"/>.</summary>
    public const string Recipe = "recipe";
    /// <summary>The one kind of goods an arm moves (section 30 of DESIGN.md); without it, whatever is wanted where it puts things.</summary>
    public const string Filter = "filter";
    /// <summary>Text naming how a lamp's light lives (<see cref="LightPlay"/>): "flicker", say.</summary>
    public const string Play = "play";
    /// <summary>Text naming what a thing keeps away: a line of salt, a charm over the door (<see cref="AgentBody.StoppedBy"/>).</summary>
    public const string Ward = "ward";
    /// <summary>Text naming what one sees with it in the hand and not without (<see cref="SeenIf.Through"/>).</summary>
    public const string Reveals = "reveals";
    /// <summary>Yes for a thing on a wall that one sees a reflection in (<see cref="SeenIf.InMirror"/>).</summary>
    public const string Mirror = "mirror";
}

/// <summary>Something that can be done to an entity of a type, and what it costs the one doing it.</summary>
public sealed record VerbDef(string Name, double Seconds = 0.5, int ActionPoints = 2);

/// <summary>
/// A type of entity, as data. Sizes are in cells. Blocking flags describe the entity
/// as it normally is; one that is <see cref="PassableWhenOpen"/> blocks nothing while open.
/// </summary>
public sealed record EntityDef(string Name)
{
    private static readonly IReadOnlyDictionary<string, EntityValue> NoValues = new Dictionary<string, EntityValue>();

    /// <summary>
    /// Extent at rotation 0. In cells: X by Y (height) by Z. On a wall face: X is the width
    /// along the wall and Y the height; on a floor face: X by Z.
    /// </summary>
    public Int3 Size { get; init; } = new(1, 1, 1);
    /// <summary>
    /// The cells it takes up at rotation 0, from its lowest corner, if that is not the whole box of <see cref="Size"/>: a wheel, an arch, a gantry. What it leaves
    /// free one walks and builds in. The box is no larger than they need. No wall or floor runs through it: where it reaches from storey to storey there has to be an opening. Null, the default: the box.
    /// </summary>
    public IReadOnlyList<Int3>? Shape { get; init; }
    /// <summary>
    /// Those of its cells that need something under them, if that is not the lowest row: the bed of an engine whose wheel hangs in a pit. One works around these if nothing
    /// else is said (<see cref="WorkPlaces"/>). Null, the default: the lowest row.
    /// </summary>
    public IReadOnlyList<Int3>? Foundation { get; init; }
    /// <summary>Where one stands for this or that, for things so large that it matters. None, the default: around it on the floor.</summary>
    public IReadOnlyList<WorkPlace> WorkPlaces { get; init; } = Array.Empty<WorkPlace>();

    /// <summary>Sits on a face between cells (door, window, switch, painting, vent) instead of occupying cells.</summary>
    public bool FaceMounted { get; init; }

    public bool BlocksMovement { get; init; }
    public bool BlocksSight { get; init; }
    /// <summary>
    /// What sound loses passing it, in metres of reach (see <see cref="Sound"/>); 0 for no
    /// effect, <see cref="double.PositiveInfinity"/> to stop it altogether.
    /// </summary>
    public double SoundLoss { get; init; }

    /// <summary>
    /// On a face: the share of the usual flow of gas, in 1/256, that gets past it while it is
    /// in the way (a door that is shut). 256 lets gas through freely, 0 seals; a few units
    /// make a door that leaks under its edge. See <see cref="GasSim"/>.
    /// </summary>
    public int GasPassage { get; init; } = 256;
    /// <summary>
    /// On a face: the most heat that crosses it while it is in the way, as the share of a
    /// temperature difference per step in 1/256, like <see cref="MaterialDef.Conductivity"/>
    /// of a thin wall (open air is <see cref="ThermalSim.AirConductivity"/>). Null leaves heat alone.
    /// </summary>
    public int? HeatConductivity { get; init; }

    private readonly int _insulation = 1;
    /// <summary>How many times less heat gets past it than <see cref="HeatConductivity"/> says; as <see cref="MaterialDef.Insulation"/>.</summary>
    public int Insulation { get => _insulation; init => _insulation = ThermalSim.CheckInsulation(value); }

    /// <summary>A lamp: lights its surroundings to this many metres while placed in the world or carried in hand (and switched on, if it has an "on" state); 0 for none. In a bag it is dark. See <see cref="Simulation.Lights"/>.</summary>
    public int LightRadius { get; init; }
    /// <summary>Light level in the lamp's own cell, falling off to nothing at <see cref="LightRadius"/>.</summary>
    public byte LightIntensity { get; init; } = 255;

    /// <summary>Has an open/closed state.</summary>
    public bool Openable { get; init; }
    /// <summary>While open it blocks neither movement nor sight nor sound: doors, gates, shutters.</summary>
    public bool PassableWhenOpen { get; init; }
    /// <summary>Extra path cost, in cells of walking, of a route that has to open this on the way.</summary>
    public float PassCost { get; init; } = 1f;

    public bool Carriable { get; init; }
    /// <summary>What one of it weighs; a stack weighs as many times that as it counts.</summary>
    public double Weight { get; init; }
    /// <summary>
    /// How much easier (above 1) or harder (below 1) to see it makes whoever carries it in hand: a
    /// bright banner, a cloak. Inside a bag it makes no difference. See <see cref="Simulation.VisibilityOf"/>.
    /// </summary>
    public double CarriedVisibility { get => _carriedVisibility; init => _carriedVisibility = Agent.Factor(value, nameof(CarriedVisibility)); }
    /// <summary>
    /// How much louder (above 1) or quieter (below 1) it makes whoever carries it, in hand or in a
    /// bag: a sack that clatters. See <see cref="Simulation.LoudnessOf"/>.
    /// </summary>
    public double CarriedLoudness { get => _carriedLoudness; init => _carriedLoudness = Agent.Factor(value, nameof(CarriedLoudness)); }
    private readonly double _carriedVisibility = 1, _carriedLoudness = 1;

    /// <summary>
    /// How many of it one entity can stand for, and one slot of a box or machine hold (see
    /// <see cref="EntityStore.CountOf"/>). 1, the default: every one is an entity of its own.
    /// </summary>
    public int Stack { get; init; } = 1;
    /// <summary>Name of the granular or liquid material this is a measured amount of (a basket of coal), if it is one. Hoppers and chutes turn the one into the other.</summary>
    public string? Bulk { get; init; }
    /// <summary>How much of <see cref="Bulk"/> one of it is; a cell holds 255.</summary>
    public int BulkUnits { get; init; } = 51;

    /// <summary>How many items it holds; 0 means it is not a container.</summary>
    public int Slots { get; init; }
    /// <summary>Total weight it holds.</summary>
    public double Capacity { get; init; } = double.PositiveInfinity;

    /// <summary>
    /// Keeps its cell at this temperature (°C) while placed in the world — and switched on, if
    /// it has an "on" state: a fireplace, a boiler. See <see cref="ThermalSim.SetSource"/>.
    /// </summary>
    public int? HeatSource { get; init; }
    /// <summary>Name of a gas it gives off under the same conditions, <see cref="GasPerStep"/> per gas step.</summary>
    public string? EmitsGas { get; init; }
    public int GasPerStep { get; init; }

    /// <summary>How it catches fire and burns while placed in the world (see <see cref="FireSim"/>); null, the default, does not. Burnt out, it is removed.</summary>
    public Flammability? Burn { get; init; }
    /// <summary>How much of it there is to burn, in the units of a material (a full block has 255).</summary>
    public int FuelUnits { get; init; } = 255;

    /// <summary>
    /// Goes on burning in somebody's hands: a torch, a lantern. It shines and uses up its fuel there, but lights
    /// nothing beside it unless the game says so (<see cref="FireSim.IgniteWith(Entity, FireTarget)"/>).
    /// While its bearer is taken out it waits. False, the default: it goes out when it is picked up.
    /// </summary>
    public bool BurnsInHand { get; init; }
    /// <summary>Such a thing is a lamp for as long as it burns, with the light its <see cref="Burn"/> says, in the hand and out of it.</summary>
    internal bool ShinesAsItBurns => BurnsInHand && Burn is { LightRadius: > 0 };
    /// <summary>A lamp of either kind, lit or not.</summary>
    internal bool IsLamp => LightRadius > 0 || ShinesAsItBurns;

    /// <summary>
    /// From which strength of an explosion on things of this type are told of by
    /// <see cref="HazardSim.EntityBlasted"/>, so that the game can break or throw them. Null, the default: never.
    /// </summary>
    public int? FeelsBlast { get; init; }

    /// <summary>
    /// One gets up and down on it (see <see cref="ClimbRules"/>): a ladder on a wall, on the side of a machine or standing free, or steep stairs. Null, the default: one does not.
    /// It is in nobody's way.
    /// </summary>
    public ClimbRules? Climb { get; init; }
    /// <summary>Too bulky to take along on a ladder or steep stairs, however light it is.</summary>
    public bool Unwieldy { get; init; }
    /// <summary>
    /// A railing or a low bar at the edge of a cell, one high: nobody walks through it, but one reaches, sees and throws over it, and what lies there runs under it.
    /// False, the default: what is in the way of a body on a face is in the way of a hand too.
    /// </summary>
    public bool ReachOver { get; init; }
    /// <summary>In the floor: while it is shut one stands and walks on it as on the floor around it, a hatch. False, the default: it only closes the gap.</summary>
    public bool Carries { get; init; }

    /// <summary>How it flies when it is thrown or shot, and what then becomes of it (see <see cref="FlightSim"/>). Null, the default: like a stone. Anything can be thrown.</summary>
    public FlightRules? Flies { get; init; }
    /// <summary>
    /// From which strength of a blow on (<see cref="FlightSim.StrengthOf"/>) it breaks and is gone: when it is hit by something that flies or
    /// rolls, and when it hits something itself. What was in it is left lying. Null, the default: never.
    /// </summary>
    public int? BreaksFrom { get; init; }
    /// <summary>Does it stop what flies? Null, the default: if it blocks movement. True for a vase one can step over, false for bars. While it stands open (<see cref="PassableWhenOpen"/>) it stops nothing.</summary>
    public bool? StopsThrown { get; init; }
    /// <summary>It can roll, and how (see <see cref="RollSim"/>): a boulder, a barrel, a log. Null, the default: it cannot.</summary>
    public RollRules? Rolls { get; init; }
    /// <summary>It feels something and shows it by its state "on" (see <see cref="SenseRules"/>): a pressure plate, a tripwire. Null, the default: it does not.</summary>
    public SenseRules? Senses { get; init; }

    public IReadOnlyList<VerbDef> Verbs { get; init; } = Array.Empty<VerbDef>();

    /// <summary>Free-form values shared by every entity of the type. Read through <see cref="Entity.Get"/>.</summary>
    public IReadOnlyDictionary<string, EntityValue> Properties { get; init; } = NoValues;
    /// <summary>The state a new entity of the type starts with.</summary>
    public IReadOnlyDictionary<string, EntityValue> InitialState { get; init; } = NoValues;

    public bool IsContainer => Slots > 0;
    /// <summary>Can get in the way of anything at all, or opens a way: where it stands matters to whoever looks for one.</summary>
    public bool CanBlock => BlocksMovement || BlocksSight || SoundLoss > 0 || GasPassage < 256 || HeatConductivity != null || Climb != null;

    public VerbDef? Verb(string name)
    {
        var verbs = Verbs; // (by index: a search for a way asks this of every door it comes by)
        for (int i = 0; i < verbs.Count; i++)
            if (verbs[i].Name == name) return verbs[i];
        return null;
    }
}

/// <summary>Entity type registry, the counterpart of <see cref="MaterialTable"/>. Saves refer to types by name.</summary>
public sealed class EntityDefTable
{
    private readonly List<EntityDef> _defs = new();
    private readonly Dictionary<string, EntityDef> _byName = new();
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    /// <summary>Position of a type in <see cref="All"/>, -1 if there is none of that name. Goods are counted by it at run time and saved by name.</summary>
    internal int IndexOf(string name) => _index.GetValueOrDefault(name, -1);

    public int Count => _defs.Count;
    /// <summary>All types in the order they were added.</summary>
    public IReadOnlyList<EntityDef> All => _defs;
    /// <summary>Is there a type with <see cref="EntityDef.FeelsBlast"/>?</summary>
    internal bool AnyFeelsBlast { get; private set; }
    /// <summary>Is there a type with <see cref="EntityDef.Rolls"/>?</summary>
    internal bool AnyRolls { get; private set; }
    /// <summary>Is there a type with <see cref="EntityDef.Senses"/>?</summary>
    internal bool AnySenses { get; private set; }
    /// <summary>Is there a type with <see cref="EntityDef.Carries"/>?</summary>
    internal bool AnyCarries { get; private set; }
    /// <summary>Is there a type with <see cref="EntityDef.Shape"/>?</summary>
    internal bool AnyShaped { get; private set; }
    /// <summary>Is there a type with <see cref="EntityDef.WorkPlaces"/>?</summary>
    internal bool AnyWorkPlaces { get; private set; }
    public EntityDef this[string name] => _byName[name];

    public EntityDef Add(EntityDef def)
    {
        if (_byName.ContainsKey(def.Name))
            throw new ArgumentException($"Entity type '{def.Name}' already exists");
        if (def.Size.X < 1 || def.Size.Y < 1 || def.Size.Z < 1)
            throw new ArgumentException($"Entity type '{def.Name}' has an empty size");
        if (def.Stack is < 1 or > EntityStore.MaxCount || def.BulkUnits < 1)
            throw new ArgumentException($"Entity type '{def.Name}' has a stack size or bulk amount out of range");
        if (def.Rolls is { Log: false } && (def.Size.X != def.Size.Z || def.Size.X != def.Size.Y) || def.Rolls != null && (def.FaceMounted || def.Size.Y != def.Size.Z || def.Size.X > 3 || def.Size.Y > 3))
            throw new ArgumentException($"Entity type '{def.Name}' rolls: a ball is as long as it is wide and high, a log as wide as it is high, neither more than 3 cells nor mounted on a face");
        if (def.Senses is { } senses && senses is { Weight: null, Crossed: false, Light: null })
            throw new ArgumentException($"Entity type '{def.Name}' senses nothing: give a weight, crossing or light");
        if (def.Senses is { Weight: not > 0 and not null })
            throw new ArgumentException($"Entity type '{def.Name}' senses a weight, which has to be more than 0");
        if (def.Climb is { } climb && (def.BlocksMovement || def.Rolls != null || climb.Slopes && (def.FaceMounted || def.Size != new Int3(1, 1, 1))))
            throw new ArgumentException($"Entity type '{def.Name}' is climbed: it does not block movement or roll, and steep stairs are one cell large and not mounted on a face");
        if (def.Carries && !(def.FaceMounted && def.BlocksMovement))
            throw new ArgumentException($"Entity type '{def.Name}' carries: it has to be mounted on a face and block movement");
        if (def.ReachOver && !(def.FaceMounted && def.BlocksMovement && !def.BlocksSight && def.Size.Y == 1))
            throw new ArgumentException($"Entity type '{def.Name}' is reached over: it has to be mounted on a face, block movement but not sight, and be one cell high");
        if (WhyNotShaped(def) is { } wrong) throw new ArgumentException($"Entity type '{def.Name}' {wrong}");
        _index[def.Name] = _defs.Count;
        _defs.Add(def);
        AnyRolls |= def.Rolls != null;
        AnySenses |= def.Senses != null;
        AnyCarries |= def.Carries;
        AnyShaped |= def.Shape != null;
        AnyWorkPlaces |= def.WorkPlaces.Count > 0;
        AnyFeelsBlast |= def.FeelsBlast != null;
        _byName[def.Name] = def;
        return def;
    }

    /// <summary>What is wrong with the cells it takes up, stands on or is worked at; null if nothing is.</summary>
    private static string? WhyNotShaped(EntityDef def)
    {
        if (def.Shape == null && def.Foundation == null && def.WorkPlaces.Count == 0) return null;
        if (def.FaceMounted || def.Rolls != null || def.Climb != null) return "has a shape, a foundation or work places: only things that stand in cells and neither roll nor are climbed have those";
        if (def.Shape is { } shape)
        {
            if (shape.Count == 0 || shape.Distinct().Count() != shape.Count) return "has a shape without cells, or with one twice";
            if (shape.Min(c => c.X) != 0 || shape.Min(c => c.Y) != 0 || shape.Min(c => c.Z) != 0 || new Int3(shape.Max(c => c.X) + 1, shape.Max(c => c.Y) + 1, shape.Max(c => c.Z) + 1) != def.Size)
                return "has a shape that does not fill its size from corner to corner";
        }
        if (def.Foundation is { } feet)
        {
            if (feet.Count == 0 || feet.Distinct().Count() != feet.Count) return "has a foundation without cells, or with one twice";
            foreach (var c in feet)
                if (!EntityStore.Covers(def, c) || EntityStore.Covers(def, c + Int3.Down)) return $"stands on {c}, which is none of its cells, or one with another of them below";
        }
        for (int i = 0; i < def.WorkPlaces.Count; i++)
        {
            var place = def.WorkPlaces[i];
            if (string.IsNullOrEmpty(place.Name) || def.WorkPlaces.Take(i).Any(p => p.Name == place.Name)) return "has a work place without a name, or two of one name";
            if (!EntityStore.Covers(def, place.At)) return $"has the work place '{place.Name}' in a cell that is not its own";
            foreach (var c in place.From)
                if (Math.Abs(c.X - place.At.X) + Math.Abs(c.Z - place.At.Z) != 1 || Math.Abs(c.Y - place.At.Y) > 1 || def.BlocksMovement && (EntityStore.Covers(def, c) || EntityStore.Covers(def, c + Int3.Up)))
                    return $"has the work place '{place.Name}' done from {c}, which is not beside it or not free";
            if (place.From.Count == 0 && !new Int3[] { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1) }.Any(d => !EntityStore.Covers(def, place.At + d))) return $"has the work place '{place.Name}' in its middle, where nobody gets to";
        }
        return null;
    }

    public bool TryGet(string name, out EntityDef def) => _byName.TryGetValue(name, out def!);

    /// <summary>A few generic types that every game can use or copy: door, window, key, chest, switch.</summary>
    public static EntityDefTable CreateDefault()
    {
        var t = new EntityDefTable();
        t.Add(new EntityDef("door")
        {
            FaceMounted = true, Size = new(1, 2, 1),
            BlocksMovement = true, BlocksSight = true, SoundLoss = 6,
            GasPassage = 4, HeatConductivity = 3,
            Openable = true, PassableWhenOpen = true, PassCost = 1f,
            Verbs = new VerbDef[]
            {
                new(VerbNames.Open, 0.4, 1), new(VerbNames.Close, 0.4, 1),
                new(VerbNames.Lock, 0.8, 2), new(VerbNames.Unlock, 0.8, 2),
            },
        });
        t.Add(new EntityDef("window")
        {
            FaceMounted = true, BlocksMovement = true, SoundLoss = 4,
            GasPassage = 0, HeatConductivity = 4,
        });
        t.Add(new EntityDef("key")
        {
            Carriable = true, Weight = 0.1,
            Verbs = new VerbDef[] { new(VerbNames.Take, 0.3, 1) },
        });
        t.Add(new EntityDef("chest")
        {
            BlocksMovement = true, Openable = true, Slots = 8, Capacity = 40,
            Verbs = new VerbDef[]
            {
                new(VerbNames.Open, 0.4, 1), new(VerbNames.Close, 0.4, 1),
                new(VerbNames.Lock, 0.8, 2), new(VerbNames.Unlock, 0.8, 2),
                new(VerbNames.Put, 0.3, 1),
            },
        });
        t.Add(new EntityDef("lamp")
        {
            FaceMounted = true, LightRadius = 8, LightIntensity = 230,
            InitialState = new Dictionary<string, EntityValue> { [StateKeys.On] = true },
            Verbs = new VerbDef[] { new(VerbNames.Toggle, 0.2, 1) },
        });
        t.Add(new EntityDef("switch")
        {
            FaceMounted = true,
            Verbs = new VerbDef[] { new(VerbNames.Toggle, 0.2, 1) },
        });
        return t;
    }
}
