using System;

/// <summary>
/// The voice of one machine: works out from its phase and its values which beats fall and how loud every loop should be. It plays nothing
/// itself, see <see cref="SoundHall"/>. The rhythm is the speed of the machine; nothing is ever sped up to fit.
/// </summary>
public sealed class MachineVoice
{
    /// <summary>From where on beats melt together, in beats a second, and where only the roll is left.</summary>
    public const float RollBegins = 7, RollAlone = 9;

    /// <summary>Beats of one layer are never closer than this, whatever the phase does.</summary>
    private const double Closest = 0.05;
    /// <summary>How beats differ from one another: by count, so that the same run always sounds the same.</summary>
    private static readonly float[] Louder = { 0, -1.2f, 0.4f, -0.7f, 0.8f, -1.6f, 0.2f }, Higher = { 1, 1.015f, 0.988f, 1.008f, 0.979f };

    public VoiceDef Def { get; }
    public IMachineSound Machine { get; }

    /// <summary>One for every layer: how loud its loop should be now, and how fast it runs. For beats, that of the roll that stands in for them.</summary>
    public float[] LoopGain { get; }
    public float[] LoopRate { get; }
    /// <summary>By how many dB the others are to step back now; 0 for not at all.</summary>
    public float Hush { get; private set; }

    private readonly float[] _values;
    private readonly double[] _clock, _since;
    private readonly int[] _count;
    private readonly float[] _before;
    private double _phase, _heard;
    private bool _started;

    /// <param name="number">Another for every machine, so that two of a kind do not play the same takes at the same time.</param>
    public MachineVoice(VoiceDef def, IMachineSound machine, int number = 0)
    {
        (Def, Machine) = (def, machine);
        int n = def.Layers.Length;
        (LoopGain, LoopRate, _clock, _since, _count, _before) = (new float[n], new float[n], new double[n], new double[n], new int[n], new float[n]);
        _values = new float[def.Values.Length];
        for (int i = 0; i < n; i++) (_count[i], _since[i], LoopRate[i]) = (number * 3 + i, 1, 1);
    }

    public static float Gain(float db) => MathF.Pow(10, db / 20);

    /// <param name="seconds">Real ones, since the last time.</param>
    /// <param name="fast">How many times faster than usual the game runs.</param>
    /// <param name="beat">Told of every beat that falls: which layer, which take, how loud and how fast.</param>
    public void Step(double seconds, float fast, IBeats beat)
    {
        for (int i = 0; i < _values.Length; i++) _values[i] = i == 0 ? Machine.Speed * 1000 : Machine.Get(Def.Values[i]);

        Hush = Def.Hushes is { } hush && _values[hush.Value] >= hush.Curve.Begins ? hush.Curve.Of(_values[hush.Value]) : 0;

        // At eight times the speed one hears the machine in its own time, only every eighth turn of it: a rhythm one knows, and no machine gun.
        double phase = Machine.Phase, gone = phase - _phase;
        double from = _heard;
        bool jump = !_started || gone < 0 || gone > 4 * Math.Max(1, fast);
        _phase = phase;
        if (jump) from = _heard = phase;
        else if (fast > 1.01f) _heard += gone / fast;
        // Back at the usual speed the puffs fall together with what one sees again.
        else (from, _heard) = (phase - gone, phase);

        for (int i = 0; i < Def.Layers.Length; i++)
        {
            var layer = Def.Layers[i];
            _since[i] += seconds;
            if (layer.IsLoop)
            {
                (LoopGain[i], LoopRate[i]) = (Level(layer), Rate(layer));
                continue;
            }
            if (layer.At is not { } at)
            {
                bool rises = layer.Rises != null;
                var (value, mark) = rises ? layer.Rises!.Value : layer.Falls!.Value;
                float now = _values[value];
                if (_started && (rises ? _before[i] < mark && now >= mark : _before[i] >= mark && now < mark)) Fire(i, layer, 1, beat);
                _before[i] = now;
                continue;
            }

            double start = from, end = _heard;
            float often = Machine.Speed;
            if (layer.Clock is { } clock)
            {
                float value = _values[clock.Value];
                often = value < clock.Curve.Begins ? 0 : clock.Curve.Of(value);
                start = _clock[i];
                end = _clock[i] = start + often * seconds;
            }
            float beats = (float)(at.Length / layer.Every) * Math.Abs(often);
            float roll = layer.Roll == null ? 0 : Math.Clamp((beats - RollBegins) / (RollAlone - RollBegins), 0, 1);
            if (layer.Roll is { } together)
            {
                LoopGain[i] = roll > 0 ? Level(layer) * MathF.Sin(roll * MathF.PI / 2) : 0;
                LoopRate[i] = Math.Clamp(beats / together.Rate, 0.5f, 2);
            }
            if (roll >= 1 || (jump && layer.Clock == null) || end <= start) continue;
            foreach (double place in at)
            {
                if (Math.Floor((end - place) / layer.Every) <= Math.Floor((start - place) / layer.Every)) continue;
                Fire(i, layer, MathF.Cos(roll * MathF.PI / 2), beat);
                break;
            }
        }
        _started = true;
    }

    /// <summary>Can one of its values be heard now as something that warns? For captions. The value is a place in <see cref="VoiceDef.Values"/>.</summary>
    public bool Warns(int value, out int strength)
    {
        strength = (int)_values[value];
        if (strength <= 0) return false;
        foreach (var layer in Def.Layers)
        {
            if (!layer.Warns) continue;
            foreach (var rule in layer.Level)
                if (rule.Value == value && strength >= rule.Curve.Begins && Level(layer) > 0) return true;
        }
        return false;
    }

    private void Fire(int i, LayerDef layer, float share, IBeats beat)
    {
        if (_since[i] < Closest) return;
        float gain = Level(layer) * share;
        if (gain <= 0) return;
        _since[i] = 0;
        int n = _count[i]++;
        beat.Beat(this, i, n % layer.Sound.Takes.Length, gain * Gain(Louder[n % Louder.Length]), Rate(layer) * Higher[n % Higher.Length]);
    }

    private float Level(LayerDef layer)
    {
        float db = layer.Loud + layer.Sound.Loud;
        foreach (var rule in layer.Level)
        {
            float value = _values[rule.Value];
            if (value < rule.Curve.Begins) return 0;
            db += rule.Curve.Of(value);
        }
        return Gain(db);
    }

    private float Rate(LayerDef layer)
    {
        float rate = 1;
        foreach (var rule in layer.Rate) rate *= rule.Curve.Of(_values[rule.Value]);
        return rate;
    }
}

public interface IBeats
{
    void Beat(MachineVoice voice, int layer, int take, float gain, float rate);
}
