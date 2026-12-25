using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Sim;
using Temple;

// Runs without a hand on the mouse: single pictures, and the whole temple played by clicks and keys that are sent through the
// same path as the player's.
public partial class TrapsMain
{
    /// <summary>Marks the events a script makes, to tell them from the real mouse.</summary>
    private const int ScriptDevice = 77;

    private bool _scripted, _scriptLooks;
    private int _speed = 1, _frames, _shotFrame = 30;
    private string? _shotPath, _shots;

    /// <summary>
    /// `-- --play=through|hurt|turns [--shots=folder] [--fast=n]` plays by clicks and quits, with 0 if all went as it should:
    /// through the whole temple unhurt, into everything, or part of it turn by turn. Runs of this kind save to a file of their own, never to the player's.
    /// `--shot=/path.png [--frames=n]` takes a picture and quits; `--yaw= --pitch= --zoom= --look=x,y,z` set the view.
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
                case "--shot": _shotPath = value; break;
                case "--frames": _shotFrame = int.Parse(value); break;
                case "--yaw": _camera.Yaw = float.Parse(value); break;
                case "--pitch": _camera.Pitch = float.Parse(value); break;
                case "--zoom": _camera.SizeGoal = float.Parse(value); break;
                case "--look":
                    var at = value.Split(',').Select(float.Parse).ToArray();
                    _camera.CenterOn(new Vector3(at[0], at[1], at[2]));
                    break;
            }
        }
        _scripted = play != "" || _shotPath != null;
        if (_scripted) _savePath = ScriptSave;
        if (play != "") _ = Run(play);
    }

    private double _longest;

    private void RunAutomation()
    {
        _longest = Math.Max(_longest, GetProcessDeltaTime());
        if (_shotPath == null || ++_frames != _shotFrame) return;
        GetViewport().Picture().SavePng(_shotPath);
        GetTree().Quit();
    }

    private async Task Run(string play)
    {
        Input.UseAccumulatedInput = false; // else a move of the real mouse is merged into one of the script's, and changes where it goes
        int code = 1;
        _scriptLooks = true;
        try
        {
            await Frames(30);
            await (play switch
            {
                "through" => PlayThrough(),
                "hurt" => PlayHurt(),
                "turns" => PlayTurns(),
                _ => throw new ArgumentException($"There is no script '{play}'"),
            });
            GD.Print($"temple script '{play}': done after {_game.Sim.Tick / 60} s, {Engine.GetFramesPerSecond()} frames a second");
            code = 0;
        }
        catch (Exception e)
        {
            GD.PrintErr($"temple script '{play}' FAILED: {e.Message} ({string.Join(", ", _game.Party.Select(w => $"{w.Name} at {w.Agent.Cell}, {w.Hearts} hearts"))}; said last: {_hud.LastSaid})");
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
        while (_game.Sim.Tick < end) await Frames(1);
    }

    private async Task Until(string what, Func<bool> done, double seconds = 40)
    {
        long end = _game.Sim.Tick + (long)(seconds * 60);
        ulong stuck = Time.GetTicksMsec() + 120_000;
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

    private async Task ClickButton(string text)
    {
        await Frames(3);
        var button = GetTree().Root.FindChildren("*", "Button", owned: false).Cast<Button>().Single(b => b.Text == text && b.IsVisibleInTree());
        await Click(button.GetGlobalRect().GetCenter());
    }

    /// <summary>A button of the bar, by the name of its action, or a card of the party.</summary>
    private async Task ClickControl(Func<Control, bool> which)
    {
        await Frames(3);
        await Click(_hud.FindChildren("*", "Control", owned: false).Cast<Control>().Single(c => c.IsVisibleInTree() && which(c)).GetGlobalRect().GetCenter());
    }

    private async Task LookAt(Vector3 place, float? zoom = null)
    {
        if (zoom is { } size) _camera.SizeGoal = size;
        _camera.CenterOn(place);
        for (double left = 5; left > 0 && (_camera.Focus - place).Length() > 0.05f; left -= GetProcessDeltaTime()) await Frames(1);
        await Frames(2);
    }

    private static Vector3 Middle(int x, int z, float y = 3) => new(x + 0.5f, y, z + 0.5f);

    private async Task ClickGround(int x, int z)
    {
        await LookAt(Middle(x, z));
        await Click(_camera.UnprojectPosition(Middle(x, z)));
    }

    /// <summary>A walk by a click on the ground, to the end.</summary>
    private async Task Walk(int who, int x, int z)
    {
        await Press(Key.Key1 + who);
        await ClickGround(x, z);
        await Until($"{_game.Party[who].Name} at {x},{z}", () => _game.Party[who].Agent is { Moving: false } agent && agent.Cell.X == x && agent.Cell.Z == z);
    }

    /// <summary>Looks for a thing with the mouse until it lights up, and clicks if the hint offers what is meant.</summary>
    private async Task Use(int who, string name, string verb)
    {
        await Press(Key.Key1 + who);
        var thing = _game.Find(name) ?? throw new InvalidOperationException($"there is no {name}");
        var outer = _world.Entities.Outermost(thing);
        var at = new Vector3(outer.Cell.X, outer.Cell.Y, outer.Cell.Z) + (outer.Placement != EntityPlacement.Face ? new Vector3(outer.Size.X / 2f, 0, outer.Size.Z / 2f)
            : outer.Axis == Axis.X ? new Vector3(0, 0, 0.5f) : new Vector3(0.5f, 0, 0));
        await LookAt(at);
        foreach (float up in new[] { 0.02f, 0.5f, 0.9f, 1.2f, 0.25f, 0.7f })
        foreach (float side in new[] { 0f, 0.2f, -0.2f })
        {
            var spot = _camera.UnprojectPosition(at + new Vector3(side, up, side));
            await Point(spot);
            if (_pointer.Thing != outer) continue;
            if (Offers(outer) is not [var (first, action), ..] || action.Verb != verb || first.Index != who) throw new InvalidOperationException($"a click on {name} would not {verb}");
            await Click(spot);
            await Until($"{verb} {name}", () => _game.Party[who].Agent.InteractTarget == null);
            return;
        }
        throw new InvalidOperationException($"the mouse cannot find {name}");
    }

    private async Task Shot(string name)
    {
        GD.Print($"{name}: {Engine.GetFramesPerSecond()} frames a second, longest frame {_longest * 1000:0} ms since the last");
        _longest = 0;
        if (_shots == null) return;
        Directory.CreateDirectory(_shots);
        GetViewport().Picture().SavePng(Path.Combine(_shots, $"temple-{name}.png"));
    }

    /// <summary>Waits until the spikes have just gone back.</summary>
    private async Task SpikesGone()
    {
        var spikes = _game.Sim.Traps.Find("spikes")!;
        int fired = spikes.Fired;
        await Until("the spikes", () => spikes.Fired > fired);
        await Until("the spikes to go back", () => _game.Sim.Traps.Active.All(a => a.Trap != spikes));
    }

    private static void Expect(bool what, string otherwise)
    {
        if (!what) throw new InvalidOperationException(otherwise);
    }

    /// <summary>The first page, the menu and the help by mouse and keys, while the game stands still; and the bar and the cards.</summary>
    private async Task PlayPages()
    {
        _hud.ShowIntro();
        long before = _game.Sim.Tick;
        await Frames(10);
        await Shot("intro");
        await ClickButton("Begin");
        Expect(!Covered && _game.Sim.Tick <= before + 10, "the first page did not go away, or the game did not wait for it");

        await Press(Key.T);
        await Press(Key.Escape);
        Expect(!_aiming && !Covered, "Escape did not put the stone away first");
        await Press(Key.Escape);
        Expect(_pause.Open, "Escape did not open the menu");
        before = _game.Sim.Tick;
        await Frames(30);
        Expect(_game.Sim.Tick == before, "the game went on behind the menu");
        await Shot("menu");
        await ClickButton("Settings");
        await ClickButton("Back");
        await ClickButton("Help");
        Expect(_hud.SheetShown && !_pause.Open, "the menu did not open the help");
        await Frames(10);
        await Shot("help");
        await Press(Key.Escape);
        Expect(!Covered, "Escape did not close the help");
        await Press(Key.Escape);
        await Press(Key.H); // as written beside its row
        Expect(_hud.SheetShown && !_pause.Open, "H in the menu did not open the help");
        await ClickButton("Go on");
        await Press(Key.Escape);
        await Press(Key.Escape);
        Expect(!Covered, "Escape did not close the menu");
        await Ticks(2);

        await ClickControl(c => c.TooltipText.StartsWith("Both", StringComparison.Ordinal));
        Expect(_selected.Count == 2, "the card for both does not choose both");
        await ClickControl(c => c.TooltipText.StartsWith("Oren", StringComparison.Ordinal));
        Expect(_selected.SetEquals(new[] { 1 }), "the card does not choose Oren");
        await ClickControl(c => c.Name == "Throw");
        Expect(_aiming, "the button does not aim");
        await ClickControl(c => c.Name == "Throw");
        await ClickControl(c => c.Name == "Pause");
        before = _game.Sim.Tick;
        await Frames(30);
        await Shot("paused");
        Expect(_paused && _game.Sim.Tick == before, "the button does not pause");
        await Press(Key.P);
        await Press(Key.Key1);
    }

    // ---- whole runs ----

    /// <summary>Everything found, disarmed, set off from afar or outrun; out with the idol and nobody hurt.</summary>
    private async Task PlayThrough()
    {
        var sim = _game.Sim;
        await PlayPages();
        await Shot("start");
        await Walk(0, 4, 4);
        await Walk(0, 7, 4);
        await Walk(1, 7, 5);
        await LookAt(Middle(9, 5), 11);
        await Shot("hall-before");
        await Press(Key.Key1);
        await Press(Key.F);
        await Ticks(30);
        await Shot("hall-found");
        await Use(1, "hall_plate", VerbNames.Disarm);
        Expect(sim.Traps.Find("darts")!.State == TrapState.Disarmed, "the darts are not disarmed");

        // A stone at a jar.
        await Press(Key.Key1);
        await Press(Key.T);
        await Point(_camera.UnprojectPosition(Middle(13, 3, 3.3f)));
        await Ticks(4);
        await Shot("aiming-at-a-jar");
        Expect(_plan is { Path.Reaches: true }, "the throw at the jar does not get there");
        int jars = _world.Entities.All.Count(e => e.Def.Name == TempleGame.Jar);
        await Click(_mouse);
        await Until("the jar to break", () => _world.Entities.All.Count(e => e.Def.Name == TempleGame.Jar) < jars, 10);
        await Ticks(4);
        await Shot("jar-broken");

        for (int who = 0; who < 2; who++)
        {
            await Walk(who, 15, 4 + who);
            await LookAt(Middle(16, 4), 9);
            await Until("the spikes", () => sim.Traps.Active.Any());
            await Ticks(12);
            if (who == 0) await Shot("spikes");
            await SpikesGone();
            await Walk(who, 18, 4 + who);
        }

        await LookAt(Middle(18, 8), 16);
        await Press(Key.F5);
        await Press(Key.Key1);
        await Press(Key.F);
        await Ticks(20);
        await Shot("corridor-wire");
        await Walk(0, 20, 9);
        await SpikesGone();
        await Walk(1, 15, 5);
        await LookAt(Middle(18, 9), 13);
        await Press(Key.Key1);
        await Press(Key.T);
        await Point(_camera.UnprojectPosition(Middle(18, 10)));
        await Ticks(4);
        await Shot("aiming-at-the-wire");
        await Click(_mouse);
        await Until("the stone in the air", () => sim.Flights.Count > 0, 5);
        await Ticks(12);
        await Shot("stone-flying");
        await Until("the boulder", () => sim.Rolling.Count > 0, 10);
        await Until("the boulder half way", () => sim.Rolling.All.Any(r => r.Position.Z > 7), 10);
        await Shot("boulder-1");
        await Ticks(7);
        await Shot("boulder-2");
        await Ticks(7);
        await Shot("boulder-3");
        await LookAt(Middle(18, 15));
        await Until("the hole filled", () => sim.Rolling.Count == 0, 20);
        await Ticks(8);
        await Shot("hole-filled");

        await Walk(0, 24, 17);
        await LookAt(Middle(25, 17), 9);
        await Click(_camera.UnprojectPosition(Middle(27, 17)));
        await Until("the leap", () => _game.Party[0].Agent.InLeap is { Progress: > 0.4 }, 10);
        await Shot("leap");
        await Until("Ilka over there", () => _game.Party[0].Agent is { Moving: false });
        await Use(0, "bridge_lever", VerbNames.Toggle);
        await LookAt(Middle(27, 17), 10);
        await Until("the bridge", () => _world.IsFullSolid(new(25, 2, 17)), 10);
        await Ticks(10);
        await Shot("bridge");
        await SpikesGone();
        await Walk(1, 22, 17);
        await Walk(1, 29, 18);
        await LookAt(Middle(27, 15), 12);
        await Ticks(15);
        await Shot("slab-rising");
        await Until("the slab", () => _world.IsFullSolid(new(27, 6, 13)), 10);
        await Walk(0, 27, 12);
        await Use(0, "slab_lever", VerbNames.Toggle);
        await Walk(1, 32, 9);
        await Walk(0, 29, 9);
        await Press(Key.F);
        await LookAt(Middle(27, 9), 15);
        await Ticks(20);
        await Shot("idol");
        await Use(0, "idol", VerbNames.Take);
        await Until("the spring", () => _game.WallIsOut, 3);
        await LookAt(Middle(27, 13), 11);
        await Ticks(120);
        await Shot("sand");
        await LookAt(Middle(27, 10), 14);
        await Until("the wall half way", () => sim.Movers.Find("press")!.X > 26, 15);
        await Shot("wall-closing");
        await Use(1, "gate_lever", VerbNames.Toggle);
        await LookAt(Middle(32, 9), 12);
        await Ticks(30);
        await Shot("gate");
        await Press(Key.Key3);
        await ClickGround(36, 9);
        await Until("the end", () => _game.Won, 30);
        await Ticks(30);
        await Shot("won");
        Expect(_game.Party.All(w => w.Hearts == Explorer.MaxHearts), "somebody was hurt");
        ulong since = Time.GetTicksMsec();
        while (!_hud.EndShown && Time.GetTicksMsec() < since + 20_000) await Frames(1);
        await Frames(20);
        await Shot("end");
        Expect(_hud.EndShown, "nothing says that it is won");
        await Press(Key.Escape);
        await Press(Key.H);
        await Press(Key.Escape);
        await Frames(3);
        Expect(_hud.EndShown, "the last page did not come back after the help");
        await Press(Key.F9);
        Expect(!_game.Won && sim.Traps.Find("boulder")!.Fired == 0 && _game.Find("boulder") != null, "the quick save did not come back");
        await LookAt(Middle(18, 6), 16);
        await Ticks(20);
        await Shot("loaded");

        await Press(Key.Escape);
        await ClickButton("Start again");
        await ClickButton("Start again"); // it asks first
        Expect(_hud.SheetShown && _game.Sim.Tick < 5 && _game.Party[0].Agent.Cell.X < 6, "the menu does not start again");
        await Press(Key.Enter);
        await Ticks(60);
        await Press(Key.F8);
        Expect(!_hud.SheetShown && _pause.AsksToRestart, "F8 starts again without asking");
        await Press(Key.F8);
        Expect(_hud.SheetShown && _game.Sim.Tick < 5, "F8 twice does not start again");
    }

    /// <summary>Into everything there is.</summary>
    private async Task PlayHurt()
    {
        var sim = _game.Sim;
        await Walk(0, 4, 4);
        await Walk(0, 8, 4);
        await LookAt(Middle(10, 4), 10);
        await Click(_camera.UnprojectPosition(Middle(12, 4)));
        await Until("the darts", () => sim.Flights.Count > 0, 10);
        await Ticks(4);
        await Shot("darts-1");
        await Until("the darts of the other side", () => sim.Traps.Find("darts")!.State != TrapState.Acting && sim.Flights.Count > 0, 5);
        await Ticks(3);
        await Shot("darts-2");
        await Until("quiet", () => sim.Flights.Count == 0 && _game.Party[0].Agent is { Moving: false }, 10);
        Expect(_game.Party[0].Hearts < Explorer.MaxHearts, "no dart has hit");
        await Ticks(20);
        await Shot("darts-in-the-wall");

        await Walk(1, 15, 4);
        await Until("the spikes", () => sim.Traps.Active.Any());
        await ClickGround(18, 4);
        await Until("Oren in the spikes", () => _game.Party[1].Hearts < Explorer.MaxHearts, 10);
        await Shot("in-the-spikes");
        await Until("Oren behind them", () => _game.Party[1].Agent is { Moving: false, Cell.X: 18 });

        await LookAt(Middle(18, 9), 14);
        await Click(_camera.UnprojectPosition(Middle(18, 14)));
        await Until("the boulder", () => sim.Rolling.Count > 0, 15);
        await Until("the boulder behind Oren", () => sim.Rolling.All.Any(r => r.Position.Z > 8) || _game.Party[1].Down, 10);
        await Shot("chase");
        // A load in the middle of it shows the same.
        await Press(Key.F5);
        await Press(Key.F9);
        await Ticks(3);
        await Shot("chase-loaded");
        await Until("the boulder at rest", () => sim.Rolling.Count == 0, 20);
        await Ticks(30);
        await Shot("after-the-boulder");
        await Until("everybody up", () => _game.Party.All(w => !w.Down), 10);
    }

    /// <summary>Turn by turn: the prices, the aim, and the boulder that waits.</summary>
    private async Task PlayTurns()
    {
        var sim = _game.Sim;
        await Walk(0, 4, 4);
        await Walk(0, 7, 4);
        await Press(Key.F);
        await Walk(0, 13, 5); // round the plates
        Expect(sim.Traps.Find("darts")!.Fired == 0, "known plates are not walked round");
        await SpikesGone();
        await Walk(0, 18, 5);
        await Press(Key.M);
        await Until("Ilka's turn", () => _turns.Waiting == _game.Party[0].Agent, 10);
        await LookAt(Middle(18, 9), 14);
        await Point(_camera.UnprojectPosition(Middle(18, 9)));
        await Ticks(10);
        await Shot("turns-route");
        await Press(Key.F);
        await Ticks(10);
        await Shot("turns-found");
        await Press(Key.Escape);
        await Frames(10);
        await Shot("turns-menu");
        await Press(Key.Escape);
        await Press(Key.T);
        await Point(_camera.UnprojectPosition(Middle(18, 10)));
        await Ticks(5);
        await Shot("turns-aiming");
        await Click(_mouse);
        await Until("the throw", () => !sim.ActionInProgress && sim.Traps.Find("boulder")!.Fired == 1, 15);
        for (int i = 0; i < 20 && sim.Rolling.All.All(r => r.Position.Z < 4); i++)
        {
            await Until("a turn", () => _turns.Waiting != null, 20);
            var here = sim.ActiveAgent!.Cell;
            if (sim.ActiveAgent == _game.Party[0].Agent && here.Z < 9)
            {
                await ClickGround(here.X, here.Z + 1);
                await Until("the step", () => !sim.ActionInProgress, 20);
            }
            else await Press(Key.Enter);
        }
        await Until("a turn", () => _turns.Waiting != null, 20);
        await LookAt(Middle(18, 7), 14);
        var before = sim.Rolling.All.Select(r => r.Position).ToArray();
        await Shot("turns-boulder-waits");
        await Frames(60);
        Expect(before.Length > 0 && before.SequenceEqual(sim.Rolling.All.Select(r => r.Position)), "the boulder does not wait");
        await Press(Key.M);
        await Until("the boulder at rest", () => sim.Rolling.Count == 0, 20);
    }
}
