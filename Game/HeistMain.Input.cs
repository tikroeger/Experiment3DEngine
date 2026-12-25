using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Heist;
using Sim;
using Sim.Ai;

// What the mouse points at, what a click there does, and the keys.
public partial class HeistMain
{
    private static Color WalkHere => Ui.Colours.Walk;
    private static Color ThrowHere => Ui.Colours.Aim;

    private Vector2 _mouse;
    private Pointer _pointer = null!;
    private Entity? _pointed => _pointer.Thing;
    private Agent? _pointedAgent => _pointer.Person?.Agent;
    private bool _aiming;
    private int _coneMode;
    private Int3? _heardAt;

    /// <summary>Whoever of the chosen comes first; the one the view follows.</summary>
    private CrewMember? Leader => _selected.Count == 0 ? null : _game.Crew[_selected.Min()];
    private IEnumerable<CrewMember> Chosens => _game.Crew.Where(c => _selected.Contains(c.Index) && !c.Caught);
    private bool Turns => _game.Sim.Mode == TimeMode.TurnBased;

    private void Select(int index)
    {
        if (_game.Crew[index].Caught) return;
        if (Turns)
        {
            _hud.Say("Turn by turn: everybody waits for their turn.");
            return;
        }
        _selected.Clear();
        _selected.Add(index);
        _otherFloor = _aiming = false;
    }

    private void SelectAll()
    {
        if (Turns) return;
        foreach (var who in _game.Free) _selected.Add(who.Index);
        _aiming = false;
    }

    private void ShowCones() => _sight.Cones = _coneMode switch { 0 => ConeMode.Hovered, 1 => ConeMode.All, _ => ConeMode.None };

    // ---- pointing ----

    private void UpdateHover()
    {
        bool idle = Covered || _menu.Visible || Pointer.OverControls(_layer, _mouse);
        if (idle) _pointer.Clear();
        else _pointer.Update(_camera, _mouse, things: !_aiming);
        _things.Highlight = _pointed?.Id;

        var goal = Goal();
        _cursor.Visible = false;
        // A coin can be thrown past people, or to their feet.
        bool ground = goal != null && (_aiming || _pointer.OnGround);
        _turns.PointAt(Turns && !_aiming && ground ? goal : null);
        if (ground && (_aiming || !Turns)) ShowCursor(goal!.Value, _aiming ? ThrowHere : WalkHere);
        ShowWhoHears(_aiming ? goal : null);
        _hud.Hint(idle ? "" : HintFor(goal), _mouse);
    }

    private void ShowCursor(Int3 cell, Color color)
    {
        _cursor.Visible = true;
        _cursor.Position = new Vector3(cell.X + 0.5f, Nav.FeetHeight(_world, cell), cell.Z + 0.5f);
        _cursor.Color = color;
    }

    /// <summary>The cell to stand in that the mouse points at.</summary>
    private Int3? Goal() => _pointer.Standing();

    /// <summary>While aiming: the floor on which a guard would hear the coin.</summary>
    private void ShowWhoHears(Int3? at)
    {
        if (at == _heardAt) return;
        _heardAt = at;
        if (at is not { } cell || Leader is not { } who || !_game.CanThrowTo(who, cell))
        {
            _heard.Clear();
            return;
        }
        var field = Sound.EmitSound(_world, cell, HeistGame.CoinLoudness);
        _heard.Show(field.Cells(1).Select(c => c.Item1 + Int3.Down).Where(c => Nav.IsStandable(_world, c, ignoreFill: true)));
    }

    // ---- what a click does ----

    /// <summary>What a click on a thing does: the first thing one of the chosen can do; or the reason why not.</summary>
    private (CrewMember Who, HeistAction Action)? Offer(Entity e)
    {
        (CrewMember, HeistAction)? refused = null;
        foreach (var who in Chosens.OrderBy(c => Far(c, e)))
        foreach (var action in _game.ActionsFor(who, e))
        {
            if (action.Possible) return (who, action);
            refused ??= (who, action);
        }
        return refused;
    }

    private static double Far(CrewMember who, Entity e) =>
        Math.Abs(who.Agent.X - e.Cell.X) + Math.Abs(who.Agent.Z - e.Cell.Z) + 4 * Math.Abs(who.Agent.Y - e.Cell.Y);

