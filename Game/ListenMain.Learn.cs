using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

// The lessons before the test: every fault by itself, next to the same machine in good order, with a dial that shows when it is to be heard.
public sealed partial class ListenMain
{
    private const float LessonWide = 760;

    /// <summary>A machine in good order, or one fault of it. The words are for someone who has never stood beside an engine.</summary>
    private sealed record Lesson(string Machine, string Condition, string Text, string Tip = "");

    private static readonly Lesson[] Lessons =
    {
        new("steam_pump", "", "A heart that beats once a second. In every stroke comes a soft [b]puff[/b] of steam, then a deep, dull [b]thud[/b]: that is the water. The two light clacks are its valves.",
            "Keep the thud in mind. As long as it is there, the pump is moving water."),
        new("steam_pump", "draws_air", "The pump sucks in air with its water. A wet [b]gulp[/b] comes in, like a bath running empty, with a tinny rattle after it, and the pump runs faster because it has nothing to push.",
            "Listen for the deep thud. The more air there is, the less of it is left."),
        new("steam_engine", "", "Two soft [b]puffs[/b] in every turn, as even as a clock, with something sliding quietly between them and the heavy wheel humming below.",
            "Tap along with the puffs. Everything that is wrong with an engine shows against this beat."),
        new("steam_engine", "knock", "A bearing has come loose, and iron strikes iron: a hard [b]knock[/b], like a hammer on an anvil, twice in every turn.",
            "A healthy puff is soft, like a breath. If the beat has a hard edge just before the puff, it knocks."),
        new("steam_engine", "dry_bearing", "A bearing has no oil. A thin, high [b]chirp[/b], like a bicycle wheel that needs oil, once in every turn. Later it is a squeal that never stops.",
            "It is much higher than everything else. Count: one chirp for two puffs."),
        new("steam_engine", "leaking_joint", "Steam gets out where two pipes meet: a steady [b]hiss[/b], like air from a bicycle tyre. It gets broader and louder as the gap grows.",
            "It keeps no time at all. Listen in the gaps between the puffs: in good order it is quiet there."),
    };

    /// <summary>How the machine of a page runs just now.</summary>
    private int _strength;
    private bool _alone, _slow;

    private void ShowLesson(int which)
    {
        var lesson = Lessons[which];
        bool well = lesson.Condition.Length == 0, last = which == Lessons.Length - 1;
        Stop();
        (_test, _then, _silence, _alone, _slow) = (null, null, 0, false, false);
        var page = Page(well ? $"{Title(lesson.Machine)}, healthy" : Title(lesson.Condition), LessonWide, 12);
        Words(page, Ui.Tint(C.Dim, $"{which + 1} of {Lessons.Length}. {Title(lesson.Machine)}"), LessonWide, Ui.Small);
        Words(page, lesson.Text, LessonWide);
        Words(page, Ui.Tint(C.Accent, lesson.Tip), LessonWide);
        Compare(page, lesson.Machine, lesson.Condition, well ? 0 : 800);
        var on = new List<Button> { Push(last ? "Practise" : "Next", () =>
        {
            if (last) StartPractice();
            else ShowLesson(which + 1);
        }, "play", main: true) };
        if (which > 0) on.Insert(0, Push("Back", () => ShowLesson(which - 1), "undo-2"));
        else on.Insert(0, Push("Leave", ShowStart, "undo-2"));
        Row(page, on.ToArray());
    }

