namespace Sim;

/// <summary>A gas given off by a fire: <paramref name="PerUnit"/> units of concentration for every unit burnt.</summary>
public sealed record GasYield(string Gas, int PerUnit);

/// <summary>
/// How a material or a type of entity burns (<see cref="MaterialDef.Burn"/>,
/// <see cref="EntityDef.Burn"/>). Fuel is counted in units of 1/255 of a cell: a full block has
/// 255, a half block 128, a thin wall or floor 63, fill as many as its amount, an entity
/// <see cref="EntityDef.FuelUnits"/>. A step is a step of the world, ten a second.
/// </summary>
/// <param name="IgniteC">It catches fire when the air at its surface is at least this hot, in °C.</param>
public sealed record Flammability(int IgniteC)
{
    private readonly int _burnRate = 4, _heatStep = 200, _catch = 20, _unitsPerAsh = 10, _chokeAt = 192, _lightRadius = 6, _burnsThrough;

    /// <summary>Units burnt per step, in 1/16: the default 4 lets a full block burn for 102 s and a thin wall for 25 s. 0 burns without being used up.</summary>
    public int BurnRate { get => _burnRate; init => _burnRate = Within(value, 0, 1_000_000); }
    /// <summary>Temperature of the flame in °C: the air at the burning surface is heated up to this.</summary>
    public int FlameC { get; init; } = 700;
    /// <summary>The power of the fire: the most it heats each cell of air at its surface per step, in °C.</summary>
    public int HeatStepC { get => _heatStep; init => _heatStep = Within(value, 0, 10_000); }
    /// <summary>
    /// How long a flame has to burn against this before it catches, in steps, when it is above
    /// the flame. Level with the flame it takes four times as long, below it twelve times.
    /// (Heat alone, from any source, lights it the moment its surface is at <see cref="IgniteC"/>.)
    /// </summary>
    public int CatchSteps { get => _catch; init => _catch = Within(value, 0, 1_000_000); }
    /// <summary>A fire whose surroundings stay colder than this (°C) for <see cref="FireSim.StarveSteps"/> steps goes out.</summary>
    public int OutC { get; init; } = 60;

    /// <summary>
    /// Thin walls and floors, and entities in an opening while they are shut (doors): how much of it, in
    /// percent, must have burnt before the fire comes through to the other side. Until then flames,
    /// smoke and full heat are only on the side it was lit from. The air on the other side is warmed
    /// more the further the fire has got: evenly from nothing to <see cref="IgniteC"/> just as it comes
    /// through. It comes through earlier if the other side gets that hot otherwise, or a flame
    /// there has touched it for as long as it takes to catch. 0, the default: it burns on both sides at once.
    /// </summary>
    public int BurnsThrough { get => _burnsThrough; init => _burnsThrough = Within(value, 0, 100); }

    /// <summary>What it gives off while it burns. Gas is also what chokes a fire: one that gives off nothing never uses up the air of a closed room.</summary>
    public IReadOnlyList<GasYield> Gives { get; init; } = new[] { new GasYield("smoke", 30) };
    /// <summary>Concentration of displaced air (see <see cref="MaterialDef.Smothers"/>), 1–255, from which it no longer burns.</summary>
    public int ChokeAt { get => _chokeAt; init => _chokeAt = Within(value, 1, 256); }
    /// <summary>False for burning oil and the like: water does not put it out, only snow, sand, lack of air and cold do.</summary>
    public bool PutOutByWater { get; init; } = true;

    /// <summary>Name of the fill it leaves, one unit for every <see cref="UnitsPerAsh"/> burnt (rounded down), or null.</summary>
    public string? Ash { get; init; }
    public int UnitsPerAsh { get => _unitsPerAsh; init => _unitsPerAsh = Within(value, 1, 1_000_000); }
    /// <summary>Blocks and thin walls: name of the solid that stands in its place once it has burnt out (charred beams), or null to leave a hole.</summary>
    public string? Becomes { get; init; }

    /// <summary>Its flame lights gas that burns (<see cref="GasFireSim"/>). False for one behind a fine mesh; the heat it gives may still do it.</summary>
    public bool LightsGas { get; init; } = true;

