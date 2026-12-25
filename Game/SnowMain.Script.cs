using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Sim;
using SnowDay;

// Runs without a hand on the mouse: single pictures, the bot, and a day played by clicks and keys that are sent through the
// same path as the player's.
public partial class SnowMain
{
    /// <summary>Marks the events a script makes, to tell them from the real mouse.</summary>
    private const int ScriptDevice = 77;
    /// <summary>The frame in which `--click` does.</summary>
    private const int ClickFrame = 10;

    private bool _scripted;
    private string? _shotPath, _shots;
    private int _shotFrame = 30, _frames, _speed = 1;
    private readonly Queue<Key> _press = new();
    private bool _bot, _botGadgets, _botJobs;
    private int _botDays = 1;
    private Vector3? _point;
    private MouseButton? _click;

    /// <summary>
    /// `-- --play=day [--shots=folder] [--fast=n]` plays a day and the next morning by clicks and quits, with 0 if all went as it
    /// should; the bot digs the long way in between. The game has no save, so none can be touched.
    /// `--shot=/path.png [--frames=n] [--bot [--gadgets] [--jobs]] [--level=2] [--days=n] [--until=HH:MM] [--press=KEY,KEY]
    /// [--yaw=d] [--pitch=d] [--zoom=s] [--look=x,y,z] [--point=x,y,z [--click=left|right]]` takes a picture and quits; the point
    /// is a place in the world for the mouse to rest on.
    /// </summary>
    private void ReadArguments()
    {
        double until = 0;
        string play = "";
        Vector3? look = null;
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            string value = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : "";
            switch (arg.Split('=')[0])
            {
                case "--play": play = value; break;
                case "--shots": _shots = value; break;
                case "--fast": _speed = int.Parse(value); break;
                case "--shot": _shotPath = value; break;
                case "--frames": _shotFrame = int.Parse(value); break;
                case "--bot": _bot = true; break;
                case "--gadgets": _botGadgets = true; break;
                case "--jobs": _botJobs = true; break;
                case "--days": _botDays = int.Parse(value); break;
                case "--press":
                    foreach (string name in value.Split(',')) _press.Enqueue(Enum.Parse<Key>(name));
                    break;
                case "--until":
                    var p = value.Split(':');
                    until = int.Parse(p[0]) * 60 + int.Parse(p[1]);
                    break;
                case "--yaw": _camera.Yaw = float.Parse(value); break;
                case "--pitch": _camera.Pitch = float.Parse(value); break;
                case "--zoom": _camera.Size = _camera.SizeGoal = float.Parse(value); break;
                case "--look": look = Place(value); break;
                case "--point": _point = Place(value); break;
                case "--click": _click = Enum.Parse<MouseButton>(value, ignoreCase: true); break;
            }
        }

        // Play ahead without drawing, to look at a later moment. Only the bot goes to bed by itself.
        if (!_bot) _botDays = 1;
        while (until > 0 && (_game.Day < _botDays || (_game.Phase != Phase.DayEnd && _game.Clock < until))) Advance();
        if (look is { } target) _camera.Target = target;
        if (_press.Count > 0 || _click != null) _bot = false; // from here on the keys and the mouse play
        _scripted = play != "" || _shotPath != null;
        if (play != "") _ = Run(play);

