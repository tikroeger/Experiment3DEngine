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
    private static readonly Color WalkHere = new(0.45f, 1f, 0.65f), ThrowHere = new(1f, 0.85f, 0.35f);

    private Vector2 _mouse;
    private Vector3 _rayFrom, _rayAlong;
    private RayHit? _hover;
    private Entity? _pointed;
    private Agent? _pointedAgent;
    private bool _aiming;
    private int _coneMode;
    private Int3? _heardAt;
    private readonly List<(CrewMember Who, HeistAction Action)> _offered = new();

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
        _rayFrom = _camera.ProjectRayOrigin(_mouse);
        _rayAlong = _camera.ProjectRayNormal(_mouse);
        _hover = GridRaycast.Cast(_world, _rayFrom.X, _rayFrom.Y, _rayFrom.Z, _rayAlong.X, _rayAlong.Y, _rayAlong.Z, 600, _view.Cut);
        bool idle = _hud.SheetShown || _menu.Visible || Over(_mouse);
        _pointedAgent = idle ? null : PickAgent();
        _pointed = idle || _aiming || _pointedAgent != null ? null : _things.Pick(_rayFrom, _rayAlong);
        // Furniture is only in the way; a click there is a click on the floor beside it.
        if (_pointed != null && Offer(_pointed) == null) _pointed = null;
        _things.Highlight = _pointed?.Id;

        var goal = idle ? null : Goal();
        _cursor.Visible = false;
        bool ground = goal != null && _pointed == null && _pointedAgent == null;
        _turns.PointAt(Turns && !_aiming && ground ? goal : null);
        if (ground && (_aiming || !Turns)) ShowCursor(goal!.Value, _aiming ? ThrowHere : WalkHere);
        ShowWhoHears(_aiming ? goal : null);
        _hud.Hint(idle ? "" : HintFor(goal), _mouse);
    }

    /// <summary>Is the mouse over something of the HUD that takes clicks?</summary>
    private bool Over(Vector2 at) => _layer.GetChildren().OfType<Control>().Any(c => Takes(c, at));

    private static bool Takes(Control control, Vector2 at)
    {
        if (!control.Visible) return false;
        if (control.MouseFilter == Control.MouseFilterEnum.Stop && control.GetGlobalRect().HasPoint(at)) return true;
        return control.GetChildren().OfType<Control>().Any(c => Takes(c, at));
    }

    private void ShowCursor(Int3 cell, Color color)
    {
        _cursor.Visible = true;
        _cursor.Position = new Vector3(cell.X + 0.5f, Nav.FeetHeight(_world, cell), cell.Z + 0.5f);
        _cursor.Color = color;
    }

    /// <summary>The cell to stand in that the mouse points at.</summary>
    private Int3? Goal()
    {
        if (_hover is not { } hit) return null;
        var cell = !hit.IsFace && _world.GetSolid(hit.Cell) == MaterialTable.Air ? hit.Cell : hit.OpenCell;
        return Nav.SnapToStandable(_world, cell);
    }

    private Agent? PickAgent()
    {
        double limit = _hover?.Distance + 0.6 ?? double.MaxValue, nearest = double.MaxValue;
        Agent? best = null;
        foreach (var view in _people)
        {
            if (!view.Visible) continue;
            for (float h = 0.25f; h < AgentView.Height; h += 0.3f)
            {
                var to = view.Position + new Vector3(0, h, 0) - _rayFrom;
                float along = to.Dot(_rayAlong), off = (to - _rayAlong * along).Length();
                if (off < AgentView.Radius + 0.12f && along < limit && along < nearest) (best, nearest) = (view.Agent, along);
            }
        }
        return best;
    }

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

    private static string Tint(string color, string text) => $"[color={color}]{text}[/color]";

    private string HintFor(Int3? goal)
    {
        if (_aiming)
        {
            if (Leader is not { } thrower || goal is not { } spot) return "";
            return _game.CanThrowTo(thrower, spot) ? $"{thrower.Name}: throw a coin here\n{Tint("#a8adb8", "Guards on the marked floor hear it and come to look")}" : Tint("#ff7a62", "Too far to throw, or something is in the way");
        }
        if (_pointedAgent is { } agent)
        {
            if (_game.MemberOf(agent) is { } mate) return Turns ? $"{mate.Name}, {agent.ActionPoints} action points" : $"Choose {mate.Name}";
            return _game.Npcs.BrainOf(agent) is not { } brain ? "" : $"{HeistGame.TitleOf(agent)}: " + brain.Alert switch
            {
                _ when !brain.Enabled => Tint("#7fd0ff", "out of breath"),
                AlertLevel.Alert => Tint("#ff5a4a", "hunting"),
                AlertLevel.Suspicious => Tint("#ffb040", "suspicious"),
                _ => Tint("#cfd4b0", "calm, on the rounds"),
            };
        }
        if (_pointed is not { } thing || Offer(thing) is not var (who, action)) return "";
        if (!action.Possible) return $"{HeistGame.Label(action.Target)}\n{Tint("#ff9a80", action.WhyNot!)}";
        string name = $"[color=#{HeistProps.CrewColors[who.Index].ToHtml(false)}]{who.Name}[/color]: {action.Label}";
        var notes = new List<string>();
        if (Turns) notes.Add($"{action.Cost.ActionPoints} AP");
        else if (action.Cost.Seconds >= 1) notes.Add($"{action.Cost.Seconds:0.#} s");
        if (action.Note.Length > 0) notes.Add(action.Note);
        int more = Choices(thing).Count - 1;
        if (more > 0) notes.Add($"right click: {more} more");
        return notes.Count == 0 ? name : $"{name}\n{Tint("#a8adb8", string.Join("  -  ", notes))}";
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
        if (Goal() is not { } goal) return;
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
        _offered.Clear();
        _offered.AddRange(Choices(_pointed));
        if (_offered.Count == 0) return;
        _menu.Clear();
        foreach (var (who, action) in _offered)
            _menu.AddItem($"{who.Name}: {action.Label}{(Turns ? $" ({action.Cost.ActionPoints} AP)" : "")}{(action.Note.Length > 0 ? $"  -  {action.Note}" : "")}");
        _menu.Position = (Vector2I)_mouse + new Vector2I(4, 4);
        _menu.ResetSize();
        _menu.Popup();
    }

    private void Chosen(int index)
    {
        if (index >= _offered.Count) return;
        var (who, action) = _offered[index];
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
            UpdateHover(); // for exactly where the click was, not where the mouse was a frame ago
            if (_hud.SheetShown)
            {
                if (!_game.Over) CloseSheet();
            }
            else if (button.ButtonIndex == MouseButton.Left) LeftClick();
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
                bool sneak = !Chosens.All(c => c.Sneaking);
                foreach (var who in Chosens) _game.SetSneaking(who, sneak);
                break;
            case Key.T:
                if (Leader is { } thrower && !_game.CoinsOf(thrower).Any()) _hud.Say($"{thrower.Name} has no coins left.");
                else _aiming = !_aiming;
                break;
            case Key.Escape:
                _aiming = false;
                break;
            case Key.Tab:
                _otherFloor = !_otherFloor;
                break;
            case Key.Space:
                _otherFloor = false;
                if (Leader is { } leader) _camera.CenterOn(FeetOf(leader.Agent));
                break;
            case Key.V:
                _coneMode = (_coneMode + 1) % 3;
                ShowCones();
                _hud.Say(_coneMode switch { 0 => "Showing what the nearest guard sees.", 1 => "Showing what every guard sees.", _ => "Not showing what guards see." });
                break;
            case Key.O:
                _hud.GoalsOpen = !_hud.GoalsOpen;
                break;
            case Key.B:
                _highWalls = !_highWalls;
                break;
            case Key.G:
                _allMarks = !_allMarks;
                _marksIn = 0;
                break;
            case Key.Enter or Key.KpEnter:
                if (_turns.Waiting == null) break;
                if (key.ShiftPressed) _passRound = _game.Sim.Round;
                _game.Sim.EndTurn();
                break;
            case Key.F5:
                QuickSave();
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
