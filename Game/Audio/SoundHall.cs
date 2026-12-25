using System;
using System.Collections.Generic;

/// <summary>
/// The ear. The camera looks down from far away, so the ear is at the point it looks at: what is there is loud, what is at the edge of the
/// picture or beyond is softer and to its side, and all of it goes down as one zooms out.
/// </summary>
/// <param name="Right">The direction on the ground that is to the right on the screen, of length 1.</param>
/// <param name="Tall">How many metres fit into the picture from top to bottom.</param>
/// <param name="Wide">The same from side to side.</param>
public readonly record struct Ear((float X, float Y, float Z) At, (float X, float Z) Right, float Tall, float Wide)
{
    /// <summary>At this height of the picture machines are as loud as their voices say.</summary>
    private const float Usual = 16;

    /// <summary>How loud something is heard, 0 to 1 or a little more, and from which side, -1 to 1.</summary>
    public (float Gain, float Pan) Of((float X, float Y, float Z) place, float reach)
    {
        if (reach <= 0) return (1, 0);
        float x = place.X - At.X, y = place.Y - At.Y, z = place.Z - At.Z;
        // What is well inside the picture is all equally near.
        float away = Math.Max(0, MathF.Sqrt(x * x + y * y + z * z) - Tall / 4);
        if (away >= reach) return (0, 0);
        float near = 1 - away / reach, zoom = MathF.Pow(Usual / Math.Max(Tall, Usual / 2), 0.8f);
        float side = (x * Right.X + z * Right.Z) / Math.Max(1, Wide / 2);
        return (near * near * zoom, Math.Clamp(side, -1, 1) * 0.8f);
    }
}

/// <summary>Whoever really plays: numbered players for loops and for beats, of which there are only so many.</summary>
public interface ISoundPlayers
{
    void StartLoop(int player, SoundDef sound, SoundBus bus, float gain, float pan, float rate);
    void ChangeLoop(int player, float gain, float pan, float rate);
    void StopLoop(int player);
    void PlayBeat(int player, SoundDef sound, int take, SoundBus bus, float gain, float pan, float rate);
    /// <summary>The game waits: nothing goes on ringing.</summary>
    void StopBeats();
}

/// <summary>A machine that can be heard. Move it by setting <see cref="Place"/>.</summary>
public sealed class HeardMachine
{
    public MachineVoice Voice { get; }
    public (float X, float Y, float Z) Place { get; set; }
    /// <summary>Loudness of the whole machine, 1 as its voice says.</summary>
    public float Gain { get; set; } = 1;
    /// <summary>What the ear and <see cref="SoundHall.Focus"/> make of it; glides.</summary>
    internal float Near, Pan, Turned = 1;
    internal bool Gone;
    internal HeardMachine(MachineVoice voice) => Voice = voice;
}

/// <summary>Something that warns and can be heard now, for whoever writes it on the screen as well.</summary>
/// <param name="Condition">The name of the value: "knock", "near_limit". Its title is in <see cref="SoundBank.Conditions"/>.</param>
/// <param name="Strength">0 to 1000.</param>
/// <param name="Gain">How loud it is at the ear, 1 for near by.</param>
/// <param name="Pan">From which side of the picture it comes, -1 to 1.</param>
public readonly record struct Warning(HeardMachine Machine, string Condition, int Strength, float Gain, float Pan);

/// <summary>
/// All machines that can be heard, and which of their sounds are really played: there are only so many players, and what warns goes before
/// the hum of what is well, the loud before the soft. Knows nothing of Godot; <see cref="SoundStage"/> plays what comes out of it.
/// </summary>
public sealed class SoundHall : IBeats
{
    /// <summary>Softer than this is not played at all.</summary>
    public const float Unheard = 0.0025f;
    /// <summary>What the others are turned down to while one listens to one machine, and what that one comes up by.</summary>
    public const float Aside = 0.33f, Forward = 1.35f;
    /// <summary>For how many seconds one listens to a machine, unless told otherwise: then all are as loud as before.</summary>
    public const double Listens = 10;
    private const float Up = 0.06f, Down = 0.15f, Turn = 0.2f;
    /// <summary>From how far off, in metres, a machine can make the others step back.</summary>
    private const float HushReach = 40;
    /// <summary>What plays already keeps its player unless another is clearly louder, so that two of a loudness do not take turns.</summary>
    private const float Keeps = 1.4f;

    private struct LoopPlayer { public HeardMachine? Machine; public int Layer; public float Gain; public bool Wanted; }
    private struct BeatPlayer { public double Left; public float Worth; }
    private struct Claim { public HeardMachine Machine; public int Layer; public float Worth; public int Player; }