        static Vector3 Place(string value)
        {
            var p = value.Split(',');
            return new Vector3(float.Parse(p[0]), float.Parse(p[1]), float.Parse(p[2]));
        }
    }

    // ---- single pictures ----

    private void PressKeys()
    {
        if (_shotPath != null && _frames % 5 == 4 && _press.TryDequeue(out var pressed))
            Input.ParseInputEvent(new InputEventKey { Device = ScriptDevice, Keycode = pressed, Pressed = true });
    }

    private void ClickPoint()
    {
        if (_frames == ClickFrame && _click is { } button && _point is { } place)
            GetViewport().PushInput(new InputEventMouseButton { Device = ScriptDevice, ButtonIndex = button, Pressed = true, Position = _camera.UnprojectPosition(place) }, inLocalCoords: true);
    }

    private void TakePicture()
    {
        if (_shotPath == null || ++_frames != _shotFrame) return;
        GD.Print($"day {_game.Day} {SnowDayGame.FormatClock(_game.Clock)} phase {_game.Phase} dad {_game.Dad.Cell} energy {_game.Energy:0} money {_game.Money}");
        if (_click != null) GD.Print($"clicked {_pointer.Hit?.Cell}: moving {_game.Dad.Moving}, shovelling {_game.Dad.ShovelTarget}, \"{_said}\"");
        GetViewport().Picture().SavePng(_shotPath);
        GetTree().Quit();
    }

    // ---- what a hand does ----

    private async Task Run(string play)
    {
        Input.UseAccumulatedInput = false; // else a move of the real mouse is merged into one of the script's, and changes where it goes
        int code = 1;
        try
        {
            _hud.ShowIntro();
            if (play == "day") await PlayDay();
            else throw new ArgumentException($"There is no script '{play}'");
            GD.Print($"snow script '{play}': day {_game.Day}, money {_game.Money}, all as it should be");
            code = 0;
        }
        catch (Exception e)
        {
            GD.PrintErr($"snow script '{play}' FAILED: {e.Message}");
            await Shot("failed");
        }
        GetTree().Quit(code);
    }

    private static void Check(bool good, string wrong)
    {
        if (!good) throw new InvalidOperationException(wrong);
    }

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Until(string what, Func<bool> done, double seconds = 30)
    {
        ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000);
        while (!done())
        {
            if (Time.GetTicksMsec() > end) throw new TimeoutException($"waited too long for: {what} (Dad at {_game.Dad.Cell}, {_said})");
            await Frames(1);
        }
    }

    private async Task Press(Key key)
    {
        foreach (bool down in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Device = ScriptDevice, Keycode = key, Pressed = down });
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
        var button = GetTree().Root.FindChildren("*", "Button", owned: false).Cast<Button>().Single(b => (b.Text == text || b.Name == text) && b.IsVisibleInTree());
        await Click(button.GetGlobalRect().GetCenter());
    }

    /// <summary>A button at the bottom right.</summary>
    private async Task ClickAction(string name)
    {
        await Frames(3);
        await Click(_hud.FindChildren(name, "Control", owned: false).Cast<Control>().First(b => b.IsVisibleInTree()).GetGlobalRect().GetCenter());
    }

    /// <summary>Moves the view to a cell and looks for it with the mouse, past the banks in front, until the words offer what is wanted.</summary>
    private async Task PointAt(Int3 cell, string offer)
    {
        var place = new Vector3(cell.X + 0.5f, TopOfSnow(cell), cell.Z + 0.5f);
        _camera.CenterOn(place);
        await Until("the view", () => (_camera.Focus - place).Length() < 0.05f, 10);
        string seen = "";
        foreach (var (x, z) in new[] { (0f, 0f), (0.25f, 0.25f), (0.4f, 0.4f), (0.4f, 0f), (0f, 0.4f) })
        {
            await Point(_camera.UnprojectPosition(place + new Vector3(x, 0, z)));
            var meant = offer == "Walk here" ? _pointer.Standing(_game.Dad.WadeBonus) : _pointer.Hit?.Cell;
            if (meant is { } m && m.X == cell.X && m.Z == cell.Z && _hud.HintNow.StartsWith(offer, StringComparison.Ordinal)) return;
            seen += $"\n{meant}: {_hud.HintNow}";
        }
        throw new InvalidOperationException($"nowhere at {cell} the mouse offers \"{offer}\", but:{seen}");
    }

    private async Task Shot(string name)
    {
        if (_shots == null) return;
        Directory.CreateDirectory(_shots);
        await Frames(12);
        GetViewport().Picture().SavePng(Path.Combine(_shots, $"snow-{name}.png"));
    }

    // ---- a whole day ----

    private async Task PlayDay()
    {
        // The beginning, the menu and the help; the clock stands still behind all of them.
        double start = _game.Clock;
        await Frames(30);
        await Shot("intro");
        Check(_game.Clock == start, "the clock ran behind the first page");
        await ClickButton("Begin");
        Check(!_hud.SheetShown, "the first page did not go away");
        await Frames(20);
        Check(_game.Clock > start, "the clock does not run");
        await Press(Key.Escape);
        Check(_pause.Open, "Escape did not open the menu");
        double before = _game.Clock;
        await Shot("menu");
        await ClickButton("Settings");
        await ClickButton("Back");
        await Frames(20);
        Check(_game.Clock == before, "the clock ran behind the menu");
        await Press(Key.Escape);
        Check(!_pause.Open, "Escape did not close the menu");
        await ClickAction("Menu");
        await Press(Key.H); // as written beside its row
        Check(_hud.Shown == SnowHud.Page.Help && !_pause.Open, "H in the menu did not open the help");
        await Shot("help");
        await ClickButton("Go on");
        Check(!Covered, "the help did not go away");

        // Walk towards the door, dig out the first cell outside, step into it.
        var inside = _game.Level.FrontDoor + new Int3(0, 0, 2);
        var outside = _game.Level.FrontDoor + new Int3(0, 0, -1);
        await PointAt(inside, "Walk here");
        await Click(_mouse);
        await Until("Dad at the door", () => _game.Dad.Cell == inside && !_game.Dad.Moving);
        double energy = _game.Energy;
        await PointAt(outside, "Shovel this snow");
        await Click(_mouse);
        Check(_game.Dad.ShovelTarget == outside, $"a click on the snow gave no order: {_said}");
        await Until("the first scoop", () => _game.Dad.Shovelling);
        await Shot("shovelling");
        await Until("the snow at the door", () => _game.Dad.ShovelTarget == null, 60);
        Check(_game.Energy < energy, "shovelling cost nothing");
        // Snow slides back from the sides: once more, as long as it is too deep.
        for (int i = 0; i < 5 && TooDeep(outside); i++)
        {
            await PointAt(outside, "Shovel this snow");
            await Click(_mouse);
            await Until("the snow at the door again", () => _game.Dad.ShovelTarget == null, 60);
        }
        await PointAt(outside, "Walk here");
        await Click(_mouse);
        await Until("Dad outside", () => _game.Dad.Cell == outside && !_game.Dad.Moving);

        // The rest of the way is the bot's; the evening is played by clicks again.
        _bot = true;
        await Until("the evening", () => _game.Phase == Phase.DayEnd, 240);
        _bot = false;
        await Until("the evening page", () => _hud.Shown == SnowHud.Page.Evening, 5);
        Check(_game.Summary is { Bus: not null }, "the bot missed the bus");
        await Shot("evening");
        int money = _game.Money;
        await ClickButton("BuySalt");
        Check(_game.Salt == 1 && _game.Money == money - SnowDayGame.SaltCost, "the click bought no salt");
        await Press(Key.Key3);
        Check(_game.Salt == 2, "the key bought no salt");
        await Press(Key.Escape);
        await Press(Key.H);
        await Press(Key.Escape);
        await Frames(3);
        Check(_hud.Shown == SnowHud.Page.Evening, "the evening did not come back after the help");
        await Shot("shop");
        await ClickButton("Sleep");
        Check(_game.Day == 2 && _game.Phase == Phase.Morning && !_hud.SheetShown, "the next morning did not come");

        // The second morning: somebody asks for help, and there is salt.
        await ClickAction("Promise");
        Check(_game.Board.Jobs[0].State == JobState.Accepted, "the button promised nothing");
        await PointAt(inside, "Walk here");
        await Click(_mouse);
        await Until("Dad at the door again", () => _game.Dad.Cell == inside && !_game.Dad.Moving);
        await ClickAction("Salt");
        Check(_aiming, "the button took no salt");
        await Press(Key.Escape);
        Check(!_aiming && !_pause.Open && _game.Salt == 2, "Escape did not put the salt away");
        await Press(Key.T);
        await PointAt(outside, "Throw salt here");
        await Shot("salt");
        await Click(_mouse);
        Check(_game.Salt == 1 && !_aiming, $"the salt was not thrown: {_said}");
        await Shot("second-day");
    }
}
