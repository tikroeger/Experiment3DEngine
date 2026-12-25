using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Tomb;

// What the mouse points at, what a click there does, and the keys.
public partial class TombMain
{
    private static readonly Color WalkHere = new(0.45f, 1f, 0.65f);

    private Vector2 _mouse;
    private bool _paused;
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
        bool idle = _menu.Visible || _hud.SheetShown || Pointer.OverControls(_layer, _mouse);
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

    /// <summary>Where somebody would go: nowhere nobody has seen yet.</summary>
    private Int3? Goal() => _pointer.Standing() is { } cell && _fog.WasSeen(cell) ? cell : null;

    /// <summary>All that can be done to a thing, by the chosen first, and for each what a click does first. What cannot be done says why.</summary>
    private List<(Explorer Who, VerbAction Action)> Offers(Entity e)
    {
        var list = new List<(Explorer, VerbAction)>();
        if (e.Placement is not (EntityPlacement.Cells or EntityPlacement.Face)) return list;
        foreach (var who in _game.Up.OrderByDescending(w => _selected.Contains(w.Index)))
        foreach (var action in _game.ActionsFor(who, e)) list.Add((who, action));
        return list;
    }

    private static string Tinted(Explorer who) => $"[color=#{PartyColors[who.Index].ToHtml(false)}]{who.Name}[/color]";

    private string HintFor()
    {
        if (_game.Of(_pointer.Person?.Agent) is { } mate) return $"{Tinted(mate)}, {mate.Weight:0} kg\n[color=#b8b0a0]click: choose   right click: hand over, put down[/color]";
        if (_pointer.Thing is not { } thing) return "";
        var lines = new List<string>();
        var offers = Offers(thing);
        if (thing.Def.Name == TombDefs.Plate)
        {
            double limit = TombGame.LimitOf(thing);
            lines.Add($"Goes down at {limit:0} kg:  " + string.Join("   ", _game.Up.Select(w => $"{Tinted(w)} {w.Weight:0} {(w.Weight >= limit ? "[color=#ff9a80]does it[/color]" : "[color=#a0e0a0]does not[/color]")}")));
        }
        if (offers.FirstOrDefault(o => o.Who == Leader) is { Action: { } first } mine)
        {
            lines.Add(first.Possible ? $"{Tinted(mine.Who)}: {first.Label}" : $"[color=#b8b0a0]{first.Label}[/color]");
            if (!first.Possible) lines.Add($"[color=#ff9a80]{first.Refusal.Text ?? first.Refusal.ToString()}[/color]");
            else if (first.Note.Length > 0) lines.Add(first.Note.Contains("SCALE") ? $"[color=#ff9a80]{first.Note}[/color]" : $"[color=#b8b0a0]{first.Note}[/color]");
        }
        if (offers.Count > 1) lines.Add("[color=#b8b0a0]right click: more[/color]");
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
            if (_hud.SheetShown)
            {
                if (!_game.Over) _hud.CloseSheet();
                return;
            }
            UpdateHover(); // for exactly where the click was
            if (button.ButtonIndex == MouseButton.Left) LeftClick();
            else RightClick();
        }
    }

    private void KeyPressed(InputEventKey key)
    {
        if (_hud.SheetShown && !_game.Over)
        {
            _hud.CloseSheet();
            return;
        }
        switch (key.Keycode)
        {
            case Key.Key1 or Key.Key2:
                Select((int)(key.Keycode - Key.Key1));
                break;
            case Key.Key3:
                foreach (var who in _game.Up) _selected.Add(who.Index);
                break;
            case Key.R:
                bool run = Chosen.Any(w => !w.Running);
                foreach (var who in Chosen) _game.SetRunning(who, run);
                _hud.Say(run ? "At a run. One sees hardly anything that way." : "At a walk, with open eyes.");
                break;
            case Key.X:
                // The heaviest goes first: whoever presses this wants to be quicker.
                if (Leader is { } bearer && _game.Carried(bearer).MaxBy(_world.Entities.WeightOf) is { } heavy) Drop(bearer, heavy);
                break;
            case Key.P or Key.Space:
                _paused = !_paused;
                break;
            case Key.B:
                _highWalls = !_highWalls;
                break;
            case Key.C:
                if (Leader is { } leader) _camera.CenterOn(FeetOf(leader.Agent));
                break;
            case Key.H:
                _hud.Advises = !_hud.Advises;
                break;
            case Key.F1:
                _hud.ShowIntro();
                break;
            case Key.F5:
                QuickSave();
                break;
            case Key.F9:
                QuickLoad();
                break;
            // It lies between saving and loading: once more to be sure.
            case Key.F8 when !_game.Over && Time.GetTicksMsec() > _againUntil:
                _againUntil = Time.GetTicksMsec() + 4000;
                _hud.Say("Begin the day again? F8 once more.");
                break;
            case Key.F8:
                (_againUntil, _paused, _endShown) = (0, false, false);
                Begin();
                break;
        }
    }
}