    private readonly ISoundPlayers _players;
    private readonly LoopPlayer[] _loops;
    private readonly BeatPlayer[] _beats;
    private readonly List<HeardMachine> _machines = new();
    private readonly List<Claim> _claims = new();
    private HeardMachine? _stepping, _asked;
    private float _duck = 1, _hush = 1;
    private double _ear;
    private int _number;

    public Ear Ear { get; set; } = new((0, 0, 0), (1, 0), 16, 26);
    /// <summary>How many times faster than usual the game runs.</summary>
    public float Fast { get; set; } = 1;
    /// <summary>While the game waits the machines are silent, and go on where they were.</summary>
    public bool Paused { get; set; }
    /// <summary>The machine one puts an ear to, or null: it comes forward and the others go down to a third, but nothing that warns does.</summary>
    public HeardMachine? Focused { get; private set; }
    public IReadOnlyList<HeardMachine> Machines => _machines;
    public int LoopsPlaying { get; private set; }

    public SoundHall(ISoundPlayers players, int loops = 20, int beats = 20)
    {
        _players = players;
        (_loops, _beats) = (new LoopPlayer[loops], new BeatPlayer[beats]);
    }

    public HeardMachine Add(VoiceDef voice, IMachineSound machine, (float X, float Y, float Z) place = default)
    {
        var heard = new HeardMachine(new MachineVoice(voice, machine, _number++)) { Place = place };
        _machines.Add(heard);
        return heard;
    }

    /// <summary>Its loops fade out; it is not asked for anything any more.</summary>
    public void Remove(HeardMachine machine)
    {
        machine.Gone = true;
        _machines.Remove(machine);
        if (Focused == machine) Focused = null;
        if (_asked == machine) _asked = null;
    }

    /// <summary>Puts an ear to a machine for a while. The same one again, as a scene may say in every frame, changes nothing; null in between begins anew.</summary>
    public void Focus(HeardMachine? machine, double seconds = Listens)
    {
        if (machine == _asked) return;
        (_asked, Focused, _ear) = (machine, machine, seconds);
    }

    /// <summary>Everything that warns and can be heard now, whether there are sound files or not.</summary>
    public void Warnings(List<Warning> into)
    {
        into.Clear();
        foreach (var m in _machines)
            for (int v = 1; v < m.Voice.Def.Values.Length; v++)
            {
                if (!m.Voice.Warns(v, out int strength)) continue;
                float reach = 0;
                foreach (var layer in m.Voice.Def.Layers)
                    if (layer.Warns) reach = Math.Max(reach, layer.Sound.Reach);
                var (gain, pan) = Ear.Of(m.Place, reach);
                if (gain * m.Gain > 0) into.Add(new Warning(m, m.Voice.Def.Values[v], strength, gain * m.Gain, pan));
            }
    }

    /// <summary>A sound that belongs to no machine: a click, a bell.</summary>
    public void Ring(SoundDef sound, int take = 0, SoundBus bus = SoundBus.Interface, float gain = 1) =>
        Play(sound, take % sound.Takes.Length, bus, gain * MachineVoice.Gain(sound.Loud), 0, 1, warns: true);

    public void Step(double seconds)
    {
        for (int i = 0; i < _beats.Length; i++) _beats[i].Left -= seconds;
        if (Paused)
        {
            for (int i = 0; i < _beats.Length; i++) _beats[i] = default;
            _players.StopBeats();
        }
        // Fast time is a little softer: one wants to hear a warning in it, not a din.
        _duck = Fast <= 1.01f ? 1 : MachineVoice.Gain(-3 * MathF.Min(3, MathF.Log2(Fast)));
        float turn = 1 - (float)Math.Exp(-seconds / Turn);
        if (!Paused && Focused != null && (_ear -= seconds) <= 0) Focused = null;
        float hush = 0;
        foreach (var m in _machines)
            if (m.Voice.Hush < 0) hush = Math.Min(hush, m.Voice.Hush * Math.Min(1, Ear.Of(m.Place, HushReach).Gain * 2));
        _hush += (MachineVoice.Gain(hush) - _hush) * turn;
        _claims.Clear();
        foreach (var m in _machines)
        {
            bool focused = m == Focused;
            m.Turned += ((Focused == null ? 1 : focused ? Forward : Aside) - m.Turned) * turn;
            _stepping = m;
            if (!Paused) m.Voice.Step(seconds, Fast, this);
            var layers = m.Voice.Def.Layers;
            for (int i = 0; i < layers.Length; i++)
            {
                if (!layers[i].IsLoop && layers[i].Roll == null) continue;
                float gain = Paused ? 0 : m.Voice.LoopGain[i] * Share(m, layers[i], out _);
                if (gain < Unheard) continue;
                int player = PlayerOf(m, i);
                _claims.Add(new Claim { Machine = m, Layer = i, Player = player, Worth = (player >= 0 ? Keeps : 1) * gain * (layers[i].Warns ? 1000 : 1) });
            }
        }
        _stepping = null;
        Settle(seconds);
    }

