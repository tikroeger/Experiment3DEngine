using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Sim.Ai;
using Tide;

// What the mouse points at, what a click there does, and the keys.
public partial class TideMain
{
    private static Color WalkHere => Ui.Colours.Walk;
    /// <summary>Where the way ends in water.</summary>
    private static readonly Color WadeHere = new(0.45f, 0.75f, 1f);

    private Vector2 _mouse;
    private Pointer _pointer = null!;
    private Entity? _pointed => _onMark ?? _pointer.Thing;
    private AgentView? _person => _onMark == null ? _pointer.Person : null;
    /// <summary>The thing whose sign the mouse is on. Signs come before everything else: somebody may well stand in front of the thing.</summary>
    private Entity? _onMark;
    private readonly List<(Entity Thing, Vector3 At)> _marked = new();
    private bool OnGround => _onMark == null && _pointer.OnGround;
    private Member? PointedMember => _game.MemberOf(_person?.Agent);

    /// <summary>Whoever of the chosen comes first; the one the view follows.</summary>
    private Member? Leader => _selected.Count == 0 ? null : _game.Party[_selected.Min()];
    private IEnumerable<Member> Chosens => _game.Party.Where(m => _selected.Contains(m.Index) && m.Able);
    private bool Turns => _game.Sim.Mode == TimeMode.TurnBased;

    private void Select(int index)
    {
        var who = _game.Party[index];
        if (who.State == MemberState.Down && who.CarriedBy < 0)
        {
            if (Helps(who).FirstOrDefault() is { Action: { } help } first) Do(first.Who, help);
            else _hud.Say($"Nobody can help {who.First} now.");
            return;
        }
        if (Turns)
        {
            _hud.Say("Turn by turn: everybody waits for their turn.");
            return;
        }
        if (who.State != MemberState.Well || who.CarriedBy >= 0)
        {
            _hud.Say(who.State switch { MemberState.Down => $"{_game.Party[who.CarriedBy].First} carries {who.First}.", MemberState.Frightened => $"{who.First} does not listen now.", _ => $"{who.First} is gone." });
            return;
        }
        // Chosen again: go and look.
        if (_selected.Count == 1 && _selected.Contains(index)) _camera.CenterOn(FeetOf(who.Agent));
        _selected.Clear();
        _selected.Add(index);
        _otherFloor = null;
    }

    private void SelectAll()
    {
        if (Turns) return;
        foreach (var who in _game.Able) _selected.Add(who.Index);
    }

    // ---- pointing ----

    private void UpdateHover()
    {
        bool idle = Paused || _menu.Visible || Pointer.OverControls(_layer, _mouse);
        if (idle) _pointer.Clear();
        else _pointer.Update(_camera, _mouse);
        _onMark = idle ? null : _marked.Where(m => m.Thing.Placement is EntityPlacement.Cells or EntityPlacement.Face)
            .Select(m => (m.Thing, Far: _camera.UnprojectPosition(m.At).DistanceTo(_mouse))).Where(m => m.Far < 14).OrderBy(m => m.Far).FirstOrDefault().Thing;
        _things.Highlight = _pointed?.Id;
        var goal = Goal();
        _cursor.Visible = false;
        bool ground = goal != null && OnGround;
        _turns.PointAt(Turns && ground ? goal : null);
        if (ground && !Turns)
        {
            _cursor.Visible = true;
            _cursor.Position = new Vector3(goal!.Value.X + 0.5f, Nav.FeetHeight(_world, goal.Value), goal.Value.Z + 0.5f);
            _cursor.Color = _game.DepthAt(goal.Value) > 0.1 ? WadeHere : WalkHere;
        }
        _hud.Hint(idle ? "" : HintFor(goal), _mouse);
    }

    /// <summary>The cell to stand in that the mouse points at, for whoever of the chosen wades deepest.</summary>
    private Int3? Goal() => _pointer.Standing(Chosens.Select(m => m.Agent.WadeBonus).DefaultIfEmpty(0).Max());

    // ---- what a click does ----

