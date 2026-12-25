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
    private BrigadeBot? _bot;
    private ulong? _seedAsked;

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

    private const ulong ScriptSeed = 3;

    /// <summary>
    /// <c>-- --play=good|lost|tour [--shots=folder] [--fast=n]</c> plays a call by clicks and quits, with 0 if all went as it should.
    /// Runs of this kind quick save to a file of their own, never to the player's; <c>--save=path</c> names another.
    /// <c>--bot=careful</c> has an automatic player play. <c>--shot=/path.png [--frames=n]</c> takes a picture and quits;
    /// <c>--measure=frames</c> says where the time of a frame goes; <c>--ahead=seconds</c> plays on before anything is drawn; <c>--floor=n --who=n --yaw= --pitch= --zoom= --look=x,y,z</c> set the view.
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
        _scripted = play != "" || _shotPath != null || _bot != null || _measure != null;
        if (_scripted) _savePath = ScriptSave;
        if (save != "") _savePath = save;
        if (play != "") _ = Run(play);
    }

    private void RunAutomation()
    {
        if (_shotPath == null || ++_frames != _shotFrame) return;
        GetViewport().GetTexture().GetImage().SavePng(_shotPath);
        GetTree().Quit();
    }

    private async Task Run(string play)
    {
        int code = 1;
        try
        {
            if (play == "good") await PlayWell();
            else if (play == "lost") await PlayToLose();
            else if (play == "tour") await PlayTour();
            else throw new ArgumentException($"There is no script '{play}'");
            GD.Print($"brigade script '{play}': {_game.Result}");
            code = 0;
        }
        catch (Exception e)
        {
            GD.PrintErr($"brigade script '{play}' FAILED: {e.Message}");
            await Shot("failed");
        }
        GetTree().Quit(code);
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

    private async Task Point(Vector2 at)
    {
        Input.ParseInputEvent(new InputEventMouseMotion { Device = ScriptDevice, Position = at, GlobalPosition = at });
        await Frames(2);
    }

    private async Task Click(Vector2 at, MouseButton which = MouseButton.Left)
    {
        await Point(at);
        foreach (bool pressed in new[] { true, false })
            Input.ParseInputEvent(new InputEventMouseButton { Device = ScriptDevice, ButtonIndex = which, Pressed = pressed, Position = at, GlobalPosition = at });
        await Frames(2);
    }

    /// <summary>Moves the view to a place, as a player would before clicking there.</summary>
    private async Task LookAt(Vector3 place)
    {
        _camera.CenterOn(place);
        for (int i = 0; i < 240 && (_camera.Focus - place).Length() > 0.05f; i++) await Frames(1);
        await Frames(2);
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
        await ShowFloorOf(thing.Cell);
        var size = thing.Size;
        var at = new Vector3(thing.Cell.X, thing.Cell.Y, thing.Cell.Z) + (thing.Placement != EntityPlacement.Face ? new Vector3(size.X / 2f, 0, size.Z / 2f)
            : thing.Axis == Axis.X ? new Vector3(0, 0, 0.5f) : thing.Axis == Axis.Z ? new Vector3(0.5f, 0, 0) : new Vector3(0.5f, 0, 0.5f));
        await LookAt(at);
        foreach (float up in new[] { 0.3f, 0.7f, 1.1f, 0.1f, 1.5f })
        foreach (float side in new[] { 0f, 0.25f, -0.25f })
        {
            var spot = _camera.UnprojectPosition(at + new Vector3(side, up, side));
            await Point(spot);
            if (PointedThing != thing || Best() is not { } best || !best.Label.Contains(offers, StringComparison.Ordinal)) continue;
            await Click(spot);
            return true;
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
                if (_pointer.Person?.Agent != person.Agent || Best() is not { WhyNot.IsNone: true }) continue;
                await Click(spot);
                return true;
            }
        }
        return false;
    }

    private async Task ClickGround(int who, Int3 cell, MouseButton button = MouseButton.Left)
    {
        await Press(Key.Key1 + who);
        await ShowFloorOf(cell);
        var place = new Vector3(cell.X + 0.5f, cell.Y, cell.Z + 0.5f);
        await LookAt(place);
        await Click(_camera.UnprojectPosition(place), button);
    }

    private async Task Shot(string name)
    {
        if (_shots == null) return;
        Directory.CreateDirectory(_shots);
        await Frames(8);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_shots, $"brigade-{name}.png"));
    }
}
