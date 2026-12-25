namespace Sim;

public enum MaterialKind : byte
{
    /// <summary>Structure: lives in the solid layer.</summary>
    Solid,
    /// <summary>Snow, sand: lives in the fill layer, piles up.</summary>
    Granular,
    /// <summary>Water: lives in the fill layer, levels out.</summary>
    Liquid,
    /// <summary>Steam, smoke: lives in the gas layer, spreads through open space.</summary>
    Gas,
}

/// <summary>
/// A change of state driven by temperature. Material is converted in whole quanta:
/// <see cref="Units"/> of the source become <see cref="Yield"/> of <see cref="Into"/>, so
/// <c>source × Yield + result × Units</c> stays constant. A rest smaller than one quantum
/// that can never convert is removed (and counted in <see cref="ThermalSim.RemainderLost"/>
/// for fill; a rest of gas simply stays gas).
/// </summary>
/// <param name="Point">Temperature in °C beyond which the change happens.</param>
/// <param name="Into">Name of the material produced.</param>
/// <param name="Units">Amount of the source in one quantum.</param>
/// <param name="Yield">Amount of the result one quantum produces.</param>
/// <param name="Rate">
/// Speed: <c>Rate / 32</c> quanta per material step for every °C beyond the point.
/// Fractions are spread over steps, so slow changes still progress.
/// </param>
public sealed record PhaseChange(int Point, string Into, int Units = 1, int Yield = 1, int Rate = 2)
{
    /// <summary>
    /// Fill turning into gas by heat: how far each quantum cools its cell, in °C, down to
    /// <see cref="Point"/> at most. It is what keeps a fire over a pond from boiling the pond
    /// away. 0, the default, costs no heat.
    /// </summary>
    public int LatentC { get; init; }
}

/// <summary>
/// A granular material taking up a liquid that lies on top of it, the way cold snow freezes
/// rain and meltwater into itself: <see cref="Units"/> of the liquid become
/// <see cref="Yield"/> of the granular material, while the granular cell is colder than
/// <see cref="BelowC"/> °C. Warmer than that, the liquid stays liquid and runs off over it.
/// </summary>
public sealed record Soak(string Liquid, int Units = 1, int Yield = 1, int BelowC = 0);

/// <summary>
/// How a liquid freezes: one unit of it becomes one unit of <paramref name="Into"/> (a granular
/// material that is <see cref="MaterialDef.Rigid"/>), and back again above the same temperature.
/// The heat this takes is stated as a speed: <c>Rate / 32</c> units per step for every °C
/// beyond the point, either way. At −5 °C and the default rate, a full cell takes 163 s.
/// </summary>
public sealed record Freezing(string Into, int PointC = 0, int Rate = 1)
{
    private readonly int _rate = Within(Rate);
    public int Rate { get => _rate; init => _rate = Within(value); }

    private static int Within(int rate) => rate is >= 1 and <= 10_000 ? rate : throw new ArgumentOutOfRangeException(nameof(Rate), "Must be 1 to 10,000");
}

