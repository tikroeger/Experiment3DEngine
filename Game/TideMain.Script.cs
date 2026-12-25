using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Sim;
using Tide;

// Runs without a hand on the mouse: single pictures, the bot, and whole evenings played by clicks and keys that are sent
// through the same path as the player's.
public partial class TideMain
{
    /// <summary>Marks the events a script makes, to tell them from the real mouse.</summary>
    private const int ScriptDevice = 77;

    private bool _scripted;
    private int _speed = 1, _frames, _shotFrame = 30;
    private string _play = "";
    private string? _shotPath, _shots;
    private TideBot? _bot;

    /// <summary>`--seed=n` plays that evening; runs without a hand on the mouse always play the same one unless told otherwise.</summary>
    private static ulong? SeedAsked()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.LastOrDefault(a => a.StartsWith("--seed=", StringComparison.Ordinal)) is { } asked) return ulong.Parse(asked["--seed=".Length..]);
        return args.Any(a => a.StartsWith("--play=", StringComparison.Ordinal) || a.StartsWith("--shot=", StringComparison.Ordinal) || a.StartsWith("--bot", StringComparison.Ordinal) || a.StartsWith("--measure", StringComparison.Ordinal)) ? 3ul : null;
    }

    /// <summary>
    /// `-- --play=win|lost|flare|find|screen [--shots=folder] [--fast=n]` plays an evening by clicks and quits, with 0 if all went as it should.
    /// `--play=load --save=path` goes on from a copy of that save, to see whether one of an earlier version still loads.
    /// Runs of this kind quick save to a file of their own, never to the player's; `--save=path` names another.
    /// `--bot=careful|hasty|guesser|fleer` has the bot play. `--shot=/path.png [--frames=n]` takes a picture and quits.
    /// `--ahead=seconds` plays on before anything is drawn; `--yaw= --pitch= --zoom= --look=x,y,z` set the view;
    /// `--floor=0..3` shows a floor; `--measure=frames` prints where the time goes and quits; `--book`, `--help` open the notebook or the help.
    /// </summary>
    private void ReadArguments()
    {
        string save = "";
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            string value = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : "";
            switch (arg.Split('=')[0])
            {
                case "--play": _play = value; break;
                case "--save": save = value; break;
                case "--shots": _shots = value; break;
                case "--fast": _speed = int.Parse(value); break;
                case "--bot": _bot = new TideBot(Enum.Parse<BotStyle>(value, true)); break;
                case "--shot": _shotPath = value; break;
                case "--frames": _shotFrame = int.Parse(value); break;
                case "--measure": _measure = int.Parse(value); break;
                case "--ahead":
                    for (int i = 0; i < int.Parse(value) * 60; i++)
                    {
                        _bot?.Act(_game);
                        _game.Step();
                    }
                    if (Leader is { } leader) _camera.Target = FeetOf(leader.Agent);
                    break;
                case "--floor": _leaderFloor = TideGame.FloorOf(_game.Party[0].Agent.Cell.Y); _otherFloor = int.Parse(value); break;
                case "--choose": _selected.Clear(); _selected.Add(int.Parse(value) - 1); break;
                case "--yaw": _camera.Yaw = float.Parse(value); break;
                case "--pitch": _camera.Pitch = float.Parse(value); break;
                case "--zoom": _camera.SizeGoal = _camera.Size = float.Parse(value); break;
                case "--look":
                    var p = value.Split(',').Select(float.Parse).ToArray();
                    _camera.Target = new Vector3(p[0], p[1], p[2]);
                    break;
                case "--book": _book.Open(); break;
                case "--help": _hud.ShowHelp(); break;
            }
        }
        _scripted = _play != "" || _shotPath != null || _bot != null || _measure > 0;
        if (_scripted) _savePath = ScriptSave;
        if (save != "") _savePath = save;
        if (_play != "") _ = Run(_play);
    }

    private void RunAutomation(double delta)
    {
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

    private async Task Run(string play)
    {
        Input.UseAccumulatedInput = false; // else a move of the real mouse is merged into one of the script's, and changes where it goes
        int code = 1;
        // Without a window the screen is a stamp of 64 by 64; the clicks need room.
        if (DisplayServer.GetName() == "headless") GetWindow().Size = new Vector2I(1600, 1000);
        try
        {
            _hud.Heard += text => GD.Print($"   {_game.Seconds:0} s {(Turns ? "(turns) " : "")}\"{text}\"");
            _hud.ShowIntro();
            await Frames(30);
            await Shot(play + "-intro");
            await Press(Key.Enter);
            if (play == "win") await PlayToWin();
            else if (play == "lost") await PlayToLose();
            else if (play == "flare") await PlayToFlee();
            else if (play == "find") await FindEverything();
            else if (play == "screen") await CheckTheScreen();
            else if (play == "load") await GoOnFromSave();
            else throw new ArgumentException($"There is no script '{play}'");
            GD.Print($"tide script '{play}': {_game.Result}; {Engine.GetFramesPerSecond()} frames a second");
            code = 0;
        }
        catch (Exception e)
        {
            GD.PrintErr($"tide script '{play}' FAILED at {_game.Seconds:0} s: {e.Message}");
            GD.PrintErr(Party());
            await Shot(play + "-failed");
        }
        PrintTimes();
        GetTree().Quit(code);
    }

    /// <summary>How everybody is, for the log.</summary>
    private string Party() => string.Join("; ", _game.Party.Select(m => $"{m.First} {m.State} at {m.Agent.Cell} in the {_game.RoomAt(m.Agent.Cell)}, wounds {m.Wounds:0} nerve {m.Nerve:0.0}, lamp {(_game.LampOf(m) is { } l ? $"{(l.IsOn ? "on" : "off")} {TideGame.OilIn(l)}" : "none")}, {(_game.RelicOf(m.Agent) is { } r ? _game.Label(r) : "no thing")}"))
        + $"; oil {_game.Flasks}, clues {_game.Known.Count()}, answers left {_game.StillPossible().Count()}, sea {_game.SeaLevel:0.00}, Drowned {string.Join(" ", _game.Drowned.Select(d => d.Cell))}";

    // ---- what a hand does ----

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Until(string what, Func<bool> done, double seconds = 60)
    {
        _doing = what;
        double end = _game.Seconds + seconds;
        ulong stuck = Time.GetTicksMsec() + 150_000;
        while (!done())
        {
            if (_game.Over) throw new InvalidOperationException($"the game was over while waiting for: {what} ({_game.Result})");
            if (_game.Seconds > end || Time.GetTicksMsec() > stuck) throw new TimeoutException($"waited too long for: {what}");
            // In turn mode somebody has to end the turns.
            if (_turns.Waiting is { } mine && !_game.Sim.ActionInProgress && !Paused && mine.Job == null && mine.InteractTarget == null) await PlayTurn(mine);
            await Frames(1);
        }
    }

    /// <summary>A turn as somebody plays it who has read the first page: light, or into the light, and wait there.</summary>
    private async Task PlayTurn(Agent mine)
    {
        if (_game.MemberOf(mine) is { Able: true } who && !_game.IsLit(mine.Cell))
        {
            if (_game.LampOf(who) is { IsOn: false }) await Press(Key.L);
            else if (_game.Sim.ReachableCells(mine).Where(c => _game.IsLit(c.Key) && _game.DepthAt(c.Key) < 0.3).OrderBy(c => c.Value).Select(c => (Int3?)c.Key).FirstOrDefault() is { } lit) await ClickGround(lit);
            for (int i = 0; i < 600 && (_game.Sim.ActionInProgress || mine.Moving); i++) await Frames(1);
        }
        if (_turns.Waiting == mine) await Press(Key.Enter);
    }

    private async Task Press(Key key, bool shift = false)
    {
        Input.ParseInputEvent(new InputEventKey { Device = ScriptDevice, Keycode = key, Pressed = true, ShiftPressed = shift });
        Input.ParseInputEvent(new InputEventKey { Device = ScriptDevice, Keycode = key, Pressed = false, ShiftPressed = shift });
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

    /// <summary>A button of the sheet or menu on show.</summary>
    private async Task ClickButton(string text)
    {
        await Frames(3);
        var button = GetTree().Root.FindChildren("*", "Button", owned: false).Cast<Button>().Single(b => b.Text == text && b.IsVisibleInTree());
        await Click(button.GetGlobalRect().GetCenter());
    }

    /// <summary>A button of the bar at the bottom right.</summary>
    private async Task ClickAction(string name)
    {
        var button = _hud.FindChildren("*", "Control", owned: false).Cast<Control>().Single(b => b.Name == name && b.GetParent() is ActionBar && b.IsVisibleInTree());
        await Click(button.GetGlobalRect().GetCenter());
    }

    /// <summary>Turns to the right floor and moves the view to a place, as a player would before clicking there.</summary>
    private async Task LookAt(Vector3 place)
    {
        int floor = TideGame.FloorOf((int)MathF.Floor(place.Y));
        for (int i = 0; i < 4 && _shownFloor != floor; i++) await Press(Key.Tab);
        _camera.CenterOn(place);
        for (double left = 5; left > 0 && (_camera.Focus - place).Length() > 0.05f; left -= GetProcessDeltaTime()) await Frames(1);
        await Frames(3);
    }

    private async Task ClickGround(Int3 cell)
    {
        var place = new Vector3(cell.X + 0.5f, cell.Y, cell.Z + 0.5f);
        await LookAt(place);
        await Click(_camera.UnprojectPosition(place));
    }

    private static Vector3 MiddleOf(Entity thing) => new Vector3(thing.Cell.X, thing.Cell.Y, thing.Cell.Z) + (thing.Placement != EntityPlacement.Face ? new Vector3(thing.Size.X / 2f, 0, thing.Size.Z / 2f)
        : thing.Axis == Axis.X ? new Vector3(0, 0, 0.5f) : new Vector3(0.5f, 0, 0));

    /// <summary>Where on a thing a hand would try.</summary>
    private static System.Collections.Generic.IEnumerable<Vector3> SpotsOn(Entity thing) =>
        from up in new[] { 0.5f, 0.05f, 0.8f, 1.2f, 0.3f, 1.6f } from side in new[] { 0f, 0.25f, -0.25f } select MiddleOf(thing) + new Vector3(side, up, side);

    /// <summary>Looks for a thing with the mouse until it lights up, checks what the words beside the mouse offer, and clicks. By way of the menu if a click would do something else.</summary>
    private async Task<Member> ClickThing(Entity thing, string verb)
    {
        await LookAt(MiddleOf(thing));
        await Frames(12);
        // Its sign first, then the thing itself.
        var spots = _marked.Where(m => m.Thing == thing).Select(m => m.At).ToList();
        spots.AddRange(SpotsOn(thing));
        foreach (var place in spots)
        {
            var spot = _camera.UnprojectPosition(place);
            await Point(spot);
            if (_pointed != thing || _person != null) continue;
            if (Offer(thing) is var (who, action) && action.Verb == verb && action.Possible && !Naming(action))
            {
                await Click(spot);
                return who;
            }
            var choices = Choices(thing);
            int line = choices.FindIndex(c => c.Action.Verb == verb);
            if (line < 0) throw new InvalidOperationException($"{verb} is not offered for {_game.Label(thing)}: {string.Join(", ", Chosens.SelectMany(c => _game.ActionsFor(c, thing)).Select(a => $"{a.Label} ({a.WhyNot})"))}");
            await Click(spot, MouseButton.Right);
            if (!_menu.Visible) throw new InvalidOperationException("a right click opened no menu");
            if (!_menu.GetItemText(line).Contains(choices[line].Action.Label)) throw new InvalidOperationException($"line {line} of the menu says {_menu.GetItemText(line)}");
            // The menu is a window of its own, out of reach of made-up keys and clicks: what the engine tells it when a line is picked.
            _menu.EmitSignal(PopupMenu.SignalName.IndexPressed, line);
            _menu.Hide();
            await Frames(2);
            return choices[line].Who;
        }
        throw new InvalidOperationException($"the mouse cannot find the {_game.Label(thing)} at {thing.Cell}, shown {IsShown(thing.Cell)}, seen {Knows(thing)}, offered {Offer(thing)?.Action.Label ?? "nothing"}, now at {_pointed}");
    }

    private async Task Shot(string name)
    {
        if (_shots == null || DisplayServer.GetName() == "headless") return;
        Directory.CreateDirectory(_shots);
        await Frames(14);
        GetViewport().Picture().SavePng(Path.Combine(_shots, $"tide-{name}.png"));
    }

    private bool Idle() => !Turns && _game.Able.All(m => m.Agent is { Moving: false, InteractTarget: null, Job: null });

    /// <summary>All three to a thing, whoever can does it, and wait for the end of it.</summary>
    private async Task Together(Entity thing, string verb)
    {
        GD.Print($"{_game.Seconds:0} s: {verb} the {_game.Label(thing)} in the {_game.RoomAt(thing.Cell)}. {string.Join(", ", _game.Party.Select(m => $"{m.First[..1]} {m.State} w{m.Wounds:0} n{m.Nerve:0} {(_game.IsLit(m.Agent.Cell) ? "lit" : "dark")}"))}, oil {_game.Flasks}, sea {_game.SeaLevel:0.0}");
        await Press(Key.Key4);
        // What nobody has seen yet cannot be clicked: walk there first.
        if (!Knows(thing))
        {
            await ClickGround(_game.Sim.InteractionSpots(thing).Where(c => Nav.IsStandable(_world, c, wadeBonus: 60)).DefaultIfEmpty(thing.Cell).First());
            await Until($"everybody at the {_game.Label(thing)}", Idle, 40);
            await Press(Key.Key4);
        }
        var who = await ClickThing(thing, verb);
        await Until($"{who.First} to {verb} the {_game.Label(thing)}", Idle, 60);
    }

    /// <summary>Pours oil before a lamp runs dry.</summary>
    private async Task MindTheLamp()
    {
        foreach (var who in _game.Party.Take(2))
        {
            if (!who.Able || _game.LampOf(who) is not { } lamp || TideGame.OilIn(lamp) > 40 && (lamp.IsOn || _game.IsLit(who.Agent.Cell))) continue;
            await Press(who.Index == 0 ? Key.Key1 : Key.Key2);
            if (TideGame.OilIn(lamp) > 40) await Press(Key.L);
            else if (_game.Flasks > 0) await Press(Key.O);
            await Until("a full lantern", Idle, 20);
        }
    }

    /// <summary>Waits for something that takes minutes, and sees to the lanterns meanwhile: in the dark the Drowned come.</summary>
    private async Task WaitInTheLight(string what, Func<bool> done, double seconds)
    {
        double end = _game.Seconds + seconds;
        while (!done())
        {
            if (_game.Seconds > end) throw new TimeoutException($"waited too long for: {what}");
            // Not when the boat is about to end the evening.
            if (!Turns && _game.BoatIn is not < 10) await MindTheLamp();
            double next = _game.Seconds + 2;
            await Until(what, () => done() || !Turns && _game.Seconds > next, seconds);
        }
    }

    // ---- whole evenings ----

    /// <summary>
    /// In by the front door, from clue to clue until one answer is left, then the thing to its place and the name; with the
    /// notebook, a mark in it, and a quick save and load on the way. The script knows where to look; it still has to click.
    /// </summary>
    private async Task PlayToWin()
    {
        await Shot("win-start");
        await Press(Key.H);
        await Shot("win-help");
        await Press(Key.Enter);
        await ClickGround(new Int3(20, 4, 12));
        await Until("everybody in the hall", () => Idle() && _game.Party.All(m => m.Agent.Cell.Z >= 9), 30);
        await Together(_game.Find("front_door"), VerbNames.Close);
        await Shot("win-hall");
        // The second mark leads down.
        await ClickGround(new Int3(18, 4, 15));
        await Until("everybody in the cellar", () => Idle() && _game.Party.All(m => m.Agent.Cell.Y < 4), 30);
        if (_beacon != null) throw new InvalidOperationException("the mark is still there");

        bool saved = false, booked = false;
        for (int turn = 0; turn < 40 && _game.StillPossible().Count() > 1; turn++)
        {
            await MindTheLamp();
            // What stops the way first, then the nearest clue: on this floor before the others, the cellar first of all.
            var here = _game.Party[0].Agent.Cell;
            var next = _world.Entities.All.Where(e => e.Def.Name == TideDefs.Clue && e.Placement == EntityPlacement.Cells && !e.Get(TideKeys.Known).AsBool || e.Get(TideKeys.Hides).AsText.StartsWith("clue_", StringComparison.Ordinal))
                .Where(e => _game.DepthAt(e.Cell) < 0.3)
                .OrderBy(e => e.Cell.Y < 4 && _game.Seconds < 60 ? 0 : 1).ThenBy(e => Math.Abs(e.Cell.X - here.X) + Math.Abs(e.Cell.Z - here.Z) + 12 * Math.Abs(e.Cell.Y - here.Y)).FirstOrDefault()
                ?? throw new InvalidOperationException("no clue is left");
            await OpenTheWay(next.Cell);
            await Together(next, next.Def.Name == TideDefs.Clue ? TideVerbs.Study : TideVerbs.Search);
            if (turn is 1 or 4) await Shot($"win-clue{turn}");
            if (!saved && _game.Known.Any())
            {
                saved = true;
                int known = _game.Known.Count();
                double at = _game.Seconds;
                await Press(Key.F5);
                await ClickGround(new Int3(20, 4, 12));
                await Frames(60);
                await Press(Key.F9);
                if (_game.Known.Count() != known || Math.Abs(_game.Seconds - at) > 1) throw new InvalidOperationException("the quick save did not come back");
            }
            if (booked || _game.Known.Count() < 5) continue;
            booked = true;
            await Press(Key.N);
            if (!_book.Visible) throw new InvalidOperationException("N opened no notebook");
            // Ring a name and cross another out, as a player who has thought about it.
            for (int i = 0; i < 2; i++) await Click(_book.PlaceOf(Question.Who, _game.Puzzle.Answer.Who));
            await Click(_book.PlaceOf(Question.Who, (_game.Puzzle.Answer.Who + 1) % 4));
            if (_game.MarkOf(Question.Who, _game.Puzzle.Answer.Who) != 2) throw new InvalidOperationException("the notebook took no mark");
            await Shot("win-notebook");
            await Press(Key.N);
        }
        var answer = _game.StillPossible().Single();
        var relic = _game.Find($"relic_{answer.What}");
        await OpenTheWay(relic.Cell);
        await Together(relic, VerbNames.Take);
        await Shot("win-relic");
        var place = _game.Find($"place_{answer.Where}");
        await OpenTheWay(place.Cell);
        // One of the Drowned in the way interrupts it: then once more.
        for (int i = 0; i < 6 && !_game.Ebbing; i++)
        {
            await MindTheLamp();
            await Together(place, TideVerbs.NameOne + answer.Who);
        }
        await Shot("win-named");
        for (int i = 0; i < 2000 && !_game.Over; i++) await Frames(1);
        await Frames(10);
        await Shot("win-end");
        if (_game.Result is not { Turned: true }) throw new InvalidOperationException($"not won: {_game.Result}");
        GD.Print($"played: {_game.Result}");
        await Press(Key.R);
        if (_game.Over || !_hud.SheetShown) throw new InvalidOperationException("R did not start again");
    }

    /// <summary>Can everything that something can be done with be found with the mouse, by its sign and by itself? The party stays where it is.</summary>
    private async Task FindEverything()
    {
        _knowAll = true;
        int hidden = 0;
        await Press(Key.M);
        foreach (var thing in _world.Entities.All.Where(e => e.Placement is EntityPlacement.Cells or EntityPlacement.Face && Offer(e) != null).OrderBy(e => e.Cell.Y).ToList())
        {
            var at = MiddleOf(thing);
            await LookAt(at);
            await Frames(12);
            int found = 0, tried = 0;
            var others = new System.Collections.Generic.HashSet<string>();
            foreach (var place in SpotsOn(thing))
            {
                tried++;
                await Point(_camera.UnprojectPosition(place));
                if (_pointed == thing && _person == null) found++;
                else others.Add(_person != null ? "somebody" : _pointed is { } other ? _game.Label(other) : _pointer.OnGround ? "ground" : "nothing");
            }
            bool sign = _marked.Any(m => m.Thing == thing);
            if (found == 0 && !sign) hidden++;
            if (found < tried / 3) GD.Print($"{_game.Label(thing)} at {thing.Cell} in the {_game.RoomAt(thing.Cell)}: {found} of {tried} spots, sign {sign}, \"{Offer(thing)?.Action.Label}\", else {string.Join(", ", others)}");
        }
        GD.Print($"{hidden} things cannot be found at all");
        if (hidden > 0) throw new InvalidOperationException("some things cannot be clicked");
    }

    /// <summary>Forces the door of a room if it is jammed.</summary>
    private async Task OpenTheWay(Int3 cell)
    {
        var zone = _world.Zones.FirstAt(cell, "room");
        foreach (var door in _world.Entities.All.Where(e => e.Get(TideKeys.Jammed).AsBool && !e.IsOpen).ToList())
            if (zone != null && (zone.Contains(door.Cell) || zone.Contains(new FaceRef(door.Cell, door.Axis).Opposite))) await Together(door, TideVerbs.Force);
    }

    /// <summary>Down into the cellar with the lantern out, and stays there.</summary>
    private async Task PlayToLose()
    {
        await Press(Key.Key1);
        await Press(Key.L);
        await Until("the dark", () => Idle() && !_game.LampOf(_game.Party[0])!.IsOn, 10);
        await Press(Key.Key4);
        await ClickGround(new Int3(20, 4, 20));
        await Until("everybody in the hall", Idle, 30);
        await ClickGround(new Int3(22, 1, 16));
        await Until("everybody in the cellar", Idle, 40);
        await Shot("lost-cellar");
        bool turns = false;
        for (int i = 0; i < 200_000 && !_game.Over; i++)
        {
            if (Turns && _turns.Waiting is { } mine)
            {
                if (!turns)
                {
                    turns = true;
                    await Point(_camera.UnprojectPosition(FeetOf(mine) + new Vector3(-1.5f, 0, 0.5f)));
                    await Shot("lost-turns");
                }
                await Press(Key.Enter, shift: i % 2 == 1);
            }
            await Frames(1);
        }
        await Frames(10);
        await Shot("lost-end");
        if (_game.Result is not { Won: false }) throw new InvalidOperationException($"not lost: {_game.Result}");
    }

    /// <summary>Up to the roof, the flare as soon as a boat can cross, and wait for it.</summary>
    private async Task PlayToFlee()
    {
        await ClickGround(new Int3(20, 4, 12));
        await Until("everybody in the hall", Idle, 30);
        await Together(_game.Find("front_door"), VerbNames.Close);
        if (_game.Find("cellar_door").IsOpen) await Together(_game.Find("cellar_door"), VerbNames.Close);
        await ClickGround(new Int3(20, 7, 13));
        await Until("everybody upstairs", Idle, 40);
        await Shot("flare-landing");
        await ClickGround(new Int3(26, 10, 13));
        await Until("everybody on the roof", Idle, 40);
        await WaitInTheLight("the reef under water", () => _game.SeaLevel >= TideGame.BoatFrom, 600);
        await ClickThing(_game.Find("flare"), TideVerbs.Flare);
        await Until("the flare", () => _game.FlareFired, 30);
        await Shot("flare-fired");
        await WaitInTheLight("the last minute", () => _game.Over || _game.BoatIn is < 20, 300);
        await Shot("flare-waiting");
        await WaitInTheLight("the boat", () => _game.Over, 300);
        await Frames(10);
        await Shot("flare-end");
        if (_game.Result is not { Won: true, Turned: false }) throw new InvalidOperationException($"not taken off: {_game.Result}");
    }
}
