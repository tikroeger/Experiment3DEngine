using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Temple;

// What the mouse points at, what a click there does, and the keys.
public partial class TrapsMain
{
    private static Color WalkHere => Ui.Colours.Walk;

    private Vector2 _mouse;
    private bool _aiming, _paused;
    private ulong _againUntil;
    private ThrowPlan? _plan;
    private (int Who, Int3 From, Int3? Cell, int Thing, long Beat) _planFor;

    private Explorer? Leader => _selected.Count == 0 ? null : _game.Party[_selected.Min()];
    private IEnumerable<Explorer> Chosen => _game.Party.Where(w => _selected.Contains(w.Index) && !w.Down);
    private bool Turns => _game.Sim.Mode == TimeMode.TurnBased;

    private void Select(int index)
    {
        if (_game.Party[index].Down) return;
        if (Turns)
        {
            _hud.Say("Turn by turn: each waits for their turn.");
            return;
        }
        _selected.Clear();
        _selected.Add(index);
        _aiming = false;
    }

    private void SelectBoth()
    {
        if (Turns)
        {
            _hud.Say("Turn by turn: each waits for their turn.");
            return;
        }
        foreach (var who in _game.Party) if (!who.Down) _selected.Add(who.Index);
        _aiming = false;
    }

    // ---- pointing ----

    private void UpdateHover()
    {
        bool idle = Covered || _menu.Visible || Pointer.OverControls(_layer, _mouse);
        if (idle) _pointer.Clear();
        else _pointer.Update(_camera, _mouse);
        _things.Highlight = _pointer.Thing?.Id;

        var goal = Goal();
        bool ground = goal != null && _pointer.OnGround && !_aiming;
        _turns.PointAt(Turns && ground ? goal : null);
        _cursor.Visible = ground && !Turns;
        if (_cursor.Visible)
        {
            var c = goal!.Value;
            _cursor.Position = new Vector3(c.X + 0.5f, Nav.FeetHeight(_world, c), c.Z + 0.5f);
        }
        Aim();
        _hud.Hint(idle || _game.Won ? "" : HintFor(), _mouse);
    }

    /// <summary>
    /// Where somebody would go. Nobody can get onto what is lifted off the ground, the stone slab above all, so the ground
    /// behind it is meant and not its top.
    /// </summary>
    private Int3? Goal()
    {
        const int floor = 3, high = floor + 1;
        var goal = _pointer.Standing();
        if (_pointer.Hit == null || goal is { Y: <= high } || _pointer.Along.Y > -0.05f) return goal;
        var at = _pointer.From + _pointer.Along * ((floor + 0.01f - _pointer.From.Y) / _pointer.Along.Y);
        var cell = new Int3(Mathf.FloorToInt(at.X), floor, Mathf.FloorToInt(at.Z));
        return Nav.IsStandable(_world, cell) ? cell : goal;
    }

    /// <summary>Works out the throw, anew only when it can have changed.</summary>
    private void Aim()
    {
        if (!_aiming || Leader is not { } who || _game.StoneOf(who) is not { } stone || who.Agent.InLeap != null)
        {
            (_plan, _planFor) = (null, default);
            _arc.Clear();
            return;
        }
        var thing = _pointer.Thing;
        var cell = thing == null ? _pointer.Cell : null;
        var now = (who.Index, who.Agent.Cell, cell, thing?.Id ?? -1, (long)_game.Sim.Tick / 15);
        if (now == _planFor) return;
        _planFor = now;
        _plan = thing != null ? _game.Sim.Flights.PlanThrow(who.Agent, stone, thing) : cell is { } c ? _game.Sim.Flights.PlanThrow(who.Agent, stone, c) : null;
        _arc.Show(_plan);
    }

    // ---- what a click does ----

    /// <summary>All that can be done to a thing and to what is in it, by the chosen first.</summary>
    private List<(Explorer Who, VerbAction Action)> Offers(Entity e)
    {
        var list = new List<(Explorer, VerbAction)>();
        if (e.Placement is not (EntityPlacement.Cells or EntityPlacement.Face)) return list;
        foreach (var who in _game.Party.Where(w => !w.Down).OrderByDescending(w => _selected.Contains(w.Index)).ThenBy(w => Far(w, e)))
        {
            if (Turns && who.Agent != _game.Sim.ActiveAgent) continue;
            foreach (var target in _world.Entities.ContentsOf(e).Append(e))
            foreach (var action in _game.Sim.ActionsOn(who.Agent, target))
                if (action.Possible) list.Add((who, action));
        }
        return list;
    }