public sealed record MaterialDef(
    string Name,
    MaterialKind Kind,
    float R,
    float G,
    float B,
    bool Destructible = true,
    /// <summary>
    /// Granular only: the height difference, in 1/255 m per metre of distance, that a
    /// pile can hold before it slides. Higher means steeper piles.
    /// </summary>
    byte Repose = 128)
{
    /// <summary>Deepest fill of this material, in 1/255 of a cell, that a character can still wade through.</summary>
    public byte WadeLimit { get; init; } = Kind == MaterialKind.Liquid ? (byte)140 : (byte)200;

    /// <summary>
    /// Colour of a thin layer of this fill; it blends to the main colour as the layer
    /// gets deeper. Null means a slightly darker version of the main colour.
    /// </summary>
    public (float R, float G, float B)? Shallow { get; init; }

    /// <summary>
    /// How well heat passes through a block or thin wall of this material, 0–127; the share
    /// (in 1/256) of a temperature difference that crosses per material step. Open air is
    /// <see cref="ThermalSim.AirConductivity"/>.
    /// </summary>
    public byte Conductivity { get; init; } = 2;

    private readonly int _insulation = 1;
    /// <summary>
    /// How many times less heat gets through than <see cref="Conductivity"/> says, 1 (the default) to
    /// <see cref="ThermalSim.MaxInsulation"/>: a wall as thick as so many of the plain one,
    /// for when conductivity 1 is still too much. See <see cref="ThermalSim"/>.
    /// </summary>
    public int Insulation { get => _insulation; init => _insulation = ThermalSim.CheckInsulation(value); }

    public const int MaxUnitWeight = 1_000_000;
    private readonly int _unitWeight;
    /// <summary>
    /// Fill: what one of the 255 units of a cell weighs, in grams, for what has to lift it (<see cref="MoverSim.LoadOf"/>). 0, the default: as good as nothing.
    /// Goods that are a measure of the material (<see cref="EntityDef.Bulk"/>) and have a weight come before it.
    /// </summary>
    public int UnitWeight { get => _unitWeight; init => _unitWeight = value is >= 0 and <= MaxUnitWeight ? value : throw new ArgumentOutOfRangeException(nameof(value)); }

    /// <summary>Fill: what it turns into above a temperature (snow to water).</summary>
    public PhaseChange? Melt { get; init; }
    /// <summary>Fill: which gas it turns into above a temperature (water to steam).</summary>
    public PhaseChange? Boil { get; init; }
    /// <summary>Gas: which fill it turns into below a temperature (steam to water).</summary>
    public PhaseChange? Condense { get; init; }
    /// <summary>
    /// Fill: what the surface of it turns into under the open sky above a temperature, applied
    /// by the weather only (puddles drying up). <see cref="PhaseChange.Into"/> may name a gas,
    /// or be empty to let it vanish. Off by default.
    /// </summary>
    public PhaseChange? Evaporate { get; init; }
    /// <summary>Granular: a liquid it takes up when cold (snow freezing water into itself).</summary>
    public Soak? Soak { get; init; }

    /// <summary>
    /// Granular: lies on liquid instead of sinking through it, as snow lies on a pond. If the
    /// liquid is what the material melts into (<see cref="Melt"/>) and is warmer than the
    /// melting point, the material melts into it on contact instead.
    /// </summary>
    public bool Floats { get; init; }

    /// <summary>
    /// Gas: tendency to rise (positive) or sink (negative), -120…120. At rest each level holds
    /// (128 + b) / (128 − b) times the concentration of the level below.
    /// </summary>
    public sbyte Buoyancy { get; init; }
    /// <summary>Gas: share (in 1/256) lost per material step in a cell open to the sky.</summary>
    public byte Dissipation { get; init; } = 16;
    /// <summary>
    /// Gas: share (in 1/256) lost per material step everywhere, indoors too, so that smoke
    /// clears from a closed room. 0 (the default) keeps gas indoors for good.
    /// </summary>
    public byte Decay { get; init; }

    // ---- ice (see IceSim) ----

    /// <summary>Liquid: what it freezes into and when. Null, the default for every material, never freezes.</summary>
    public Freezing? Freeze { get; init; }
    /// <summary>Granular: one solid piece rather than loose grains. Liquid lies on it and does not run through.</summary>
    public bool Rigid { get; init; }
    /// <summary>Fill: how slippery it is to walk on, 0–100 (see <see cref="World.SlipperyAt"/>).</summary>
    public byte Slippery { get; init; }
    /// <summary>
    /// What a liquid freezes into: how thick it must be, in 1/255 of a cell, to carry one
    /// person over the liquid for good. From half of that it can be walked on, but gives way.
    /// </summary>
    public byte Bears { get; init; }

    // ---- fire (see FireSim) ----

    /// <summary>Solid or fill: how it catches fire and burns. Null, the default for every material, does not burn.</summary>
    public Flammability? Burn { get; init; }
    /// <summary>Fill: lying on or against something that burns, it puts the fire out (water, snow, sand).</summary>
    public bool Quenches { get; init; }
    /// <summary>Gas: how much of its concentration displaces air, in percent. A fire in a cell with too little air goes out; 0 lets it burn on.</summary>
    public byte Smothers { get; init; } = 100;

    /// <summary>Gas: how it burns and explodes (see <see cref="GasFireSim"/>). Null, the default for every gas, does not.</summary>
    public GasFlammability? GasFire { get; init; }

    /// <summary>
    /// Solid: ground that takes up liquid. As a block, half block or thin floor of this
    /// material it takes <c>Drain / 32</c> units a material step (10 steps a second) out of
    /// each cell of liquid lying on it, also through snow or sand in between. What trickles
    /// through snow or sand (meltwater, light rain) it takes at once. The liquid is gone, and
    /// counted in <see cref="MaterialSim.Drained"/>. 0, the default, is watertight.
    /// </summary>
    public byte Drain { get; init; }

    /// <summary>
    /// Solid: as a thin floor (or thin wall) it is a grating. It carries whoever walks on it, stops what is thrown and is in the way of a hand as any other, but light, sight, sound,
    /// gas, heat and air pass as if it were not there, and so do liquids and what <see cref="Sifts"/>. It is no roof: what lies under it is under the open sky if the grating is.
    /// False, the default for every material. A block or half block of it is an ordinary one.
    /// </summary>
    public bool Grated { get; init; }
    /// <summary>Granular: fine enough to fall through a grating (<see cref="Grated"/>), as ash and sand do. False, the default: it comes to lie on it, as snow does.</summary>
    public bool Sifts { get; init; }

    // ---- structure: damage, debris and support (see StructureSim) ----

    /// <summary>
    /// Solid: damage a full block of this material takes before it breaks. A half block has
    /// half of it and a thin wall or floor a quarter (rounded up). 0, the default, means the
    /// material cannot be damaged at all; so does <see cref="Destructible"/> = false.
    /// </summary>
    public int HitPoints { get; init; }
    /// <summary>Solid: how much of each kind of damage gets through, in percent. Null is <see cref="Sim.Vulnerability.Default"/>.</summary>
    public Vulnerability? Vulnerability { get; init; }
    /// <summary>Solid: what is left when a piece breaks or collapses. Null leaves nothing.</summary>
    public Debris? Debris { get; init; }
    /// <summary>
    /// Solid: how far, in cells, a piece of this material may be from something that carries
    /// it down to firm ground before it collapses (see <see cref="StructureSim"/>). 0, the
    /// default, is rigid: it never collapses and counts as firm ground for everything else.
    /// Only looked at in worlds whose <see cref="StructureSim.Enabled"/> is set.
    /// </summary>
    public byte Span { get; init; }
}

