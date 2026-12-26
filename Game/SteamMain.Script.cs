using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Sim;
using Steam;

// Runs without a hand on the mouse: a day played by clicks that go the same way as the player's, pictures, and a bot to watch.
public partial class SteamMain
{
    /// <summary>Marks the events a script makes, to tell them from the real mouse.</summary>
    private const int ScriptDevice = Scripted.Device;

    private bool _scripted;
    private string? _shots;
    private string _play = "";
    private SteamBot? _bot;
    private int _fast = 1;
    private long _cared = -1000;

    /// <summary>
    /// `-- --play=clicks [--shots=folder] [--fast=n]` plays the first day and a morning with the mouse and quits, with 0 if all went as it should; every picture is also checked for panels
    /// that cover each other. `-- --bot=greedy|thrifty|cautious [--fast=n]` lets a bot play for one to watch. `--play=remote`: see SteamMain.Remote.cs. Such runs save to files of their own; `--slot=name` gives this
    /// run (or a player) files of that name, so that two at a time do not write into each other's. `--level=mill` goes straight to that one.
    /// </summary>
    private void ReadArguments()
    {
        string slot = "";
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            string value = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : "";
            switch (arg.Split('=')[0])
            {
                case "--play": _play = value; break;
                case "--shots": _shots = value; break;
                case "--slot": slot = string.Concat(value.Where(char.IsLetterOrDigit)); break;
                case "--level": (_level, _levelGiven) = ("steam-" + string.Concat(value.Where(char.IsLetterOrDigit)), true); break;
                case "--remote": _remote = value; break;
                case "--fast": _fast = int.Parse(value); break;
                case "--bot": _bot = new SteamBot(new[] { SteamBot.Greedy, SteamBot.Thrifty, SteamBot.Cautious }.First(p => p.Name == value)); break;
            }
        }
        if (_play == "clicks" && _fast == 1) _fast = 12; // it only waits that fast; what a hand does goes at the speed of the game
        _scripted = _play != "" || _bot != null;
        // Nobody plays without a screen either: whatever is only tried leaves the player's files alone.
        if ((_scripted || Ui.Scripted || DisplayServer.GetName() == "headless") && slot == "") slot = "script";
        _slot = slot;
        (_savePath, _journalPath) = PathsOf(_level);
        if (_remote != "") (_savePath, _journalPath) = ($"{_remote}/steam.save", $"{_remote}/journal.txt");
        if (_play != "") Callable.From(() => { _ = Run(); }).CallDeferred();
    }

    private void RunAutomation()
    {
        if (_bot == null) return;
        _speed = _fast;
        if (_pageShown && _game.Phase == SteamPhase.Night) NextDay();
    }

    private async Task Run()
    {
        Scripted.Begin();
        int code = 1;
        try
        {
            await Frames(20);
            if (_play == "clicks") await PlayClicks();
            else if (_play == "remote") await PlayRemote();
            else throw new ArgumentException($"There is no script '{_play}'");
            GD.Print($"steam script '{_play}': done");
            code = 0;
        }
        catch (Exception e)
        {
            GD.PrintErr($"steam script '{_play}' FAILED: {e}");
            await Picture("failed", check: false);
        }
        GetTree().Quit(code);
    }

    // ---- what a hand does ----

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>Waits for something of the game, as fast as asked for.</summary>
    private async Task Until(string what, Func<bool> done, double seconds)
    {
        long end = _sim.Tick + (long)(seconds * 60), before = -1;
        int still = 0;
        while (!done())
        {
            if (_sim.Tick == before && ++still > 3600) throw new TimeoutException($"nothing moves any more while waiting for: {what}; last said: {_hud.LastSaid}");
            if (_sim.Tick != before) (before, still) = (_sim.Tick, 0);
            if (_sim.Tick > end) throw new TimeoutException($"waited too long for: {what}; last said: {_hud.LastSaid}");
            _speed = _fast;
            await Frames(1);
        }
        _speed = 1;
        _words = 0;
        await Frames(3);
    }

    private async Task Press(Key key)
    {
        foreach (bool pressed in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Device = ScriptDevice, Keycode = key, Pressed = pressed });
        await Frames(3);
    }

    /// <summary>Events come in pixels of the window, whatever the size of words.</summary>
    private Vector2 OnWindow(Vector2 at) => GetWindow().GetFinalTransform() * at;

    private async Task MoveTo(Vector2 at)
    {
        Input.ParseInputEvent(new InputEventMouseMotion { Device = ScriptDevice, Position = OnWindow(at), GlobalPosition = OnWindow(at) });
        await Frames(2);
    }

    private async Task Click(Vector2 at)
    {
        await MoveTo(at);
        foreach (bool pressed in new[] { true, false })
            Input.ParseInputEvent(new InputEventMouseButton { Device = ScriptDevice, ButtonIndex = MouseButton.Left, Pressed = pressed, Position = OnWindow(at), GlobalPosition = OnWindow(at) });
        await Frames(3);
    }

    private async Task ClickButton(string text) => await Click(await ButtonAt(text));

    /// <summary>The middle of the button with this text.</summary>
    private async Task<Vector2> ButtonAt(string text)
    {
        await Frames(3);
        var found = GetTree().Root.FindChildren("*", "Button", owned: false).Cast<Button>().Where(b => b.Text == text && b.IsVisibleInTree()).ToList();
        if (found.Count == 0) throw new InvalidOperationException($"There is no button '{text}'");
        return found[0].GetGlobalRect().GetCenter();
    }

    private async Task Settle()
    {
        for (double left = 5; left > 0 && ((_camera.Focus - _camera.Target).Length() > 0.03f || Mathf.Abs(_camera.Size - _camera.SizeGoal) > 0.03f); left -= GetProcessDeltaTime()) await Frames(1);
        await Frames(3);
    }

    /// <summary>Looks for a machine with the mouse until it is the one pointed at, and clicks it.</summary>
    private async Task ClickThing(string name)
    {
        var e = _game.Find(name) ?? throw new InvalidOperationException($"There is no '{name}'");
        await Settle();
        foreach (float up in new[] { 0f, 0.25f, -0.25f, 0.4f, -0.4f, 0.7f })
            foreach (float side in new[] { 0f, 0.3f, -0.3f, 0.6f, -0.6f })
            {
                await MoveTo(_camera.UnprojectPosition(Middle(e) + new Vector3(side, up, 0)));
                if (_pointed != e) continue;
                await Click(_mouse);
                if (_selected != e) throw new InvalidOperationException($"A click on '{name}' did not choose it");
                return;
            }
        throw new InvalidOperationException($"The mouse does not find '{name}'");
    }

    private async Task Picture(string name, bool check = true)
    {
        await Frames(12);
        if (check) Apart(name);
        if (_shots == null || DisplayServer.GetName() == "headless") return;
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

    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException(what);
    }

    // ---- the script ----

    private async Task PlayClicks()
    {
        _hud.ShowIntro();
        await Picture("01-intro");
        await Press(Key.Enter);
        Check(!Covered, "Enter did not begin the game");
        await Press(Key.H);
        await Picture("02-help");
        await Press(Key.Escape);
        await ClickThing("boiler"); // the gauge: the first "Show me" points at it, and it has no buttons
        await Picture("02-gauge");
        await ClickThing("fire");
        await ClickButton("Shovel coal");
        Check(_game.CoalOn(_game.Find("fire")!) > SteamGame.ByHand, "no coal came on the grate");
        await ClickButton("Open");
        Check(_sim.Machines.Of(_game.Find("fire")!)!.Node!.Opening == 1000, "the damper is not open");
        await Picture("03-fire");
        await Until("steam", () => _game.Pressure > 125, 90);
        await ClickThing("main");
        await ClickButton("Open");
        await Until("the first coin", () => _game.Purse.Cents > 4000, 60);
        GD.Print($"first coin after {_sim.Tick / 60.0:0} s");
        await Until("somebody to hire", () => { KeepFire(); return _game.CanHire && _advice.Title == "Take on a stoker"; }, 120);
        await Picture("04-first-customer");
        await Press(Key.N); // at once: the card has just changed, so this does nothing
        for (double t = Time.GetTicksMsec(); Time.GetTicksMsec() - t < 700;) await Frames(1);
        await Press(Key.N);
        Check(_game.Workers.Count == 1, "nobody was hired");
        await Until("an offer", () => { KeepFire(); return _game.Customers.Any(_game.IsOffered); }, 120);
        await Picture("05-offer");
        await ClickButton("Sign");
        Check(_game.Customer("weavers").Signed, "the weavers did not sign");
        // Two with the same buttons, one right after the other: they act on the one that the panel names.
        await ClickThing("joinery");
        await Frames(3);
        await ClickThing("weavers");
        await ClickButton("Cut them off");
        Check(_game.Customer("weavers").CutOff && !_game.Customer("joinery").CutOff, "the button cut off somebody else than the panel names");
        await ClickButton("Let them on again");
        Check(!_game.Customer("weavers").CutOff, "the weavers were not let on again");
        await Until("money for the heater", () => { KeepFire(); return _game.Purse.Free >= _game.CostOf(_game.Set("heater")); }, 400);
        await ClickButton("Exhaust heater");
        await Settle();
        await Picture("06-chalk");
        for (int i = 0; i < 2; i++)
        {
            Check(_marks.Top != null, "nothing is chalked on the ground");
            await Click(_camera.UnprojectPosition(_marks.Top!.Value + Vector3.Down * 0.55f));
            await Until("the piece", () => !_game.IsWaiting(_game.Set("heater")), 20);
            await Frames(4);
        }
        Check(_game.IsBuilt(_game.Set("heater")), $"the heater is not whole; last said: {_hud.LastSaid}");
        await Picture("07-heater");
        await Press(Key.F5);
        long tick = _sim.Tick;
        await Until("a while", () => _sim.Tick > tick + 600, 20);
        await Press(Key.F9);
        Check(_sim.Tick < tick + 300 && _game.IsBuilt(_game.Set("heater")), "the save was not loaded");
        await Press(Key.C);
        await Picture("08-pieces");
        await Press(Key.C);
        await Press(Key.Key3);
        Check(_speed == 4, "3 does not make it fast");
        // A card that has only just come is not run past, and one that has stood is. The works stand still meanwhile, so that no other card comes between.
        await Until("a card with something to do", () => _advice is { Wants: true, Urgent: false } && _game.Advise(_marks.Shown).Title == _advice.Title, 700);
        (_paused, _advisedAt) = (true, Time.GetTicksMsec());
        _passed.Clear();
        await Press(Key.Key4);
        Check(_paused && _passed.Count == 0, $"4 ran past a card nobody can have read: {_advice.Title}");
        _advisedAt -= 2000;
        await Press(Key.Key4);
        Check(!_paused && _passed.Count == 1, $"4 does not run on past a card one has read: {_advice.Title}; last said: {_hud.LastSaid}");
        await Until("a card that stops it, or the evening", () => _speed == 1 || _pageShown, 60);
        Check(_pageShown || _advice.Wants || !IsPassed(_game.Advise()), $"it stopped for nothing: {_advice.Title}");
        await Press(Key.Key3);
        await Until("the evening", () => { KeepFire(); return _pageShown; }, 500);
        await Picture("09-page");
        var evening = _game;
        await Press(Key.F5);
        await Press(Key.F9);
        await Frames(3);
        Check(_game != evening && _pageShown && _hud.SheetShown && _game.Day == 1, "the save of the evening was not loaded with its page");
        await ClickButton("Next day");
        Check(_game.Day == 2 && _game.Phase == SteamPhase.Day, "the next day did not come");
        await Picture("10-morning");
        // Whoever goes on from a save and goes under begins this day again, and not the first one.
        await Until("some time", () => { FollowCard(); return _game.Clock.TimeOfDay > 7 * 3600; }, 60);
        await Press(Key.F5);
        BeginAnew(intro: false);
        await Press(Key.F9);
        BeginDayAgain();
        await Frames(3);
        Check(_game.Day == 2 && _game.Clock.TimeOfDay < 6 * 3600 + 600, $"the day begins again on day {_game.Day} at {_game.Clock.TimeText}");
        // The new engine, by the same clicks.
        await Press(Key.Key3);
        bool Enough() => _game.IsOpen(_game.Set("engine")) && _game.Purse.Free >= _game.CostOf(_game.Set("engine"));
        while (!Enough())
        {
            await Until("money for the engine", () => { FollowCard(); return Enough() || _pageShown; }, 700);
            if (_pageShown) await ClickButton(_game.Done ? "One more day" : "Next day");
            Check(_game.Day < 6, "no money for the engine in five days");
        }
        await ClickButton("New engine");
        await Settle();
        await Picture("11-engine-chalk");
        for (int i = 0; i < _game.Set("engine").Pieces.Length; i++)
        {
            Check(_marks.Top != null, "nothing is chalked for the engine");
            await Click(_camera.UnprojectPosition(_marks.Top!.Value + Vector3.Down * 0.55f));
            await Until("the piece", () => !_game.IsWaiting(_game.Set("engine")), 20);
            await Frames(4);
        }
        Check(_game.IsBuilt(_game.Set("engine")), $"the engine is not whole; last said: {_hud.LastSaid}");
        await Until("the new engine to turn", () => { FollowCard(); return _sim.Machines.Of(_game.Find("engine_2")!)!.Node!.LastCycles > 0; }, 60);
        await Picture("12-new-engine");
        // The other works, by the menu.
        int day = _game.Day;
        await Press(Key.F8);
        await Picture("13-works");
        await ClickButton("Stay here");
        Check(!Covered && _game.Day == day && _level == "steam-yard", "one cannot stay");
        await Press(Key.F8);
        await ClickButton("2. Monday morning");
        await Picture("14-mill");
        await ClickButton("Begin");
        Check(_level == "steam-mill" && _game.Customers.Count == 4 && !Covered, "the mill did not begin");
        await Picture("15-mill-begins");
        await Until("the shaft of the mill", () => { FollowCard(); return !_game.Clock.Paused; }, 200);
        await Press(Key.F5);
        await Picture("16-mill-runs");
    }

    /// <summary>A glance every four seconds of play, however many of them pass in a frame.</summary>
    private bool TimeToLook()
    {
        if (_game.Phase != SteamPhase.Day || Math.Abs(_sim.Tick - _cared) < 240) return false;
        _cared = _sim.Tick;
        return true;
    }

    /// <summary>Does whatever the card says, but buys nothing.</summary>
    private void FollowCard()
    {
        if (TimeToLook() && _game.Advise() is { Buys: null, Do: { } act }) act();
    }

    /// <summary>What a player does with the damper and the pump, through the same calls as their buttons.</summary>
    private void KeepFire()
    {
        if (!TimeToLook()) return;
        var advice = _game.Advise();
        if (advice.Title is "Coal on the fire" or "Too much steam" or "Open the damper" or "More water" or "Less water" or "Water!") advice.Do?.Invoke();
    }
}