    /// <summary>What is left of a layer's loudness after distance, focus and fast time, and the side it comes from.</summary>
    private float Share(HeardMachine m, LayerDef layer, out float pan)
    {
        var (near, side) = Ear.Of(m.Place, layer.Sound.Reach);
        // With the ear to it, distance does not count.
        if (m == Focused) (near, side) = (Math.Max(near, 1), side * 0.3f);
        pan = side;
        bool stays = layer.Bus == SoundBus.Alarms || layer.Warns;
        return near * m.Gain * (stays ? Math.Max(1, m.Turned) : m.Turned * _duck * _hush);
    }

    private int PlayerOf(HeardMachine m, int layer)
    {
        for (int i = 0; i < _loops.Length; i++)
            if (_loops[i].Machine == m && _loops[i].Layer == layer) return i;
        return -1;
    }

    /// <summary>Gives the players to the most important loops. Who loses one, or has nothing to say any more, fades out first.</summary>
    private void Settle(double seconds)
    {
        if (_claims.Count > 1) _claims.Sort(static (a, b) => b.Worth.CompareTo(a.Worth));
        for (int i = 0; i < _loops.Length; i++) _loops[i].Wanted = false;
        int most = Math.Min(_claims.Count, _loops.Length);
        for (int c = 0; c < most; c++)
            if (_claims[c].Player >= 0) _loops[_claims[c].Player].Wanted = true;
        for (int c = 0; c < most; c++)
        {
            if (_claims[c].Player >= 0) continue;
            int free = Array.FindIndex(_loops, static p => p.Machine == null);
            // All still taken: one of them is fading, and next time it is free.
            if (free < 0) break;
            var (m, layer) = (_claims[c].Machine, _claims[c].Layer);
            _loops[free] = new LoopPlayer { Machine = m, Layer = layer, Wanted = true };
            var def = m.Voice.Def.Layers[layer];
            Share(m, def, out float pan);
            _players.StartLoop(free, def.Roll ?? def.Sound, def.Bus, 0, pan, m.Voice.LoopRate[layer]);
        }
        float up = 1 - (float)Math.Exp(-seconds / Up), down = 1 - (float)Math.Exp(-seconds / Down);
        LoopsPlaying = 0;
        for (int i = 0; i < _loops.Length; i++)
        {
            ref var p = ref _loops[i];
            if (p.Machine is not { } m) continue;
            float share = Share(m, m.Voice.Def.Layers[p.Layer], out float pan), goal = p.Wanted && !m.Gone && !Paused ? m.Voice.LoopGain[p.Layer] * share : 0;
            p.Gain += (goal - p.Gain) * (goal > p.Gain ? up : down);
            if (goal == 0 && p.Gain < Unheard / 2)
            {
                _players.StopLoop(i);
                p = default;
                continue;
            }
            LoopsPlaying++;
            _players.ChangeLoop(i, p.Gain, pan, m.Voice.LoopRate[p.Layer]);
        }
    }

    void IBeats.Beat(MachineVoice voice, int layer, int take, float gain, float rate)
    {
        var def = voice.Def.Layers[layer];
        gain *= Share(_stepping!, def, out float pan);
        if (gain >= Unheard) Play(def.Sound, take, def.Bus, gain, pan, rate, def.Warns);
    }

    /// <summary>On a free player, or on that of the beat that matters least, if it matters less than this one.</summary>
    private void Play(SoundDef sound, int take, SoundBus bus, float gain, float pan, float rate, bool warns)
    {
        float worth = gain * (warns ? 1000 : 1);
        int at = -1;
        float least = worth;
        for (int i = 0; i < _beats.Length; i++)
        {
            if (_beats[i].Left <= 0)
            {
                at = i;
                break;
            }
            if (_beats[i].Worth < least) (at, least) = (i, _beats[i].Worth);
        }
        if (at < 0) return;
        _beats[at] = new BeatPlayer { Left = sound.Seconds / Math.Max(0.1f, rate), Worth = worth };
        _players.PlayBeat(at, sound, take, bus, gain, pan, rate);
    }

    /// <summary>Everything off at once, as when the scene goes.</summary>
    public void Clear()
    {
        _machines.Clear();
        (Focused, _asked, _hush) = (null, null, 1);
        for (int i = 0; i < _loops.Length; i++)
        {
            if (_loops[i].Machine != null) _players.StopLoop(i);
            _loops[i] = default;
        }
        for (int i = 0; i < _beats.Length; i++) _beats[i] = default;
        _players.StopBeats();
        LoopsPlaying = 0;
    }
}