    /// <summary>The flame is behind glass: it lights nothing beside it and burns nobody. It still lights gas (<see cref="LightsGas"/>), and heats the air as <see cref="HeatStepC"/> says.</summary>
    public bool Guarded { get; init; }

    /// <summary>How far one fire of it shines, in metres; 0 gives no light.</summary>
    public int LightRadius { get => _lightRadius; init => _lightRadius = Within(value, 0, LightMap.MaxRadius); }
    public byte LightIntensity { get; init; } = 200;

    private static int Within(int value, int min, int max) =>
        value >= min && value <= max ? value : throw new ArgumentOutOfRangeException(nameof(value), $"Must be {min} to {max}");

    // Ready-made kinds of fuel, to use as they are or to vary with "with".

    /// <summary>Beams, boards, furniture. Thin walls, floors and shut doors of it hold a fire back for 60 percent of their life.</summary>
    public static readonly Flammability Wood = new(300) { Ash = "ash", UnitsPerAsh = 12, BurnsThrough = 60 };
    /// <summary>Curtains, carpets, paper: catches at once and is soon gone.</summary>
    public static readonly Flammability Cloth = new(230) { BurnRate = 10, CatchSteps = 4, FlameC = 600, Gives = new[] { new GasYield("smoke", 12) } };
    /// <summary>Lamp oil: spreads over its whole surface within a second, and water does not put it out.</summary>
    public static readonly Flammability Oil = new(220) { BurnRate = 8, CatchSteps = 1, FlameC = 800, PutOutByWater = false };
    /// <summary>Hard to light, slow and hot.</summary>
    public static readonly Flammability Coal = new(400) { BurnRate = 1, CatchSteps = 100, FlameC = 900, Ash = "ash", UnitsPerAsh = 8, Gives = new[] { new GasYield("smoke", 15) } };
    /// <summary>A small steady flame for things that are carried (<see cref="EntityDef.BurnsInHand"/>): 255 units last nearly seven minutes. Neither cold nor its own smoke puts it out.</summary>
    public static readonly Flammability Torch = new(250) { BurnRate = 1, HeatStepC = 60, OutC = -300, LightRadius = 7, LightIntensity = 220, Gives = Array.Empty<GasYield>() };
    /// <summary>The same behind glass: may stand on a wooden floor.</summary>
    public static readonly Flammability Lantern = Torch with { Guarded = true, HeatStepC = 0 };
}

/// <summary>What kind of thing burns.</summary>
public enum FirePart : byte
{
    /// <summary>The block or half block of a cell.</summary>
    Block,
    /// <summary>The thin wall on a cell's low-X face.</summary>
    FaceX,
    /// <summary>The thin floor on a cell's bottom face.</summary>
    FaceY,
    /// <summary>The thin wall on a cell's low-Z face.</summary>
    FaceZ,
    /// <summary>The fill of a cell: oil, coal.</summary>
    Fill,
    Entity,
}

