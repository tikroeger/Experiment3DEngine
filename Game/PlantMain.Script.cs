using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Sim;

// Runs without a hand on the mouse: single pictures, and a whole plant built by clicks and keys that go the same way as the player's.
public partial class PlantMain
{
    /// <summary>Marks the events a script makes, to tell them from the real mouse.</summary>
    private const int ScriptDevice = 77;

    private bool _scripted;
    private int _frames, _shotFrame = 40;
    private string? _shotPath, _shots;

    /// <summary>
    /// `-- --play=screens|build|tour|trouble|tasks|hands|beginner [--shots=folder]` (or `--play=remote`, see PlantMain.Remote.cs) plays by itself and quits, with 0 if all went as it should: goes through the sheets, the menu and the buttons, builds and starts the small plant, looks around in the finished one,
    /// lets things go wrong, or has everything on the lists of what is worth trying done, by the key for it (tasks) or as a player would (hands). Runs of this kind save to a file of their own. Wherever a picture is due, it is also checked that no panel covers another. `--shot=/path.png [--frames=n]` takes a picture and quits.
    /// `--tell` prints the state of every machine and pipe.
    /// `--finished` begins with the finished plant; `--ahead=seconds` runs on before anything is drawn; `--yaw= --pitch= --zoom= --look=x,y,z` set the view.
    /// </summary>
    private void ReadArguments()
    {
        string play = "";
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            string value = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : "";
            float Number() => float.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            switch (arg.Split('=')[0])
            {
                case "--play": play = value; break;
                case "--shots": _shots = value; break;
                case "--remote": _remote = value; break;
                case "--shot": _shotPath = value; break;
                case "--frames": _shotFrame = int.Parse(value); break;
                case "--ahead": _site.Run(Number()); break;
                case "--tell":
                    _camera.ForceUpdateTransform();
                    foreach (var e in _sim.Entities.All)
                        if (e.Def.Name == "box") GD.Print($"box {e.Get(InstrumentKeys.Name).AsText} on the screen at {_camera.UnprojectPosition(Middle(e))}");
                    Tell();
                    break;
                case "--yaw": _camera.Yaw = Number(); break;
                case "--pitch": _camera.Pitch = Number(); break;
                case "--zoom": _camera.SizeGoal = _camera.Size = Number(); break;
                case "--look":
                    var p = value.Split(',').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    _camera.Target = new Vector3(p[0], p[1], p[2]);
                    break;
            }
        }
        _scripted = play != "" || _shotPath != null;
        if (_scripted) _savePath = ScriptSave;
        if (play != "") _ = Run(play);
    }

    /// <summary>Prints the state of every machine and pipe.</summary>
    private void Tell()
    {
        foreach (var m in _sim.Machines.All)
            GD.Print($"{m.Entity?.Def.Name} {m.Entity?.Cell} {m.Status} {m.For} cycles={m.Node?.LastCycles}/{m.Node?.Def.MaxCycles} open={m.Node?.Opening} runs={m.RunsDone} reads={(m.Gauge is { } g ? _sim.Networks.Read(g) : 0)}");
        foreach (var net in _sim.Networks.Networks)
            if (_sim.Networks.TryGetState(net.Id, out var s)) GD.Print($"net {net.Id} {_sim.Networks.Catalog.Kinds[net.Kind].Name} {s.Pressure / 100.0:0.0} bar {s.Celsius} C level {s.Level} speed {s.Speed} wear {s.Wear}");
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
            await Frames(20);
            if (play == "screens") await PlayScreens();
            else if (play == "build") await PlayBuild();
            else if (play == "tour") await PlayTour();
            else if (play == "trouble") await PlayTrouble();
            else if (play == "tasks") await PlayTasks();
            else if (play == "hands") await PlayHands();
            else if (play == "remote") await PlayRemote();
            else if (play == "beginner") await PlayBeginner();
            else throw new ArgumentException($"There is no script '{play}'");
            GD.Print($"plant script '{play}': done");
            code = 0;
        }
        catch (Exception e)
        {
            GD.PrintErr($"plant script '{play}' FAILED: {e}");
            await Shot("failed");
        }
        GetTree().Quit(code);
    }

    // ---- what a hand does ----

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Seconds(double seconds)
    {
        long end = _sim.Tick + (long)(seconds * 60);
        while (_sim.Tick < end) await Frames(1);
    }

    private async Task Until(string what, Func<bool> done, double seconds)
    {
        long end = _sim.Tick + (long)(seconds * 60);
        while (!done())
        {
            if (_sim.Tick > end) throw new TimeoutException($"waited too long for: {what}");
            await Frames(1);
        }
    }

    /// <summary>A key that is held: it comes again and again.</summary>
    private async Task Held(Key key)
    {
        for (int i = 0; i < 3; i++) Input.ParseInputEvent(new InputEventKey { Device = ScriptDevice, Keycode = key, Pressed = true, Echo = true });
        await Frames(2);
    }

    private async Task Key_(Key key)
    {
        foreach (bool pressed in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Device = ScriptDevice, Keycode = key, Pressed = pressed });
        await Frames(2);
    }

    /// <summary>Events come in pixels of the window, whatever the size of words.</summary>
    private Vector2 OnWindow(Vector2 at) => GetWindow().GetFinalTransform() * at;

    private async Task Move(Vector2 at)
    {
        Input.ParseInputEvent(new InputEventMouseMotion { Device = ScriptDevice, Position = OnWindow(at), GlobalPosition = OnWindow(at) });
        await Frames(2);
    }

    private async Task Click(Vector2 at, MouseButton which = MouseButton.Left)
    {
        await Move(at);
        foreach (bool pressed in new[] { true, false })
            Input.ParseInputEvent(new InputEventMouseButton { Device = ScriptDevice, ButtonIndex = which, Pressed = pressed, Position = OnWindow(at), GlobalPosition = OnWindow(at) });
        await Frames(2);
    }

    private async Task LookAt(Vector3 place, float zoom = 0)
    {
        _camera.CenterOn(place);
        if (zoom > 0) _camera.SizeGoal = zoom;
        for (double left = 5; left > 0 && ((_camera.Focus - place).Length() > 0.03f || Mathf.Abs(_camera.Size - _camera.SizeGoal) > 0.03f); left -= GetProcessDeltaTime()) await Frames(1);
        await Frames(2);
    }

    private async Task Shot(string name)
    {
        await Frames(12);
        Apart(name);
        if (_shots == null) return;
        GetViewport().Picture().SavePng($"{_shots}/{name}.png");
    }

    /// <summary>No panel covers another or is cut off by the edge.</summary>
    private void Apart(string when)
    {
        var room = new Rect2(Vector2.Zero, GetViewport().GetVisibleRect().Size);
        var panels = _hud.Panels().ToList();
        for (int i = 0; i < panels.Count; i++)
        {
            if (!room.Encloses(panels[i].At)) throw new InvalidOperationException($"{when}: '{panels[i].Name}' is cut off, {panels[i].At} in {room}");
            for (int j = 0; j < i; j++)
                if (panels[i].At.Intersects(panels[j].At)) throw new InvalidOperationException($"{when}: '{panels[i].Name}' {panels[i].At} covers '{panels[j].Name}' {panels[j].At}");
        }
    }

    private async Task ClickButton(string text)
    {
        await Frames(3);
        var button = GetTree().Root.FindChildren("*", "Button", owned: false).Cast<Button>().Single(b => b.Text == text && b.IsVisibleInTree());
        await Click(button.GetGlobalRect().GetCenter());
    }

    /// <summary>One of the buttons with a picture, bottom right or beside the clock.</summary>
    private async Task ClickAction(string name)
    {
        await Frames(3);
        await Click(((Control)_hud.FindChild(name, owned: false)).GetGlobalRect().GetCenter());
    }

    /// <summary>Chooses a piece as a player does: a click on its group, then on the piece.</summary>
    private async Task Pick(string name)
    {
        await Click(_hud.TabOf(name).GetCenter());
        await Frames(2);
        await Click(_hud.PlaceOf(name).GetCenter());
        if ((_cursor.Tool == BuildTool.Build ? _cursor.Def!.Name : "") != name) throw new InvalidOperationException($"A click on '{name}' in the list chose {_cursor.Def?.Name}");
    }

    /// <summary>Brings the cursor over a cell, on its level.</summary>
    private async Task Over(Int3 cell)
    {
        var seen = _camera.UnprojectPosition(new Vector3(cell.X + 0.5f, cell.Y, cell.Z + 0.5f));
        var room = GetViewport().GetVisibleRect().Size;
        if (seen.X < PlantHud.ListWidth + 20 || seen.Y < 100 || seen.X > room.X - 80 || seen.Y > room.Y - 110) await LookAt(new Vector3(cell.X + 0.5f, 1, cell.Z + 0.5f));
        await Move(_camera.UnprojectPosition(new Vector3(cell.X + 0.5f, cell.Y, cell.Z + 0.5f)));
        for (int i = 0; i < 40 && _cursor.Level != cell.Y; i++) await Key_((_cursor.Level ?? int.MaxValue) > cell.Y ? Key.G : Key.T);
        await Move(_camera.UnprojectPosition(new Vector3(cell.X + 0.5f, cell.Y, cell.Z + 0.5f)));
        if (_cursor.Cell != cell) throw new InvalidOperationException($"The mouse is on {_cursor.Cell}, not on {cell}");
    }

    private async Task BuildStep(PlantSite.Step step, string? shot = null)
    {
        await Pick(step.Def);
        for (int i = 0; i < 4 && _cursor.Quarters != step.Turn; i++) await Key_(Key.R);
        var first = step.Corners[0] + _cursor.Hold(step.Def, step.Turn);
        var goal = new Vector3(first.X + 0.5f, 1, first.Z + 0.5f);
        if ((_camera.Focus - goal).Length() > 4) await LookAt(goal);
        bool line = _sim.Building.DefOf(step.Def)!.Form is BuildForm.Pipe or BuildForm.Belt;
        for (int i = 0; i < step.Corners.Length; i++)
        {
            var cell = i == 0 ? first : step.Corners[i];
            await Over(cell);
            if (i == step.Corners.Length - 1 && _cursor.Check is { Ok: false } not) throw new InvalidOperationException($"{step.Def} at {cell}: {not.First}");
            if (shot != null && i == step.Corners.Length - 1) await Shot(shot);
            await Click(_mouse);
            if (line && step.Corners.Length == 1) await Click(_mouse);
        }
        await Click(_mouse, MouseButton.Right);
        if (_cursor.Tool != BuildTool.None) await Click(_mouse, MouseButton.Right);
        foreach (var item in _site.ItemsOf(step))
            if (!_sim.Building.At(item.Cell).Any(t => t.Def.Thing == _sim.Building.DefOf(item.Def)!.Thing)) throw new InvalidOperationException($"{item} was not built");
    }

    /// <summary>Looks for a thing with the mouse until it is the one pointed at, and clicks.</summary>
    private async Task ClickThing(Entity e, MouseButton button = MouseButton.Left)
    {
        var middle = Middle(e);
        if ((_camera.Focus - middle).Length() > 4) await LookAt(new Vector3(middle.X, 1, middle.Z));
        foreach (float up in new[] { 0f, 0.25f, -0.25f, 0.4f, -0.4f })
            foreach (float side in new[] { 0f, 0.3f, -0.3f, 0.6f, -0.6f })
            {
                await Move(_camera.UnprojectPosition(middle + new Vector3(side, up, 0)));
                if (_things.Pick(_pointer.From, _pointer.Along) != e) continue;
                await Click(_mouse, button);
                return;
            }
        throw new InvalidOperationException($"The mouse does not find {e}");
    }

    private Entity At(PlantSite.Step step) => _sim.Entities.At(step.Corners[0]).First(e => e.Def.Name == step.Def);
    private Entity StepNamed(string name) => At(PlantSite.SmallPlant.First(s => s.Name == name));

    // ---- the scripts ----

    /// <summary>The sheets, the menu, and every button that is not used by the other scripts; and that the words fit where they stand.</summary>
    private async Task PlayScreens()
    {
        void Is(bool so, string what)
        {
            if (!so) throw new InvalidOperationException(what);
        }
        // A file that an earlier run has left, perhaps one of an earlier version.
        if (Godot.FileAccess.FileExists(_savePath))
        {
            var before = _site;
            await Key_(Key.F9);
            Is(_site != before, "The save of an earlier run does not load");
            GD.Print("the save of an earlier run loads");
        }
        BeginAnew(PlantSite.Empty());
        _hud.ShowIntro(_tasks, finished: false);
        await Shot("01-beginning");
        await Key_(Key.Enter);
        Is(!Covered, "Enter did not put the first sheet away");
        await Shot("02-play");

        // The menu: the clock stands still behind it.
        long tick = _sim.Tick;
        await Key_(Key.Escape);
        Is(_pause.Open, "Escape did not open the menu");
        await Frames(30);
        await Shot("03-menu");
        await ClickButton("Settings");
        await ClickButton("Back");
        await ClickButton("Help");
        Is(_hud.SheetShown && !_pause.Open, "The menu did not open the help");
        await Shot("04-help");
        await Key_(Key.Escape);
        await Key_(Key.P);
        await Key_(Key.H); // as written beside its row
        Is(_hud.SheetShown && !_pause.Open, "H in the menu did not open the help");
        await Key_(Key.Escape);
        await Key_(Key.Escape);
        Is(_pause.Open, "Escape did not open the menu again");
        await Frames(30);
        Is(_sim.Tick <= tick + 12, $"The yard went on behind the menu, {_sim.Tick - tick} steps");
        await Key_(Key.Escape);
        Is(!Covered, "Escape did not close the menu");
        tick = _sim.Tick;
        await Frames(30);
        Is(_sim.Tick > tick, "The yard does not go on after the menu");

        // Another yard is only begun if one says so.
        var site = _site;
        await Key_(Key.F8);
        await Shot("05-start-again");
        await Key_(Key.Escape);
        Is(_site == site && !Covered, "Escape on the question began another yard");

        // Speed and pause, by button and by key.
        foreach (var (name, key, speed) in new[] { ("Very fast", Key.Key3, 8), ("Fast", Key.Key2, 3), ("Normal", Key.Key1, 1) })
        {
            await ClickAction("Pause");
            Is(_paused, "The button does not pause");
            await ClickAction(name);
            Is(!_paused && _speed == speed, $"'{name}' gives speed {_speed}");
            _speed = 0;
            await Key_(key);
            Is(_speed == speed, $"{key} gives speed {_speed}");
        }

        // Every piece has its line, and it fits.
        float top = _hud.BuildPanel.Position.Y;
        foreach (string piece in _hud.Pieces)
        {
            await Pick(piece);
            await Frames(2);
            Is(_hud.PieceText.Split('\n') is { Length: > 1 } lines && lines[1].Length > 10, $"Nothing is said about {piece}");
            Is(Mathf.Abs(_hud.BuildPanel.Position.Y - top) < 1, $"The words about {piece} do not fit: the panel begins at {_hud.BuildPanel.Position.Y}, not {top}");
        }
        await Pick("turbine");
        await Move(new Vector2(900, 500));
        await Shot("06-turbine-in-hand");
        int quarters = _cursor.Quarters;
        await ClickAction("Turn");
        Is(_cursor.Quarters == (quarters + 1 & 3), "The button does not turn the piece");
        await ClickAction("Stop");
        Is(_cursor.Tool == BuildTool.None && !Covered, "The button does not put the piece away");
        await ClickAction("Take down");
        Is(_cursor.Tool == BuildTool.TakeDown, "The button does not take down");
        await Key_(Key.Escape);
        await ClickAction("Menu");
        Is(_pause.Open, "The button does not open the menu");
        await Key_(Key.Escape);

        // What cannot be paid.
        int has = (int)_sim.Building.Funds!.Has(0, PlantSite.Money);
        _sim.Building.Funds.Take(0, PlantSite.Money, has - 10);
        await Click(_hud.TabOf("engine").GetCenter());
        await Move(_hud.PlaceOf("engine").GetCenter());
        await Seconds(0.5);
        Is(_hud.PieceText.Contains("not enough"), "Nothing says that there is too little iron for an engine");
        await Shot("07-too-dear");

        // The words of every step in both yards, one by one and all together.
        foreach (bool finished in new[] { false, true })
        {
            if (finished)
            {
                await Key_(Key.F7);
                await ClickButton("Finished plant");
                await Frames(3);
                Is(_site != site && !Covered, "The button did not begin the finished plant");
            }
            for (int i = 0; i < _tasks.All.Count; i++)
            {
                await Key_(Key.O);
                await Shot($"08-steps-{(finished ? "finished" : "empty")}");
                await ClickButton($"{i + 1}  {_tasks.All[i].Title}");
                Is(_task == i && !_hud.AllTasks, $"A click did not choose step {i + 1}");
                await Shot($"09-step-{(finished ? "finished" : "empty")}-{i + 1}");
            }
        }

        // The longest that is said about a machine, and its menu by the button.
        foreach (string type in new[] { "boiler", "engine", "condenser", "lathe", "regulator" })
        {
            await ClickThing(First(type));
            await Move(new Vector2(900, 900));
            await Seconds(0.5);
            await Shot($"10-about-{type}");
            _selected = null;
            _cursor.Cancel();
        }
        await ClickThing(First("lathe"));
        await Seconds(0.5);
        await ClickButton("What can be done ...");
        Is(_menu.Visible, "The button does not open the menu of the lathe");
        _menu.Hide();
        _selected = null;

        // With large words there is less room.
        foreach (float words in UiSettings.TextSizes.Where(w => w > 1))
        {
            GetWindow().ContentScaleFactor = words;
            _selected = First("boiler");
            await Seconds(0.5);
            await Shot($"11-words-{words * 10:0}");
        }
        GetWindow().ContentScaleFactor = 1;
        _selected = null;
    }

    /// <summary>Builds the small plant out of nothing, by clicks alone, and gets it going.</summary>
    private async Task PlayBuild()
    {
        if (_sim.Entities.All.Any(e => e.Def.Name == "firebox")) Begin(PlantSite.Empty());
        await LookAt(new Vector3(14, 1, 20), 15);
        await Shot("01-empty-yard");
        int n = 0;
        foreach (var step in PlantSite.SmallPlant)
        {
            n++;
            string? shot = n switch { 1 => "02-first-preview", 6 => "03-pipe-line", 7 => "04-engine-preview", 12 => "05-condenser-preview", 15 => "06-long-line", 27 => "07-gauge", _ => null };
            await BuildStep(step, shot);
        }
        // Something that does not fit, and why.
        await Pick("turbine");
        await Over(PlantSite.SmallPlant[6].Corners[0]);
        await Shot("08-no-room");
        GD.Print($"no room: {_cursor.Text}");
        if (!_cursor.Text.Contains("40 iron") || !_cursor.Text.Contains("is there already")) throw new InvalidOperationException("The cursor does not say the price and what is in the way");
        await Click(_mouse, MouseButton.Right);
        await LookAt(new Vector3(15, 1, 20), 17);
        await Shot("09-built");

        int i = 0;
        foreach (var rule in PlantSite.Rules)
        {
            var regulator = _sim.Entities.At(rule.At).First(e => e.Def.Name == PlantMachines.Regulator);
            await ClickThing(regulator);
            if (_cursor.Tool != BuildTool.Point) throw new InvalidOperationException("A click on a regulator should ask what to point it at");
            await ClickThing(StepNamed(rule.Gauge));
            if (i++ == 0)
            {
                await Move(_camera.UnprojectPosition(Middle(StepNamed(rule.Sets))));
                await Shot("10-pointing");
            }
            await ClickThing(StepNamed(rule.Sets));
            if (_cursor.Tool != BuildTool.None) throw new InvalidOperationException($"The regulator for {rule.Sets} still wants something");
            _sim.Machines.Regulate(regulator, rule.Target, rule.Band);
        }
        _sim.Crew.Add(_site.World.EntityDefs["ash"], 0, StepNamed("pan"), _site.Named("ashes"), 3, keep: true);
        _sim.Crew.Add(_site.World.EntityDefs["part"], 0, StepNamed("lathe"), _site.Named("store"), 1, keep: true);
        _cursor.ChooseHaul(_site.Named("depot"), PlantSite.Money);
        await ClickThing(StepNamed("lathe"));
        if (_sim.Crew.Hauls.Count != 3) throw new InvalidOperationException("The haul to the lathe was not taken");

        await LookAt(new Vector3(13, 1, 19), 13);
        _selected = null;
        await Seconds(12);
        await Shot("11-coal-on-the-belt");
        await Key_(Key.Key3);
        var gauge = StepNamed("boiler");
        await Until("4.5 bar", () => _sim.Machines.Of(gauge)?.Gauge is { } g && _sim.Networks.Read(g) >= 450, 200);
        await Key_(Key.Key1);
        await Shot("12-steam-up");
        var valve = StepNamed("main");
        for (int turn = 0; turn < 4; turn++)
        {
            Order(valve, PlantHands.OpenMore);
            int before = _sim.Machines.Of(valve)!.Node!.Opening;
            await Until("the foreman at the main valve", () => _sim.Machines.Of(valve)!.Node!.Opening > before, 40);
        }
        await LookAt(new Vector3(17, 1, 19.5f), 13);
        await Until("the first part", () => _sim.Machines.Ledger(_site.World.EntityDefs["part"]).Made > 0, 90);
        await Shot("13-running");
        await LookAt(new Vector3(14, 1, 20), 17);
        await Seconds(20);
        await Shot("14-all-of-it");
    }

    /// <summary>Looks at the finished plant from near and from all sides; takes a part away and puts it back; saves and loads.</summary>
    private async Task PlayTour()
    {
        if (!_sim.Entities.All.Any(e => e.Def.Name == "firebox")) Begin(PlantSite.Finished());
        await Move(new Vector2(1500, 500));
        await LookAt(new Vector3(14, 1, 20), 17);
        await Shot("20-finished");
        await LookAt(new Vector3(10.5f, 1.5f, 18), 7);
        await Shot("21-boiler");
        await LookAt(new Vector3(16.5f, 1, 18.5f), 7);
        await Shot("22-engine");
        await LookAt(new Vector3(6.5f, 1, 18), 7);
        await Shot("23-belt");
        await LookAt(new Vector3(20, 1, 18), 8);
        await Seconds(4);
        await Shot("24-lathe");
        foreach (float yaw in new[] { 305f, 35f, 125f })
        {
            _camera.Yaw = yaw;
            await LookAt(new Vector3(15, 1, 20), 15);
            await Shot($"25-yaw-{yaw:0}");
        }
        _camera.Yaw = 215;
        await LookAt(new Vector3(12, 1, 19), 12);
        await Move(_camera.UnprojectPosition(Middle(_site.Named("engine"))));
        await Shot("26-ends-of-the-engine");
        await ClickThing(_sim.Entities.At(PlantSite.Rules[0].At).First(e => e.Def.Name == PlantMachines.Regulator));
        await Shot("27-links");
        _selected = null;

        await Key_(Key.K);
        var drawn = new Int3(23, 1, 20);
        await LookAt(new Vector3(20, 1, 20), 12);
        await Move(_camera.UnprojectPosition(Middle(_site.Named("lathe"))));
        await Shot("28-take-down");
        int things = _sim.Entities.All.Count();
        await ClickThing(_site.Named("lathe"));
        if (_sim.Entities.All.Count(e => e.Def.Name == "lathe") != 0) throw new InvalidOperationException("The lathe is still there");
        await Key_(Key.U);
        if (_sim.Entities.All.Count(e => e.Def.Name == "lathe") != 1) throw new InvalidOperationException("Undo did not bring the lathe back");
        await Key_(Key.Escape);

        long tick = _sim.Tick;
        await Key_(Key.F5);
        await Seconds(5);
        await Key_(Key.F9);
        if (_sim.Tick > tick + 60) throw new InvalidOperationException("The load did not go back");
        await LookAt(new Vector3(14, 1, 20), 17);
        await Shot("29-after-a-load");
    }

    /// <summary>Has everything on the list done, by its key, in both yards, and waits until each has come about.</summary>
    private async Task PlayTasks()
    {
        foreach (bool finished in new[] { true, false })
        {
            await Key_(finished ? Key.F7 : Key.F8);
            await Key_(Key.Enter);
            await Seconds(1);
            await Shot(finished ? "40-finished-list" : "41-empty-list");
            for (int i = 0; i < _tasks.All.Count; i++)
            {
                int which = i;
                if (_tasks.IsDone(i)) continue;
                await Key_(Key.Key1);
                await Key_(Key.N);
                await Seconds(3);
                await Shot($"42-{(finished ? "finished" : "empty")}-{i + 1}");
                await Key_(Key.Key2);
                long from = _sim.Tick;
                await Until(_tasks.All[i].Title, () => _tasks.IsDone(which), 200);
                GD.Print($"{_tasks.All[i].Title}: {(_sim.Tick - from) / 60 + 3} s");
                // The main valve is opened again for what comes next.
                if (finished && i == 0) _sim.Machines.Of(_site.Named("main"))!.Node!.Opening = PlantSite.Open;
            }
            await Key_(Key.Key1);
            await Seconds(2);
            await Shot(finished ? "43-ruin" : "44-first-plant");
        }
        await Key_(Key.Key3);
        await Seconds(300);
        if (_tasks.IsRuin || !_sim.Machines.Of(_site.Named("generator"))!.Runs) throw new InvalidOperationException("The first plant does not go on by itself");
    }

    /// <summary>Opens the menu of a thing with the right button and takes the line that begins like this.</summary>
    private async Task Menu(Entity e, string label, string? shot = null)
    {
        await ClickThing(e, MouseButton.Right);
        await Frames(3);
        if (shot != null) await Shot(shot);
        int line = Enumerable.Range(0, _menu.ItemCount).FirstOrDefault(i => _menu.GetItemText(i).StartsWith(label, StringComparison.Ordinal), -1);
        if (!_menu.Visible || line < 0) throw new InvalidOperationException($"The menu of {e.Def.Name} has no line '{label}': {string.Join(", ", Enumerable.Range(0, _menu.ItemCount).Select(_menu.GetItemText))}");
        _menu.Hide();
        _menu.EmitSignal(PopupMenu.SignalName.IndexPressed, line);
        await Frames(3);
    }

    private Entity First(string type) => _sim.Entities.All.First(e => e.Def.Name == type);

    /// <summary>All that the two lists propose, done with mouse and keys as their words say.</summary>
    private async Task PlayHands()
    {
        async Task Came(int which, double seconds)
        {
            await Until(_tasks.All[which].Title, () => _tasks.IsDone(which), seconds);
            GD.Print($"by hand: {_tasks.All[which].Title}");
        }
        await Key_(Key.F7);
        await Key_(Key.Enter);
        var yard = _site;
        await Held(Key.F7);
        if (_site != yard || Covered || _sim.Building.UndoCount(0) != 0) throw new InvalidOperationException("A key that is held is pressed many times, or the finished plant can be undone");
        await Seconds(1);
        await Menu(First("steam_valve"), "Shut it at once", "50-menu");
        await Came(0, 60);
        await Menu(First("steam_valve"), "Open it at once");
        await BuildStep(new PlantSite.Step("whistle", new Int3[] { new(10, 3, 18) }));
        await Menu(First("whistle"), "Open it at once");
        await Came(1, 20);
        await Menu(First("whistle"), "Shut it at once");
        await BuildStep(new PlantSite.Step("lathe", new Int3[] { new(19, 1, 16) }), "51-second-lathe");
        await Menu(_site.Named("depot"), "Have iron brought");
        await ClickThing(_sim.Entities.At(new(19, 1, 16)).First(e => e.Def.Name == "lathe"));
        await Came(2, 90);
        await Menu(First("firebox"), "Open it at once");
        await Came(3, 90);
        await Menu(First("steam_valve"), "Shut it at once");
        await Key_(Key.K);
        await ClickThing(First("safety_valve"));
        await Key_(Key.Escape);
        await Came(4, 120);
        await Seconds(8);
        await Shot("53-wreck");
        GD.Print("broken: " + string.Join(", ", _sim.Machines.All.Where(m => m.Broken).Select(m => m.Entity?.Def.Name)));
        await PointAtWrecks();
        await Menu(First("boiler"), "Mend it");

        await Key_(Key.F8);
        await Key_(Key.Enter);
        await Seconds(1);
        await DrawBelts();
        foreach (var step in PlantTasks.First[0]) await BuildStep(step);
        await Came(0, 5);
        foreach (var step in PlantTasks.First[1]) await BuildStep(step);
        await Came(1, 60);
        await Menu(_site.Named("coal"), "Have coal brought");
        await ClickThing(First("firebox"));
        await Came(2, 60);
        foreach (var step in PlantTasks.First[3]) await BuildStep(step);
        await Menu(First("steam_valve"), "Open it at once");
        foreach (var step in PlantTasks.First[4]) await BuildStep(step);
        await Menu(_site.Named("depot"), "Have iron brought");
        await ClickThing(First("lathe"));
        await Menu(First("lathe"), "Have part brought");
        await LookAt(new Vector3(20, 1, 18), 17);
        await ClickThing(_site.Named("store"));
        foreach (var step in PlantTasks.First[5]) await BuildStep(step);
        await Came(3, 200);
        await Came(4, 60);
        await Until("3 bar", () => _sim.Machines.Of(First("pressure_gauge"))?.Gauge is { } g && _sim.Networks.Read(g) >= 300, 60);
        await ClickThing(First(PlantMachines.Regulator));
        await ClickThing(First("pressure_gauge"));
        await ClickThing(First("firebox"));
        await Came(5, 5);
        await Shot("52-by-hand");
        await Key_(Key.Key3);
        await Seconds(300);
        if (_tasks.IsRuin || !_sim.Machines.Of(First("open_engine"))!.Runs)
        {
            Tell();
            throw new InvalidOperationException("What was built by hand does not go on by itself");
        }
    }

    /// <summary>The mouse goes over something sooty and away again: the soot is there all the while.</summary>
    private async Task PointAtWrecks()
    {
        foreach (var e in _sim.Machines.All.Where(m => m.Broken && m.Def?.Vessel != "boiler").Select(m => m.Entity!).ToList())
        {
            var shapes = _things.NodeOf(e.Id)!.FindChildren("*", "MeshInstance3D", owned: false).OfType<MeshInstance3D>().Where(s => s.MaterialOverlay != null).ToList();
            var soot = shapes.Select(s => s.MaterialOverlay).ToList();
            if (shapes.Count == 0) throw new InvalidOperationException($"There is no soot on {e}");
            _things.Highlight = e.Id;
            if (shapes.All(s => s.MaterialOverlay == soot[0])) throw new InvalidOperationException($"{e} gets no outline");
            _things.Highlight = null;
            if (!shapes.Select(s => s.MaterialOverlay).SequenceEqual(soot)) throw new InvalidOperationException($"Pointing at {e} wipes the soot off");
        }
        await Frames(1);
    }

    /// <summary>Belts drawn on from click to click, one piece by itself, and taking down: what has to stay, and thinking better of it over a panel.</summary>
    private async Task DrawBelts()
    {
        await BuildStep(new PlantSite.Step("belt", new Int3[] { new(18, 1, 8), new(21, 1, 8), new(21, 1, 11) }));
        await BuildStep(new PlantSite.Step("belt", new Int3[] { new(24, 1, 8) }, 3));
        _sim.Belts.TryGet(new(21, 1, 8), out var corner);
        _sim.Belts.TryGet(new(24, 1, 8), out var single);
        if ((corner.Rotation, single.Rotation) != (2, 3)) throw new InvalidOperationException($"The corner runs {corner.Rotation}, the single piece {single.Rotation}");

        await Key_(Key.K);
        await ClickThing(_site.Named("depot"));
        _site.Named("depot");
        // The end of the belt comes to lie behind the list; the button goes down beside it and up over it.
        var end = new Vector3(21.5f, 1.2f, 11.5f);
        await LookAt(end, 13);
        var seen = _camera.UnprojectPosition(end);
        var off = (seen - _hud.BuildPanel.GetCenter()) * _camera.Size / GetViewport().GetVisibleRect().Size.Y;
        // Up in the picture is farther away on the ground, and the more so the flatter one looks.
        var away = _camera.GlobalBasis.Y with { Y = 0 };
        await LookAt(end + _camera.GlobalBasis.X * off.X - away / away.LengthSquared() * off.Y);
        seen = _camera.UnprojectPosition(end);
        if (!_hud.BuildPanel.Grow(-20).HasPoint(seen)) throw new InvalidOperationException($"The belt is at {seen}, not behind the list");
        await Move(new Vector2(PlantHud.ListWidth + 200, seen.Y));
        foreach (bool pressed in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventMouseButton { Device = ScriptDevice, ButtonIndex = MouseButton.Left, Pressed = pressed, Position = OnWindow(_mouse), GlobalPosition = OnWindow(_mouse) });
            await Frames(2);
            if (pressed) await Move(seen);
        }
        if (!_sim.Belts.TryGet(new(21, 1, 11), out _)) throw new InvalidOperationException("Letting go over the list took down what is behind it");
        await Key_(Key.Escape);
        for (int i = 0; i < 4; i++) await Key_(Key.U);
        if (_sim.Belts.PieceCount != 0) throw new InvalidOperationException("The belts were not undone");
    }

    /// <summary>What it looks like when things go wrong: the safety valve blows, a pipe bursts, a boiler goes up.</summary>
    private async Task PlayTrouble()
    {
        if (!_sim.Entities.All.Any(e => e.Def.Name == "firebox")) Begin(PlantSite.Finished());
        await Move(new Vector2(1500, 500));
        await LookAt(new Vector3(12, 1.5f, 18.5f), 11);
        var fire = _site.Named("fire");
        foreach (var rule in PlantSite.Rules) _sim.Machines.Switch(_sim.Entities.At(rule.At).First(e => e.Def.Name == PlantMachines.Regulator), false);
        _sim.Machines.Of(fire)!.Node!.Opening = PlantSite.Open;
        _sim.Machines.Of(_site.Named("main"))!.Node!.Opening = 0;
        var gauge = _sim.Machines.Of(_site.Named("boiler"))!;
        await Until("the safety valve", () => _sim.Networks.Nodes.Any(v => v.Blowing), 200);
        await Seconds(1);
        await Shot("30-safety-valve");
        _sim.Machines.Of(_site.Named("main"))!.Node!.Opening = PlantSite.Open;
        await Seconds(3);
        ushort steam = _sim.Networks.Catalog.KindId("steam_pipe");
        _sim.Networks.DestroySegment(new Int3(13, 1, 18), steam);
        await Frames(10);
        await Shot("31-burst-pipe");
        await Seconds(2);
        await Shot("32-leak");
        var valve = _sim.Entities.All.First(e => e.Def.Name == "safety_valve");
        _sim.Building.TakeDown(new[] { _sim.Building.ThingOf(valve)! });
        _sim.Machines.Of(_site.Named("main"))!.Node!.Opening = 0;
        _sim.Machines.Of(_site.Named("feed"))!.Node!.Opening = 0;
        _sim.Machines.Of(_site.Named("fill"))!.Node!.Opening = 0;
        await Key_(Key.Key2);
        await Until("the boiler", () => _sim.Networks.StateAt(new Int3(10, 2, 18), _sim.Networks.Catalog.KindId("boiler")) is { Creaking: true }, 400);
        await Seconds(1);
        if (!_hud.Warns) throw new InvalidOperationException("Nothing warns of the boiler that is about to blow");
        await Shot("33-creaking");
        bool up = false;
        _sim.Networks.Alarm += a => up |= a.What == NetworkAlarmKind.Burst;
        await Until("the bang", () => up, 400);
        await Key_(Key.Key1);
        await Frames(3);
        await Shot("34-bang");
        await Frames(12);
        await Shot("34-bang-b");
        await Seconds(0.8);
        await Shot("34-bang-c");
        await Seconds(1.5);
        await Shot("35-after-it");
        await Seconds(12);
        await Shot("36-burns-on");
        var plates = _sim.Entities.All.Count(e => e.Def.Name == PlantSite.Plate);
        if (plates < 4) throw new InvalidOperationException($"Only {plates} plates of the boiler lie about");
        if (_sim.Entities.All.Any(e => e.Def.Name is "pressure_gauge" or "water_glass")) throw new InvalidOperationException("A gauge hangs at the torn boiler, unharmed");
        // All that stays is there after a load as well.
        QuickSave();
        QuickLoad();
        if (!_tasks.IsRuin || !_tasks.IsDone(4)) throw new InvalidOperationException("After a load the boiler is whole, or what was tried is forgotten");
        await Seconds(1);
        await Shot("37-after-a-load");
        _ = gauge;
    }
}
