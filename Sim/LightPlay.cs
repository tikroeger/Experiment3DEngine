namespace Sim;

/// <summary>
/// A stretch of a <see cref="LightPlay"/>. The light goes evenly from the share <paramref name="From"/>
/// of its strength to the share <paramref name="To"/> (in 1/256; 256 is its full strength) and, if
/// <see cref="Beat"/> says so, jumps about below that.
/// </summary>
/// <param name="Ticks">How long it takes, in ticks of simulated time (60 are a second); 1 at least.</param>
public sealed record LightPhase(int Ticks, int From, int To)
{
    /// <summary>Every so many ticks the light takes a new strength at random; 0 for a light that does not flicker.</summary>
    public int Beat { get; init; }
    /// <summary>The share of the strength it falls to at the lowest, in 1/256 of what it would be without flickering.</summary>
    public int Low { get; init; } = 256;
    /// <summary>How many beats of 256 it burns steadily in: 0 for a flame that is never still, 240 for a lamp that fails now and then.</summary>
    public int Steady { get; init; }
}

/// <summary>
/// How a light lives: flickering, dying down, going out, coming back. Plain data, and a function of time
/// alone: how bright a lamp is follows from its play, when that began and which lamp it is.
/// So nothing has to be done for it from tick to tick, everybody who asks gets the same answer,
/// and two lamps with one play do not flicker alike.
/// </summary>
/// <param name="Name">The text a lamp has in its state value "play".</param>
public sealed record LightPlay(string Name, params LightPhase[] Phases)
{
    /// <summary>Begins again after its last phase. Otherwise it stays as it was at the end of it.</summary>
    public bool Loops { get; init; }

    /// <summary>A flame: never still, never dark.</summary>
    public static LightPlay Flicker { get; } = new("flicker", new LightPhase(600, 256, 256) { Beat = 5, Low = 150 }) { Loops = true };
    /// <summary>A lamp with a bad contact: mostly steady, now and then almost out.</summary>
    public static LightPlay Failing { get; } = new("failing", new LightPhase(600, 256, 256) { Beat = 6, Low = 10, Steady = 215 }) { Loops = true };
    /// <summary>Swells and sinks, as if something breathed.</summary>
    public static LightPlay Breathing { get; } = new("breathing", new LightPhase(120, 60, 256), new LightPhase(150, 256, 60)) { Loops = true };
    /// <summary>Dies down within four seconds and stays out.</summary>
    public static LightPlay Dimming { get; } = new("dimming", new LightPhase(240, 256, 0));
    /// <summary>Struggles for a second and a half and is out.</summary>
    public static LightPlay Dying { get; } = new("dying", new LightPhase(90, 256, 120) { Beat = 5, Low = 0, Steady = 60 }, new LightPhase(1, 0, 0));
    /// <summary>Out at first, then stutters and burns again.</summary>
    public static LightPlay Returning { get; } = new("returning", new LightPhase(60, 0, 200) { Beat = 6, Low = 0, Steady = 60 }, new LightPhase(30, 200, 256));

    internal static IEnumerable<LightPlay> BuiltIn => [Flicker, Failing, Breathing, Dimming, Dying, Returning];

    /// <summary>
    /// The share of its strength (0 to 256) a light has <paramref name="ticks"/> after the play began. Before
    /// it began (below 0) it is as at the start of the first phase: a lamp that is to go out
    /// still burns, one that is to come back is still out.
    /// </summary>
    /// <param name="lamp">Which light it is (the entity's id): another one flickers differently.</param>
    public int ShareAt(long ticks, int lamp)
    {
        if (Phases.Length == 0) return 256;
        if (ticks < 0) return Phases[0].From;
        long lap = 0;
        if (Loops)
        {
            long all = 0;
            foreach (var p in Phases) all += p.Ticks;
            (lap, ticks) = (ticks / all, ticks % all);
        }
        for (int i = 0; i < Phases.Length; i++)
        {
            var p = Phases[i];
            if (ticks >= p.Ticks)
            {
                ticks -= p.Ticks;
                continue;
            }
            int share = p.From + (int)((p.To - p.From) * ticks / p.Ticks);
            if (p.Beat <= 0) return share;
            uint chance = Mix((uint)lamp, (uint)lap, (uint)i, (uint)(ticks / p.Beat));
            if ((chance & 255) < p.Steady) return share;
            return share * (p.Low + (int)((chance >> 8) % (uint)(257 - p.Low))) >> 8;
        }
        return Phases[^1].To;
    }

    /// <summary>A number that looks random and is always the same for the same four.</summary>
    private static uint Mix(uint a, uint b, uint c, uint d)
    {
        uint h = 2166136261;
        h = Stir(h ^ a);
        h = Stir(h ^ b);
        h = Stir(h ^ c);
        return Stir(h ^ d);

        static uint Stir(uint h)
        {
            h ^= h >> 16;
            h *= 0x85ebca6b;
            h ^= h >> 13;
            h *= 0xc2b2ae35;
            return h ^ h >> 16;
        }
    }

    internal string? Problem()
    {
        if (Scenarios.Scenario.NameProblem(Name, "play") is { } name) return name;
        if (Phases == null || Phases.Length == 0) return $"the play '{Name}' has no phases";
        foreach (var p in Phases)
            if (p == null || p.Ticks < 1 || p.From is < 0 or > 256 || p.To is < 0 or > 256 || p.Beat < 0 || p.Low is < 0 or > 256 || p.Steady is < 0 or > 256)
                return $"the play '{Name}' has a phase that cannot be: it takes 1 tick at least, and shares and steadiness are from 0 to 256";
        return null;
    }
}
