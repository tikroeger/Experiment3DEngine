using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using NoticeToQuit;
using Sim;

// What the mouse points at, what a click there does, and the keys.
public partial class HauntMain
{
    private static readonly Color WalkHere = new(1f, 0.84f, 0.55f);

    private Vector2 _mouse;
    private Pointer _pointer = null!;
    private Entity? Pointed => _pointer.Thing;
    private Agent? PointedPerson => _pointer.Person?.Agent is { } a && _game.IsVisitor(a) ? a : null;

    /// <summary>Whoever of the chosen comes first; the one the view follows.</summary>
    private Agent? Leader => _selected.Count == 0 ? null : _game.Visitors[_selected.Min()];
    private IEnumerable<Agent> Chosen => _game.Visitors.Where((_, i) => _selected.Contains(i));
    private bool Turns => _game.Sim.Mode == TimeMode.TurnBased;

    private void Select(int index)
    {
        if (Turns)
        {
            _hud.Say(null, "Turn by turn: everybody waits for their turn.");
            return;
        }
        _selected.Clear();
        _selected.Add(index);
        BringIntoView(_game.Visitors[index]);
    }

    // ---- pointing ----

    private void UpdateHover()
    {
        bool idle = _hud.SheetShown || _game.Over || _menu.Visible || Pointer.OverControls(_layer, _mouse);
        if (idle) _pointer.Clear();
        else _pointer.Update(_camera, _mouse);
        _things.Highlight = Pointed?.Id;
        bool ground = !idle && _pointer.OnGround;
        var goal = ground ? _pointer.Standing() : null;
        _turns.PointAt(Turns ? goal : null);
        _cursor.Visible = goal != null && !Turns;
        if (goal is { } cell) _cursor.Position = new Vector3(cell.X + 0.5f, Nav.FeetHeight(_world, cell), cell.Z + 0.5f);
        _hud.Hint(idle ? "" : HintFor(), _mouse);
    }

    // ---- what a click does ----

    /// <summary>What a click on a thing does: the first thing one of the chosen can do; or the reason why not.</summary>
    private (Agent Who, HauntAction Action)? Offer(Entity e)
    {
        (Agent, HauntAction)? refused = null, last = null;
        foreach (var who in Chosen.OrderBy(a => Math.Abs(a.X - e.Cell.X) + Math.Abs(a.Z - e.Cell.Z)))
        foreach (var action in _game.ActionsFor(who, e))
        {
            // To clear the table again is a thing to do on purpose, not the answer to a click on the card there.
            if (action.Verb == HauntVerbs.Pack && e.Get(HauntKeys.OnTable).AsText == Table.Laid) last ??= (who, action);
            else if (action.Possible) return (who, action);
            else refused ??= (who, action);
        }
        return refused ?? last;
    }

    private static string Tint(string color, string text) => $"[color={color}]{text}[/color]";
    private string NameOf(Agent who) => $"[color=#{HauntProps.Colors[HauntProps.IndexOf(_game, who)].ToHtml(false)}]{who.Name}[/color]";

    private string HintFor()
    {
        if (PointedPerson is { } mate) return Turns ? $"{NameOf(mate)}, {mate.ActionPoints} action points" : $"Choose {NameOf(mate)}";
        if (Pointed is not { } thing || Offer(thing) is not var (who, action)) return "";
        if (!action.Possible) return $"{HauntGame.Label(action.Target)}\n{Tint("#d8a890", action.WhyNot!)}";
        var notes = new List<string>();
        if (Turns) notes.Add($"{action.Cost.ActionPoints} AP");
        else if (action.Cost.Seconds >= 1.5) notes.Add($"{action.Cost.Seconds:0.#} s");
        if (action.Note.Length > 0) notes.Add(action.Note);
        int more = Choices(thing).Count - 1;
        if (more > 0) notes.Add($"right click: {more} more");
        string line = $"{NameOf(who)}: {action.Label}";
        return notes.Count == 0 ? line : $"{line}\n{Tint("#a8adb8", string.Join("  -  ", notes))}";
    }

    private List<(Agent Who, HauntAction Action)> Choices(Entity e)
    {
        var list = new List<(Agent Who, HauntAction Action)>();
        foreach (var who in _game.Visitors.OrderByDescending(Chosen.Contains))
        {
            if (Turns && who != _game.Sim.ActiveAgent) continue;
            foreach (var action in _game.ActionsFor(who, e))
                if (action.Possible && !list.Any(o => o.Action.Label == action.Label)) list.Add((who, action));
        }
        return list;
    }

