using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Brigade;
using Godot;
using Sim;

// Runs without a hand on the mouse: single pictures, the bot, and whole calls played by clicks and keys that are sent
// through the same path as the player's.
public partial class BrigadeMain
{
    /// <summary>Marks the events a script makes, to tell them from the real mouse.</summary>
    private const int ScriptDevice = 77;

    private bool _scripted;
    private int _speed = 1, _frames, _shotFrame = 30;
    private string? _shotPath, _shots;
    private bool _logs;
    private BrigadeBot? _bot;
    private ulong? _seedAsked;
    /// <summary>Shown in place of what the game would advise, to see whether it fits.</summary>
    private string? _tryAdvice;

    /// <summary>
    /// The call asked for on the command line, or null to let the player choose: <c>-- --call=easy|middle|hard</c> and
    /// <c>--seed=n</c>. Runs without a hand on the mouse always play the same night unless told otherwise.
    /// </summary>
    private BrigadeOptions? Asked()
    {
        string? call = null;
        bool hands = true;
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--call=", StringComparison.Ordinal)) call = arg["--call=".Length..];
            if (arg.StartsWith("--seed=", StringComparison.Ordinal)) _seedAsked = ulong.Parse(arg["--seed=".Length..]);
            hands &= !(arg.StartsWith("--play=", StringComparison.Ordinal) || arg.StartsWith("--shot=", StringComparison.Ordinal) || arg.StartsWith("--bot", StringComparison.Ordinal) || arg.StartsWith("--measure", StringComparison.Ordinal));
        }
        if (!hands) _seedAsked ??= ScriptSeed;
        return call == null && hands ? null : new BrigadeOptions { Call = call ?? "middle", Seed = NewSeed() };
    }

    private const ulong ScriptSeed = 5;

    /// <summary>
    /// <c>-- --play=good|lost|tour|load [--shots=folder] [--fast=n]</c> plays a call by clicks and quits, with 0 if all went as it should.
    /// Runs of this kind quick save to a file of their own, never to the player's; <c>--save=path</c> names another.
    /// <c>--bot=careful</c> has an automatic player play. <c>--shot=/path.png [--frames=n]</c> takes a picture and quits;
    /// <c>--log</c> writes out what happens; <c>--measure=frames</c> says where the time of a frame goes; <c>--ahead=seconds</c> plays on before anything is drawn; <c>--floor=n --who=n --yaw= --pitch= --zoom= --look=x,y,z</c> set the view.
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
                case "--bot": _bot = new BrigadeBot(BotStyle.All.FirstOrDefault(s => s.Name == value) ?? BotStyle.Careful); break;
                case "--shot": _shotPath = value; break;
                case "--frames": _shotFrame = int.Parse(value); break;
                case "--ahead":
                    for (int i = 0; i < int.Parse(value) * 60 && !_game.Over; i++)
                    {
                        _bot?.Act(_game);
                        _game.Step();
                    }
                    break;
                case "--log": _logs = true; break;
                case "--measure": _measure = new BrigadeMeasure(int.Parse(value), GetViewport().GetViewportRid()); break;
                case "--floor": _floor = int.Parse(value); break;
                case "--who": Select(int.Parse(value) - 1); break;
                case "--yaw": _camera.Yaw = float.Parse(value); break;
                case "--pitch": _camera.Pitch = float.Parse(value); break;
                case "--zoom": _camera.SizeGoal = _camera.Size = float.Parse(value); break;
                case "--look":
                    var p = value.Split(',').Select(float.Parse).ToArray();
                    _camera.Target = new Vector3(p[0], p[1], p[2]);
                    break;
            }
        }
        // Without a screen (godot --headless) the window is tiny, and the sheets would cover all of it.
        if (DisplayServer.GetName() == "headless") GetTree().Root.Size = new Vector2I(1600, 1000);
        _scripted = play != "" || _shotPath != null || _bot != null || _measure != null;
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
            if (play == "good") await PlayWell();
            else if (play == "lost") await PlayToLose();
            else if (play == "tour") await PlayTour();
            else if (play == "load") await PlayLoad();
            else throw new ArgumentException($"There is no script '{play}'");
            GD.Print($"brigade script '{play}' went as it should");
            code = 0;
        }
        catch (Exception e)
        {
            GD.PrintErr($"brigade script '{play}' FAILED: {e.Message}");
            await Shot("failed", check: false);
        }
        GetTree().Quit(code);
    }

    /// <summary>One line about where everybody is and what they are at, with <c>--log</c>.</summary>
    private void Log(string what)
    {
        if (!_logs) return;
        GD.Print($"{_game.Seconds,6:0.0} {what} | {string.Join("  ", _game.Crew.Select(c => $"{c.Name} {c.Task.Kind}{(c.Way.Count > 0 ? ">" + c.Way.Count : "")} {c.Cell} b{_game.Breath(c)} h{_game.Health(c)}{(c.Carrying >= 0 ? " +" + _game.People[c.Carrying].Name : "")}"))}"
            + $" | safe {_game.Residents.Count(r => r.State == PersonState.Safe)}/{_game.Residents.Count()} rooms {_game.Searched.Count} fires {_game.Sim.Fire.BurningCount} stands {_game.Standing}");
    }

    // ---- what a hand does ----

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>Waits until something has come about. False if it took too long or the call was over before.</summary>
    private async Task<bool> Until(Func<bool> done, double seconds = 60)
    {
        double end = _game.Seconds + seconds;
        ulong stuck = Time.GetTicksMsec() + 400_000;
        while (!done())
        {
            if (_game.Over || _game.Seconds > end || Time.GetTicksMsec() > stuck) return false;
            await Frames(1);
        }
        return true;
    }

    private async Task Press(Key key, bool shift = false)
    {
        foreach (bool pressed in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Device = ScriptDevice, Keycode = key, Pressed = pressed, ShiftPressed = shift });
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

    /// <summary>A button of a page, by its words.</summary>
    private async Task ClickButton(string text)
    {
        await Frames(3);
        var button = GetTree().Root.FindChildren("*", "Button", owned: false).Cast<Button>().Single(b => b.Text == text && b.IsVisibleInTree());
        await Click(button.GetGlobalRect().GetCenter());
    }

    /// <summary>One of the buttons at the bottom right, by its name.</summary>
    private async Task ClickAction(string name)
    {
        var button = _hud.GetNode("ActionBar").GetChildren().OfType<Control>().Single(b => b.Name == name && b.IsVisibleInTree());
        await Click(button.GetGlobalRect().GetCenter());
    }

    /// <summary>Nothing on the screen covers anything else on it, and all of it is on the picture.</summary>
    private void NothingOverlaps(string where)
    {
        var picture = _hud.GetViewportRect().Grow(1);
        var panels = (_sheets.Shown ? new[] { ("page", _sheets.PageAt) } : _hud.Panels()).ToList();
        for (int i = 0; i < panels.Count; i++)
        {
            var (name, at) = panels[i];
            if (!picture.Encloses(at)) throw new InvalidOperationException($"{where}: {name} is not wholly on the picture: {at} of {picture}");
            foreach (var (other, there) in panels.Skip(i + 1))
                if (at.Grow(-1).Intersects(there)) throw new InvalidOperationException($"{where}: {name} covers {other}: {at} and {there}");
        }
    }

    /// <summary>Moves the view to a place, as a player would before clicking there.</summary>
    private async Task LookAt(Vector3 place)
    {
        _camera.CenterOn(place);
        _camera._Process(2); // the view glides there; nobody is watching
        await Frames(1);
    }

    /// <summary>Shows the floor a cell is on, the way a player pages to it.</summary>
    private async Task ShowFloorOf(Int3 cell)
    {
        if (_game.Outside(cell)) { await Press(Key.Tab); return; }
        for (int i = 0; i < 6 && (_closed || ShownFloor != FloorOf(cell)); i++) await Press(_closed || ShownFloor < FloorOf(cell) ? Key.R : Key.V);
        await Frames(3);
    }

    /// <summary>Chooses somebody, looks for a thing with the mouse until it lights up, and clicks if the words offer what is meant.</summary>
    private async Task<bool> ClickThing(int who, Entity thing, string offers)
    {
        await Press(Key.Key1 + who);
        if (!await FindThing(thing, offers)) return false;
        await Click(_mouse);
        return true;
    }

    /// <summary>Moves the mouse about until it points at a thing, and the words beside it offer what is meant.</summary>
    private async Task<bool> FindThing(Entity thing, string offers = "")
    {
        await ShowFloorOf(thing.Cell);
        var size = thing.Size;
        var at = new Vector3(thing.Cell.X, thing.Cell.Y, thing.Cell.Z) + (thing.Placement != EntityPlacement.Face ? new Vector3(size.X / 2f, 0, size.Z / 2f)
            : thing.Axis == Axis.X ? new Vector3(0, 0, 0.5f) : thing.Axis == Axis.Z ? new Vector3(0.5f, 0, 0) : new Vector3(0.5f, 0, 0.5f));
        await LookAt(at);
        foreach (float up in new[] { 0.3f, 0.7f, 1.1f, 0.1f, 1.5f })
        foreach (float side in new[] { 0f, 0.25f, -0.25f })
        {
            await Point(_camera.UnprojectPosition(at + new Vector3(side, up, side)));
            if (PointedThing == thing && (offers == "" || Best() is { } best && best.Label.Contains(offers, StringComparison.Ordinal))) return true;
            Log($"not {thing.Def.Name} at {thing.Cell}, {offers}: thing {PointedThing?.Def.Name} {PointedThing?.Cell}, person {_pointer.Person?.Agent.Name}, over controls {Pointer.OverControls(_layer, _mouse)}, best {Best()?.Label} {Best()?.WhyNot.Text}");
        }
        return false;
    }

    private async Task<bool> ClickPerson(int who, Person person)
    {
        await Press(Key.Key1 + who);
        await ShowFloorOf(person.Cell);
        for (int tries = 0; tries < 4; tries++)
        {
            var at = FeetOf(person.Agent);
            await LookAt(at);
            foreach (float up in new[] { 0.3f, 0.8f, 1.3f, 0.1f })
            {
                var spot = _camera.UnprojectPosition(FeetOf(person.Agent) + new Vector3(0, up, 0));
                await Point(spot);
                if (_pointer.Person?.Agent != person.Agent || Best() is not { WhyNot.IsNone: true })
                {
                    Log($"not {person.Name} at {person.Cell}: person {_pointer.Person?.Agent.Name}, thing {PointedThing?.Def.Name}, over controls {Pointer.OverControls(_layer, _mouse)}, best {Best()?.Label} {Best()?.WhyNot.Text}");
                    continue;
                }
                if (HintFor(null, false).Contains("choose", StringComparison.Ordinal)) throw new InvalidOperationException($"the words beside the mouse say something else than the click does: {HintFor(null, false)}");
                await Click(spot);
                return true;
            }
        }
        return false;
    }

    /// <summary>Chooses one of the crew by a click on the figure, if the words beside the mouse say that this is what it does.</summary>
    private async Task ChooseByMouse(Person mate)
    {
        await LookAt(FeetOf(mate.Agent));
        foreach (float up in new[] { 0.8f, 1.3f, 0.3f })
        {
            await Point(_camera.UnprojectPosition(FeetOf(mate.Agent) + new Vector3(0, up, 0)));
            if (_pointer.Person?.Agent != mate.Agent) continue;
            if (!HintFor(null, false).Contains("click: choose", StringComparison.Ordinal)) throw new InvalidOperationException($"the words beside the mouse do not say that a click chooses: {HintFor(null, false)}");
            await Click(_mouse);
            if (_selected.Count != 1 || !_selected.Contains(mate.Id)) throw new InvalidOperationException($"a click did not choose {mate.Name}");
            return;
        }
        throw new InvalidOperationException($"the mouse cannot find {mate.Name}");
    }

    /// <summary>
    /// Chooses somebody and clicks on the floor of a cell (for water it may be what stands there), where nothing else is in the way of the mouse. What the house hides from here is looked
    /// at from the other side, as with Q and E.
    /// </summary>
    private async Task ClickGround(int who, Int3 cell, MouseButton button = MouseButton.Left)
    {
        await Press(Key.Key1 + who);
        await ShowFloorOf(cell);
        float yaw = _camera.Yaw;
        foreach (float turned in new[] { 0f, 180f, 90f, -90f })
        {
            _camera.Yaw = yaw + turned;
            await LookAt(new Vector3(cell.X + 0.5f, cell.Y, cell.Z + 0.5f));
            foreach (var (x, z) in new[] { (0.5f, 0.5f), (0.25f, 0.25f), (0.75f, 0.75f), (0.25f, 0.75f), (0.75f, 0.25f) })
            {
                await Point(_camera.UnprojectPosition(new Vector3(cell.X + x, cell.Y + (button == MouseButton.Right ? 0 : 0.02f), cell.Z + z)));
                bool there = button == MouseButton.Right ? Aim() is { } at && Math.Abs(at.X - cell.X) + Math.Abs(at.Z - cell.Z) < 2 && FloorOf(at) == FloorOf(cell) : OnGround && Storey() == null && _pointer.Standing() is { } stand && stand.X == cell.X && stand.Z == cell.Z && Math.Abs(stand.Y - cell.Y) < 2;
                if (!there)
                {
                    Log($"not at {cell} with the mouse at {_mouse}: over controls {Pointer.OverControls(_layer, _mouse)}, thing {PointedThing?.Def.Name}, person {_pointer.Person != null}, cell {_pointer.Cell}, storey {Storey()}");
                    continue;
                }
                await Click(_mouse, button);
                _camera.Yaw = yaw;
                return;
            }
        }
        _camera.Yaw = yaw;
    }

    private async Task Shot(string name, bool check = true)
    {
        await Frames(8);
        if (check) NothingOverlaps(name);
        if (_shots == null) return;
        Directory.CreateDirectory(_shots);
        GetViewport().Picture().SavePng(Path.Combine(_shots, $"brigade-{name}.png"));
    }
}
