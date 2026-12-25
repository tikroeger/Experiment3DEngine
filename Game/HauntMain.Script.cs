using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using NoticeToQuit;
using Sim;

// Runs without a hand on the mouse: single pictures, the bot, and a whole night played by clicks and keys that are sent
// through the same path as the player's.
public partial class HauntMain
{
    /// <summary>Marks the events a script makes, to tell them from the real mouse.</summary>
    private const int ScriptDevice = 77;

    private bool _scripted;
    private int _speed = 1, _frames, _shotFrame = 30;
    private string? _shotPath, _shots;
    private HauntBot? _bot;

    private static ulong? SeedAsked()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.LastOrDefault(a => a.StartsWith("--seed=", StringComparison.Ordinal)) is { } asked) return ulong.Parse(asked["--seed=".Length..]);
        return args.Any(a => a.StartsWith("--play=", StringComparison.Ordinal) || a.StartsWith("--shot=", StringComparison.Ordinal) || a == "--bot") ? 3 : null;
    }

    /// <summary>
    /// `-- --play=settled [--shots=folder] [--fast=n]` plays a night by clicks and quits, with 0 if all went as it should;
    /// `--play=idle` sees whether somebody who does nothing is told what to do.
    /// Runs of this kind quick save to a file of their own, never to the player's. `--bot` has the bot play.
    /// `--shot=/path.png [--frames=n]` takes a picture and quits. `--ahead=seconds` plays on before anything is drawn;
    /// `--yaw= --pitch= --zoom= --look=x,y,z` set the view.
    /// </summary>
    private void ReadArguments()
    {
        string play = "";
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            string value = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : "";
            switch (arg.Split('=')[0])
            {
                case "--play": play = value; break;
                case "--shots": _shots = value; break;
                case "--fast": _speed = int.Parse(value); break;
                case "--bot": _bot = new HauntBot(); break;
                case "--shot": _shotPath = value; break;
                case "--frames": _shotFrame = int.Parse(value); break;
                case "--ahead":
                    for (int i = 0; i < double.Parse(value) * 60; i++)
                    {
                        _bot?.Act(_game);
                        _game.Step();
                    }
                    _hud.CloseSheet();
                    break;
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
        if (play != "") _ = Run(play);
    }

    private void RunAutomation()
    {
        if (_shotPath == null || ++_frames != _shotFrame) return;
        GetViewport().Picture().SavePng(_shotPath);
        GetTree().Quit();
    }

    /// <summary>All that was said so far: at many times the speed the words are not on the screen long enough.</summary>
    private string _heard = "";

    private async Task Run(string play)
    {
        Input.UseAccumulatedInput = false; // else a move of the real mouse is merged into one of the script's, and changes where it goes
        int code = 1;
        try
        {
            _game.Said += (who, text) =>
            {
                _heard += text;
                GD.Print($"{_game.Seconds,4:0} s fear {string.Join("/", _game.Visitors.Select(v => $"{_game.Fear(v):0}"))}  {who?.Name}: {text}");
            };
            _hud.ShowIntro();
            if (play == "settled") await PlayToSettled();
            else if (play == "idle") await DoNothing();
            else throw new ArgumentException($"There is no script '{play}'");
            GD.Print($"haunt script '{play}': {_game.Ending} at {_game.Story.Clock.TimeText}, {_game.Seconds:0} s; {Engine.GetFramesPerSecond()} frames a second");
            if (play == "settled")
            {
                await ClickButton("Another night");
                if (_game.Over || !_hud.SheetShown) throw new InvalidOperationException("no other night began");
            }
            code = 0;
        }
        catch (Exception e)
        {
            GD.PrintErr($"haunt script '{play}' FAILED: {e.Message}");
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
            if (_game.Over) throw new InvalidOperationException($"the night was over while waiting for: {what} ({_game.Ending})");
            if (_game.Seconds > end || Time.GetTicksMsec() > stuck) throw new TimeoutException($"waited too long for: {what}");
            await Frames(1);
        }
    }

    private async Task Press(Key key)
    {
        foreach (bool pressed in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Device = ScriptDevice, Keycode = key, Pressed = pressed });
        await Frames(2);
    }

    private async Task Point(Vector2 at)
    {
        Input.ParseInputEvent(new InputEventMouseMotion { Device = ScriptDevice, Position = OnWindow(at), GlobalPosition = OnWindow(at) });
        await Frames(2);
    }

    /// <summary>Where on the window a place of the picture is; they differ when words are larger or smaller than usual.</summary>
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
    private async Task LookTo(Vector3 place)
    {
        _camera.CenterOn(place);
        for (double left = 5; left > 0 && (_camera.Focus - place).Length() > 0.05f; left -= GetProcessDeltaTime()) await Frames(1);
        await Frames(2);
    }

    private async Task ClickGround(int x, int y, int z)
    {
        var place = new Vector3(x + 0.5f, y, z + 0.5f);
        await LookTo(place);
        await Click(_camera.UnprojectPosition(place));
    }

    /// <summary>Walks somebody to a cell and waits until they are there.</summary>
    private async Task Walk(Key who, int x, int z)
    {
        await Press(who);
        await ClickGround(x, 1, z);
        var agent = Leader!;
        await Until($"{agent.Name} at {x},{z}", () => !agent.Moving && Math.Abs(agent.Cell.X - x) + Math.Abs(agent.Cell.Z - z) <= 1);
    }

    /// <summary>Sends somebody to the parlour; whoever has panicked goes by themselves.</summary>
    private async Task ToTheFire(Key who, int x, int z)
    {
        await Press(who);
        var agent = Leader!;
        await ClickGround(x, 1, z);
        await Until($"{agent.Name} at the fire", () => !agent.Moving && _world.Zones.Contains("fireside", agent.Cell));
    }

    /// <summary>Looks for a thing with the mouse until it lights up, checks what the words beside the mouse offer, and clicks.</summary>
    private async Task ClickThing(string name, string verb)
    {
        if (_hud.SheetShown) await Press(Key.Enter);
        var thing = _game.Find(name) ?? throw new InvalidOperationException($"there is no {name}");
        var outer = Outer(thing);
        var size = outer.Size;
        var at = new Vector3(outer.Cell.X, outer.Cell.Y, outer.Cell.Z) + (outer.Placement != EntityPlacement.Face ? new Vector3(size.X / 2f, 0, size.Z / 2f)
            : outer.Axis == Axis.X ? new Vector3(0, 0, 0.5f) : new Vector3(0.5f, 0, 0));
        await LookTo(at);
        foreach (float up in new[] { 0.7f, 0.05f, 1.1f, 0.4f, 1.5f, 0.15f })
        foreach (float side in new[] { 0f, 0.25f, -0.25f })
        {
            var spot = _camera.UnprojectPosition(at + new Vector3(side, up, side));
            await Point(spot);
            if (Pointed != outer) continue;
            if (Offer(outer) is not var (who, action) || action.Verb != verb || !action.Possible)
                throw new InvalidOperationException($"a click on {name} would {Offer(outer)?.Action.Label} ({Offer(outer)?.Action.WhyNot}), not {verb}");
            await Click(spot);
            await Until($"{who.Name} to {verb} the {name}", () => who is { Moving: false, InteractTarget: null } || _hud.SheetShown || _game.Over);
            return;
        }
        throw new InvalidOperationException($"the mouse cannot find {name}");
    }

    private async Task Shot(string name)
    {
        if (name != "failed") CheckLayout(name);
        if (_shots == null) return;
        Directory.CreateDirectory(_shots);
        await Frames(12);
        GetViewport().Picture().SavePng(Path.Combine(_shots, $"haunt-{name}.png"));
    }

    /// <summary>No panel lies on another or runs out of the picture.</summary>
    private void CheckLayout(string when)
    {
        var panels = _hud.Panels.ToList();
        var picture = GetViewport().GetVisibleRect();
        foreach (var (name, at) in panels)
        {
            if (!picture.Encloses(at)) throw new InvalidOperationException($"{when}: the {name} runs out of the picture: {at}");
            if (panels.FirstOrDefault(p => p.Name != name && p.At.Intersects(at)) is { Name: { } other }) throw new InvalidOperationException($"{when}: the {name} and the {other} overlap");
        }
    }

    private async Task Read(string shot)
    {
        await Until("a paper: " + shot, () => _hud.SheetShown, 10);
        await Shot(shot);
        await Press(Key.Enter);
    }

    // ---- whole nights ----

    private async Task DoNothing()
    {
        await Frames(40);
        await Press(Key.Enter);
        await LookRound();
        await Until("a hint", () => _adviceGiven, AdviceAfter + 30);
        if (!_hud.Saying.Contains(_game.Advice.Words, StringComparison.Ordinal)) throw new InvalidOperationException($"'{_hud.Saying}' is shown, not the hint");
        await Shot("20-hint");
    }

    /// <summary>The help, the menu and its pages, and turn mode; the night stands still behind all that is to be read.</summary>
    private async Task LookRound()
    {
        await Press(Key.H);
        await Shot("21-help");
        await Press(Key.Escape);
        if (Covered) throw new InvalidOperationException("Escape did not close the help");
        await Press(Key.Escape);
        double before = _game.Seconds;
        if (!_pause.Open) throw new InvalidOperationException("Escape did not open the menu");
        await Frames(60);
        await Shot("22-menu");
        await ClickButton("Settings");
        await ClickButton("Back");
        if (_game.Seconds != before) throw new InvalidOperationException("the night went on behind the menu");
        await Press(Key.Escape);
        if (Covered) throw new InvalidOperationException("the menu did not go away");
        await Frames(30);
        if (_game.Seconds <= before) throw new InvalidOperationException("the night did not go on after the menu");
        await Press(Key.P);
        await ClickButton("Help");
        if (!_hud.SheetShown || _pause.Open) throw new InvalidOperationException("the menu did not open the help");
        await ClickButton("Go on");

        await Press(Key.T);
        if (!Turns) throw new InvalidOperationException("T did not begin turn mode");
        await Shot("23-turns");
        await Press(Key.T);
        if (Turns) throw new InvalidOperationException("T did not end turn mode");
    }

    private async Task PlayToSettled()
    {
        await Frames(40);
        await Shot("01-intro");
        await Press(Key.Enter);
        await Shot("02-start");

        // The kitchen, all three; and out again.
        await Press(Key.Key1);
        await ClickThing(HauntDefs.KitchenTable, HauntVerbs.Pack);
        await Shot("03-packed");
        await ClickThing(HauntDefs.Pile, HauntVerbs.Stack);
        await Shot("04-stacked");
        await ClickThing(HauntDefs.Dresser, HauntVerbs.Pack);
        await Shot("05-laid");
        if (!_game.Story.State.Flag("seen_table")) throw new InvalidOperationException("nobody saw the table laid");
        await ClickThing(HauntDefs.Pile, HauntVerbs.Stack);

        await ClickThing(HauntDefs.RentBook, VerbNames.Take);
        await Read("06-book");
        await Shot("07-study");
        await Press(Key.F5);
        await ToTheFire(Key.Key1, 24, 7); // she left her lamp in the kitchen, and it is dark in there

        // Imre takes the mirror and holds it to the card.
        await Press(Key.Key3);
        await ClickThing(HauntDefs.HandMirror, HauntVerbs.Hold);
        await Shot("08-mirror");
        await ClickThing(HauntDefs.KitchenTable, HauntVerbs.Read);
        await Read("09-card");

        // Saved here; what happens until the load has not happened.
        await Press(Key.F5);
        double saved = _game.Seconds;
        await ToTheFire(Key.Key3, 23, 7);
        await Press(Key.G);
        await Until("the mirror put down", () => _game.InHand(_game.Visitors[2]) == null);
        await Press(Key.F9);
        if (Math.Abs(_game.Seconds - saved) > 0.5 || !_game.Has(_game.Visitors[2], HauntDefs.HandMirror) || !_game.Story.State.Flag("card_read") || _game.RoomAt(_game.Visitors[2].Cell) != "kitchen")
            throw new InvalidOperationException($"the load did not go back to where it was saved: {saved:0.0} s, now {_game.Seconds:0.0}; Imre in the {_game.RoomAt(_game.Visitors[2].Cell)} with {_game.InHand(_game.Visitors[2])?.Def.Name}, card read {_game.Story.State.Flag("card_read")}");
        await Shot("09b-loaded");

        // Tobit plays, does not look round, and reads.
        await Press(Key.Key2);
        await ClickThing(HauntDefs.Piano, HauntVerbs.Play);
        await Walk(Key.Key2, 13, 8);
        await Until("the page", () => _game.Find(HauntDefs.Piano)!.Get(HauntKeys.Turned).AsBool);
        await ClickThing(HauntDefs.Piano, HauntVerbs.Read);
        await Read("10-page");

        await Press(Key.Key1);
        await ClickThing(HauntDefs.CoatStand, HauntVerbs.LookThrough);
        await Read("11-coat");

        // Him.
        await Press(Key.Key3);
        for (int i = 0; i < 40 && !_game.Story.State.Flag("key_left"); i++)
        {
            var he = _game.Lodger!.Cell;
            _game.Sim.OrderMove(_game.Visitors[2], new Int3(Math.Clamp(he.X - 2, 5, 19), 1, he.Z));
            await Until("a step", () => _game.SeesLodger || !_game.Visitors[2].Moving);
            await Frames(10);
        }
        await ClickThing(HauntDefs.RoomKey, VerbNames.Take);
        await Read("13-key");
        await Until("the lamps to go out", () => !_game.Find("study_lamp")!.IsOn && !_game.Find("hall_lamp")!.IsOn, 15);
        await Until("somebody to say so", () => _hud.Saying.Contains("we are expected", StringComparison.Ordinal) || (_speed > 1 && _heard.Contains("we are expected", StringComparison.Ordinal)), 30);
        await Shot("13b-expected");
        await Press(Key.N);
        await Shot("14-notebook");
        await Press(Key.N);

        // The fourth door.
        await ToTheFire(Key.Key1, 24, 7);
        await ToTheFire(Key.Key2, 23, 8);
        var imre = _game.Visitors[2];
        for (int night = 0; night < 4 && !_game.Over; night++)
        {
            for (int i = 0; i < 6 && !_game.Story.State.Flag("door_known"); i++)
            {
                await Walk(Key.Key3, 8, 5);
                // It comes after a look at a passage without it, so the first time back from the fire there may be none.
                double end = _game.Seconds + 8;
                await Until("a while", () => _game.Sim.Rooms.Current("passage") == "let" || _game.Seconds > end);
                await Walk(Key.Key3, 13, 10);
            }
            await Shot("15-door");
            await Press(Key.Key3);
            await ClickThing(HauntDefs.LodgerTable, HauntVerbs.Settle);
            while (!_game.Over && !_game.IsPanicked(imre)) await Frames(1);
            if (_game.Over) break;
            // Whoever loses their nerve on the way runs to the fire. They sit there for a while and try again.
            await Until("Imre to calm down", () => !_game.IsPanicked(imre) && !imre.Moving);
            await ToTheFire(Key.Key3, 23, 6);
            await Until("Imre to be calm", () => _game.Fear(imre) < 10);
        }
        await Frames(90);
        await Shot("16-lamps");
        for (int i = 0; i < 1000 && !_hud.SheetShown; i++) await Frames(1);
        await Shot("17-end");
        if (_hud.Panels.Any(p => p.Name == "goal")) throw new InvalidOperationException("there is still a goal after the end");
        if (_game.Ending != "settled") throw new InvalidOperationException($"it ended as {_game.Ending}");
    }
}