/// <summary>
/// Share of incoming damage a material takes, per <see cref="DamageKind"/>, in percent:
/// 100 takes it as it comes, 0 is immune, 300 takes three times as much. The damage that
/// counts is <c>amount × percent / 100</c>, rounded down.
/// </summary>
public sealed record Vulnerability(int Blunt = 100, int Dig = 100, int Blast = 100, int Heat = 0)
{
    /// <summary>Full blunt, dig and blast damage; none from heat.</summary>
    public static readonly Vulnerability Default = new();

    public int Of(DamageKind kind) => kind switch
    {
        DamageKind.Blunt => Blunt,
        DamageKind.Dig => Dig,
        DamageKind.Blast => Blast,
        DamageKind.Heat => Heat,
        _ => 100,
    };
}

/// <summary>
/// What a solid leaves behind when it breaks: <see cref="PerBlock"/> units of the material
/// <see cref="Into"/> from a full block, <c>PerBlock / 2</c> from a half block and
/// <c>PerBlock / 4</c> from a thin wall or floor (both rounded down). For a granular or liquid
/// material the units are 1/255 of a cell of fill, for a gas units of concentration.
/// </summary>
public sealed record Debris(string Into, int PerBlock = 255);

/// <summary>Material registry. Id 0 is always "air" (nothing).</summary>
public sealed class MaterialTable
{
    public const ushort Air = 0;