/// <summary>
/// One thing that can burn. Ordered by height, then Z, then X, then part; entities last, by id.
/// </summary>
public readonly record struct FireTarget : IComparable<FireTarget>
{
    private FireTarget(FirePart part, Int3 cell, int entityId)
    {
        Part = part;
        Cell = cell;
        EntityId = entityId;
    }

    public FirePart Part { get; }
    /// <summary>The cell, or the cell that owns the face. Not set for an entity, which may move.</summary>
    public Int3 Cell { get; }
    /// <summary>Id of the entity; 0 for parts of the world.</summary>
    public int EntityId { get; }

    public static FireTarget Block(Int3 cell) => new(FirePart.Block, cell, 0);
    public static FireTarget Fill(Int3 cell) => new(FirePart.Fill, cell, 0);
    /// <summary>The thin wall or floor on the low face of a cell, as in <see cref="World.GetFace"/>.</summary>
    public static FireTarget Face(Int3 cell, Axis axis) => new(FirePart.FaceX + (byte)axis, cell, 0);
    public static FireTarget Of(Entity entity) => new(FirePart.Entity, default, entity.Id);
    internal static FireTarget Make(FirePart part, Int3 cell, int entityId) => new(part, cell, entityId);

    public bool IsFace => Part is FirePart.FaceX or FirePart.FaceY or FirePart.FaceZ;
    /// <summary>For a face: its axis.</summary>
    public Axis Axis => (Axis)(Part - FirePart.FaceX);

    public int CompareTo(FireTarget other)
    {
        bool entity = Part == FirePart.Entity, otherEntity = other.Part == FirePart.Entity;
        if (entity || otherEntity) return entity != otherEntity ? (entity ? 1 : -1) : EntityId.CompareTo(other.EntityId);
        if (Cell.Y != other.Cell.Y) return Cell.Y.CompareTo(other.Cell.Y);
        if (Cell.Z != other.Cell.Z) return Cell.Z.CompareTo(other.Cell.Z);
        if (Cell.X != other.Cell.X) return Cell.X.CompareTo(other.Cell.X);
        return Part.CompareTo(other.Part);
    }

    public override string ToString() => Part == FirePart.Entity ? $"Entity#{EntityId}" : $"{Part}({Cell.X},{Cell.Y},{Cell.Z})";
}

/// <summary>A fire as a view or a game sees it.</summary>
/// <param name="Target">What burns.</param>
/// <param name="Cell">
/// Where: the target's cell, for an entity the cell it is in now, or its bearer. Of a thin piece that burns on one
/// side only (<see cref="Side"/>) the cell on that side; where the piece itself is, the target or its entity says.
/// </param>
/// <param name="Material">The material that burns; 0 for an entity.</param>
/// <param name="Age">Steps it has burnt, ten a second.</param>
/// <param name="Burnt">Units burnt so far; for fill, since it caught fire.</param>
/// <param name="Fuel">Units left to burn.</param>
/// <param name="Choked">It has no air at the moment: no flame, no heat, and it will go out unless that changes.</param>
public readonly record struct FireInfo(FireTarget Target, Int3 Cell, ushort Material, int Age, int Burnt, int Fuel, bool Choked)
{
    /// <summary>
    /// The side of a thin wall, floor or shut door that burns while the fire has not come through
    /// (<see cref="Flammability.BurnsThrough"/>): flames belong there only. Both for everything else.
    /// </summary>
    public FaceSide Side { get; init; }
}

/// <summary>Something that has burnt in part and does not burn now, as <see cref="FireSim.Charred"/> lists it.</summary>
/// <param name="Burnt">Units of it that are gone, as from <see cref="FireSim.BurntOf"/>.</param>
public readonly record struct Charred(FireTarget Target, int Burnt)
{
    /// <summary>
    /// The side of a thin piece that is charred, if the fire (the last one, if there were several) went out before it
    /// had come through (<see cref="Flammability.BurnsThrough"/>). Both for everything else.
    /// </summary>
    public FaceSide Side { get; init; }
}

/// <summary>Why a fire went out before its fuel was used up.</summary>
public enum FireEnd : byte
{
    /// <summary>Water, snow or sand on it.</summary>
    Doused,
    /// <summary>Smoke, steam or another gas took its air, or it was buried.</summary>
    NoAir,
    /// <summary>Its surroundings stayed too cold.</summary>
    Cold,
    /// <summary>What was burning is no longer there.</summary>
    Removed,
    /// <summary>The place was made fireproof.</summary>
    Fireproof,
    /// <summary><see cref="FireSim.Extinguish(FireTarget)"/>.</summary>
    Command,
}

/// <summary>What somebody in a cell is exposed to. What that does to them is the game's rule.</summary>
/// <param name="Celsius">Temperature of the air.</param>
/// <param name="Flames">Number of burning things in the cell or bordering on it.</param>
public readonly record struct HeatExposure(float Celsius, int Flames);

/// <summary>A light that stands for one or more fires close together; see <see cref="FireSim.Lights"/>.</summary>
public readonly record struct FireLight(Int3 Cell, int Radius, byte Intensity);
