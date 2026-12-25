namespace Sim;

/// <summary>
/// Something that flows as a liquid and as a gas: water and steam. A segment kind that names a
/// substance (<see cref="NetworkKindDef.Substance"/>) holds it in both forms, with a temperature
/// and a pressure. Two numbers are kept for each network, how much is in it and how much heat;
/// temperature, pressure, how much of it is steam and how much is ice all follow from them, so
/// boiling, condensing and freezing need no rules of their own and nothing is lost by them.
///
/// Heat is counted in units that warm one unit of the liquid by 1 °C, from 0 °C on.
/// Pressures are in hundredths of a bar.
/// </summary>
/// <param name="Name">The name segment kinds refer to it by.</param>
/// <param name="Liquid">The medium it is as a liquid.</param>
/// <param name="Gas">The medium it is as a gas.</param>
public sealed record SubstanceDef(string Name, string Liquid, string Gas)
{
    /// <summary>Units of the gas one unit of the liquid turns into. Should agree with <see cref="PhaseChange.Yield"/> of the materials.</summary>
    public int GasPerLiquid { get; init; } = 8;
    /// <summary>Units of volume that one unit of the gas fills at 1 bar and 100 °C.</summary>
    public int Thinness { get; init; } = 8;
    /// <summary>Heat it takes to turn a unit of the liquid into gas.</summary>
    public int BoilHeat { get; init; } = 200;
    /// <summary>Heat it takes to thaw a unit of the frozen liquid.</summary>
    public int ThawHeat { get; init; } = 80;
    /// <summary>The medium of heat itself: ports of it plug into pipes of the substance and warm or cool what is in them.</summary>
    public string Heat { get; init; } = "heat";
    /// <summary>
    /// Where it boils: temperature in °C and the pressure, in hundredths of a bar and with nothing
    /// around it (so 100 is ordinary air), both strictly rising, the first at 0 °C.
    /// </summary>
    public IReadOnlyList<(int Celsius, int Pressure)> BoilingCurve { get; init; } = WaterCurve;

    private static readonly (int, int)[] WaterCurve =
    {
        (0, 1), (20, 2), (40, 7), (60, 20), (80, 47), (100, 100), (120, 199), (140, 361), (160, 618),
        (180, 1003), (200, 1555), (225, 2550), (250, 3978), (275, 5946), (300, 8590),
    };

    /// <summary>Water and steam, by the media "water" and "steam".</summary>
    public static readonly SubstanceDef Water = new("water", "water", "steam");
}

/// <summary>What is in a pipe, tank or boiler, worked out from its mass and heat.</summary>
/// <param name="Units">Temperature in 1/32 °C.</param>
/// <param name="Gas">Units of gas.</param>
/// <param name="Liquid">Units of liquid, frozen or not.</param>
/// <param name="Ice">How much of the liquid is frozen, 0–1000.</param>
/// <param name="Absolute">Pressure of the gas in hundredths of a bar; 100 is that of ordinary air.</param>
internal readonly record struct FluidPhase(int Units, long Gas, long Liquid, int Ice, int Absolute);

/// <summary>
/// The sums behind <see cref="SubstanceDef"/>. Mass is counted in units of gas and heat in 1/32 °C
/// for the mass of one unit of gas, whole numbers throughout.
/// </summary>
internal sealed class Substance
{
    public const int Scale = World.TemperatureScale;
    /// <summary>The hottest anything gets, in 1/32 °C.</summary>
    public const int Hottest = 2000 * Scale;
    /// <summary>0 °C on the absolute scale, in 1/32 °C.</summary>
    public const int Zero = 8741;
    private const int BoilingPoint = 100 * Scale + Zero;
    private const int Fine = 16;

    public readonly SubstanceDef Def;
    /// <summary>Mass of a unit of liquid; heat of a unit of the heat medium.</summary>
    public readonly int PerLiquid, HeatUnit;
    /// <summary>Heat hidden in a unit of gas, and set free by the freezing of one unit of mass.</summary>
    public readonly long Latent, Frost;
    private readonly int[] _curve; // pressure at each whole °C, in 1/16 of a hundredth of a bar

