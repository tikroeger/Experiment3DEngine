using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Tomb;

// What the mouse points at, what a click there does, and the keys.
public partial class TombMain
{
    private Vector2 _mouse;
    private ulong _againUntil;

    private Explorer? Leader => _selected.Count == 0 ? null : _game.Party[_selected.Min()];
    private IEnumerable<Explorer> Chosen => _game.Up.Where(w => _selected.Contains(w.Index));

    private void Select(int index)
    {
        if (_game.Party[index].Down) return;
        _selected.Clear();
        _selected.Add(index);
    }

    // ---- pointing ----

    private void UpdateHover()
    {
        bool idle = _menu.Visible || Covered || Pointer.OverControls(_layer, _mouse);
        if (idle) _pointer.Clear();
        else _pointer.Update(_camera, _mouse);
        _things.Highlight = _pointer.Thing?.Id;
        var goal = _pointer.OnGround ? Goal() : null;
        _cursor.Visible = goal != null && !_game.Over;
        if (_cursor.Visible)
        {
            var c = goal!.Value;
            _cursor.Position = new Vector3(c.X + 0.5f, Nav.FeetHeight(_world, c), c.Z + 0.5f);
        }
        _hud.Hint(idle || _game.Over ? "" : HintFor(), _mouse);
    }

    /// <summary>Where somebody would go. Into the dark as well: that is what one is here for.</summary>
    private Int3? Goal() => _pointer.Standing();

    /// <summary>All that can be done to a thing, by the chosen first, and for each what a click does first. What cannot be done says why.</summary>
    private List<(Explorer Who, VerbAction Action)> Offers(Entity e)
    {
        var list = new List<(Explorer, VerbAction)>();
        if (e.Placement is not (EntityPlacement.Cells or EntityPlacement.Face)) return list;
        foreach (var who in _game.Up.OrderByDescending(w => _selected.Contains(w.Index)))
        foreach (var action in _game.ActionsFor(who, e)) list.Add((who, action));
        return list;
    }

    private static string Tinted(Explorer who) => Ui.Tint(PartyColors[who.Index], who.Name);

    private string HintFor()
    {
        if (_game.Of(_pointer.Person?.Agent) is { } mate) return $"{Tinted(mate)}, {mate.Weight:0} kg\n{Ui.Tint(Ui.Colours.Dim, "click: choose   right click: hand over, put down")}";
        if (_pointer.Thing is not { } thing) return "";
        var lines = new List<string>();
        var offers = Offers(thing);
        if (thing.Def.Name == TombDefs.Plate)
        {
            double limit = TombGame.LimitOf(thing);
            lines.Add($"Goes down at {limit:0} kg:  " + string.Join("   ", _game.Up.Select(w => $"{Tinted(w)} {w.Weight:0} {(w.Weight >= limit ? Ui.Tint(Ui.Colours.Accent, "does it") : Ui.Tint(Ui.Colours.Dim, "does not"))}")));
        }
        if (offers.FirstOrDefault(o => o.Who == Leader) is { Action: { } first } mine)
        {
            lines.Add(first.Possible ? $"{Tinted(mine.Who)}: {first.Label}" : Ui.Tint(Ui.Colours.Dim, first.Label));
            if (!first.Possible) lines.Add(Ui.Tint(Ui.Colours.Bad, first.Refusal.Text ?? first.Refusal.ToString()));
            else if (first.Note.Length > 0) lines.Add(first.Note.Contains("SCALE") ? Ui.Tint(Ui.Colours.Bad, first.Note) : Ui.Tint(Ui.Colours.Dim, first.Note));
        }
        if (offers.Count > 1) lines.Add(Ui.Tint(Ui.Colours.Dim, "right click: more"));
        return string.Join("\n", lines);
    }

    // ---- what a click does ----

    private void Do(Explorer who, VerbAction action)
    {
        if (!action.Target.Alive) return;
        // What was offered a while ago may look different by now.
        var now = _game.Sim.ActionOn(who.Agent, action.Target, action.Verb, action.With);
        if (!now.Possible) _hud.Say($"{who.Name}: {now.Refusal.Text ?? now.Refusal.ToString()}.");
        else if (!_game.Order(who, now)) _hud.Say($"{who.Name} finds no way there.");
    }

    private void LeftClick()
    {
        if (_game.Over) return;
        if (_game.Of(_pointer.Person?.Agent) is { } mate)
        {
            Select(mate.Index);
            return;
        }
        if (_pointer.Thing is { } thing && Offers(thing) is { Count: > 0 } offers)
        {
            // The chosen one does it; if they cannot and the other can, the reason is told, not guessed at.
            var mine = offers.Where(o => o.Who == Leader).ToList();
            if (mine.Count > 0)
            {
                Do(mine[0].Who, mine[0].Action);
                return;
            }
        }
        if (Goal() is not { } goal) return;
        var chosen = Chosen.ToList();
        if (chosen.Count == 1)
        {
            if (!_game.Go(chosen[0], goal)) _hud.Say($"{chosen[0].Name} finds no way there.");
        }
        else if (_game.GoTogether(goal) == 0) _hud.Say("No way there.");
    }

