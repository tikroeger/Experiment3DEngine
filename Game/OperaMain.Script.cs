using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Opera;
using Sim;

// Runs without a hand on the mouse: single pictures, the bot, and whole seasons played by clicks and keys that are sent through the engine.
public partial class OperaMain
{
    private const int ScriptDevice = 77;
    private bool _scripted;
    private int _speed = 1, _frames, _shotFrame = 30;
    private string _play = "";
    private string? _shotPath, _shots;
    private OperaBot? _bot;

    /// <summary>`--seed=n` plays that season; runs without a hand on the mouse always play the same one unless told otherwise.</summary>
    private static ulong? SeedAsked()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.LastOrDefault(a => a.StartsWith("--seed=", StringComparison.Ordinal)) is { } asked) return ulong.Parse(asked["--seed=".Length..]);
        return args.Any(a => new[] { "--play=", "--shot=", "--bot=", "--measure=" }.Any(p => a.StartsWith(p, StringComparison.Ordinal))) ? 4ul : null;
    }

    /// <summary>
    /// `-- --play=win|lose [--shots=folder] [--fast=n]` plays a season by clicks and quits, with 0 if all went as it should.
    /// Runs of this kind quick save to a file of their own, never to the player's; `--save=path` names another.
    /// `--evening=1..5` begins with that morning, the evenings before played by a bot; `--ahead=seconds` has the bot build and plays on so far.
    /// `--bot=ushers|mirrors|...` lets that bot send people about. `--shot=/path.png [--frames=n]` takes a picture and quits.
    /// `--yaw= --pitch= --zoom= --look=x,y,z` set the view; `--act=1..3` the act of the forecast, `--tool=` what is in the hand, `--mouse=x,z` points at a
    /// cell; `--intro`, `--help`, `--menu` open these pages; `--load` begins with the save of `--save`; `--measure=frames` prints where the time goes and quits.
    /// </summary>
    private void ReadArguments()
    {
        string save = "", page = "";
        _teaches = OS.GetCmdlineUserArgs().All(a => a.StartsWith("--play=", StringComparison.Ordinal) || a.StartsWith("--shots=", StringComparison.Ordinal) || a.StartsWith("--seed=", StringComparison.Ordinal) || a.StartsWith("--fast=", StringComparison.Ordinal) || a.StartsWith("--save=", StringComparison.Ordinal));
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            string value = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : "";
            switch (arg.Split('=')[0])
            {
                case "--play": _play = value; break;
                case "--save": save = value; break;
                case "--shots": _shots = value; break;
                case "--fast": _speed = int.Parse(value); break;
                case "--bot": _bot = new OperaBot(Enum.Parse<BotStyle>(value, true)); break;
                case "--shot": _shotPath = value; break;
                case "--frames": _shotFrame = int.Parse(value); break;
                case "--measure": _measure = int.Parse(value); break;
                case "--evening":
                    var before = _bot ?? new OperaBot(BotStyle.Ushers);
                    while (_game.EveningIndex < int.Parse(value) - 1 && !_game.Over) StepBot(before);
                    break;
                case "--ahead":
                    var ahead = _bot ?? new OperaBot(BotStyle.Ushers);
                    ahead.Morning(_game);
                    _game.StartShow();
                    for (int i = 0; i < int.Parse(value) * 60 && _game.Phase == Phase.Show; i++) StepBot(ahead);
                    break;
                case "--yaw": _camera.Yaw = float.Parse(value); break;
                case "--pitch": _camera.Pitch = float.Parse(value); break;
                case "--zoom": _camera.SizeGoal = _camera.Size = float.Parse(value); break;
                case "--look":
                    var p = value.Split(',').Select(float.Parse).ToArray();
                    _camera.Target = new Vector3(p[0], p[1], p[2]);
                    break;
                case "--act": _act = int.Parse(value) - 1; break;
                case "--tool": PickTool(Enum.Parse<Tool>(value, true)); break;
                case "--mouse":
                    var m = value.Split(',').Select(float.Parse).ToArray();
                    _pointAt = new Vector3(m[0], 1, m[1]);
                    break;
                case "--intro": page = "intro"; break;
                case "--help": page = "help"; break;
                case "--load": page = "load"; break;
                case "--menu": _menu.Pause(); break;
            }
        }
        _scripted = _play != "" || _shotPath != null || _bot != null || _measure > 0;
        if (_scripted) _savePath = ScriptSave;
        if (save != "") _savePath = save;
        if (page == "intro") _hud.ShowIntro();
        else if (page == "help") _hud.ShowHelp();
        else if (page == "load")
        {
            _hud.Heard += GD.Print;
            QuickLoad();
            GD.Print($"at {Clock()}, £{_game.Money}, guests {_game.Guests.Count}, things {_world.Entities.All.Count()}");
        }
        else if (_game.Phase == Phase.Bill) _hud.ShowBill();
        else if (_shotPath != null && _game.EveningIndex > 0 && page == "") _hud.CloseSheet();
        if (_play != "") _ = Run(_play);
    }

    private Vector3? _pointAt;

    private void StepBot(OperaBot bot)
    {
        if (_game.Phase == Phase.Building)
        {
            bot.Morning(_game);
            _game.StartShow();
        }
        else if (_game.Phase == Phase.Show)
        {
            bot.Act(_game);
            _game.Step();
        }
        else _game.NextMorning();
    }

    private void RunAutomation(double delta)
    {
        if (_pointAt is { } at) _mouse = _camera.UnprojectPosition(at);
        if (_measure > 0)
        {
            _frames++;
            _times ??= new();
            MeasureFrame(delta);
            MeasureEnd();
        }
        if (_shotPath == null || ++_frames != _shotFrame) return;
        GetViewport().Picture().SavePng(_shotPath);
        GetTree().Quit();
    }

    // ---- whole seasons ----

    private async Task Run(string play)
    {
        Input.UseAccumulatedInput = false; // else a move of the real mouse is merged into one of the script's, and changes where it goes
        int code = 1;
        // Without a window the screen is a stamp of 64 by 64; the clicks need room.
        if (DisplayServer.GetName() == "headless") GetWindow().Size = new Vector2I(1600, 1000);
        try
        {
            _hud.Heard += text => GD.Print($"   {Clock()}: {text}");
            _hud.ShowIntro();
            await Frames(30);
            await Shot(play + "-intro");
            await Press(Key.Enter);
            if (_hud.SheetShown) throw new InvalidOperationException("the first page does not close");
            if (play == "win") await PlayToWin();
            else if (play == "lose") await PlayToLose();
            else throw new ArgumentException($"There is no script '{play}'");
            await Frames(5);
            if (!_hud.SheetShown) throw new InvalidOperationException("the last page is missing");
            await Shot(play + "-end");
            GD.Print($"opera script '{play}': {_game.Ending} after evening {_game.EveningIndex + 1}, £{_game.Money}; {Engine.GetFramesPerSecond()} frames a second");
            // And another season after it.
            await Press(Key.R);
            await Frames(10);
            if (_game.Phase != Phase.Building || _game.EveningIndex != 0) throw new InvalidOperationException("R does not begin another season");
            code = 0;
        }
        catch (Exception e)
        {
            GD.PrintErr($"opera script '{play}' FAILED at {Clock()}: {e}");
            await Shot(play + "-failed");
        }
        PrintTimes();
        GetTree().Quit(code);
    }

    /// <summary>A house with ushers, and somebody who clicks what trembles. Saves and loads on the way.</summary>
    private async Task PlayToWin()
    {
        while (!_game.Over)
        {
            await BuildByHand(BotStyle.Ushers);
            await Shot($"win-{_game.EveningIndex + 1}-morning");
            if (_game.EveningIndex == 0)
            {
                // The real mouse reaches the panels too, and may take the place of the script's for a moment.
                for (int i = 0; i < 10 && _hovered != "gas"; i++) await Point(_hud.LineAt("gas") + new Vector2(i, 0));
                await Frames(2);
                if (!_hud.HintNow.Contains(Capital(Weak.Of("gas").Name))) throw new InvalidOperationException($"the list does not tell of the thing the mouse is on, but '{_hud.HintNow}' with {_hovered ?? "no line"}");
                await Shot("win-list");
                await Point(new Vector2(800, 300));
            }
            if (_game.EveningIndex == 1) await SaveAndLoad();
            await Click(_hud.ButtonAt("Open the doors"));
            if (_game.Phase != Phase.Show) throw new InvalidOperationException("the doors stay shut");
            await PlayEvening();
            if (_game.Over) break;
            await Shot($"win-{_game.EveningIndex + 1}-bill");
            int evening = _game.EveningIndex;
            if (evening == 0)
            {
                // The help lies over the bill, and goes back to it.
                await Press(Key.H);
                await Shot("help");
                await Press(Key.H);
                if (_game.EveningIndex != evening || !_hud.SheetShown) throw new InvalidOperationException("the bill is gone after the help");
                await ClickButton("The next morning");
            }
            else await Press(Key.Enter);
            if (_game.EveningIndex != evening + 1 || !_hud.SheetShown) throw new InvalidOperationException("there is no next morning");
            await Shot($"win-{_game.EveningIndex + 1}-news");
            await Press(Key.Enter);
        }
        if (!_game.Won) throw new InvalidOperationException($"it was to be won, and ended with {_game.Ending}");
    }

    /// <summary>Builds nothing, sends nobody, and looks on.</summary>
    private async Task PlayToLose()
    {
        while (!_game.Over)
        {
            await Press(Key.Enter);
            if (_game.Phase != Phase.Show) throw new InvalidOperationException("the doors stay shut");
            await SpeedUp();
            bool shot = false;
            while (_game.Phase == Phase.Show)
            {
                if (_why != null && !shot)
                {
                    shot = true;
                    await Shot($"lose-{_game.EveningIndex + 1}-deed");
                }
                if (_held != null) await Click(new Vector2(800, 990));
                await Frames(1);
            }
            if (_game.Over) break;
            await Frames(3);
            await Press(Key.Enter);
            await Press(Key.Enter);
        }
        if (_game.Won) throw new InvalidOperationException("it was to be lost, and was won");
    }

    /// <summary>As fast as it goes. While a lesson stands only the click that puts it away is heard.</summary>
    private async Task SpeedUp()
    {
        for (int i = 0; _speed < 4; i++)
        {
            if (i > 10) throw new InvalidOperationException("F does not make it faster");
            if (_held != null) await Click(new Vector2(800, 990));
            else await Press(Key.F);
        }
    }

    private async Task PlayEvening()
    {
        await SpeedUp();
        bool saved = false, shot = false, paused = false;
        int wait = 0;
        while (_game.Phase == Phase.Show)
        {
            await Frames(1);
            if (_held != null)
            {
                await Shot($"win-lesson-{_held}");
                await Click(new Vector2(800, 990));
            }
            if (!paused && _held == null && _game.Part == Part.ActOne && _game.EveningIndex == 0)
            {
                paused = true;
                await UseMenu();
            }
            if (!saved && _game.Part == Part.ActTwo && _game.PartTicks > 600)
            {
                saved = true;
                await SaveAndLoad();
            }
            if (!shot && _game.Part == Part.ActOne && _game.Signs.Any())
            {
                shot = true;
                await Shot($"win-{_game.EveningIndex + 1}-show");
            }
            if (--wait > 0) continue;
            wait = 4;
            await React();
            _paused = false;
        }
    }

    /// <summary>Escape and the menu, its settings and its help; and the evening stands still meanwhile.</summary>
    private async Task UseMenu()
    {
        await Press(Key.Escape);
        if (!_menu.Open) throw new InvalidOperationException("Escape does not open the menu");
        int ticks = _game.PartTicks;
        await Frames(30);
        await Shot("menu");
        await ClickButton("Settings");
        await ClickButton("Back");
        await ClickButton("Help");
        if (!_hud.HelpShown || _menu.Open) throw new InvalidOperationException("the menu does not open the help");
        if (_game.PartTicks != ticks) throw new InvalidOperationException("the evening went on behind the menu");
        await Press(Key.Escape);
        if (_hud.SheetShown || _menu.Open) throw new InvalidOperationException("Escape does not close the help");
        await Press(Key.Escape);
        ticks = _game.PartTicks;
        await Frames(30);
        if (_game.PartTicks != ticks) throw new InvalidOperationException("the evening goes on behind the menu");
        await Press(Key.H); // as written beside its row
        if (!_hud.HelpShown || _menu.Open) throw new InvalidOperationException("H in the menu does not open the help");
        await Press(Key.Escape);
        await Press(Key.Escape);
        await Press(Key.Escape);
        if (Reading) throw new InvalidOperationException("Escape does not close the menu");
        await Frames(10);
        if (_game.PartTicks == ticks) throw new InvalidOperationException("the evening does not go on after the menu");
    }

    /// <summary>Clicks what matters most, as somebody would who has read the first page.</summary>
    private async Task React()
    {
        bool Goes(string key) => _game.Hands.Any(h => h.Task == HandTask.Tend && h.Thing == key);
        string? key = _game.Signs.FirstOrDefault(k => !Goes(k));
        if (_game.Looming != null) key ??= _game.Purpose.Things.FirstOrDefault(k => _game.IsBroken(k) && _game.CanMend(k) && !_game.Hands.Any(_game.IsMending));
        key ??= _game.Cues.Where(c => c.Left < 13 && !Goes(c.Cue.Thing) && !_game.IsBroken(c.Cue.Thing)).Select(c => c.Cue.Thing).FirstOrDefault(k => _game.InPlay.Contains(k));
        if (key == null && _game.IsBroken(Weak.Singer) && !Goes(Weak.Singer)) key = Weak.Singer;
        if (key == null) return;
        // Time stands still for the hand, as it may for a player: how fast the machine draws must not decide the season.
        _paused = true;
        var at = _marks.SignOf(key);
        await Point(at);
        if (_game.Phase != Phase.Show || _held != null) return;
        // Two signs may lie over each other; the list is the other way.
        if (_marks.At(at) != key) return;
        await Click(at);
    }

    /// <summary>Has a bot build in a copy of the house, and does the same here with the mouse.</summary>
    private async Task BuildByHand(BotStyle style)
    {
        var copy = new OperaGame();
        using (var file = new MemoryStream())
        {
            _game.Save(file);
            file.Position = 0;
            copy.Load(file);
        }
        var had = copy.World.Entities.All.Select(e => e.Id).ToHashSet();
        new OperaBot(style).Morning(copy);
        foreach (var e in copy.World.Entities.All.Where(e => !had.Contains(e.Id)).OrderBy(e => e.Id).ToArray())
        {
            var tool = e.Def.Name switch { OperaDefs.Seat => Tool.Seat, OperaDefs.Post => Tool.Post, OperaDefs.Lamp => Tool.Lamp, _ => throw new InvalidOperationException($"no hand for a {e.Def.Name}") };
            if (_tool != tool) await Click(_hud.ButtonAt(tool == Tool.Post ? "Usher" : tool.ToString()));
            if (_tool != tool) throw new InvalidOperationException($"the button for {tool} does nothing");
            for (int i = 0; tool == Tool.Post && _turn != e.Rotation && i < 4; i++) await Press(Key.R);
            await Click(_camera.UnprojectPosition(FeetOf(e.Cell)));
            if (!_world.Entities.At(e.Cell).Any(x => x.Def.Name == e.Def.Name && (tool != Tool.Post || x.Rotation == e.Rotation)))
                throw new InvalidOperationException($"a click at {e.Cell} did not build a {tool}: the mouse is on {_cell}");
        }
        // One thing more and back again.
        int money = _game.Money;
        if (_game.UndoCount > 0)
        {
            await Press(Key.U);
            if (_game.Money == money) throw new InvalidOperationException("undo gave nothing back");
            var last = copy.World.Entities.All.Where(e => !had.Contains(e.Id)).OrderBy(e => e.Id).Last();
            await Click(_camera.UnprojectPosition(FeetOf(last.Cell)));
        }
        if (_game.Money != copy.Money) throw new InvalidOperationException($"£{_game.Money} are left instead of £{copy.Money}");
        await Click(new Vector2(800, 300), MouseButton.Right);
    }

    private async Task SaveAndLoad()
    {
        string Now() => $"{Clock()} £{_game.Money} {_game.Applause} {string.Join(",", _game.Hands.Select(h => _game.AgentOf(h).Cell))} {_game.Guests.Count}";
        _paused = true;
        await Press(Key.F5);
        string before = Now();
        _paused = false;
        if (_game.Phase == Phase.Show) await Frames(60);
        else await Press(Key.Enter);
        _paused = true;
        await Press(Key.F9);
        string after = Now();
        await Frames(3);
        _paused = false;
        if (before != after) throw new InvalidOperationException($"loaded something else: {before} / {after}");
    }

    // ---- what a hand does ----

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Press(Key key)
    {
        foreach (bool pressed in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Device = ScriptDevice, Keycode = key, Pressed = pressed });
        await Frames(2);
    }

    /// <summary>Events come in pixels of the window, whatever the size of words.</summary>
    private Vector2 OnWindow(Vector2 at) => GetWindow().GetFinalTransform() * at;

    private async Task Point(Vector2 at)
    {
        Input.ParseInputEvent(new InputEventMouseMotion { Device = ScriptDevice, Position = OnWindow(at), GlobalPosition = OnWindow(at) });
        await Frames(2);
    }

    private async Task Click(Vector2 at, MouseButton which = MouseButton.Left)
    {
        await Point(at);
        foreach (bool pressed in new[] { true, false })
            Input.ParseInputEvent(new InputEventMouseButton { Device = ScriptDevice, ButtonIndex = which, Pressed = pressed, Position = OnWindow(at), GlobalPosition = OnWindow(at) });
        await Frames(2);
    }

    private async Task ClickButton(string text)
    {
        await Frames(3);
        var button = GetTree().Root.FindChildren("*", "Button", owned: false).Cast<Button>().Single(b => b.Text == text && b.IsVisibleInTree());
        await Click(button.GetGlobalRect().GetCenter());
    }

    private async Task Shot(string name)
    {
        if (_shots == null || DisplayServer.GetName() == "headless") return;
        Directory.CreateDirectory(_shots);
        await Frames(14);
        GetViewport().Picture().SavePng(Path.Combine(_shots, $"opera-{name}.png"));
    }
}