    private void Do(Agent who, HauntAction action)
    {
        if (!action.Possible) _hud.Say(who, char.ToUpperInvariant(action.WhyNot![0]) + action.WhyNot[1..] + ".");
        else if (Turns && who != _game.Sim.ActiveAgent) _hud.Say(null, "Wait for your turn.");
        else if (!_game.Order(who, action))
            _hud.Say(null, Turns ? $"{who.Name} cannot get there and do that with {who.ActionPoints} action points." : $"{who.Name} finds no way there.");
    }

    private void LeftClick()
    {
        if (PointedPerson is { } mate)
        {
            Select(HauntProps.IndexOf(_game, mate));
            return;
        }
        if (Pointed != null && Offer(Pointed) is var (who, action))
        {
            Do(who, action);
            return;
        }
        if (_pointer.Standing() is not { } goal) return;
        if (Turns)
        {
            if (_turns.Waiting == null) return;
            if (_turns.Route == null) _hud.Say(null, "No way there.");
            else if (!_turns.GoThere()) _hud.Say(null, "Too far for this turn. Enter ends it.");
            return;
        }
        var able = Chosen.Where(a => !_game.IsPanicked(a)).ToList();
        if (able.Count == 0) _hud.Say(null, $"{Leader?.Name} does not listen. The fire is the only thing that helps.");
        else if (_game.Sim.OrderGroupMove(able, goal) == 0) _hud.Say(null, "No way there.");
    }

    private void RightClick()
    {
        if (Pointed == null) return;
        _menu.Open(_mouse + new Vector2(4, 4), Choices(Pointed).Select<(Agent Who, HauntAction Action), (string, Action?)>(c =>
            ($"{c.Who.Name}: {c.Action.Label}{(Turns ? $" ({c.Action.Cost.ActionPoints} AP)" : "")}{(c.Action.Note.Length > 0 ? $"  -  {c.Action.Note}" : "")}", () =>
            {
                // Things may have changed while the menu was open.
                if (c.Action.Target.Alive && _game.ActionsFor(c.Who, Outer(c.Action.Target)).FirstOrDefault(a => a.Verb == c.Action.Verb) is { } still) Do(c.Who, still);
            })));
    }

    private Entity Outer(Entity e) => _world.Entities.Outermost(e);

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
            UpdateHover(); // for exactly where the click was, not where the mouse was a frame ago
            if (_hud.SheetShown)
            {
                if (!_game.Over) _hud.CloseSheet();
            }
            else if (button.ButtonIndex == MouseButton.Left) LeftClick();
            else RightClick();
        }
    }

    private void KeyPressed(InputEventKey key)
    {
        switch (key.Keycode)
        {
            case Key.F8 or Key.R when _game.Over || key.Keycode == Key.F8:
                Begin();
                _hud.ShowIntro();
                return;
            case Key.F9:
                QuickLoad();
                return;
        }
        if (_game.Over) return;
        if (_hud.SheetShown)
        {
            if (key.Keycode is Key.Enter or Key.KpEnter or Key.Space or Key.Escape or Key.H or Key.P or Key.N) _hud.CloseSheet();
            return;
        }
        switch (key.Keycode)
        {
            case Key.Key1 or Key.Key2 or Key.Key3:
                Select((int)(key.Keycode - Key.Key1));
                break;
            case Key.Key4 or Key.Key0 when !Turns:
                for (int i = 0; i < 3; i++) _selected.Add(i);
                break;
            case Key.X:
                foreach (var who in Chosen) _game.OrderPutDown(who);
                break;
            case Key.T:
                if (Turns) _game.Sim.LeaveTurnMode();
                else _game.Sim.EnterTurnMode();
                _hud.Say(null, Turns ? "Turn by turn. Nothing moves while you think." : "Real time.");
                break;
            case Key.Space:
                if (Leader is { } leader) _camera.CenterOn(FeetOf(leader));
                break;
            case Key.B:
                _highWalls = !_highWalls;
                break;
            case Key.Enter or Key.KpEnter:
                if (_turns.Waiting != null) _game.Sim.EndTurn();
                break;
            case Key.F5:
                QuickSave();
                break;
            case Key.N:
                _hud.ShowNotebook();
                break;
            case Key.H or Key.F1:
                _hud.ShowHelp();
                break;
            case Key.P:
                _hud.ShowPause();
                break;
        }
    }
}