    /// <summary>What a click on a thing does: the first thing one of the chosen can do; or the reason why not.</summary>
    private (Member Who, TideAction Action)? Offer(Entity e)
    {
        (Member, TideAction)? refused = null;
        // Whoever has the best chance at a clue goes first, the strongest to a stuck door, the quickest to a search; else whoever is nearest.
        bool stuck = !e.IsOpen && (e.Get(TideKeys.Jammed).AsBool || e.Def.Name is TideDefs.Door or TideDefs.GlassDoor && _game.Pressed(e)), search = e.Get(TideKeys.Search).AsBool;
        foreach (var who in Chosens.OrderByDescending(c => e.Def.Name == TideDefs.Clue && !e.Get(TideKeys.Known).AsBool ? _game.Odds(c, e) : stuck ? c.Profile.Strength : search ? c.Profile.Learning : 0).ThenBy(c => Far(c, e)))
        foreach (var action in _game.ActionsFor(who, e))
        {
            if (action.Possible) return (who, action);
            refused ??= (who, action);
        }
        return refused;
    }

    private static double Far(Member who, Entity e) => Math.Abs(who.Agent.X - e.Cell.X) + Math.Abs(who.Agent.Z - e.Cell.Z) + 4 * Math.Abs(who.Agent.Y - e.Cell.Y);

    private static string Tint(Color color, string text) => Ui.Tint(color, text);
    private static string Named(Member who) => Tint(TideProps.PartyColors[who.Index], who.First);

    private string HintFor(Int3? goal)
    {
        if (_person is { } person)
        {
            if (PointedMember is not { } mate) return HintForDrowned(person.Agent);
            var help = Helps(mate).FirstOrDefault();
            string more = $"\n{Tint(Ui.Colours.Dim, $"health {mate.Wounds:0} of {mate.Profile.Wounds}, nerve {mate.Nerve:0} of {mate.Profile.Nerve}  -  right click: what can be done")}";
            if (mate.State != MemberState.Well && help.Action != null) return $"{Named(help.Who)}: {help.Action.Label}{Price(help.Action, 0)}{more}";
            return $"{mate.Name}, {mate.Profile.Role}{more}";
        }
        if (_pointed is not { } thing || Offer(thing) is not var (who, action))
        {
            if (goal is not { } cell || !OnGround) return "";
            if (Meant(cell) != cell) return "Down into the cellar";
            double depth = _game.DepthAt(cell);
            return depth < 0.15 ? "" : Tint(TideHud.Sea, $"water {depth:0.0} m deep") + (depth > 0.62 ? "\n" + Tint(Ui.Colours.Bad, "puts out a lamp in the hand" + (depth < 0.97 ? ", but not Berit's" : "")) : "");
        }
        if (!action.Possible) return $"{Capital(_game.Label(thing))}\n{Tint(Ui.Colours.Bad, action.WhyNot!)}";
        if (Naming(action)) return $"{Named(who)}: Bind the tide here with {Lore.Name(Question.What, TideGame.WhichOf(_game.RelicOf(who.Agent)!))} and name the one who called\n{Tint(Ui.Colours.Dim, $"click: choose whom  -  {action.Note}")}";
        return $"{Named(who)}: {action.Label}{Price(action, Choices(thing).Count - 1)}";
    }

    private static bool Naming(TideAction action) => action.Verb.StartsWith(TideVerbs.NameOne, StringComparison.Ordinal);

    private string HintForDrowned(Agent one)
    {
        if (_game.Npcs.BrainOf(one) is not { } brain) return "";
        var prey = _game.Party.FirstOrDefault(m => m.Able && brain.PerceptOf(m.Agent) is { Detected: true });
        return $"One of the Drowned: {(prey == null ? Tint(Ui.Colours.Good, "feels nobody yet") : Tint(Ui.Colours.Bad, $"is after {prey.First}"))}\n{Tint(Ui.Colours.Dim, "does not enter light, and light takes it apart")}";
    }