    public Substance(SubstanceDef def)
    {
        if (def.GasPerLiquid is < 1 or > 255 || def.Thinness is < 1 or > 1000 || def.BoilHeat is < 1 or > 10_000 || def.ThawHeat is < 1 or > 10_000)
            throw new ArgumentException($"Substance '{def.Name}' has a value out of range");
        if (def.Liquid == def.Gas || def.Heat == def.Liquid || def.Heat == def.Gas)
            throw new ArgumentException($"Substance '{def.Name}' needs three different media");
        var points = def.BoilingCurve;
        if (points.Count < 2 || points[0].Celsius != 0) throw new ArgumentException($"The boiling curve of '{def.Name}' has to start at 0 °C and have two points");
        for (int i = 0; i < points.Count; i++)
            if (points[i].Pressure is < 1 or > 1_000_000 || points[i].Celsius > 1000 || i > 0 && (points[i].Celsius <= points[i - 1].Celsius || points[i].Pressure <= points[i - 1].Pressure))
                throw new ArgumentException($"The boiling curve of '{def.Name}' has to rise");
        Def = def;
        PerLiquid = def.GasPerLiquid;
        HeatUnit = PerLiquid * Scale;
        Latent = (long)def.BoilHeat * Scale;
        Frost = (long)def.ThawHeat * Scale;
        _curve = new int[points[^1].Celsius + 1];
        for (int i = 1; i < points.Count; i++)
            for (int c = points[i - 1].Celsius; c <= points[i].Celsius; c++)
                _curve[c] = Fine * points[i - 1].Pressure
                    + (int)((long)Fine * (points[i].Pressure - points[i - 1].Pressure) * (c - points[i - 1].Celsius) / (points[i].Celsius - points[i - 1].Celsius));
    }

    /// <summary>Heat of a unit of gas at a temperature.</summary>
    public long InGas(int units) => units + Latent;

    /// <summary>Pressure at which the liquid boils, in 1/16.</summary>
    private long Saturation(int units)
    {
        int c = units / Scale, last = _curve.Length - 1;
        if (c < last) return _curve[c] + (long)(_curve[c + 1] - _curve[c]) * (units - c * Scale) / Scale;
        return _curve[last] + (long)(_curve[last] - _curve[last - 1]) * (units - last * Scale) / Scale;
    }

    /// <summary>The temperature at which it boils under a pressure in hundredths of a bar, with nothing around it; the reverse of the curve.</summary>
    public int BoilsAt(long absolute)
    {
        int low = 0, high = Hottest;
        while (low < high)
        {
            int middle = low + (high - low + 1) / 2;
            if (Saturation(middle) <= absolute * Fine) low = middle;
            else high = middle - 1;
        }
        return low;
    }

    /// <summary>The most gas there can be beside the liquid at a temperature: the rest has condensed.</summary>
    private long MostGas(int units, long mass, long volume)
    {
        long room = volume * PerLiquid - mass; // as if everything were liquid
        if (room <= 0) return 0;
        // Units of gas that fill one unit of volume, in 1/1024.
        long dense = Saturation(units) * BoilingPoint * 1024 / ((long)Fine * 100 * Def.Thinness * (units + Zero));
        long left = PerLiquid * 1024L - dense;
        if (left <= PerLiquid * 64L) return mass; // so dense that there is no difference any more
        return (long)Int128.Min((Int128)dense * room / left, mass);
    }

    private long HeatAt(int units, long mass, long shell, long volume) => units * (mass + shell) + Latent * MostGas(units, mass, volume);

    /// <summary>Units of heat above 0 °C that go with <paramref name="mass"/> all liquid at a temperature.</summary>
    public static long InLiquid(int units, long mass) => units * mass;

    /// <param name="mass">What is in it, in units of gas.</param>
    /// <param name="shell">What the walls are worth in heat, as so much mass.</param>
    /// <param name="empty">Temperature to state where there is nothing to have one.</param>
    public FluidPhase Phase(long mass, long heat, long shell, long volume, int empty)
    {
        if (mass + shell <= 0) return new(empty, 0, 0, 0, 0);
        if (heat < 0)
        {
            long all = Frost * mass;
            if (-heat < all) return new(0, mass % PerLiquid, mass / PerLiquid, (int)((Int128)(-heat) * 1000 / all), 0);
            return new((int)Math.Max((heat + all) / (mass + shell), -Zero), mass % PerLiquid, mass / PerLiquid, mass > 0 ? 1000 : 0, 0);
        }
        // The highest temperature whose heat is there: the sum rises with the temperature.
        int low = 0, high = (int)Math.Min(heat / (mass + shell), Hottest);
        while (low < high)
        {
            int middle = low + (high - low + 1) / 2;
            if (HeatAt(middle, mass, shell, volume) <= heat) low = middle;
            else high = middle - 1;
        }
        long gas = Math.Clamp((heat - low * (mass + shell)) / Latent, 0, mass);
        gas -= ((gas - mass) % PerLiquid + PerLiquid) % PerLiquid; // whole units of liquid
        if (gas < 0) gas += PerLiquid;
        long liquid = (mass - gas) / PerLiquid;
        long pressure = liquid > 0
            ? Saturation(low) / Fine
            : (long)Int128.Min((Int128)gas * PressurePerGas1024(low, Math.Max(volume, 1)) / 1024, 1_000_000);
        return new(low, gas, liquid, 0, (int)Math.Min(pressure, 1_000_000));
    }

    /// <summary>What one more unit of gas adds to the pressure in a room of this volume, in 1/1024 of a hundredth of a bar.</summary>
    public long PressurePerGas1024(int units, long room) => 1024L * 100 * Def.Thinness * (Math.Max(units, 0) + Zero) / (BoilingPoint * Math.Max(room, 1));
}