    /// <summary>The dial, and buttons to go from well to ill and back while the machine runs on.</summary>
    private void Compare(VBoxContainer page, string machine, string condition, int strength)
    {
        _strength = strength;
        var it = new ListenMachine(machine);
        float pace = it.Pace;
        var dial = new TurnDial(it, condition) { CustomMinimumSize = new Vector2(0, 250) };
        page.AddChild(dial);
        // Its phase stays, so that the beat goes on and only what is wrong comes and goes.
        void Again()
        {
            Stop();
            bool joint = condition == "leaking_joint";
            it.Pace = _slow ? pace / 2 : pace;
            if (condition.Length > 0 && !joint) it.Set(condition, _strength);
            var hiss = new ListenMachine("valve_joint");
            if (joint) hiss.Set(condition, _strength);
            dial.Sources.Clear();
            Put(it, !joint || !_alone);
            if (joint) Put(hiss, true);
        }
        void Put(ListenMachine m, bool heard)
        {
            var voice = SoundStage.Bank.Voices[m.Voice];
            var all = _sounds.Add(m.Voice, m);
            if (_alone || !heard)
            {
                _sounds.Hall.Remove(all);
                all = _sounds.Hall.Add(voice with { Layers = heard ? voice.Layers.Where(l => l.Warns).ToArray() : Array.Empty<LayerDef>() }, m);
            }
            _running.Add((m, all));
            dial.Sources.Add((voice, m));
        }
        Again();

        if (condition.Length > 0)
        {
            var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            row.AddThemeConstantOverride("separation", 8);
            var group = new ButtonGroup();
            foreach (int s in ListenTest.Strengths.Prepend(0))
            {
                string word = s == 0 ? Title("") : char.ToUpperInvariant(ListenTest.Word(s)[0]) + ListenTest.Word(s)[1..];
                var button = Ui.Button(word, () => { });
                (button.ToggleMode, button.ButtonGroup, button.ButtonPressed) = (true, group, s == _strength);
                button.CustomMinimumSize = new Vector2(130, 42);
                button.Pressed += () =>
                {
                    _strength = s;
                    Again();
                };
                row.AddChild(button);
            }
            page.AddChild(row);
        }
        var more = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        more.AddThemeConstantOverride("separation", 24);
        void Check(string text, Action<bool> set)
        {
            var check = new CheckButton { Text = text, FocusMode = FocusModeEnum.None };
            check.Toggled += on =>
            {
                set(on);
                Again();
            };
            more.AddChild(check);
        }
        if (condition.Length > 0) Check("Only what is wrong", on => _alone = on);
        Check("Half as fast", on => _slow = on);
        page.AddChild(more);
    }

    // ---- practice ----

    /// <summary>Clear and alarming faults only; the answer is told at once and can be compared.</summary>
    private void StartPractice()
    {
        _test = new ListenTest(_seed ?? (int)(Time.GetUnixTimeFromSystem() % 1_000_000), practice: true);
        ShowPractice();
    }

    private void ShowPractice()
    {
        var test = _test!;
        Stop();
        if (test.Over)
        {
            var end = Page("Practice", 640);
            int right = test.Rounds.Count(r => r.Right);
            Words(end, $"{right} of {test.Rounds.Count} right. {(right >= 6 ? "You have the ear for it. The test also has faint faults, and tells you nothing before the end." : "Go through the lessons again, or practise once more. It takes a few times.")}", 640);
            Row(end, Push("Lessons", () => ShowLesson(0), "undo-2"), Push("Once more", StartPractice, "rotate-ccw", main: right < 6), Push("Test", StartTest, "play", main: right >= 6));
            return;
        }
        var round = test.Rounds[test.Now];
        const float Wide = 560;
        var page = Page("What do you hear?", Wide, 10);
        Words(page, Ui.Tint(C.Dim, $"{test.Now + 1} of {test.Rounds.Count}. {Title(round.Machine)}. Take your time."), Wide, Ui.Small);
        foreach (string answer in ListenTest.Answers.Where(a => ListenTest.CanBe(round.Machine, a)).Append(ListenTest.Unsure))
        {
            var pair = new VBoxContainer();
            pair.AddThemeConstantOverride("separation", 2);
            pair.AddChild(Push(Title(answer), () =>
            {
                test.Answer(answer, _listened);
                ShowTold(round);
            }));
            if (Meaning(answer) is { Length: > 0 } meaning) Words(pair, $"[center]{Ui.Tint(C.Dim, meaning)}[/center]", Wide, Ui.Small).BbcodeEnabled = true;
            page.AddChild(pair);
        }
        Row(page, Push("Leave", ShowStart, "undo-2"));
        Run(round);
        _listened = 0;
    }

    private void ShowTold(ListenRound round)
    {
        Stop();
        (_alone, _slow) = (false, false);
        var page = Page(round.Right ? "Right" : $"It was: {Title(round.Condition)}", LessonWide, 12);
        string said = round.Right || round.Answer == ListenTest.Unsure ? "" : $"You said: {Title(round.Answer!)}. ";
        // For a healthy machine that was taken for an ill one, what was heard in it is to be compared.
        string shown = round.Well && !round.Right && round.Answer != ListenTest.Unsure ? round.Answer! : round.Condition;
        var lesson = Lessons.First(l => l.Condition == shown && (shown.Length > 0 || l.Machine == round.Machine));
        Words(page, $"{said}{(shown == round.Condition ? $"{Title(round.Condition)}{(round.Well ? "" : $", {ListenTest.Word(round.Strength)}")}." : "This one was healthy. Here is what you took it for, to compare:")} {lesson.Text}", LessonWide);
        Words(page, Ui.Tint(C.Accent, lesson.Tip), LessonWide);
        Compare(page, round.Machine, shown, round.Strength);
        Row(page, Push("Next", ShowPractice, "play", main: true));
    }