    private readonly List<MaterialDef> _defs = new();
    private readonly Dictionary<string, ushort> _byName = new();

    public MaterialTable()
    {
        Add(new MaterialDef("air", MaterialKind.Solid, 0, 0, 0, false));
    }

    public int Count => _defs.Count;
    /// <summary>Goes up with every change to the table.</summary>
    internal int Version { get; private set; }
    /// <summary>Is there a liquid in the table that freezes? If not, nothing asks about ice.</summary>
    public bool CanFreeze { get; private set; }
    /// <summary>Is any material slippery?</summary>
    public bool AnySlippery { get; private set; }
    /// <summary>Is any material <see cref="MaterialDef.Grated"/>? If not, nothing asks which.</summary>
    internal bool AnyGrated { get; private set; }

    /// <summary>Does a thin wall or floor of this material shut the opening, for light, sound, gas and heat? Not if there is none, or it is a grating.</summary>
    internal bool Closes(ushort face) => face != Air && !(AnyGrated && _defs[face].Grated);

    /// <summary>Does a thin wall or floor of this material hold a fill back? A grating lets liquids through, and what is fine enough.</summary>
    internal bool Holds(ushort face, ushort fill) =>
        face != Air && !(AnyGrated && _defs[face].Grated && _defs[fill] is { } def && (def.Kind == MaterialKind.Liquid || def.Sifts));
    public MaterialDef this[ushort id] => _defs[id];

    public ushort Add(MaterialDef def)
    {
        if (_byName.ContainsKey(def.Name))
            throw new ArgumentException($"Material '{def.Name}' already exists");
        var id = (ushort)_defs.Count;
        _defs.Add(def);
        Summarise();
        _byName[def.Name] = id;
        return id;
    }

    /// <summary>
    /// Puts a changed definition in the place of the one with the same name, keeping its id.
    /// For setting a table up (a level adjusting how steep its sand lies), not for a running
    /// simulation. The kind cannot change: cells already hold the material in its layer.
    /// </summary>
    public void Override(MaterialDef def)
    {
        if (!_byName.TryGetValue(def.Name, out ushort id) || id == Air)
            throw new ArgumentException($"There is no material '{def.Name}' to override");
        if (_defs[id].Kind != def.Kind)
            throw new ArgumentException($"Material '{def.Name}' is {_defs[id].Kind} and cannot become {def.Kind}");
        _defs[id] = def;
        Summarise();
    }

    private void Summarise()
    {
        Version++;
        CanFreeze = _defs.Exists(static d => d.Freeze != null);
        AnySlippery = _defs.Exists(static d => d.Slippery > 0);
        AnyGrated = _defs.Exists(static d => d.Grated);
    }

    /// <summary>Takes back the materials added last, down to a count: for undoing a setup that failed half-way, before anything uses them.</summary>
    internal void RemoveFrom(int count)
    {
        for (int i = _defs.Count - 1; i >= count && i > Air; i--)
        {
            _byName.Remove(_defs[i].Name);
            _defs.RemoveAt(i);
        }
        Summarise();
    }

    public ushort Id(string name) => _byName[name];
    public bool TryId(string name, out ushort id) => _byName.TryGetValue(name, out id);

    /// <summary>
    /// An iron grating, for walkways and platforms (<see cref="MaterialDef.Grated"/>). Not in the default table, whose materials every save lists: a game that wants it adds it.
    /// </summary>
    public static MaterialDef Grating { get; } = new("grating", MaterialKind.Solid, 0.33f, 0.35f, 0.38f) { Grated = true, Conductivity = 20, HitPoints = 150, Span = 6 };

