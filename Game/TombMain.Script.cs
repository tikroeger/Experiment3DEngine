using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Sim;
using Tomb;

// Runs without a hand on the mouse: single pictures, the bot at play, and a day played by clicks that are sent through the same path
// as the player's.
public partial class TombMain
{
    /// <summary>Marks the events a script makes, to tell them from the real mouse.</summary>
    private const int ScriptDevice = 77;

    private bool _scripted, _scriptLooks;
    private int _speed = 1;
    private string? _shots;
    private TombBot? _bot;

    /// <summary>
    /// `-- --bot=careful|everything|greedy|careless [--fast=n]` lets the bot play for one to watch.
    /// `-- --play=pictures|clicks [--shots=folder] [--fast=n]` plays and quits, with 0 if all went as it should: pictures goes to
    /// every room and into every trap, clicks plays a day with the mouse. Such runs save to a file of their own.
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
                case "--bot": _bot = BotOf(value); break;
            }
        }
        _scripted = play != "" || _bot != null;
        if (_scripted) _savePath = ScriptSave;
        if (play != "") _ = Run(play);
    }

    private static TombBot BotOf(string name) => name switch
    {
        "careful" => TombBot.Careful(), "everything" => TombBot.Everything(), "greedy" => TombBot.Greedy(), "careless" => TombBot.Careless(),
        _ => throw new ArgumentException($"There is no bot '{name}'"),
    };

    private double _longest;

    private void RunAutomation() => _longest = Math.Max(_longest, GetProcessDeltaTime());

    private async Task Run(string play)
    {
        Input.UseAccumulatedInput = false; // else a move of the real mouse is merged into one of the script's, and changes where it goes
        int code = 1;
        _scriptLooks = true;
        try
        {
            // Without a window Godot makes do with one of 64 by 64, and clicks would land elsewhere.
            if (DisplayServer.GetName() == "headless") GetWindow().Size = new Vector2I(1600, 1000);
            await Frames(30);
            await (play switch
            {
                "pictures" => PlayPictures(),
                "clicks" => PlayClicks(),
                _ => throw new ArgumentException($"There is no script '{play}'"),
            });
            GD.Print($"tomb script '{play}': done after {_game.Seconds:0} s, {Engine.GetFramesPerSecond()} frames a second");
            code = 0;
        }
        catch (Exception e)
        {
            GD.PrintErr($"tomb script '{play}' FAILED: {e.Message} ({string.Join(", ", _game.Party.Select(w => $"{w.Name} at {w.Agent.Cell}, {w.Hearts} hearts"))}; said last: {_hud.LastSaid})\n{e.StackTrace}");
            await Shot("failed");
        }
        GetTree().Quit(code);
    }

    // ---- what a hand does ----

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>Lets the game go on by some ticks, however few pictures the machine draws meanwhile.</summary>
    private async Task Ticks(int n)
    {
        long end = _game.Sim.Tick + n;
        while (_game.Sim.Tick < end && !_game.Over) await Frames(1);
    }

    private async Task Until(string what, Func<bool> done, double seconds = 25)
    {
        long end = _game.Sim.Tick + (long)(seconds * 60);
        ulong stuck = Time.GetTicksMsec() + (ulong)Math.Max(20_000, seconds * 2000);
        while (!done())
        {
            if (_game.Sim.Tick > end || Time.GetTicksMsec() > stuck) throw new TimeoutException($"waited too long for: {what}");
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

    /// <summary>Clicks a button of a sheet or the menu by its words.</summary>
    private async Task ClickButton(string text)
    {
        await Frames(3);
        var button = GetTree().Root.FindChildren("*", "Button", owned: false).Cast<Button>().Single(b => b.Text == text && b.IsVisibleInTree());
        await Click(button.GetGlobalRect().GetCenter());
        await Frames(3);
    }

    /// <summary>Clicks one of the buttons at the bottom right, counted from the left.</summary>
    private async Task ClickAction(int which)
    {
        var bar = (Control)_hud.FindChild("ActionBar", owned: false);
        await Click(bar.GetChild<Control>(which).GetGlobalRect().GetCenter());
    }

    /// <summary>The sheets, the menu and the buttons do what they say, and time stands still behind them.</summary>
    private async Task TryTheScreen()
    {
        _hud.ShowIntro();
        await Frames(3);
        double before = _game.Seconds;
        await Shot("intro");
        await ClickButton("Begin");
        Expect(!Covered, "the intro did not go away");
        await Press(Key.H);
        await Shot("help");
        await Press(Key.Escape);
        await Press(Key.Escape);
        await Shot("menu");
        await ClickButton("Settings");
        await ClickButton("Back");
        await ClickButton("Help");
        Expect(_hud.SheetShown && !_pause.Open, "Help in the menu did not open the help");
        await ClickButton("Go on");
        Expect(!Covered, "the menu did not go away");
        Expect(_game.Seconds < before + 0.5 * _speed, "the day went on behind the menu");
        await ClickAction(0);
        Expect(_selected.Count == 2, "the button does not choose both");
        await ClickAction(1);
        Expect(_game.Party.All(w => w.Running), "the button does not make them run");
        await Press(Key.R);
        Expect(!_game.Party.Any(w => w.Running), "R does not make them walk again");
        var day = _game;
        await Until("something to lose", () => _game.Seconds > 1.5, 10);
        await Press(Key.F8);
        Expect(_game == day && _pause.AsksToRestart, "F8 begins again without asking");
        await Press(Key.F8);
        Expect(_game != day && _hud.SheetShown, "F8 twice does not begin again");
        await ClickButton("Begin");
    }

    /// <summary>The last page: it comes back after the help, tells of a save that cannot be loaded, and begins again at one key.</summary>
    private async Task TryTheEnd()
    {
        Expect(_hud.EndShown, "nothing says that it is won");
        await Press(Key.Escape);
        await ClickButton("Help");
        Expect(_hud.SheetShown && !_hud.EndShown, "no help at the end");
        await ClickButton("Go on");
        Expect(_hud.EndShown, "the last page did not come back after the help");
        using (var file = Godot.FileAccess.Open(ScriptSave, Godot.FileAccess.ModeFlags.Write)) file.StoreString("not a save");
        await ClickButton("Load the last save");
        await Shot("bad-save");
        Expect(_hud.EndShown && _hud.Says, "nobody sees why the save cannot be loaded");
        var day = _game;
        await Press(Key.F8);
        Expect(_game != day && !_game.Over && _hud.SheetShown, "F8 at the end does not begin again");
    }

    private async Task LookAt(int x, int z, float zoom = 14)
    {
        var place = Middle(x, z);
        _camera.SizeGoal = zoom;
        _camera.CenterOn(place);
        for (double left = 5; left > 0 && (_camera.Focus - place).Length() > 0.05f; left -= GetProcessDeltaTime()) await Frames(1);
        await Frames(12);
    }

    private static Vector3 Middle(int x, int z) => new(x + 0.5f, 1, z + 0.5f);

    private async Task Walk(int who, int x, int z)
    {
        await Press(Key.Key1 + who);
        await LookAt(x, z);
        await Click(_camera.UnprojectPosition(Middle(x, z)));
        await Until($"{_game.Party[who].Name} at {x},{z}", () => !_game.Party[who].Busy && _game.Party[who].Agent.Cell.X == x && _game.Party[who].Agent.Cell.Z == z);
    }

    /// <summary>Looks for a thing with the mouse until it lights up, and clicks if that would do what is meant.</summary>
    private async Task Use(int who, string name, string verb)
    {
        await Press(Key.Key1 + who);
        var outer = _world.Entities.Outermost(_game.Find(name));
        await LookAt(outer.Cell.X, outer.Cell.Z);
        var at = _things.NodeOf(outer.Id)!.Position;
        foreach (float up in new[] { 0.3f, 0.6f, 0.9f, 0.05f, 1.2f })
        foreach (float side in new[] { 0f, 0.2f, -0.2f })
        {
            var spot = _camera.UnprojectPosition(at + new Vector3(side, up, side));
            await Point(spot);
            if (_pointer.Thing != outer) continue;
            var first = Offers(outer).First(o => o.Who.Index == who).Action;
            if (first.Verb != verb || !first.Possible) throw new InvalidOperationException($"a click on {name} would {first.Verb} ({first.Refusal}), not {verb}");
            await Shot($"use-{name}");
            await Click(spot);
            await Until($"{verb} {name}", () => !_game.Party[who].Busy);
            return;
        }
        throw new InvalidOperationException($"the mouse cannot find {name}");
    }

    private async Task Shot(string name)
    {
        GD.Print($"{name}: {Engine.GetFramesPerSecond()} frames a second, longest frame {_longest * 1000:0} ms since the last");
        _longest = 0;
        if (_shots == null || DisplayServer.GetName() == "headless") return;
        Directory.CreateDirectory(_shots);
        GetViewport().Picture().SavePng(Path.Combine(_shots, $"tomb-{name}.png"));
    }

    private static void Expect(bool what, string otherwise)
    {
        if (!what) throw new InvalidOperationException(otherwise);
    }

    // ---- whole runs ----

    private void Put(int who, int x, int z) => _game.Sim.Teleport(_game.Party[who].Agent, new Int3(x, 1, z));

    /// <summary>Every room and every trap, for looking at them.</summary>
    private async Task PlayPictures()
    {
        await LookAt(21, 6, 17);
        await Shot("camp");
        _fog.FogOfWar = false;
        await LookAt(21, 24, 44);
        await Shot("whole");
        _fog.FogOfWar = true;
        foreach (var (name, x, z, zoom) in new[] { ("hall", 21, 14, 14f), ("store", 9, 14, 11f), ("sandroom", 33, 14, 11f), ("embalmers", 11, 28, 13f), ("burial", 21, 28, 16f), ("treasury", 32, 28, 13f) })
        {
            Put(0, x, z + 2);
            Put(1, x + 1, z + 3);
            await Ticks(40);
            await LookAt(x, z, zoom);
            await Shot(name);
        }
        Put(1, 21, 6);
        Put(0, 20, 20);
        await Ticks(30);
        await LookAt(15, 20, 13);
        await Shot("gallery");
        Put(0, 17, 20);
        await Until("a dart", () => _game.Sim.Flights.Count > 0, 5);
        await Ticks(2);
        await Shot("dart");
        Put(0, 35, 22);
        await LookAt(35, 26, 12);
        await Until("the first thorns", () => _game.Sim.Traps.Find("thorns1")!.Fired > 1, 10);
        await Ticks(12);
        await Shot("thorns");
        Put(0, 5, 26);
        _game.World.Entities.GiveTo(_game.Party[1].Agent, _game.Find("heart"));
        Put(1, 5, 27);
        await Ticks(20);
        await LookAt(6, 28, 11);
        await Shot("west-way");
        _game.Go(_game.Party[1], new Int3(5, 1, 30));
        await Until("the spikes", () => _game.Sim.Traps.Find("spikes")!.Fired > 0, 6);
        await Ticks(12);
        await Shot("spikes");
        await Until("the boulder", () => _game.Sim.Rolling.Count > 0, 6);
        Put(1, 12, 38);
        Put(0, 16, 37);
        _game.SetRunning(_game.Party[0], true);
        await Ticks(1);
        _game.Go(_game.Party[0], new Int3(6, 1, 37));
        await LookAt(15, 37, 14);
        await Until("the boulder near", () => _game.Find("boulder").Cell.X < 22, 20);
        await Shot("boulder");
        await Until("the boulder on the west way", () => _game.Find("boulder").Cell.Z < 32, 20);
        await LookAt(6, 29, 13);
        await Shot("boulder-north");
        Put(1, 33, 13);
        Put(0, 21, 6);
        await Ticks(30);
        Expect(_game.Order(_game.Party[1], _game.Sim.ActionOn(_game.Party[1].Agent, _game.Find("mask"), VerbNames.Take)), "the mask cannot be taken");
        await LookAt(33, 14, 11);
        await Until("the sand", () => _game.Sim.Traps.Find("sand")!.Fired > 0, 6);
        await Ticks(5 * 60);
        await Shot("sand-1");
        await Ticks(10 * 60);
        await Shot("sand-2");
        await Until("the end", () => _game.Over, 70);
        await Frames(10);
        await Shot("lost");
    }

    /// <summary>A careful day, played with the mouse alone, and a save in between.</summary>
    private async Task PlayClicks()
    {
        await Shot("start");
        await TryTheScreen();
        await Walk(0, 21, 12);
        await Walk(1, 15, 14);
        await Walk(1, 12, 14);
        await Use(1, "block", VerbNames.Take);
        await Use(0, "bag1", VerbNames.Take);
        // Down with it by a click on the card, and up again.
        await Click(new Vector2(40, GetViewport().GetVisibleRect().Size.Y - 2 * 130 + 88 + 12 - 8));
        Expect(_game.Party[0].Load == 0, "a click on the card does not put the sand down");
        await Use(0, "bag1", VerbNames.Take);
        await Use(1, "hall_plate", TombVerbs.Weigh);
        await Until("the gate", () => _game.Find("inner_gate").IsOpen, 5);
        await Walk(1, 21, 13);
        await Walk(1, 23, 6);
        await Walk(0, 21, 17);
        await Walk(0, 21, 20);
        await Walk(0, 13, 21);
        await Walk(0, 5, 21);
        await Walk(0, 5, 26);
        await Walk(0, 5, 34);
        await Press(Key.F5);
        await Walk(0, 5, 37);
        await Press(Key.F9);
        await Frames(10);
        Expect(_game.Party[0].Agent.Cell == new Int3(5, 1, 34), "the quick save did not come back");
        await Walk(0, 8, 37);
        await Walk(0, 20, 37);
        await Walk(0, 21, 33);
        await Use(0, "heart_stand", TombVerbs.Swap);
        Expect(_game.Find("heart").Placement == EntityPlacement.Held, "the Heart is not taken");
        await Walk(0, 20, 37);
        await Walk(0, 5, 37);
        await Walk(0, 5, 21);
        await Walk(0, 21, 20);
        await Walk(0, 21, 12);
        await Walk(0, 21, 6);
        await Until("the Heart aboard", () => _game.Aboard(_game.Find("heart")), 5);
        await Use(0, "camel", TombVerbs.Depart);
        await Until("the end", () => _game.Over, 10);
        await Frames(10);
        await Shot("won");
        Expect(_game.Result!.Won && _game.Wounds == 0, "the day did not go well");
        await TryTheEnd();
    }
}