    private string Price(TideAction action, int more)
    {
        var notes = new List<string>();
        if (Turns) notes.Add($"{action.Cost.ActionPoints} AP");
        else if (action.Cost.Seconds >= 1) notes.Add($"{action.Cost.Seconds:0.#} s");
        if (action.Note.Length > 0) notes.Add(action.Note);
        if (more > 0) notes.Add($"right click: {more} more");
        return notes.Count == 0 ? "" : "\n" + Tint(Ui.Colours.Dim, string.Join("  -  ", notes));
    }

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>All that can be done to a thing: by the chosen, and by the others too, since they may be better at it.</summary>
    private List<(Member Who, TideAction Action)> Choices(Entity e)
    {
        var list = new List<(Member Who, TideAction Action)>();
        foreach (var who in _game.Able.OrderByDescending(c => _selected.Contains(c.Index)))
        {
            if (Turns && who.Agent != _game.Sim.ActiveAgent) continue;
            foreach (var action in _game.ActionsFor(who, e))
                // Clues and doors are worth asking everybody about: the chances differ.
                if (action.Possible && (action.Verb is TideVerbs.Study or TideVerbs.Force || !list.Any(o => o.Action.Verb == action.Verb))) list.Add((who, action));
        }
        return list;
    }

    /// <summary>What the chosen, or else anybody, can do for one of the others.</summary>
    private List<(Member Who, TideAction Action)> Helps(Member other)
    {
        var list = new List<(Member Who, TideAction Action)>();
        foreach (var who in _game.Able.OrderByDescending(c => _selected.Contains(c.Index)))
        {
            if (Turns && who.Agent != _game.Sim.ActiveAgent) continue;
            foreach (var action in _game.ActionsFor(who, other))
                if (action.Possible && !list.Any(o => o.Action.Label == action.Label)) list.Add((who, action));
        }
        return list;
    }

    private void Do(Member who, TideAction action)
    {
        if (!action.Possible) _hud.Say($"{who.First}: {action.WhyNot}.");
        else if (Turns && who.Agent != _game.Sim.ActiveAgent) _hud.Say("Wait for your turn.");
        else if (_game.Order(who, action) is { Accepted: false } refused)
            _hud.Say(refused.Why.Text is { Length: > 0 } why ? $"{who.First}: {why}." : Turns ? $"{who.First} cannot get there and do that with {who.Agent.ActionPoints} action points." : $"{who.First} finds no way there. Is a door jammed, or the water too deep?");
    }

    /// <summary>The same, and the rest of those chosen come along, and the light with them. Not to a door that is shut: they would walk through it and leave it open.</summary>
    private void DoTogether(Member who, TideAction action)
    {
        Do(who, action);
        if (action.Thing is { Placement: not EntityPlacement.Held } && action.Verb != VerbNames.Close && _selected.Count > 1 && _selected.Contains(who.Index)) _game.GoWith(Chosens, who);
    }

    private void LeftClick()
    {
        if (PointedMember is { } mate)
        {
            if (mate.State != MemberState.Well && Helps(mate).FirstOrDefault() is { Action: { } help } first) Do(first.Who, help);
            else Select(mate.Index);
            return;
        }
        if (_pointed != null && Offer(_pointed) is var (who, action))
        {
            // A name is not said by accident: a wrong one costs too much.
            if (action.Possible && Naming(action))
            {
                RightClick();
                return;
            }
            DoTogether(who, action);
            return;
        }
        // Whoever clicks on one of them does not want to walk up to it.
        if (_person != null || Goal() is not { } goal) return;
        if (Turns)
        {
            if (_turns.Waiting == null) _hud.Say("The Drowned are moving.");
            else if (_turns.Route == null) _hud.Say("No way there.");
            else if (!_turns.GoThere()) _hud.Say("Too far for this turn. Enter ends it.");
            return;
        }
        if (!Chosens.Any()) _hud.Say(Leader is { State: MemberState.Frightened } lost ? $"{lost.First} does not listen now." : "Nobody can go there now.");
        else if (_game.OrderMove(Chosens, Meant(goal)) == 0) _hud.Say("No way there. Is a door jammed, or the water too deep?");
    }