    private static double Far(Explorer who, Entity e) => Math.Abs(who.Agent.X - e.Cell.X) + Math.Abs(who.Agent.Z - e.Cell.Z);

    private static string Say(VerbAction a) => a.Verb switch
    {
        VerbNames.Take => $"Take the {a.Target.Def.Name}",
        VerbNames.Toggle => "Pull the lever",
        _ => a.Label,
    };

    private string HintFor()
    {
        if (_aiming)
        {
            if (_plan == null) return Ui.Tint(Ui.Colours.Bad, "Too far to throw");
            string where = _pointer.Thing is { } target ? $"Throw at the {target.Def.Name}" : "Throw here";
            return _plan.Path.Reaches ? where : $"{where}\n{Ui.Tint(Ui.Colours.Bad, "Something is in the way")}";
        }
        if (_pointer.Person?.Agent is { } agent && _game.Of(agent) is { } mate) return Turns ? $"{mate.Name}, {agent.ActionPoints} action points" : $"Choose {mate.Name}";
        if (_pointer.Thing is not { } thing || Offers(thing) is not { Count: > 0 } offers) return "";
        var (who, action) = offers[0];
        string hint = $"{Ui.Tint(PartyColors[who.Index], who.Name)}: {Say(action)}";
        var notes = new List<string>();
        if (Turns) notes.Add($"{action.Cost} AP");
        if (action.Note is { Length: > 0 } note) notes.Add(note);
        if (offers.Count > 1) notes.Add(offers.Count == 2 ? "right click: other choice" : "right click: other choices");
        return notes.Count == 0 ? hint : $"{hint}\n{Ui.Tint(Ui.Colours.Dim, string.Join("  -  ", notes))}";
    }

    private void Do(Explorer who, VerbAction action)
    {
        var result = _game.Sim.OrderInteract(who.Agent, action.Target, action.Verb);
        if (!result) _hud.Say(result.Why == Reason.NotEnoughPoints ? $"{who.Name} has not enough action points for that." : $"{who.Name} finds no way there.");
    }

    private void LeftClick()
    {
        if (_aiming)
        {
            if (Leader is not { } thrower || _game.StoneOf(thrower) is not { } stone || _plan == null) return;
            var result = _pointer.Thing is { } target ? _game.Sim.OrderThrow(thrower.Agent, stone, target)
                : _pointer.Cell is { } cell ? _game.Sim.OrderThrow(thrower.Agent, stone, cell) : default;
            if (result) _aiming = false;
            else _hud.Say(result.Why == Reason.NotEnoughPoints ? "Not enough action points for that." : "It cannot be thrown there.");
            return;
        }
        if (_game.Of(_pointer.Person?.Agent) is { } mate)
        {
            Select(mate.Index);
            return;
        }
        if (_pointer.Thing is { } thing && Offers(thing) is { Count: > 0 } offers)
        {
            Do(offers[0].Who, offers[0].Action);
            return;
        }
        if (Goal() is not { } goal) return;
        if (Turns)
        {
            if (_turns.Waiting == null) return;
            if (_turns.Route == null) _hud.Say("No way there.");
            else if (!_turns.GoThere()) _hud.Say("Too far for this turn. Enter ends it.");
            return;
        }
        if (_game.Sim.OrderGroupMove(Chosen.Select(w => w.Agent).ToList(), goal) == 0) _hud.Say("No way there.");
    }

    private void RightClick()
    {
        if (_aiming)
        {
            _aiming = false;
            return;
        }
        if (_pointer.Thing is not { } thing) return;
        _menu.Open(_mouse + new Vector2(4, 4), Offers(thing).Select<(Explorer Who, VerbAction Action), (string, Action?)>(o =>
            ($"{o.Who.Name}: {Say(o.Action)}{(o.Action.Note is { Length: > 0 } note ? $"  -  {note}" : "")}", () => { if (o.Action.Target.Alive) Do(o.Who, o.Action); })));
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
        else if (e is InputEventMouseButton { Pressed: true, AltPressed: false, ButtonIndex: MouseButton.Left or MouseButton.Right } button)
        {
            if (Covered) return; // its buttons answer
            UpdateHover(); // for exactly where the click was
            if (button.ButtonIndex == MouseButton.Left) LeftClick();
            else RightClick();
        }
    }