    /// <summary>
    /// One turn of the machine as a clock face. The hand goes round with it; every sound has its place at the rim and lights up when it comes,
    /// what is wrong in red. A sound that never stops is a ring.
    /// </summary>
    private sealed partial class TurnDial : Control
    {
        private static readonly Dictionary<string, string> Short = new()
        {
            ["pump_puff"] = "puff", ["pump_thump"] = "thud", ["pump_clack"] = "clack", ["pump_rattle"] = "rattle", ["pump_suck"] = "gulp",
            ["engine_puff"] = "puff", ["engine_slide"] = "slide", ["engine_knock"] = "KNOCK", ["bearing_chirp"] = "chirp", ["bearing_squeal"] = "squeal", ["hiss_thin"] = "hiss", ["hiss_broad"] = "hiss",
        };
        private readonly ListenMachine _hand;
        private readonly string _condition;
        public readonly List<(VoiceDef Voice, ListenMachine Machine)> Sources = new();

        public TurnDial(ListenMachine hand, string condition)
        {
            (_hand, _condition) = (hand, condition);
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Process(double delta) => QueueRedraw();

        /// <summary>How loud a layer is by its rules, in dB, or null while it is silent.</summary>
        private static float? Loud(VoiceDef voice, LayerDef layer, ListenMachine machine)
        {
            float sum = layer.Loud;
            foreach (var rule in layer.Level)
            {
                string of = voice.Values[rule.Value];
                float value = of == SoundBank.Speed ? machine.Speed * 1000 : machine.Get(of);
                if (value < rule.Curve.Begins) return null;
                sum += rule.Curve.Of(value);
            }
            return sum < -50 ? null : sum;
        }

        public override void _Draw()
        {
            var middle = Size / 2;
            const float Rim = 82;
            var font = GetThemeDefaultFont();
            DrawCircle(middle, Rim, C.Raised, antialiased: true);
            DrawArc(middle, Rim, 0, Mathf.Tau, 96, C.Accent with { A = 0.7f }, 2, antialiased: true);
            string never = "";
            foreach (var (voice, machine) in Sources)
                foreach (var layer in voice.Layers)
                {
                    if (!Short.TryGetValue(layer.Sound.Name, out string? word)) continue;
                    if (Loud(voice, layer, machine) is not { } loud) continue;
                    if (layer.IsLoop)
                    {
                        if (!layer.Warns) continue;
                        never = word;
                        DrawArc(middle, Rim + 9, 0, Mathf.Tau, 96, C.Bad with { A = Mathf.Clamp(1 + loud / 45, 0.25f, 1) }, 5, antialiased: true);
                        continue;
                    }
                    if (layer.At == null) continue;
                    foreach (double at in layer.At)
                    {
                        double past = ((_hand.Phase - at) % layer.Every + layer.Every) % layer.Every;
                        float lit = Mathf.Exp((float)(-past / Math.Max(0.2, _hand.Speed) * 7));
                        var way = Vector2.FromAngle((float)(at * Math.Tau) - Mathf.Pi / 2);
                        var colour = layer.Warns ? C.Bad : C.Accent;
                        DrawCircle(middle + way * Rim, 6 + 8 * lit, colour with { A = 0.35f + 0.65f * lit }, antialiased: true);
                        var room = font.GetStringSize(word, fontSize: Ui.Small);
                        var place = middle + way * (Rim + 24) + new Vector2((way.X - 1) / 2 * room.X, room.Y * (0.3f + 0.35f * way.Y));
                        DrawString(font, place, word, fontSize: Ui.Small, modulate: (layer.Warns ? C.Bad : C.Text) with { A = 0.6f + 0.4f * lit });
                    }
                }
            var hand = Vector2.FromAngle((float)(_hand.Phase % 1 * Math.Tau) - Mathf.Pi / 2);
            DrawLine(middle - hand * 14, middle + hand * (Rim - 12), C.Text, 3, antialiased: true);
            DrawCircle(middle, 6, C.Accent, antialiased: true);
            if (never.Length == 0) return;
            var words = $"{never}, without a pause";
            DrawString(font, new Vector2(middle.X + Rim + 70, middle.Y + 5), words, fontSize: Ui.Small, modulate: C.Bad);
        }
    }
}
