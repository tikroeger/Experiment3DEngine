using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Heist;
using Sim;

// Runs without a hand on the mouse: single pictures, the bot, and whole evenings played by clicks and keys that are sent
// through the same path as the player's.
public partial class HeistMain
{
    /// <summary>Marks the events a script makes, to tell them from the real mouse.</summary>
    private const int ScriptDevice = 77;

    private bool _scripted;
    private int _speed = 1, _frames, _shotFrame = 30;
    private string? _shotPath, _shots;
    private HeistBot? _bot;

    /// <summary>`--seed=n` plays that evening; runs without a hand on the mouse always play the same one unless told otherwise.</summary>
    private static ulong? SeedAsked()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.LastOrDefault(a => a.StartsWith("--seed=", StringComparison.Ordinal)) is { } asked) return ulong.Parse(asked["--seed=".Length..]);
        return args.Any(a => a.StartsWith("--play=", StringComparison.Ordinal) || a.StartsWith("--shot=", StringComparison.Ordinal) || a == "--bot") ? ScriptSeed : null;
    }

    /// <summary>An evening in which the way of the winning script is clear when it goes there: it watches for rooms, not for steps.</summary>
    private const ulong ScriptSeed = 5;

    /// <summary>
    /// `-- --play=win|caught|tour [--shots=folder] [--fast=n]` plays an evening by clicks and quits, with 0 if all went as it should.
    /// Runs of this kind quick save to a file of their own, never to the player's; `--save=path` names another.
    /// `--bot` has the bot play. `--shot=/path.png [--frames=n]` takes a picture and quits. `--ahead=seconds` plays on before
    /// anything is drawn; `--yaw= --pitch= --zoom= --look=x,y,z` set the view; `--upstairs` shows the upper floor.
    /// </summary>
    private void ReadArguments()
    {
        string play = "", save = "";
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            string value = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : "";
            switch (arg.Split('=')[0])
            {
                case "--play": play = value; break;
                case "--save": save = value; break;
                case "--shots": _shots = value; break;
                case "--fast": _speed = int.Parse(value); break;
                case "--bot": _bot = HeistBot.Quiet(); break;
                case "--shot": _shotPath = value; break;
                case "--frames": _shotFrame = int.Parse(value); break;
                case "--ahead":
                    for (int i = 0; i < int.Parse(value) * 60; i++)
                    {
                        _bot?.Act(_game);
                        _game.Step();
                    }
                    break;
                case "--upstairs": _otherFloor = true; break;
                case "--yaw": _camera.Yaw = float.Parse(value); break;
                case "--pitch": _camera.Pitch = float.Parse(value); break;
                case "--zoom": _camera.SizeGoal = _camera.Size = float.Parse(value); break;
                case "--look":
                    var p = value.Split(',').Select(float.Parse).ToArray();
                    _camera.Target = new Vector3(p[0], p[1], p[2]);
                    break;
            }
        }
        _scripted = play != "" || _shotPath != null || _bot != null;
        if (_scripted) _savePath = ScriptSave;
        if (save != "") _savePath = save;
        if (play != "") _ = Run(play);
    }

    private void RunAutomation()
    {
        if (_shotPath == null || ++_frames != _shotFrame) return;
        GetViewport().Picture().SavePng(_shotPath);
        GetTree().Quit();
    }

    private async Task Run(string play)
    {
        Input.UseAccumulatedInput = false; // else a move of the real mouse is merged into one of the script's, and changes where it goes
        int code = 1;
        try
        {
            _hud.ShowIntro();
            if (play == "win") await PlayToWin();
            else if (play == "caught") await PlayToBeCaught();
            else if (play == "tour") await PlayTour();
            else throw new ArgumentException($"There is no script '{play}'");
            GD.Print($"heist script '{play}': {_game.Result}");
            code = 0;
        }
        catch (Exception e)
        {
            GD.PrintErr($"heist script '{play}' FAILED: {e.Message}");
            await Shot("failed");
        }
        GetTree().Quit(code);
    }

    // ---- what a hand does ----

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Until(string what, Func<bool> done, double seconds = 60)
    {
        double end = _game.Seconds + seconds;
        ulong stuck = Time.GetTicksMsec() + 120_000;
        while (!done())
        {
            if (_game.Over) throw new InvalidOperationException($"the game was over while waiting for: {what} ({_game.Result})");
            if (_game.Seconds > end || Time.GetTicksMsec() > stuck) throw new TimeoutException($"waited too long for: {what}");
            await Frames(1);
        }
    }

    private async Task Press(Key key, bool shift = false)
    {
        Input.ParseInputEvent(new InputEventKey { Device = ScriptDevice, Keycode = key, Pressed = true, ShiftPressed = shift });
        Input.ParseInputEvent(new InputEventKey { Device = ScriptDevice, Keycode = key, Pressed = false, ShiftPressed = shift });
        await Frames(2);
    }

    private async Task Point(Vector2 at)
    {
        Input.ParseInputEvent(new InputEventMouseMotion { Device = ScriptDevice, Position = OnWindow(at), GlobalPosition = OnWindow(at) });
        await Frames(2);
    }

    /// <summary>Events come in pixels of the window, whatever the size of words.</summary>
    private Vector2 OnWindow(Vector2 at) => GetWindow().GetFinalTransform() * at;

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

    /// <summary>Moves the view to a place, as a player would before clicking there.</summary>
    private async Task LookAt(Vector3 place)
    {
        _camera.CenterOn(place);
        for (double left = 5; left > 0 && (_camera.Focus - place).Length() > 0.05f; left -= GetProcessDeltaTime()) await Frames(1);
        await Frames(2);
    }

    private async Task ClickGround(int x, int y, int z)
    {
        var place = new Vector3(x + 0.5f, y, z + 0.5f);
        await LookAt(place);
        await Click(_camera.UnprojectPosition(place));
    }

    /// <summary>Looks for a thing with the mouse until it lights up, checks what the words beside the mouse offer, and clicks.</summary>
    private async Task ClickThing(string name, string verb, MouseButton button = MouseButton.Left)
    {
        var thing = _game.Find(name);
        var outer = _world.Entities.Outermost(thing);
        var size = outer.Size;
        var at = new Vector3(outer.Cell.X, outer.Cell.Y, outer.Cell.Z) + (outer.Placement != EntityPlacement.Face ? new Vector3(size.X / 2f, 0, size.Z / 2f)
            : outer.Axis == Axis.X ? new Vector3(0, 0, 0.5f) : new Vector3(0.5f, 0, 0));
        await LookAt(at);
        foreach (float up in new[] { 0.7f, 1.1f, 0.4f, 1.5f, 0.15f })
        foreach (float side in new[] { 0f, 0.25f, -0.25f })
        {
            var spot = _camera.UnprojectPosition(at + new Vector3(side, up, side));
            await Point(spot);
            if (_pointed != outer) continue;
            if (Offer(outer) is not var (who, action) || action.Verb != verb || !action.Possible)
                throw new InvalidOperationException($"a click on {name} would {Offer(outer)?.Action.Label} ({Offer(outer)?.Action.WhyNot}), not {verb}");
            await Click(spot, button);
            if (button == MouseButton.Left && who.Agent.InteractTarget == null && !who.Agent.Moving) await Frames(3);
            return;
        }
        throw new InvalidOperationException($"the mouse cannot find {name}");
    }

    private async Task Shot(string name)
    {
        if (_shots == null) return;
        Directory.CreateDirectory(_shots);
        await Frames(12);
        GetViewport().Picture().SavePng(Path.Combine(_shots, $"heist-{name}.png"));
    }

    private Agent Guard(int index) => _game.Guards.ElementAt(index);
    private bool GuardIn(int index, params string[] rooms) => rooms.Any(r => _world.Zones.Contains(r, Guard(index).Cell));
    private bool Idle(int crew) => _game.Crew[crew].Agent is { Moving: false, InteractTarget: null };

    // ---- whole evenings ----

    /// <summary>In by the service door, the key, the crown, and out, without being seen; with a quick save and load on the way.</summary>
    private async Task PlayToWin()
    {
        await Frames(30);
        await Shot("intro");
        await Press(Key.Enter);
        await Shot("start");
        await Press(Key.H);
        await Shot("help");
        await Press(Key.Escape);
        await Press(Key.Escape);
        await Shot("menu-pause");
        double before = _game.Seconds;
        await ClickButton("Settings");
        await ClickButton("Back");
        await ClickButton("Help");
        await Press(Key.Escape);
        await Press(Key.P);
        await Press(Key.H); // as written beside its row
        if (!_hud.SheetShown || _pause.Open) throw new InvalidOperationException("H in the menu did not open the help");
        if (_game.Seconds > before + 0.2) throw new InvalidOperationException("the evening went on behind the menu");
        await Press(Key.Escape);
        if (Covered) throw new InvalidOperationException("the menu did not go away");

        // Aim a coin and think better of it.
        await Press(Key.T);
        await Point(_camera.UnprojectPosition(new Vector3(9.5f, 1, 12.5f)));
        await Shot("aiming");
        await Press(Key.Escape);
        if (_aiming || _game.CoinsOf(_game.Crew[0]).Count() != 3) throw new InvalidOperationException("Esc did not put the coin away");

        // The door by way of the menu.
        await Press(Key.Key3);
        await ClickThing("service_door", HeistVerbs.BreakIn, MouseButton.Right);
        if (!_menu.Visible) throw new InvalidOperationException("a right click opened no menu");
        // Everybody's own way of doing it: Odile picks the lock, Bram breaks it.
        if (_menu.ItemCount != 2) throw new InvalidOperationException($"{_menu.ItemCount} ways past the lock in the menu, not 2");
        await Shot("menu");
        await Click(new Vector2(_menu.Position.X + 40, _menu.Position.Y + 16));
        if (_game.Crew[2].Agent.InteractVerb != HeistVerbs.BreakIn) throw new InvalidOperationException("the menu gave no order");
        await Until("Odile at the lock", () => !_game.Crew[2].Agent.Moving);
        await Shot("picking");
        await Until("the service door", () => !_game.Find("service_door").IsLocked);
        await Press(Key.Key1);
        await ClickGround(19, 1, 13);
        await Until("Wren in the workshop", () => _game.Crew[0].Agent.Cell == new Int3(19, 1, 13));
        await Shot("inside");
        await Until("the guard among the antiquities", () => GuardIn(0, "antiquities"));
        await ClickThing("strongroom_key", VerbNames.Take);
        await Until("the key", () => _game.Find("strongroom_key").Placement == EntityPlacement.Held);
        await Shot("key");
        await Press(Key.F5);
        await Press(Key.F9);
        await Until("the way upstairs", () => GuardIn(1, "portraits", "office"));
        await Press(Key.Tab);
        await ClickThing("strongroom_door", VerbNames.Unlock);
        await Until("the strongroom door", () => !_game.Find("strongroom_door").IsLocked && Idle(0));
        await ClickGround(19, 4, 24);
        await Until("Wren in the strongroom", () => _game.Crew[0].Agent.Cell == new Int3(19, 4, 24));
        await ClickThing("strongroom_door", VerbNames.Close);
        await Until("the door shut behind", () => !_game.Find("strongroom_door").IsOpen && Idle(0));
        await ClickThing("crown_case", VerbNames.Unlock);
        await Until("the case", () => !_game.Find("crown_case").IsLocked && Idle(0));
        await Shot("strongroom");
        await ClickThing("crown_case", VerbNames.Open);
        await Until("the open case", () => _game.Find("crown_case").IsOpen && Idle(0));
        await ClickThing("crown_case", VerbNames.Take);
        await Until("the crown", () => _game.Find("crown").Placement == EntityPlacement.Held);
        await Shot("crown");
        await Until("a quiet moment", () => GuardIn(1, "portraits", "office") && !GuardIn(0, "hall", "workshop"), 120);
        await Press(Key.Tab);
        await ClickGround(12, 1, 12);
        await Until("Wren back in the workshop", () => _game.Crew[0].Agent.Cell == new Int3(12, 1, 12));
        await Press(Key.Key4);
        await ClickGround(7, 1, 6);
        await Until("everybody at the van", () => _game.Crew.All(c => _game.AtVan(c) && Idle(c.Index)) && _game.Aboard(_game.Find("crown")));
        await Shot("van");
        await ClickThing("van", HeistVerbs.DriveOff);
        double end = _game.Seconds + 10;
        while (!_game.Over && _game.Seconds < end) await Frames(1);
        await Frames(10);
        await Shot("won");
        if (_game.Result is not { Won: true }) throw new InvalidOperationException($"not won: {_game.Result}");
        GD.Print($"played: {_game.Result}; {Engine.GetFramesPerSecond()} frames a second");
        await Press(Key.R);
        if (_game.Over || !_hud.SheetShown) throw new InvalidOperationException("R did not start again");
    }

    /// <summary>The other ways of doing things: all goals open, breaking in, a coin, the lights out, saving and loading in turn mode.</summary>
    private async Task PlayTour()
    {
        await Frames(30);
        await Press(Key.Enter);
        await Press(Key.O);
        await Press(Key.G);
        await Shot("tour-goals");
        await Press(Key.O);
        await Press(Key.G);

        // Odile opens up, cuts the power; the museum is dark until a guard comes to the fuse box.
        await Press(Key.Key3);
        await ClickThing("service_door", HeistVerbs.BreakIn);
        await Until("the service door", () => !_game.Find("service_door").IsLocked && Idle(2));
        await ClickThing("fuse_box", HeistVerbs.Wire);
        await Until("the dark", () => !_game.Find("fuse_box").IsOn);
        await Shot("tour-dark");

        // Bram breaks the front door: loud.
        await Press(Key.Key2);
        await ClickThing("front_door", HeistVerbs.BreakIn);
        await Until("the bang", () => _game.Find("front_door").Get(HeistKeys.Broken).AsBool);
        await Frames(6);
        await Shot("tour-bang");

        await Press(Key.Tab);
        await Press(Key.V);
        await LookAt(new Vector3(26, 4, 18));
        await Shot("tour-upstairs");
        await Press(Key.Tab);
        await Press(Key.V);
        await Press(Key.V);

        await Until("being seen", () => Turns, 120);
        await Until("a turn of the crew", () => _turns.Waiting != null, 60);
        await Shot("tour-turns");
        await Press(Key.F5);
        int round = _game.Sim.Round, points = _game.Sim.ActiveAgent!.ActionPoints;
        await Press(Key.Enter, shift: true);
        await Until("the next round", () => !Turns || _game.Sim.Round > round, 60);
        await Press(Key.F9);
        if (!Turns || _game.Sim.Round != round || _game.Sim.ActiveAgent!.ActionPoints != points) throw new InvalidOperationException("the quick save of turn mode did not come back");
        await Shot("tour-loaded");
        await Press(Key.B);
        await Shot("tour-walls");

        // Leaving asks first, and one can stay.
        await Press(Key.Escape);
        await ClickButton("Quit");
        await ClickButton("Stay");
        await ClickButton("Go on");
        if (Covered) throw new InvalidOperationException("staying did not lead back to the game");

        // Starting again keeps what the player wants to see of the guards' view.
        while (_coneMode != 1) await Press(Key.V);
        await Press(Key.F8);
        if (!_pause.AsksToRestart && _game.Seconds >= 1) throw new InvalidOperationException("F8 starts again without asking");
        if (_pause.Open) await Press(Key.F8);
        if (_sight.Cones != ConeMode.All) throw new InvalidOperationException("the guards' view was lost when starting again");
    }

    /// <summary>Straight through the hall into the arms of the guard, turn by turn, until all are caught.</summary>
    private async Task PlayToBeCaught()
    {
        await Frames(30);
        await Press(Key.Enter);
        await Press(Key.Key3);
        await ClickThing("service_door", HeistVerbs.BreakIn);
        await Until("the service door", () => !_game.Find("service_door").IsLocked);
        await Press(Key.Key4);
        await ClickGround(23, 1, 13);
        await Until("being seen", () => Turns, 90);
        await Shot("seen");
        bool moved = false, taken = false;
        for (int i = 0; i < 400 && !_game.Over; i++)
        {
            await Until("a turn of the crew", () => _turns.Waiting != null || _game.Over || !Turns, 600);
            if (_game.Over) break;
            if (!Turns)
            {
                await Press(Key.Key4);
                await ClickGround(24, 1, 15);
                await Until("being seen again", () => Turns, 120);
                continue;
            }
            if (!moved)
            {
                // One walk by mouse, with the price of it on show.
                moved = true;
                var here = _game.Sim.ActiveAgent!.Cell;
                await LookAt(new Vector3(here.X, here.Y, here.Z));
                await Point(_camera.UnprojectPosition(new Vector3(here.X - 1.5f, here.Y, here.Z + 0.5f)));
                await Frames(10);
                await Shot("turns");
                await Click(_mouse);
                await Until("the walk", () => !_game.Sim.ActionInProgress);
            }
            if (_turns.Waiting != null && !taken && _game.Free.Count() == 2)
            {
                taken = true;
                if (_game.Sim.TurnOrder.Any(a => a.TakenOut) || _people.Any(v => v.Agent.TakenOut && v.Visible)) throw new InvalidOperationException("whoever was caught is still there");
                await Shot("taken");
            }
            if (_turns.Waiting != null) await Press(Key.Enter, shift: i % 2 == 1);
            if (i == 12) await Shot("chase");
        }
        await Frames(10);
        await Shot("lost");
        if (_game.Result is not { Won: false }) throw new InvalidOperationException($"not lost: {_game.Result}");
    }
}