    private void RightClick()
    {
        if (_game.Over) return;
        if (_game.Of(_pointer.Person?.Agent) is { } person)
        {
            var other = _game.Party[1 - person.Index];
            var choices = new List<(string, Action?)>();
            foreach (var item in _game.Carried(person).ToArray())
            {
                string what = $"{TombGame.Label(item)}, {_world.Entities.WeightOf(item):0} kg";
                if (!other.Down && TombGame.Beside(person, other))
                    choices.Add(($"Give {other.Name} the {what}", _world.Entities.CanCarry(other.Agent, item) ? () => Give(person, other, item) : null));
                choices.Add(($"Put down the {what}", () => Drop(person, item)));
            }
            if (choices.Count == 0) choices.Add(($"{person.Name} carries nothing", null));
            else if (!TombGame.Beside(person, other)) choices.Add(($"(to hand something over the two must stand side by side)", null));
            _menu.Open(_mouse + new Vector2(4, 4), choices);
            return;
        }
        if (_pointer.Thing is not { } thing) return;
        _menu.Open(_mouse + new Vector2(4, 4), Offers(thing).Select<(Explorer Who, VerbAction Action), (string, Action?)>(o =>
            ($"{o.Who.Name}: {o.Action.Label}{(o.Action.Possible ? o.Action.Note.Length > 0 ? $"  -  {o.Action.Note}" : "" : $"  -  {o.Action.Refusal.Text ?? o.Action.Refusal.ToString()}")}",
                o.Action.Possible ? () => Do(o.Who, o.Action) : null)));
    }

    private void Drop(Explorer who, Entity item)
    {
        if (!_game.Drop(who, item)) _hud.Say($"There is no room to put the {TombGame.Label(item)} down here.");
    }

    private void Give(Explorer from, Explorer to, Entity item)
    {
        if (!_game.Give(from, to, item)) _hud.Say($"{to.Name} cannot take the {TombGame.Label(item)} now.");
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
        if (key.Keycode == Key.F9)
        {
            QuickLoad();
            return;
        }
        if (_hud.EndShown)
        {
            if (key.Keycode is Key.Enter or Key.KpEnter or Key.F8 or Key.R) StartAgain();
            else if (key.Keycode is Key.Escape or Key.P) _pause.Pause();
            return;
        }
        if (_hud.SheetShown)
        {
            if (key.Keycode is Key.Enter or Key.KpEnter or Key.Space or Key.Escape or Key.H or Key.P or Key.F1) _hud.CloseSheet();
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
            case Key.R:
                Run();
                break;
            case Key.T:
                PutDownHeaviest();
                break;
            case Key.O:
                _hud.Advises = !_hud.Advises;
                break;
            case Key.B:
                _highWalls = !_highWalls;
                break;
            case Key.Space:
                if (Leader is { } leader) _camera.CenterOn(FeetOf(leader.Agent));
                break;
            case Key.F5:
                QuickSave();
                break;
            // It lies between saving and loading: once more to be sure.
            case Key.F8 when Time.GetTicksMsec() > _againUntil:
                _againUntil = Time.GetTicksMsec() + 4000;
                _hud.Say("Begin the day again? F8 once more.");
                break;
            case Key.F8:
                StartAgain();
                break;
            case Key.H or Key.F1:
                _hud.ShowHelp();
                break;
            case Key.Escape or Key.P:
                _pause.Pause();
                break;
        }
    }

    // ---- what keys and buttons do ----

    private GameAction[] Actions() => new GameAction[]
    {
        new("Both", "3", "users", "Lead both at once.", SelectBoth) { On = () => _selected.Count == 2, Possible = () => _game.Up.Count() == 2 },
        new("Run", "R", "footprints", "Half as fast again, but at a run Nessa sees loose slabs too late.", Run) { On = () => Leader?.Running == true },
        new("Put down", "T", "hand", "Put down the heaviest thing carried: whoever carries less is faster, and lighter on the plates.", PutDownHeaviest) { Possible = () => Leader is { Load: > 0 } },
        new("Advice", "O", "list-checks", "Say what to try next, and mark it with an arrow.", () => _hud.Advises = !_hud.Advises) { On = () => _hud.Advises },
        new("Walls", "B", "layers", "The near walls up or down.", () => _highWalls = !_highWalls) { On = () => _highWalls },
        new("Menu", "Esc", "menu", "Pause, save, load, help and settings.", () => _pause.Pause()),
    };

    private void SelectBoth()
    {
        foreach (var who in _game.Up) _selected.Add(who.Index);
    }

    private void Run()
    {
        bool run = Chosen.Any(w => !w.Running);
        foreach (var who in Chosen) _game.SetRunning(who, run);
    }

    /// <summary>The heaviest goes first: whoever asks for this wants to be quicker.</summary>
    private void PutDownHeaviest()
    {
        if (Leader is { } bearer && _game.Carried(bearer).MaxBy(_world.Entities.WeightOf) is { } heavy) Drop(bearer, heavy);
    }
}