    public static MaterialTable CreateDefault()
    {
        var t = new MaterialTable();
        // Durability only matters to code that calls StructureSim.Damage, and Span only in a
        // world that turns structural support on. Stone and grass are rigid: ground never collapses.
        t.Add(new("stone", MaterialKind.Solid, 0.52f, 0.53f, 0.56f)
        {
            Conductivity = 3, HitPoints = 200, Vulnerability = new(Blunt: 50), Debris = new("rubble"),
        });
        t.Add(new("grass", MaterialKind.Solid, 0.36f, 0.58f, 0.30f)
        {
            Conductivity = 2, HitPoints = 60, Vulnerability = new(Dig: 200),
        });
        t.Add(new("wood", MaterialKind.Solid, 0.62f, 0.44f, 0.27f)
        {
            Conductivity = 1, HitPoints = 60, Vulnerability = new(Heat: 100), Span = 6,
        });
        t.Add(new("brick", MaterialKind.Solid, 0.66f, 0.33f, 0.27f)
        {
            Conductivity = 2, HitPoints = 120, Debris = new("rubble"), Span = 4,
        });
        t.Add(new("roof", MaterialKind.Solid, 0.30f, 0.32f, 0.40f) { Conductivity = 1, HitPoints = 40, Span = 6 });
        // 4 units of snow melt into 1 unit of water; water on cold snow freezes back at the same ratio.
        t.Add(new("snow", MaterialKind.Granular, 0.96f, 0.97f, 1.00f, Repose: 170)
        {
            WadeLimit = 100, Shallow = (0.58f, 0.70f, 0.90f), Melt = new(0, "water", Units: 4, Yield: 1, Rate: 2),
            Soak = new("water", Units: 1, Yield: 4, BelowC: 0),
            Floats = true, Quenches = true, UnitWeight = 975,
        });
        t.Add(new("sand", MaterialKind.Granular, 0.88f, 0.78f, 0.52f, Repose: 110) { Shallow = (0.72f, 0.62f, 0.40f), Quenches = true, UnitWeight = 6_300, Sifts = true });
        // 1 unit of water boils into 8 units of steam, and 8 units of steam condense into 1 of water.
        t.Add(new("water", MaterialKind.Liquid, 0.16f, 0.38f, 0.74f)
        {
            Shallow = (0.42f, 0.66f, 0.86f), Boil = new(100, "steam", Units: 1, Yield: 8, Rate: 8),
            Quenches = true, UnitWeight = 3_900,
        });
        t.Add(new("steam", MaterialKind.Gas, 0.92f, 0.94f, 0.96f)
        {
            Buoyancy = 60, Dissipation = 24, Condense = new(60, "water", Units: 8, Yield: 1, Rate: 1),
        });
        t.Add(new("smoke", MaterialKind.Gas, 0.22f, 0.22f, 0.24f) { Buoyancy = 80, Dissipation = 12 });
        // What broken stone and brick leave behind: a coarse granular fill that piles steeply.
        t.Add(new("rubble", MaterialKind.Granular, 0.47f, 0.45f, 0.44f, Repose: 200) { Shallow = (0.40f, 0.38f, 0.37f), UnitWeight = 5_900 });
        // Brittle: for windows as thin walls. Breaks at a tap and leaves nothing.
        t.Add(new("glass", MaterialKind.Solid, 0.70f, 0.85f, 0.90f)
        {
            Conductivity = 4, HitPoints = 8, Vulnerability = new(Blunt: 400, Blast: 400), Span = 2,
        });
        // Ground that rain and meltwater sink into, about a millimetre deep in a quarter of a second.
        t.Add(new("soil", MaterialKind.Solid, 0.40f, 0.31f, 0.22f)
        {
            Conductivity = 2, HitPoints = 60, Vulnerability = new(Dig: 200), Drain = 3,
        });
        return t;
    }
}
