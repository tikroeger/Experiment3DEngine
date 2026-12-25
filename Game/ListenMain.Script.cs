using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;

// Runs without a hand on the mouse: the test clicked through, and the voices written to files to be measured.
public sealed partial class ListenMain
{
    private string? _shots;

    /// <summary>
    /// `-- --play=test [--seed=n] [--shots=folder]` clicks through the whole of it and quits, with 0 if all went as it should.
    /// `-- --play=mix --sound --out=folder [--only=text]` records machines as they are heard into WAV files; run it with `--audio-driver Dummy`, or it is loud.
    /// `-- --shot=/path.png [--page=free|lesson0|round]` takes a picture and quits.
    /// </summary>
    private void StartScript()
    {
        string Asked(string name) => OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith(name, StringComparison.Ordinal))?[name.Length..] ?? "";
        _shots = Asked("--shots=") is { Length: > 0 } folder ? folder : null;
        string play = Asked("--play="), shot = Asked("--shot=");
        if (play.Length > 0) _ = Play(play, Asked("--out="), Asked("--only="));
        else if (shot.Length > 0) _ = Picture(shot, Asked("--page="));
    }

    private async Task Picture(string path, string page)
    {
        if (page == "free") ShowFree();
        else if (page.StartsWith("lesson", StringComparison.Ordinal)) ShowLesson(int.Parse(page["lesson".Length..], CultureInfo.InvariantCulture));
        else if (page == "round") StartTest();
        await Frames(20);
        GetViewport().GetTexture().GetImage().SavePng(path);
        GetTree().Quit();
    }

    private async Task Play(string play, string into, string only)
    {
        int code = 1;
        // Without a window the screen is a stamp of 64 by 64; the clicks need room.
        if (DisplayServer.GetName() == "headless") GetWindow().Size = new Vector2I(1600, 1000);
        try
        {
            if (play == "test") await PlayTest();
            else if (play == "mix") await RecordAll(into, only);
            else throw new ArgumentException($"There is no script '{play}'");
            GD.Print($"listen script '{play}': done");
            code = 0;
        }
        catch (Exception e)
        {
            GD.PrintErr($"listen script '{play}' FAILED: {e.Message}");
        }
        GetTree().Quit(code);
    }

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Seconds(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    private async Task Shot(string name)
    {
        if (_shots == null) return;
        await Frames(3);
        GetViewport().GetTexture().GetImage().SavePng($"{_shots}/{name}.png");
    }

    private async Task Click(string text)
    {
        await Frames(3);
        var button = GetTree().Root.FindChildren("*", "Button", owned: false).Cast<Button>().First(b => b.Text == text && b.IsVisibleInTree() && !b.Disabled);
        var at = GetWindow().GetFinalTransform() * button.GetGlobalRect().GetCenter();
        foreach (bool pressed in new[] { true, false })
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at });
        await Frames(3);
    }

    /// <summary>All one can read and press on the page, and where it stands.</summary>
    private string Screen() => string.Join("\n", _page!.FindChildren("*", "Control", owned: false).Cast<Control>().Where(c => c.IsVisibleInTree())
        .Select(c => $"{c.GetType().Name} {(c as Button)?.Text}{(c as Label)?.Text}{(c as RichTextLabel)?.Text} {c.GetGlobalRect()} {c.TooltipText}"));

    private static void Check(bool so, string what)
    {
        if (!so) throw new InvalidOperationException(what);
    }

    private async Task PlayTest()
    {
        await Shot("start");
        Fits();
        await Click("Learn");
        for (int i = 0; i < Lessons.Length; i++)
        {
            await Seconds(0.4);
            await Shot($"lesson{i}");
            Fits();
            Check(_running[0].Machine.Voice == Lessons[i].Machine, $"lesson {i + 1} runs the wrong machine");
            if (Lessons[i].Condition is { Length: > 0 } fault)
            {
                Check(_running[^1].Machine.Get(fault) == 800, $"nothing is wrong in lesson {i + 1}");
                await Click("Healthy");
                Check(_running[^1].Machine.Get(fault) == 0, $"lesson {i + 1} cannot be compared with a healthy one");
                await Click("Faint");
                await Click("Only what is wrong");
                Check(_running[^1].Machine.Get(fault) == 150 && _running[^1].Heard.Voice.Def.Layers.All(l => l.Warns), $"lesson {i + 1} does not play the fault by itself");
            }
            await Click(i == Lessons.Length - 1 ? "Practise" : "Next");
        }
        for (int i = 0; i < ListenTest.Count; i++)
        {
            var round = _test!.Rounds[i];
            if (i == 1) await Shot("practice");
            Fits();
            await Click(Title(i % 3 == 2 ? ListenTest.Answers.First(a => a != round.Condition && ListenTest.CanBe(round.Machine, a)) : round.Condition));
            Check(_test.Now == i + 1, "the answer was not taken");
            await Shot($"told{i}");
            Fits();
            await Click("Next");
        }
        Check(_test!.Over && _test.Rounds.Count(r => r.Right) == 6, "the practice did not count");
        await Shot("practised");
        await Click("Test");
        var test = _test!;
        string? first = null;
        for (int i = 0; i < ListenTest.Count; i++)
        {
            // Too early: it does not count.
            await Click(Title("knock"));
            Check(test.Now == i, "a click in the silence was taken for an answer");
            while (_silence > 0) await Frames(1);
            await Frames(3);
            string screen = Screen();
            Check(screen == (first ??= screen), $"round {i + 1} looks different from the first:\n{screen}");
            Check(_running.Count == 2 && _running[0].Machine.Voice == test.Rounds[i].Machine, $"round {i + 1} runs the wrong machine");
            if (i == 2) await Shot("round");
            await Seconds(0.3);
            // Every third answer is a wrong one.
            string right = test.Rounds[i].Condition;
            await Click(Title(i == 2 ? ListenTest.Unsure : i % 3 == 2 ? ListenTest.Answers.First(a => a != right) : right));
            Check(test.Now == i + 1, $"the answer of round {i + 1} was not taken");
        }
        while (_silence > 0) await Frames(1);
        await Frames(3);
        await Shot("result");
        Fits();
        Check(test.Rounds.Count(r => r.Right) == 6, $"{test.Rounds.Count(r => r.Right)} right, and not 6");
        string written = FileAccess.GetFileAsString(ResultPath);
        Check(written.Contains($"--seed={test.Seed}"), "the result does not say its order");
        GD.Print(written);
        await Click("Hear it");
        Check(_running.Count == 2, "nothing to hear again");
        await Click("Try freely");
        foreach (string voice in SoundStage.Bank.Voices.Keys.Where(v => v != "boiler_house"))
        {
            await Click(Title(voice));
            Fits();
            // Whatever follows a speed has one here, or it would stand still and say nothing.
            Check(_running[0].Machine.Speed > 0 || SoundStage.Bank.Voices[voice].Layers.All(l => l.Clock != null || l.At == null && l.Level.All(r => r.Value != 0)), $"{voice} stands still");
            await Shot("free-" + voice);
        }
        await Click("Back");
        await Click("Learn");
        await Frames(3);
        _menu.Pause();
        await Frames(5);
        Check(_sounds.Hall.Paused, "the machines run on under the menu");
        await Click("Settings");
        await Shot("settings");
        var last = GetTree().Root.FindChildren("*", "Button", owned: false).Cast<Button>().Last(b => b.Text == "Back" && b.IsVisibleInTree());
        Check(GetViewportRect().Encloses(last.GetGlobalRect()), $"the settings do not fit: Back is at {last.GetGlobalRect()}");
        await Click("Back");
        await Click("Go on");
        Check(!_sounds.Hall.Paused, "the machines stay silent after the menu");
    }

    private void Fits()
    {
        var (page, screen) = (_page!.GetGlobalRect(), GetViewportRect());
        Check(screen.Grow(-4).Encloses(page), $"the page {page} does not fit into {screen}");
    }

    // ---- what the voices sound like, for measuring ----

    private async Task RecordAll(string into, string only)
    {
        Check(_sounds.CanBeHeard, "there is nothing to record: --sound is missing, or the files are");
        ShowFree();
        var recorder = new AudioEffectRecord();
        AudioServer.AddBusEffect(0, recorder);
        // name, machine, condition, strength, whether fire and the others run beside it
        var all = new List<(string Name, string Voice, string Condition, int Strength, bool Company)>();
        foreach (string voice in new[] { "steam_pump", "steam_engine", "dynamo", "fire", "boiler" })
        {
            all.Add(($"{voice}-healthy", voice, "", 0, false));
            all.Add(($"{voice}-healthy-in-company", voice, "", 0, true));
            foreach (string name in SoundStage.Bank.Voices[voice].Values.Where(SoundStage.Bank.Conditions.ContainsKey))
                foreach (int strength in ListenTest.Strengths)
                {
                    all.Add(($"{voice}-{name}-{strength}", voice, name, strength, false));
                    if (strength == 450) all.Add(($"{voice}-{name}-{strength}-in-company", voice, name, strength, true));
                }
        }
        all.Add(("engine_with_joint-healthy", "steam_engine", "", 0, false));
        foreach (int strength in ListenTest.Strengths) all.Add(($"engine_with_joint-leaking_joint-{strength}", "steam_engine", "leaking_joint", strength, false));
        all.Add(("engine_with_joint-healthy-in-company", "steam_engine", "", 0, true));
        all.Add(("engine_with_joint-leaking_joint-450-in-company", "steam_engine", "leaking_joint", 450, true));
        all.Add(("safety_valve-blowing-800", "safety_valve", "blowing", 800, false));
        all.Add(("whistle-blowing-800", "whistle", "blowing", 800, false));

        foreach (var (name, voice, condition, strength, company) in all.Where(a => a.Name.Contains(only, StringComparison.Ordinal)))
        {
            Stop();
            await Seconds(1);
            bool joint = name.StartsWith("engine_with_joint", StringComparison.Ordinal);
            var machine = Run(voice, joint ? "" : condition, strength);
            if (joint) Run("valve_joint", condition, strength);
            if (company) Company(voice);
            await Seconds(1);
            recorder.SetRecordingActive(true);
            await Seconds(10);
            recorder.SetRecordingActive(false);
            using var wave = recorder.GetRecording();
            wave.SaveToWav($"{into}/{name}.wav");
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"{name}: {machine.Speed:0.00} turns a second, {_sounds.Hall.LoopsPlaying} loops"));
        }
    }
}
