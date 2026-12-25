using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Sim;

// Runs without a hand on the mouse: single pictures, and everything the yard shows, by clicks and keys that go the same way as the player's.
public partial class HoistsMain
{
    /// <summary>Marks the events a script makes, to tell them from the real mouse.</summary>
    private const int ScriptDevice = 77;

    private bool _scripted;
    private int _frames, _shotFrame = 40;
    private string? _shotPath, _shots;

    /// <summary>
    /// `-- --play=baskets|coal|all [--shots=folder] [--fast=n]` plays by itself and quits, with 0 if all went as it should. Runs of this kind save to a file of
    /// their own. `--shot=/path.png [--frames=n]` takes a picture and quits; `--iron` shows it all in the look of the steam plant; `--yaw= --pitch= --zoom= --look=x,y,z` set the view.
    /// </summary>
    private void ReadArguments()
    {
        string play = "";
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            string value = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : "";
            float Number(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
            switch (arg.Split('=')[0])
            {
                case "--play": play = value; break;
                case "--shots": _shots = value; break;
                case "--fast": _speed = int.Parse(value); break;
                case "--shot": _shotPath = value; break;
                case "--frames": _shotFrame = int.Parse(value); break;
                case "--yaw": _camera.Yaw = Number(value); break;
                case "--pitch": _camera.Pitch = Number(value); break;
                case "--zoom": _camera.SizeGoal = _camera.Size = Number(value); break;
                case "--look":
                    var p = value.Split(',').Select(Number).ToArray();
                    _camera.Target = new Vector3(p[0], p[1], p[2]);
                    break;
            }
        }
        _scripted = play != "" || _shotPath != null;
        if (_scripted) _savePath = ScriptSave;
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
            if (play is not ("baskets" or "coal" or "all")) throw new ArgumentException($"There is no script '{play}'");
            await Frames(30);
            if (play != "coal") await PlayBaskets();
            if (play != "baskets") await PlayCoal();
            GD.Print($"hoists script '{play}': done after {_sim.Tick / 60} s");
            code = 0;
        }
        catch (Exception e)
        {
            GD.PrintErr($"hoists script '{play}' FAILED: {e.Message} ({string.Join(", ", _sim.Agents.Select(a => $"{a.Name} at {a.Cell}"))}; {string.Join(", ", _sim.Hoists.All.Select(h => $"{h.Name} at {h.Mover.Y:0.00}: {_sim.Hoists.StateOf(h)}"))}; said: {_said})");
            await Shot("failed");
        }
        GetTree().Quit(code);
    }

    // ---- what a hand does ----

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Ticks(int n)
    {
        long end = _sim.Tick + n;
        while (_sim.Tick < end) await Frames(1);
    }

    private async Task Until(string what, Func<bool> done, double seconds = 30)
    {
        long end = _sim.Tick + (long)(seconds * 60);
        while (!done())
        {
            if (_sim.Tick > end) throw new TimeoutException($"waited too long for: {what}");
            await Frames(1);
        }
    }

    private async Task Press(Key key)
    {
        foreach (bool pressed in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Device = ScriptDevice, Keycode = key, Pressed = pressed });
        await Frames(2);
    }

    private async Task ClickAt(Vector3 place)
    {
        var at = GetWindow().GetFinalTransform() * _camera.UnprojectPosition(place);
        Input.ParseInputEvent(new InputEventMouseMotion { Device = ScriptDevice, Position = at, GlobalPosition = at });
        await Frames(2);
        foreach (bool pressed in new[] { true, false })
            Input.ParseInputEvent(new InputEventMouseButton { Device = ScriptDevice, ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at });
        await Frames(2);
    }

    /// <summary>Chooses somebody by key and sends them to a cell by a click on its ground.</summary>
    private async Task Walk(int who, Int3 to, double seconds = 30)
    {
        await Press(Key.Key1 + who);
        await ClickAt(new Vector3(to.X + 0.5f, to.Y + 0.02f, to.Z + 0.5f));
        await Until($"{_sim.Agents[who].Name} at {to}", () => _sim.Agents[who] is { Moving: false } a && a.Cell == to, seconds);
    }

    private async Task Shot(string name)
    {
        if (_shots == null) return;
        Directory.CreateDirectory(_shots);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_shots, $"hoists-{name}.png"));
    }

    private static void Expect(bool what, string otherwise)
    {
        if (!what) throw new InvalidOperationException(otherwise);
    }

    // ---- whole runs ----

    /// <summary>Two go down in the one basket and pull the third up in the other; the brake holds them on the way, and a save there goes on.</summary>
    private async Task PlayBaskets()
    {
        await Shot("yard");
        await Walk(1, new(7, HoistsSite.Top, 3));
        await Walk(0, new(6, HoistsSite.Top, 2));
        await Walk(2, new(6, 1, 7));
        Expect(_sim.Hoists.StateOf(_site.Baskets) == HoistState.Braked && _site.Baskets.Mover.CurrentStop == "up", "the brake does not hold");
        await Shot("baskets-braked");
        await Press(Key.B);
        await Until("the baskets half way", () => _site.Baskets.Mover.Y < 3.6);
        await Shot("baskets-passing");
        await Press(Key.B);
        double at = _site.Baskets.Mover.Y;
        await Ticks(60);
        Expect(_site.Baskets.Mover.Y == at, "the brake does not hold them on the way");
        await Shot("baskets-held");
        await Press(Key.F5);
        await Press(Key.B);
        await Until("the left basket down", () => _site.Baskets.Mover.CurrentStop == "down");
        await Press(Key.F9);
        Expect(_said == "Loaded" && _site.Baskets.Braked && _site.Baskets.Mover.Y == at, "the save did not come back");
        await Frames(5);
        await Shot("baskets-loaded");
        await Press(Key.B);
        await Until("the left basket down after the load", () => _site.Baskets.Mover.CurrentStop == "down");
        Expect(_site.Baskets.Other!.CurrentStop == "up" && _sim.Agents[2].Cell.Y == HoistsSite.Top, "Cleo is not up");
        await Shot("baskets-changed-places");
        await Walk(2, new(9, HoistsSite.Top, 7));
        await Walk(0, new(4, 1, 2));
        await Walk(1, new(4, 1, 3));
        // The lever: Cleo puts the brake on by a click.
        await Press(Key.Key3);
        var lever = _sim.Entities.All.Single(e => e.Def.Name == HoistsSite.Lever);
        await ClickAt(new Vector3(lever.Cell.X - 0.1f, lever.Cell.Y + 0.9f, lever.Cell.Z + 0.5f));
        await Until("the brake on by the lever", () => _site.Baskets.Braked, 10);
    }

    /// <summary>The same load with and without a counterweight, somebody who takes the cage as a lift, and a shaft that comes to a stand on the way.</summary>
    private async Task PlayCoal()
    {
        await Until("the shaft at speed", () => _sim.Networks.Reading(_site.Motor, 0) >= 290);
        bool Both(string stop) => _site.Coal(false).Mover.CurrentStop == stop && _site.Coal(true).Mover.CurrentStop == stop;
        await Press(Key.C);
        await Until("the cages half way", () => _site.Coal(true).Mover.Y > 3.3);
        await Shot("coal-going-up");
        await Until("the coal up", () => Both("up"));
        await Ticks(60);
        long plain = _site.Used(false), balanced = _site.Used(true);
        GD.Print($"up with the coal: {plain} kJ without a counterweight, {balanced} kJ with one");
        Expect(balanced > 0 && plain > 2 * balanced, "the counterweight saves nothing");
        await Shot("coal-up");
        await Press(Key.C);
        await Until("the coal down", () => Both("down"));
        await Ticks(60);
        Expect(_site.Used(false) == plain && _site.Used(true) == balanced, "going down with the coal took power");

        // Somebody below is sent up there and takes the cage as a lift.
        int below = Array.FindIndex(_sim.Agents.ToArray(), a => a.Cell.Y == 1);
        await Walk(below, new(10, HoistsSite.Top, 13), 60);
        await Until("the coal on both at one level", () => _site.Coal(false).Mover.InGrid && _site.Coal(true).Mover.InGrid);
        if (!Both("down"))
        {
            foreach (var h in new[] { _site.Coal(false), _site.Coal(true) }) _sim.Movers.GoTo(h.Mover, "down");
            await Until("both down again", () => Both("down"));
        }

        await Press(Key.R);
        await Press(Key.C);
        await Until("the hoists to stand for want of power", () => new[] { false, true }.Any(b => _sim.Hoists.StateOf(_site.Coal(b)) == HoistState.NoPower), 60);
        await Ticks(120);
        var stand = _site.Coal(false).Mover.Y;
        Expect(stand > 1 && stand < HoistsSite.Top, $"the plain one stands at {stand}");
        await Ticks(120);
        Expect(_site.Coal(false).Mover.Y == stand, "it does not hold without power");
        await Shot("coal-without-power");
        await Press(Key.R);
        await Until("the coal up after all", () => Both("up"), 60);
        await Shot("coal-up-after-all");
    }
}