    private string HintFor(Int3? goal)
    {
        if (_aiming)
        {
            if (Leader is not { } thrower || goal is not { } spot) return "";
            return _game.CanThrowTo(thrower, spot) ? $"{thrower.Name}: throw a coin here\n{Ui.Tint(Ui.Colours.Dim, "Guards on the marked floor hear it and come to look")}" : Ui.Tint(Ui.Colours.Bad, "Too far to throw, or something is in the way");
        }
        if (_pointedAgent is { } agent)
        {
            if (_game.MemberOf(agent) is { } mate) return Turns ? $"{mate.Name}, {agent.ActionPoints} action points" : $"Choose {mate.Name}";
            return _game.Npcs.BrainOf(agent) is not { } brain ? "" : $"{HeistGame.TitleOf(agent)}: " + brain.Alert switch
            {
                _ when !brain.Enabled => Ui.Tint(Ui.Colours.Dim, "out of breath"),
                AlertLevel.Alert => Ui.Tint(Ui.Colours.Bad, "hunting"),
                AlertLevel.Suspicious => Ui.Tint(Ui.Colours.Warn, "suspicious"),
                _ => Ui.Tint(Ui.Colours.Good, "calm, on the rounds"),
            };
        }
        if (_pointed is not { } thing || Offer(thing) is not var (who, action)) return "";
        if (!action.Possible) return $"{HeistGame.Label(action.Target)}\n{Ui.Tint(Ui.Colours.Bad, action.WhyNot!)}";
        string name = $"[color=#{HeistProps.CrewColors[who.Index].ToHtml(false)}]{who.Name}[/color]: {action.Label}";
        var notes = new List<string>();
        if (Turns) notes.Add($"{action.Cost.ActionPoints} AP");
        else if (action.Cost.Seconds >= 1) notes.Add($"{action.Cost.Seconds:0.#} s");
        if (action.Note.Length > 0) notes.Add(action.Note);
        int more = Choices(thing).Count - 1;
        if (more > 0) notes.Add($"right click: {more} more");
        return notes.Count == 0 ? name : $"{name}\n{Ui.Tint(Ui.Colours.Dim, string.Join("  -  ", notes))}";
    }

    /// <summary>All that can be done to a thing: by the chosen, and by the others if they do it better.</summary>
    private List<(CrewMember Who, HeistAction Action)> Choices(Entity e)
    {
        var list = new List<(CrewMember Who, HeistAction Action)>();
        foreach (var who in _game.Free.OrderByDescending(c => _selected.Contains(c.Index)))
        {
            if (Turns && who.Agent != _game.Sim.ActiveAgent) continue;
            foreach (var action in _game.ActionsFor(who, e))
                if (action.Possible && !list.Any(o => o.Action.Label == action.Label && o.Action.Target == action.Target)) list.Add((who, action));
        }
        return list;
    }

    private void Do(CrewMember who, HeistAction action)
    {
        if (!action.Possible) _hud.Say($"{who.Name}: {action.WhyNot}.");
        else if (Turns && who.Agent != _game.Sim.ActiveAgent) _hud.Say("Wait for your turn.");
        else if (!_game.Order(who, action))
            _hud.Say(Turns ? $"{who.Name} cannot get there and do that with {who.Agent.ActionPoints} action points." : $"{who.Name} finds no way there.");
    }

    private void LeftClick()
    {
        if (_aiming)
        {
            if (Goal() is not { } spot || Leader is not { } thrower) return;
            if (_game.OrderThrow(thrower, spot)) _aiming = false;
            else _hud.Say(Turns && _game.CanThrowTo(thrower, spot) ? "Not enough action points for that." : "The coin cannot be thrown there.");
            return;
        }
        if (_game.MemberOf(_pointedAgent) is { } mate)
        {
            Select(mate.Index);
            return;
        }
        if (_pointed != null && Offer(_pointed) is var (who, action))
        {
            Do(who, action);
            return;
        }
        // Whoever clicks on a guard does not mean the floor behind them, and least of all wants to walk up to them.
        if (_pointedAgent != null || Goal() is not { } goal) return;
        if (Turns)
        {
            if (_turns.Waiting == null) _hud.Say("The guards are moving.");
            else if (_turns.Route == null) _hud.Say("No way there.");
            else if (!_turns.GoThere()) _hud.Say("Too far for this turn. Enter ends it.");
            return;
        }
        var group = Chosens.Select(c => c.Agent).ToList();
        if (_game.Sim.OrderGroupMove(group, goal) == 0) _hud.Say("No way there. Is a door locked?");
    }

    private void RightClick()
    {
        if (_aiming)
        {
            _aiming = false;
            return;
        }
        if (_pointed == null) return;
        _menu.Open(_mouse + new Vector2(4, 4), Choices(_pointed).Select<(CrewMember Who, HeistAction Action), (string, Action?)>(c =>
            ($"{c.Who.Name}: {c.Action.Label}{(Turns ? $" ({c.Action.Cost.ActionPoints} AP)" : "")}{(c.Action.Note.Length > 0 ? $"  -  {c.Action.Note}" : "")}",
            () => Chosen(c.Who, c.Action))));
    }

    private void Chosen(CrewMember who, HeistAction action)
    {
        // Things may have changed while the menu was open.
        if (_game.ActionsFor(who, action.Target).FirstOrDefault(a => a.Verb == action.Verb) is { } still) Do(who, still);
        else if (action.Target.Alive) Do(who, action);
    }

    // ---- events ----