    private void RightClick()
    {
        if (PointedMember is { } mate) OpenMenu(Helps(mate), $"Nothing can be done for {mate.First} now.");
        else if (_pointed is { } thing) OpenMenu(Choices(thing), Offer(thing) is { Action: { Possible: false } refused } ? $"{Capital(_game.Label(thing))}: {refused.WhyNot}." : $"Nothing can be done with the {_game.Label(thing)} now.");
    }

    /// <summary>The menu of what somebody has with them; also opened by a right click on their card.</summary>
    private void OpenPockets(int index)
    {
        var who = _game.Party[index];
        if (Paused || Turns && who.Agent != _game.Sim.ActiveAgent) return;
        OpenMenu(_game.ActionsFor(who, who).Where(a => a.Possible).Select(a => (who, a)).ToList(), $"{who.First} can do nothing with what is at hand.");
    }

    private void OpenMenu(List<(Member Who, TideAction Action)> choices, string none)
    {
        if (choices.Count == 0)
        {
            if (none.Length > 0) _hud.Say(none);
            return;
        }
        _menu.Open(_mouse + new Vector2(4, 4), choices.Select<(Member Who, TideAction Action), (string, Action?)>(c =>
            ($"{c.Who.First}: {c.Action.Label}{(Turns ? $" ({c.Action.Cost.ActionPoints} AP)" : "")}{(c.Action.Note.Length > 0 ? $"  -  {c.Action.Note}" : "")}", () => Chosen(c.Who, c.Action))));
    }

    private void Chosen(Member who, TideAction action)
    {
        // Things may have changed while the menu was open.
        var now = action.Thing is { } thing ? _game.ActionsFor(who, thing) : action.Other is { } other ? _game.ActionsFor(who, other) : new List<TideAction>();
        if (now.FirstOrDefault(a => a.Verb == action.Verb && a.Item == action.Item) is { } still) DoTogether(who, still);
        else _hud.Say("That cannot be done any more.");
    }

