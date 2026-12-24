namespace Sim;

/// <summary>
/// How a gas burns (<see cref="MaterialDef.GasFire"/>): lamp gas, firedamp, vapours. Amounts are
/// units of concentration, of which a cell holds up to 255. A step is a step of the world, ten a second.
/// </summary>
/// <param name="IgniteC">Air at least this hot (°C) lights it, whatever heated it. Flames and sparks light it in any case.</param>
public sealed record GasFlammability(int IgniteC)
{
    private readonly int _from = 10, _burnRate = 40, _spread = 2, _heat = 10, _chokeAt = 192, _blastPower = 40, _lightRadius = 6;
    private readonly int? _explodesFrom = 120;

    /// <summary>It catches fire where there is at least this much of it. Once alight, a cell burns until it is empty.</summary>
    public int From { get => _from; init => _from = Within(value, 1, 255); }
    /// <summary>Where there is at least this much of it, it does not burn but explode, all at once with what is as dense around it. Null: never.</summary>
    public int? ExplodesFrom { get => _explodesFrom; init => _explodesFrom = value is { } v ? Within(v, 1, 255) : null; }
    /// <summary>Units a burning cell uses up per step.</summary>
    public int BurnRate { get => _burnRate; init => _burnRate = Within(value, 1, 255); }
    /// <summary>Steps until a burning cell lights the next: 2 is five metres a second.</summary>
    public int SpreadSteps { get => _spread; init => _spread = Within(value, 1, 10_000); }
    /// <summary>What every unit burnt heats the air of its cell by, in °C, up to <see cref="FlameC"/>.</summary>
    public int HeatC { get => _heat; init => _heat = Within(value, 0, 1000); }
    public int FlameC { get; init; } = 900;

    /// <summary>What it turns into.</summary>
    public IReadOnlyList<GasYield> Gives { get; init; } = new[] { new GasYield("smoke", 1) };
    /// <summary>Concentration of displaced air (see <see cref="MaterialDef.Smothers"/>) from which it does not burn. Gases that burn do not count: smoke and steam do.</summary>
    public int ChokeAt { get => _chokeAt; init => _chokeAt = Within(value, 1, 256); }

    /// <summary>
    /// The power of an explosion, for each metre of its radius. The radius follows from the gas:
    /// twice the edge of the cube it would fill at 255, so 3 for two cells, 9 for a room of 70, at most 16.
    /// 0 flares up without any force.
    /// </summary>
    public int BlastPower { get => _blastPower; init => _blastPower = Within(value, 0, 1_000_000); }

    public int LightRadius { get => _lightRadius; init => _lightRadius = Within(value, 0, LightMap.MaxRadius); }
    public byte LightIntensity { get; init; } = 220;

    private static int Within(int value, int min, int max) =>
        value >= min && value <= max ? value : throw new ArgumentOutOfRangeException(nameof(value), $"Must be {min} to {max}");
}

/// <summary>A cell in which gas burns.</summary>
/// <param name="Age">Steps it has burnt.</param>
public readonly record struct GasFlame(Int3 Cell, ushort Gas, int Age);

/// <summary>Gas has exploded. The blast itself is one of <see cref="StructureSim.Explode"/>, in the same step of the world.</summary>
/// <param name="Cells">How many cells of gas went off.</param>
/// <param name="Units">How much gas that was.</param>
/// <param name="Power">0 if it had no force.</param>
public readonly record struct GasExplosion(Int3 Centre, ushort Gas, int Cells, int Units, int Radius, int Power);