    public override void _Input(InputEvent e)
    {
        // While a script plays, a hand on the real mouse must not get in its way.
        if (_scripted && e.Device != ScriptDevice)
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (e is InputEventMouse mouse) _mouse = mouse.Position;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false } key) KeyPressed(key);
        else if (e is InputEventMouseButton { Pressed: true, AltPressed: false } button)
        {
            if (button.ButtonIndex is not (MouseButton.Left or MouseButton.Right)) return;
            if (Covered) return; // its buttons answer
            UpdateHover(); // for exactly where the click was, not where the mouse was a frame ago
            if (button.ButtonIndex == MouseButton.Left) LeftClick();
            else RightClick();
        }
    }

    private void CloseSheet()
    {
        _hud.CloseSheet();
        if (_game.Seconds < 1) _hud.Say("The side door by the van is locked, but Odile can pick it: press 3, then click the door.");
    }

    private void KeyPressed(InputEventKey key)
    {
        if (_pause.KeyPressed(key.Keycode)) return;
        switch (key.Keycode)
        {
            case Key.F8 or Key.R when _game.Over || key.Keycode == Key.F8:
                _pause.AskRestart();
                return;
            case Key.F9:
                QuickLoad();
                return;
        }
        if (_game.Over && (_hud.EndShown || !_hud.SheetShown))
        {
            if (key.Keycode == Key.Escape) _pause.Pause();
            return;
        }
        if (_hud.SheetShown)
        {
            if (key.Keycode is Key.Enter or Key.KpEnter or Key.Space or Key.Escape or Key.H or Key.P) CloseSheet();
            return;
        }
        switch (key.Keycode)
        {
            case Key.Key1 or Key.Key2 or Key.Key3:
                Select((int)(key.Keycode - Key.Key1));
                break;
            case Key.Key4 or Key.Key0:
                SelectAll();
                break;
            case Key.C:
                Sneak();
                break;
            case Key.T:
                Aim();
                break;
            case Key.Escape:
                if (_aiming) _aiming = false;
                else _pause.Pause();
                break;
            case Key.Tab:
                _otherFloor = !_otherFloor;
                break;
            case Key.Space:
                _otherFloor = false;
                if (Leader is { } leader) _camera.CenterOn(FeetOf(leader.Agent));
                break;
            case Key.V:
                NextCones();
                break;
            case Key.O:
                _hud.GoalsOpen = !_hud.GoalsOpen;
                break;
            case Key.B:
                _highWalls = !_highWalls;
                break;
            case Key.G:
                MarkAll();
                break;
            case Key.Enter or Key.KpEnter:
                EndTurn(all: key.ShiftPressed);
                break;
            case Key.F5:
                QuickSave();
                break;
            case Key.H or Key.F1:
                _hud.ShowHelp();
                break;
            case Key.P:
                _pause.Pause();
                break;
        }
    }

    // ---- what keys and buttons do ----

    private GameAction[] Actions() => new GameAction[]
    {
        new("Sneak", "C", "footprints", "Slow, but guards hardly hear you.", Sneak) { On = () => Leader?.Sneaking == true },
        new("Coin", "T", "coins", "Throw a coin: guards who hear it come to look.", Aim)
        {
            On = () => _aiming, Possible = () => Leader is { } who && _game.CoinsOf(who).Any(), Count = () => Leader is { } who ? $"{_game.CoinsOf(who).Count()}" : "",
        },
        new("Guards", "V", "eye", "What guards see: the nearest guard, all of them, or none.", NextCones) { On = () => _coneMode != 2, NameNow = () => _coneMode switch { 0 => "One guard", 1 => "All guards", _ => "Guards" } },
        new("Marks", "G", "sparkles", "Mark everything on this floor that can be used.", MarkAll) { On = () => _allMarks },
        new("Upstairs", "Tab", "layers", "Look at the other floor.", () => _otherFloor = !_otherFloor) { NameNow = () => Upstairs ? "Go down" : "Go up", On = () => _otherFloor },
        new("Menu", "Esc", "menu", "Pause, save, load, help and settings.", () => _pause.Pause()),
        new("End all", "Shift Enter", "fast-forward", "End the turns of the whole crew for this round.", () => EndTurn(all: true)) { Shown = () => Turns, Possible = () => _turns.Waiting != null },
        new("End turn", "Enter", "skip-forward", "The next in the order takes their turn.", () => EndTurn(all: false)) { Shown = () => Turns, Possible = () => _turns.Waiting != null, Main = true },
    };

    private void Sneak()
    {
        bool sneak = !Chosens.All(c => c.Sneaking);
        foreach (var who in Chosens) _game.SetSneaking(who, sneak);
    }

    private void Aim()
    {
        if (!_aiming && Leader is { } thrower && !_game.CoinsOf(thrower).Any()) _hud.Say($"{thrower.Name} has no coins left.");
        else _aiming = !_aiming;
    }

    private void NextCones()
    {
        _coneMode = (_coneMode + 1) % 3;
        ShowCones();
        _hud.Say(_coneMode switch { 0 => "Showing what the nearest guard sees.", 1 => "Showing what every guard sees.", _ => "Not showing what guards see." });
    }

    private void MarkAll()
    {
        _allMarks = !_allMarks;
        _marksIn = 0;
    }

    private void EndTurn(bool all)
    {
        if (_turns.Waiting == null) return;
        if (all) _passRound = _game.Sim.Round;
        _game.Sim.EndTurn();
    }
}