    private void KeyPressed(InputEventKey key)
    {
        if (_pause.KeyPressed(key.Keycode)) return;
        if (_hud.SheetShown)
        {
            SheetKey(key.Keycode);
            return;
        }
        switch (key.Keycode)
        {
            case Key.Key1 or Key.Key2:
                Select((int)(key.Keycode - Key.Key1));
                break;
            case Key.Key3:
                SelectBoth();
                break;
            case Key.F:
                Search();
                break;
            case Key.T:
                AimOrNot();
                break;
            case Key.Escape:
                if (_aiming) _aiming = false;
                else _pause.Pause();
                break;
            case Key.M:
                TurnsOrNot();
                break;
            case Key.Enter or Key.KpEnter:
                EndTurn();
                break;
            case Key.P:
                PauseOrNot();
                break;
            case Key.O:
                AdviseOrNot();
                break;
            case Key.B:
                _highWalls = !_highWalls;
                break;
            case Key.Space:
                if (Leader is { } leader) _camera.CenterOn(FeetOf(leader.Agent));
                break;
            case Key.H or Key.F1:
                _hud.ShowHelp();
                break;
            case Key.F5:
                QuickSave();
                break;
            case Key.F9:
                QuickLoad();
                break;
            // It lies between saving and loading: once more to be sure.
            case Key.F8 when !_game.Won && Time.GetTicksMsec() > _againUntil:
                _againUntil = Time.GetTicksMsec() + 4000;
                _hud.Say("Begin again from the start? F8 once more.");
                break;
            case Key.F8:
                StartAgain();
                break;
        }
    }

    /// <summary>Keys while there is something to read. The last page only goes for one of its answers.</summary>
    private void SheetKey(Key key)
    {
        if (key == Key.F9) QuickLoad();
        else if (!_hud.EndShown)
        {
            if (key is Key.Enter or Key.KpEnter or Key.Space or Key.Escape or Key.H or Key.P) _hud.CloseSheet();
        }
        else if (key is Key.Enter or Key.KpEnter or Key.F8) StartAgain();
        else if (key == Key.Escape) _pause.Pause();
    }

    // ---- what keys and buttons do ----

    private GameAction[] Actions() => new GameAction[]
    {
        new("Look", "F", "search", $"Look for traps. Ilka finds them from {_game.Party[0].Eye} metres, Oren from {_game.Party[1].Eye}.", Search)
        {
            Possible = () => Turns ? _turns.Waiting is { } agent && agent.ActionPoints >= TempleGame.SearchPoints : Chosen.Any(), Count = () => Turns ? $"{TempleGame.SearchPoints} AP" : "",
        },
        new("Throw", "T", "crosshair", "Throw a stone, at a wire or a jar. The number says how many are left.", AimOrNot)
        {
            On = () => _aiming, Possible = () => _aiming || Leader is { } who && _game.StoneOf(who) != null, Count = () => Leader is { } who ? $"{_game.StonesOf(who)}" : "",
        },
        new("Hints", "O", "lamp", "Say what to try next, and point at it with the golden arrow.", AdviseOrNot) { On = () => _hud.Advises },
        new("Pause", "P", "pause", "The game stands still. You can look about and give orders.", PauseOrNot) { On = () => _paused, Shown = () => !Turns || _paused },
        new("By turns", "M", "list-checks", "Play turn by turn, or in real time again.", TurnsOrNot) { On = () => Turns },
        new("Menu", "Esc", "menu", "Save, load, help, settings and other games.", () => _pause.Pause()),
        new("End turn", "Enter", "skip-forward", "The next in the order takes their turn.", EndTurn) { Shown = () => Turns, Possible = () => _turns.Waiting != null, Main = true },
    };

    private void Search()
    {
        foreach (var who in Turns ? Chosen.Where(w => w.Agent == _game.Sim.ActiveAgent) : Chosen)
            if (!_game.Search(who)) _hud.Say($"{who.Name} cannot look round now.");
    }

    private void AimOrNot()
    {
        if (Leader is { } thrower && _game.StoneOf(thrower) == null) _hud.Say($"{thrower.Name} has no stones left. There are some lying about.");
        else _aiming = !_aiming;
    }

    private void TurnsOrNot()
    {
        if (Turns) _game.Sim.LeaveTurnMode();
        else _game.Sim.EnterTurnMode();
    }

    private void EndTurn()
    {
        if (_turns.Waiting != null) _game.Sim.EndTurn();
    }

    private void PauseOrNot() => _paused = !_paused;

    private void AdviseOrNot() => _hud.Advises = !_hud.Advises;
}
