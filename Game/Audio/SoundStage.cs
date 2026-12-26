using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// Makes a scene heard: <c>var sounds = SoundStage.AddTo(this, camera)</c>, then <c>sounds.Add("steam_pump", source, place)</c> for every machine.
/// It asks each machine for its values in every frame, and <see cref="SoundHall"/> decides what is played. It goes silent with the scene.
/// Runs without a hand on the mouse are silent unless <c>--sound</c> is given, and a file that is missing is only not heard.
/// </summary>
public sealed partial class SoundStage : Node, ISoundPlayers
{
    private const string Folder = "res://sounds/";
    private const int Loops = 20, Beats = 20;

    private static SoundBank? _bank;
    /// <summary>Kept for good: they are small, and a stream that is collected while it plays takes the sound with it.</summary>
    private static readonly Dictionary<string, AudioStream?> Streams = new();

    private readonly AudioStreamPlayer[] _loops = new AudioStreamPlayer[Loops], _beats = new AudioStreamPlayer[Beats];
    private readonly Dictionary<SoundDef, AudioStream?[]> _takes = new();
    private IsoCamera? _camera;
    private bool _silent, _still;

    public SoundHall Hall { get; private set; } = null!;
    public static SoundBank Bank => _bank ??= SoundBank.Read(FileAccess.GetFileAsString(Folder + "bank.json"), FileAccess.GetFileAsString(Folder + "voices.json"));

    /// <summary>Whether anything would be heard: there are sound files, and this is not a silent run.</summary>
    public bool CanBeHeard => !_silent && _takes.Values.Any(t => t.Any(s => s != null));

    /// <param name="camera">The ear is where it looks. Without one everything is near.</param>
    public static SoundStage AddTo(Node scene, IsoCamera? camera = null)
    {
        var stage = new SoundStage { Name = "Sounds", _camera = camera, _silent = Ui.Scripted && !OS.GetCmdlineUserArgs().Contains("--sound") };
        stage.Hall = new SoundHall(stage, Loops, Beats);
        scene.AddChild(stage);
        return stage;
    }

    public override void _Ready()
    {
        // Pause is a matter of Hall.Paused; if a game stops the whole tree, the machines still have to fade.
        ProcessMode = ProcessModeEnum.Always;
        if (_silent) return;
        SoundBuses.Make();
        for (int i = 0; i < Loops; i++) AddChild(_loops[i] = new AudioStreamPlayer());
        for (int i = 0; i < Beats; i++) AddChild(_beats[i] = new AudioStreamPlayer());
    }

    public HeardMachine Add(string voice, IMachineSound machine, Vector3 place = default)
    {
        var def = Bank.Voices[voice];
        foreach (var layer in def.Layers)
        {
            Load(layer.Sound);
            if (layer.Roll != null) Load(layer.Roll);
        }
        return Hall.Add(def, machine, (place.X, place.Y, place.Z));
    }

    /// <summary>A sound of the interface: ui_click, ui_coin, ui_warning, ui_cheer.</summary>
    public void Ring(string sound, float gain = 0.5f)
    {
        var def = Bank.Sounds[sound];
        Load(def);
        Hall.Ring(def, (int)(Time.GetTicksMsec() / 100), gain: gain);
    }

    /// <summary>The machine to put an ear to, or null.</summary>
    public void Focus(HeardMachine? machine, double seconds = SoundHall.Listens) => Hall.Focus(machine, seconds);

    public override void _Process(double delta)
    {
        if (_camera != null)
        {
            float yaw = Mathf.DegToRad(_camera.Yaw), tall = _camera.Size;
            var at = _camera.Focus;
            var picture = _camera.GetViewport().GetVisibleRect().Size;
            Hall.Ear = new Ear((at.X, at.Y, at.Z), (Mathf.Cos(yaw), -Mathf.Sin(yaw)), tall, tall * picture.X / Mathf.Max(1, picture.Y));
        }
        Hall.Step(delta);
    }

    public override void _ExitTree() => Hall.Clear();

    // ---- files ----

    private void Load(SoundDef sound)
    {
        if (_silent || _takes.ContainsKey(sound)) return;
        _takes[sound] = sound.Takes.Select(t => Stream(t, sound.Loop)).ToArray();
    }

    /// <summary>
    /// Read from the file itself, because a fresh checkout has not been imported; an exported game holds only the imported one. The files are
    /// not in the repository: without them there is no sound, and no error.
    /// </summary>
    private static AudioStream? Stream(string file, bool loop)
    {
        if (Streams.TryGetValue(file, out var known)) return known;
        string path = Folder + file;
        AudioStream? stream = FileAccess.FileExists(path) ? AudioStreamOggVorbis.LoadFromFile(path) : ResourceLoader.Exists(path) ? GD.Load<AudioStream>(path) : null;
        // Import settings are not in the repository either, so what loops is said here.
        if (stream is AudioStreamOggVorbis ogg) ogg.Loop = loop;
        return Streams[file] = stream;
    }

    private AudioStream? Of(SoundDef sound, int take) => !_silent && _takes.TryGetValue(sound, out var takes) ? takes[take] : null;

    // ---- the players ----

    private static float Db(float gain) => Mathf.LinearToDb(Mathf.Max(gain, 0.0001f));

    void ISoundPlayers.StartLoop(int player, SoundDef sound, SoundBus bus, float gain, float pan, float rate)
    {
        if (Of(sound, 0) is not { } stream) return;
        var p = _loops[player];
        (p.Stream, p.Bus, p.VolumeDb, p.PitchScale) = (stream, SoundBuses.For(bus, pan), Db(gain), rate);
        // Two joints that hiss must not run in step, or they are one with an echo.
        p.Play((float)(player * 0.37 % Math.Max(0.1, stream.GetLength())));
        _busOf[player] = bus;
    }

    private readonly SoundBus[] _busOf = new SoundBus[Loops];

    void ISoundPlayers.ChangeLoop(int player, float gain, float pan, float rate)
    {
        if (_silent) return;
        var p = _loops[player];
        p.VolumeDb = Db(gain);
        p.PitchScale = Mathf.Max(0.05f, rate);
        var bus = SoundBuses.For(_busOf[player], pan);
        if (!ReferenceEquals(bus, _sideOf[player])) p.Bus = _sideOf[player] = bus;
    }

    private readonly StringName?[] _sideOf = new StringName?[Loops];

    void ISoundPlayers.StopLoop(int player)
    {
        if (_silent) return;
        _loops[player].Stop();
        _sideOf[player] = null;
    }

    void ISoundPlayers.PlayBeat(int player, SoundDef sound, int take, SoundBus bus, float gain, float pan, float rate)
    {
        if (Of(sound, take) is not { } stream) return;
        var p = _beats[player];
        (p.Stream, p.Bus, p.VolumeDb, p.PitchScale) = (stream, SoundBuses.For(bus, pan), Db(gain), Mathf.Max(0.05f, rate));
        p.Play();
        _still = false;
    }

    void ISoundPlayers.StopBeats()
    {
        if (_silent || _still) return;
        _still = true;
        foreach (var p in _beats) p.Stop();
    }
}