    /// <summary>Lights or douses, or fills, the lantern among those of the chosen that needs it.</summary>
    private void Lamp(params string[] verbs)
    {
        if (!Chosens.Any(m => _game.LampOf(m) != null)) _hud.Say(Leader is { } dark ? $"{dark.First} has no lantern." : "Nobody there has a lantern.");
        else if (_game.WithLantern(_selected.Order().Select(i => _game.Party[i]), verbs) is var (who, action)) Do(who, action);
        else if (verbs.Contains(TideVerbs.Douse)) _hud.Say("Choose one (1 2 3) to put a lantern out.");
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
            if (Paused) return; // a sheet takes its clicks itself
            else if (button.ButtonIndex == MouseButton.Left) LeftClick();
            else RightClick();
        }
    }

    private void CloseSheet()
    {
        _hud.CloseSheet();
        if (_game.Over) _endShown = false; // the help was asked for from the menu: back to how it ended
        else if (_game.Seconds < 1) _hud.Say("Click the marked floor to go in. A right click shows everything that can be done with a thing.");
    }

    private ulong _giveUpUntil;

    private void KeyPressed(InputEventKey key)
    {
        if (_pause.KeyPressed(key.Keycode)) return;
        switch (key.Keycode)
        {
            case Key.F8 or Key.R when _game.Over || key.Keycode == Key.F8:
                // F8 lies beside F9: an evening under way is only given up if it is pressed twice.
                if (!_game.Over && _game.Seconds >= 1 && Time.GetTicksMsec() > _giveUpUntil)
                {
                    _giveUpUntil = Time.GetTicksMsec() + 4000;
                    _hud.Notice("F8 once more gives this evening up and starts another.");
                    return;
                }
                _giveUpUntil = 0;
                StartAgain();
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
        if (_book.Visible)
        {
            if (key.Keycode is Key.N or Key.Escape or Key.Space or Key.Enter) _book.Close();
            return;
        }
        switch (key.Keycode)
        {
            case Key.Key1 or Key.Key2 or Key.Key3: Select((int)(key.Keycode - Key.Key1)); break;
            case Key.Key4 or Key.Key0: SelectAll(); break;
            case Key.N: OpenBook(); break;
            case Key.L: LightLantern(); break;
            case Key.O: PourOil(); break;
            case Key.G: Lamp(TideVerbs.SetDown); break;
            case Key.V: ShowLit(); break;
            case Key.M: MarkAll(); break;
            case Key.B: _highWalls = !_highWalls; break;
            case Key.F: Faster(); break;
            case Key.Tab: NextFloor(); break;
            case Key.Space:
                _otherFloor = null;
                if (Leader is { } leader) _camera.CenterOn(FeetOf(leader.Agent));
                break;
            case Key.Enter or Key.KpEnter:
                EndTurn(all: key.ShiftPressed);
                break;
            case Key.F5: QuickSave(); break;
            case Key.H or Key.F1: _hud.ShowHelp(); break;
            case Key.P or Key.Escape: _pause.Pause(); break;
        }
    }

    // ---- what keys and buttons do ----

    private GameAction[] Actions() => new GameAction[]
    {
        new("All three", "4", "users", "Choose all three: they go together.", SelectAll) { On = () => _selected.Count > 1, Shown = () => !Turns },
        new("Lantern", "L", "lamp", "Light a lantern. With one of them chosen, also put it out.", LightLantern)
        {
            On = () => Leader is { } who && _game.LampOf(who) is { IsOn: true }, Possible = () => Chosens.Any(m => _game.LampOf(m) != null),
        },
        new("Pour oil", "O", "droplets", "Pour a flask of oil into the lantern that has the least.", PourOil)
        {
            Possible = () => _game.Flasks > 0 && Chosens.Any(m => _game.LampOf(m) != null), Count = () => $"{_game.Flasks}",
        },
        new("Notebook", "N", "book-open", "What the clues say, and who, what and where. Time stands still.", OpenBook) { Count = () => $"{_game.Known.Count()}" },
        new("Light", "V", "eye", "Show the floor that is light enough to keep the Drowned off.", ShowLit) { On = () => _showLit || Turns },
        new("Marks", "M", "sparkles", "Mark everything on this floor that can be used.", MarkAll) { On = () => _allMarks, Shown = () => !Turns },
        new("Floor", "Tab", "layers", "Look at the next floor. Space goes back to whoever is chosen.", NextFloor) { NameNow = () => FloorNames[_shownFloor], On = () => _otherFloor is { } other && other != _leaderFloor },
        new("Faster", "F", "fast-forward", "Three times as fast, and back.", Faster) { On = () => _speed > 1 && !_scripted, Shown = () => !Turns },
        new("Menu", "Esc", "menu", "Pause, save, load, help and settings.", () => _pause.Pause()),
        new("End all", "Shift Enter", "fast-forward", "End the turns of all three for this round.", () => EndTurn(all: true)) { Shown = () => Turns, Possible = () => _turns.Waiting != null },
        new("End turn", "Enter", "skip-forward", "The next in the order takes their turn.", () => EndTurn(all: false)) { Shown = () => Turns, Possible = () => _turns.Waiting != null, Main = true },
    };

    private void LightLantern() => Lamp(TideVerbs.Light, TideVerbs.Douse);
    private void PourOil() => Lamp(TideVerbs.Fill);
    private void OpenBook() => _book.Open();
    private void NextFloor() => _otherFloor = (_shownFloor + 1) % 4;

    private void ShowLit()
    {
        _showLit = !_showLit;
        _litIn = 0;
    }

    private void MarkAll()
    {
        _allMarks = !_allMarks;
        _marksIn = 0;
    }

    private void Faster()
    {
        if (!_scripted) _speed = _speed > 1 ? 1 : 3;
    }

    private void EndTurn(bool all)
    {
        if (_turns.Waiting == null) return;
        if (all) _passRound = _game.Sim.Round;
        _game.Sim.EndTurn();
    }
}
