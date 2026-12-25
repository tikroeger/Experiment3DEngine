using System;
using System.Collections.Generic;
using System.Linq;
using Brigade;
using Godot;
using Sim;

// What the mouse points at, what a click there does, and the keys.
public partial class BrigadeMain
{
    private static Color WalkHere => Ui.Colours.Walk;

    private Vector2 _mouse;
    private Pointer _pointer = null!;
    /// <summary>The door whose board is pointed at, where the pointer itself sees only the floor beside it.</summary>
    private Entity? _door;
    private Entity? PointedThing => _pointer.Thing ?? _door;
    private bool OnGround => _pointer.OnGround && _door == null;
    /// <summary>"Search" was asked for without a room to search: the next click on one names it.</summary>
    private bool _seeking;

    /// <summary>One thing somebody can be told to do, as the menu and the words beside the mouse show it.</summary>
    private sealed record Choice(Person Who, string Label, Reason WhyNot, Func<Reason> Give, string Note = "");

    /// <summary>Whoever of the chosen comes first; the one the view follows.</summary>
    private Person? Leader => _selected.Count == 0 ? null : _game.People[_selected.Min()];
    private IEnumerable<Person> Chosen => _selected.Select(i => _game.People[i]).Where(p => p.OnFeet);

    private void Select(int index, bool more = false)
    {
        if (!more) _selected.Clear();
        if (more && _selected.Contains(index) && _selected.Count > 1) _selected.Remove(index);
        else _selected.Add(index);
        _floor = null;
        _seeking = false;
    }

    // ---- pointing ----

    private void UpdateHover()
    {
        bool idle = Covered || _menu.Visible || Pointer.OverControls(_layer, _mouse);
        if (idle) _pointer.Clear();
        else _pointer.Update(_camera, _mouse);
        _door = idle || _pointer.Thing != null || _pointer.Person != null ? null : _doors.Pick(_pointer.From, _pointer.Along);
        _things.Highlight = PointedThing?.Id;
        var goal = OnGround ? _pointer.Standing() : null;
        _cursor.Visible = goal != null && Storey() == null && !(_pointer.Person != null || PointedThing != null);
        if (goal is { } cell) _cursor.Position = new Vector3(cell.X + 0.5f, Nav.FeetHeight(_world, cell), cell.Z + 0.5f);
        _cursor.Color = WalkHere;
        _hud.Hint(idle ? "" : HintFor(goal, Input.IsKeyPressed(Key.Shift)), _mouse);
    }

    /// <summary>From outside a click on the house looks into the storey that is pointed at. Its doors to the street are doors all the same.</summary>
    private int? Storey()
    {
        if (!_closed || _pointer.Person != null || PointedThing is { } e && !_game.IsWindow(e) || _pointer.Point is not { } at) return null;
        var house = _game.House;
        if (at.X < house.Min.X - 0.3f || at.X > house.Max.X + 1.3f || at.Z < house.Min.Z - 0.3f || at.Z > house.Max.Z + 1.3f || at.Y < house.Min.Y + 0.05f) return null;
        return Math.Clamp((int)((at.Y - house.Min.Y) / 3), 0, _game.Call.Storeys - 1);
    }

    private static string Dim(string text) => Ui.Tint(Ui.Colours.Dim, text);
    private static string Wet(string text) => Ui.Tint(BrigadeHud.Water, text);
    private static string NameOf(Person p) => p.IsCrew ? $"[color=#{BrigadeProps.CrewColors[p.Id].ToHtml(false)}]{p.Name}[/color]" : p.Name;

    private string HintFor(Int3? goal, bool more)
    {
        string text = "";
        var click = ClickNow(more);
        if (Storey() is { } storey)
            return $"{(_seeking ? Ui.Tint(Ui.Colours.Accent, "Which room is to be searched?") + "\n" : "")}{Capital(StoreyName(storey))}\n{click.Words}{(Chosen.Contains(_game.Holder) ? Wet("\nright click: water here") : "")}";
        if (_seeking) return click.Words;
        if (_pointer.Person is { } view && _game.PersonOf(view.Agent) is { } person)
        {
            text = person.IsCrew ? $"{NameOf(person)}, {person.Profile!.Trade}" : $"{person.FullName}: {StateOf(person)}";
        }
        else if (PointedThing is { } thing) text = (_game.IsDoor(thing) ? $"{Capital(BrigadeGame.Label(thing))} of {_game.DoorPlace(thing)}" : Capital(BrigadeGame.Label(thing))) + DoorState(thing);
        if (click.Words.Length > 0) text += (text.Length > 0 ? "\n" : "") + click.Words;
        if (Aim() is { } at && Chosen.Contains(_game.Holder) && _game.Holder is { } holder)
        {
            var (hit, arrives) = _game.Stream(holder.Cell, at, _game.SprayReach);
            text += (text.Length > 0 ? "\n" : "") + (arrives ? Wet("right click: water here") : Dim(hit == holder.Cell ? "right click: water, but something is in the way" : "right click: water, falls short"));
        }
        else if (text.Length > 0 && Choices().Count > 1) text += Dim("\nright click: more");
        if (text.Length == 0 && goal is { } cell && Leader != null)
        {
            var room = _game.RoomAt(cell);
            text = Capital(_game.PlaceLabel(cell)) + (room != null ? _game.Searched.Contains(room.Name) ? Ui.Tint(Ui.Colours.Good, "\nsearched") : Dim("\nF: search this room") : "");
        }
        return text;
    }

    private static string StateOf(Person p) => p.State switch
    {
        PersonState.Asleep => "asleep",
        PersonState.Hiding => "hides",
        PersonState.Down => Ui.Tint(Ui.Colours.Bad, "unconscious"),
        PersonState.Dead => "dead",
        PersonState.Safe => Ui.Tint(Ui.Colours.Good, "safe"),
        PersonState.Carried => "in good hands",
        _ => p.Leader >= 0 ? "follows" : "afraid",
    };

    private string DoorState(Entity e)
    {
        if (!_game.IsDoor(e) && !_game.IsWindow(e)) return "";
        string felt = e.Get(BrigadeKeys.Felt).AsText;
        string state = e.Get(BrigadeKeys.Broken).AsBool ? "broken" : e.IsOpen ? "open" : e.IsLocked ? "locked" : "shut";
        return $", {state}{(felt.Length > 0 && !e.IsOpen ? $", felt {felt}" : "")}";
    }

    // ---- what can be done with what the mouse points at ----

    private Choice Make(Person who, string label, PersonTask task, string note = "") => new(who, label, _game.WhyNot(who, task), () => _game.Order(who, task), note);

    /// <summary>All that the chosen, and then the others, can do here. The first that is possible is what a click does.</summary>
    private List<Choice> Choices()
    {
        var list = new List<Choice>();
        var crew = _game.Crew.Where(c => c.OnFeet).OrderByDescending(c => _selected.Contains(c.Id)).ToList();
        if (crew.Count == 0) return list;
        var first = Chosen.FirstOrDefault() ?? crew[0];
        if (_pointer.Person is { } view && _game.PersonOf(view.Agent) is { } person)
        {
            if (person == _game.Holder && person != first) list.Add(Make(first, "help with the hose", new(TaskKind.Help, _game.NozzleCell, person.Id)));
            else if (!person.Out && (!person.IsCrew || person.State == PersonState.Down))
            {
                bool carried = person.State is PersonState.Down || person.Kind == PersonKind.Child;
                foreach (var c in crew) list.Add(Make(c, carried ? $"carry {person.Name} out" : $"lead {person.Name} out", new(TaskKind.Take, person.Cell, person.Id, "out")));
            }
            return list;
        }
        if (PointedThing is { } e)
        {
            if (_game.IsDoor(e) || _game.IsWindow(e))
            {
                string what = _game.IsDoor(e) ? "the door" : "the window";
                bool magdaNear = e.IsLocked;
                var hand = magdaNear ? crew.FirstOrDefault(c => c.Profile!.Axe <= 1 && _selected.Contains(c.Id)) ?? first : first;
                if (e.IsLocked) list.Add(Make(hand, $"break {what} open", new(TaskKind.Force, e.Cell, e.Id), $"{3 * hand.Profile!.Axe:0} s"));
                else if (e.IsOpen) list.Add(Make(first, $"shut {what}", new(TaskKind.Shut, e.Cell, e.Id)));
                else list.Add(Make(first, $"open {what}", new(TaskKind.Open, e.Cell, e.Id)));
                if (_game.IsDoor(e) && !e.IsOpen) list.Add(Make(first, "feel the door", new(TaskKind.Feel, e.Cell, e.Id)));
                if (_game.IsWindow(e) && !e.IsOpen) list.Add(Make(first, "smash the window", new(TaskKind.Force, e.Cell, e.Id), "it stays open"));
                if (_game.IsWindow(e) && e.IsOpen && !_game.Outside(first.Cell)) list.Add(Make(first, "jump into the sheet", new(TaskKind.Jump, e.Cell, e.Id), "it hurts"));
                if (!e.IsOpen && _game.IsDoor(e))
                    foreach (var c in crew.Where(c => c != hand && c.Profile!.Axe <= 1)) list.Add(Make(c, $"break {what} open", new(TaskKind.Force, e.Cell, e.Id), "3 s, it stays open"));
            }
            else if (e.Def.Name == "hydrant") foreach (var c in crew) list.Add(Make(c, "connect the hydrant", new(TaskKind.Hydrant, e.Cell, e.Id)));
            else if (e.Def.Name == BrigadeDefs.Skylight) foreach (var c in crew.OrderBy(c => c.Profile!.Axe)) list.Add(Make(c, "open the hatch", new(TaskKind.Hatch, e.Cell), "from the top landing"));
            else if (e.Def.Name == "fire_engine")
            {
                if (_game.Holder == null && _game.NozzleCell == _game.Hose[0]) list.Add(Make(first, "take the nozzle", new(TaskKind.Nozzle, _game.NozzleCell)));
                list.Add(new(first, "back to the engine", Reason.None, () => _game.GoOut(first), "to catch some breath"));
            }
            return list;
        }
        if (_pointer.Standing() is { } cell)
        {
            if (_game.Holder == null && BrigadeNear(cell, _game.NozzleCell)) list.Add(Make(first, "take the nozzle", new(TaskKind.Nozzle, _game.NozzleCell)));
            if (_game.RoomAt(cell) is { } room && !_game.Searched.Contains(room.Name))
                foreach (var c in crew) list.Add(Make(c, "search this room", new(TaskKind.Search, room.Bounds.Min, Zone: room.Name)));
        }
        return list;

        static bool BrigadeNear(Int3 a, Int3 b) => a == b || a.Y == b.Y && Math.Abs(a.X - b.X) + Math.Abs(a.Z - b.Z) == 1;
    }

    /// <summary>What a left click does, or why it cannot. On bare floor it is to walk there, which needs no words.</summary>
    private Choice? Best()
    {
        var all = Choices();
        if (OnGround) return all.FirstOrDefault(c => c.Label == "take the nozzle" && c.WhyNot.IsNone);
        return all.FirstOrDefault(c => c.WhyNot.IsNone && _selected.Contains(c.Who.Id)) ?? all.FirstOrDefault(c => _selected.Contains(c.Who.Id));
    }

    private void Do(Choice choice) => Answer(choice.Who, choice.Give());

    /// <summary>Where the water would be sent: what is pointed at, or the place on the wall or floor there.</summary>
    private Int3? Aim() => PointedThing is { } e ? e.Cell : _pointer.Person is { } p ? p.Agent.Cell : _pointer.Cell;

    // ---- the mouse ----

    /// <summary>What a left click does where the mouse is, and the words beside the mouse that say so; "" where it needs none.</summary>
    private readonly record struct ClickMeaning(string Words, Action Act);

    /// <summary>The one place where it is decided what a left click means: the words beside the mouse and the click itself both ask here.</summary>
    /// <param name="more">Shift is held.</param>
    private ClickMeaning ClickNow(bool more)
    {
        if (_seeking && Storey() == null)
            return PointedRoom is { } wanted ? new($"click: search the {_game.PlaceLabel(wanted.Bounds.Min)}", () => SearchRooms(wanted))
                : new(Ui.Tint(Ui.Colours.Accent, "Which room is to be searched?"), () => _hud.Say("That is no room of a flat. Esc leaves it."));
        var best = Best();
        // With somebody else chosen a click on the one with the nozzle is to help them; on all others of the crew it chooses.
        if (_pointer.Person is { } view && _game.PersonOf(view.Agent) is { IsCrew: true, OnFeet: true } mate && (more || best == null || mate != _game.Holder || _selected.Contains(mate.Id)))
        {
            bool chosen = _selected.Contains(mate.Id);
            string words = more ? !chosen ? "click: choose as well" : _selected.Count > 1 ? "click: leave out" : "" : !chosen || _selected.Count > 1 ? "click: choose" : "";
            return new(words.Length > 0 ? Dim(words) : "", () => Select(mate.Id, more));
        }
        if (Storey() is { } storey) return new("click: look inside", () => _floor = storey);
        if (best != null)
            return new(best.WhyNot.IsNone ? $"{NameOf(best.Who)}: {best.Label}{(best.Note.Length > 0 ? Dim("  - " + best.Note) : "")}"
                : $"{best.Label}: {Ui.Tint(Ui.Colours.Bad, best.WhyNot.Text ?? "")}", () => Do(best));
        if (_pointer.Person != null) return new("", () => { });
        return new("", GoThere);
    }

    private void LeftClick(bool more) => ClickNow(more).Act();

    /// <summary>On bare floor: those chosen walk there.</summary>
    private void GoThere()
    {
        if (!SomebodyListens()) return;
        if (_pointer.Standing() is not { } goal)
        {
            if (_pointer.Point != null) _hud.Say("Nobody can stand there.", true);
            return;
        }
        foreach (var p in Chosen.ToList()) Answer(p, _game.Go(p, goal));
    }

    private void RightClick()
    {
        if (_seeking)
        {
            _seeking = false;
            return;
        }
        // Whoever has the nozzle points it; for everybody else it is the menu.
        if (_game.Holder is { } holder && _selected.Count == 1 && _selected.Contains(holder.Id) && Aim() is { } at)
        {
            var why = _game.Spray(at);
            if (!why.IsNone) _hud.Say($"{holder.Name}: {why.Text}", true);
            else if (!_game.Stream(holder.Cell, at, _game.SprayReach).Arrives) _hud.Say($"{holder.Name}: the water does not get there, I have to go nearer.", true);
            return;
        }
        var choices = Choices();
        if (_pointer.Cell is { } cell && _game.Holder is { } nozzle)
            choices.Add(new(nozzle, "water here", Reason.None, () => _game.Spray(cell)));
        if (choices.Count == 0)
        {
            _hud.Say("There is nothing to be done there. A left click on the floor sends somebody.");
            return;
        }
        _menu.Open(_mouse + new Vector2(4, 4), choices.Select<Choice, (string, Action?)>(c =>
            ($"{c.Who.Name}: {c.Label}{(c.Note.Length > 0 ? $"  -  {c.Note}" : "")}{(c.WhyNot.IsNone ? "" : $"  ({c.WhyNot.Text})")}", c.WhyNot.IsNone ? () => Do(c) : null)));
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
            UpdateHover(); // for exactly where the click was, not where the mouse was a frame ago
            if (button.ButtonIndex == MouseButton.Left) LeftClick(button.ShiftPressed);
            else RightClick();
        }
    }

    /// <summary>Is anybody chosen who can still be told something? If not, says so.</summary>
    private bool SomebodyListens()
    {
        if (Chosen.Any()) return true;
        _hud.Say(Leader is { } gone ? $"{gone.Name} cannot do anything any more. Choose somebody else (1 to 4)." : "Choose somebody first: 1 to 4.", true);
        return false;
    }

    private void ShowCalls() => _sheets.ShowCalls(HasSave, back: !_standIn);

    /// <summary>Puts a page away. Before a call is chosen, and after one is over, there is another to go back to.</summary>
    private void CloseSheet()
    {
        if (_standIn) ShowCalls();
        else if (_game.Over) _sheets.ShowEnd(_game, _game.Result!, HasSave);
        else
        {
            _sheets.Close();
            // Time stands still until the first orders are given: see BrigadeAdvice.
            if (_game.Seconds < 1) _paused = true;
        }
    }

    private void KeyPressed(InputEventKey key)
    {
        if (_pause.KeyPressed(key.Keycode)) return;
        if (_sheets.Shown)
        {
            SheetKey(key.Keycode);
            return;
        }
        switch (key.Keycode)
        {
            case >= Key.Key1 and <= Key.Key4: Select((int)(key.Keycode - Key.Key1), key.ShiftPressed); break;
            case Key.Key5: foreach (var p in _game.Crew.Where(c => c.OnFeet)) _selected.Add(p.Id); break;
            case Key.Space: StopTime(); break;
            case Key.Comma: _pace = Math.Max(0, _pace - 1); break;
            case Key.Period: _pace = Math.Min(Paces.Length - 1, _pace + 1); break;
            case Key.C: Crawl(); break;
            case Key.T: ShutDoors(); break;
            case Key.L: GetOut(); break;
            case Key.F: SearchHere(); break;
            case Key.O: OpenHatch(); break;
            case Key.G: PutDown(); break;
            case Key.Backspace: if (SomebodyListens()) foreach (var p in Chosen.ToList()) _game.Halt(p); break;
            case Key.Tab: _floor = null; break;
            case Key.Pageup or Key.R: _floor = Math.Min(ShownFloor + 1, _game.Call.Storeys - 1); break;
            case Key.Pagedown or Key.V: _floor = Math.Max((_closed ? 1 : ShownFloor) - 1, 0); break;
            case Key.B: _highWalls = !_highWalls; break;
            case Key.H or Key.F1: _sheets.ShowHelp(_game); break;
            case Key.F5: QuickSave(); break;
            case Key.F8: ShowCalls(); break;
            case Key.F9: QuickLoad(); break;
            case Key.Enter or Key.KpEnter: AskEnd(); break;
            case Key.Escape:
                if (_seeking) _seeking = false;
                else _pause.Pause();
                break;
            case Key.P: _pause.Pause(); break;
        }
    }

    /// <summary>Keys while a page is up.</summary>
    private void SheetKey(Key key)
    {
        bool enter = key is Key.Enter or Key.KpEnter;
        switch (key)
        {
            case Key.F9:
                QuickLoad();
                return;
            case Key.F8:
                ShowCalls();
                return;
            // From the result, and before a call is chosen, there is nothing to go back to but the menu.
            case Key.Escape or Key.P when _sheets.On == BrigadeSheets.Page.End || _sheets.On == BrigadeSheets.Page.Calls && _standIn:
                _pause.Pause();
                return;
        }
        switch (_sheets.On)
        {
            case BrigadeSheets.Page.Calls:
                var calls = CallBook.Load().Calls;
                if (key >= Key.Key1 && key < Key.Key1 + calls.Length) Begin(new BrigadeOptions { Call = calls[key - Key.Key1].Name, Seed = NewSeed() });
                else if (key == Key.Escape || enter && !_standIn) CloseSheet();
                break;
            case BrigadeSheets.Page.End:
                if (enter || key == Key.R) Begin(_game.Options);
                else if (key == Key.N) Begin(_game.Options with { Seed = NewSeed() });
                break;
            case BrigadeSheets.Page.Question when enter:
                EndCall();
                break;
            default:
                if (enter || key is Key.Space or Key.Escape or Key.H or Key.P) CloseSheet();
                break;
        }
    }

    // ---- what keys and buttons do ----

    /// <summary>All of the crew are out, and have been in: the call can be ended.</summary>
    private bool MayEnd => _game.CanEnd && _game.Seconds > 20;
    private bool HasHandsFull(Person p) => _game.Holder == p || p.Carrying >= 0 || _game.Residents.Any(r => r.Leader == p.Id);

    // What comes and goes stands on the left, so that nothing else moves with it. Nine at most: the end takes the place of the hatch.
    private GameAction[] Actions() => new GameAction[]
    {
        new("End call", "Enter", "list-checks", "The whole crew is outside. Whoever is still in the house is given up.", AskEnd) { Shown = () => MayEnd, Main = true },
        new("Put down", "G", "hand", "Put down the nozzle, or whoever is carried or led.", PutDown) { Shown = () => Chosen.Any(HasHandsFull) },
        new("Hatch", "O", "wind", "Open the hatch over the stairs, from the top landing: the smoke goes out there.", OpenHatch) { Shown = () => !MayEnd && _game.Find("skylight") is { IsOpen: false } },
        new("Crawl", "C", "footprints", "Slow, but there is more air near the floor.", Crawl) { On = () => Chosen.Any() && Chosen.All(p => p.Crawls) },
        new("Doors", "T", "door-open", "Lit: they shut doors behind them. Otherwise they leave them open.", ShutDoors) { On = () => Chosen.Any() && Chosen.All(p => p.ShutsDoors) },
        new("Search", "F", "search", "Search the room under the mouse, or the one that is clicked next.", SearchHere) { On = () => _seeking },
        new("Get out", "L", "log-out", "Out to the engine, with whoever they lead or carry. Breath comes back there.", GetOut),
        new("Follow", "Tab", "eye", "Back to the floor of whoever is chosen.", () => _floor = null) { Possible = () => _floor != null },
        new("Stop time", "Space", "pause", "Orders can be given while time stands still. Comma and full stop: slower, faster.", StopTime) { NameNow = () => _paused ? "Go on" : "Stop time", On = () => _paused },
        new("Menu", "Esc", "menu", "Pause, save, load, help and settings.", () => _pause.Pause()),
    };

    private void StopTime() => _paused = !_paused;

    private void Crawl()
    {
        if (!SomebodyListens()) return;
        bool crawl = Chosen.Any(p => !p.Crawls);
        foreach (var p in Chosen) _game.SetCrawling(p, crawl);
        _hud.Say(crawl ? "Crawling: slow, but there is more air near the floor." : "On their feet again.");
    }

    private void ShutDoors()
    {
        if (!SomebodyListens()) return;
        bool shut = Chosen.Any(p => !p.ShutsDoors);
        foreach (var p in Chosen) _game.SetShutsDoors(p, shut);
        _hud.Say(shut ? "Doors are shut behind." : "Doors are left open behind.");
    }

    private void GetOut()
    {
        if (!SomebodyListens()) return;
        foreach (var p in Chosen.ToList()) Answer(p, _game.GoOut(p));
    }

    private void OpenHatch()
    {
        if (SomebodyListens() && Chosen.OrderBy(p => p.Profile!.Axe).FirstOrDefault() is { } opener) Answer(opener, _game.OpenHatch(opener));
    }

    private void PutDown()
    {
        if (!SomebodyListens()) return;
        foreach (var p in Chosen.ToList())
            if (_game.Holder == p) _game.DropNozzle();
            else if (HasHandsFull(p)) _game.LetGo(p);
            else _hud.Say($"{p.Name} has nothing to put down.");
    }

    private void AskEnd()
    {
        if (_game.CanEnd && _game.Seconds > 5) _sheets.AskEnd(_game);
        else _hud.Say("The call can be ended when the whole crew is outside: 5 chooses all four, L gets them out.");
    }

    private void EndCall()
    {
        _sheets.Close();
        _game.EndCall();
    }

    private void Answer(Person who, Reason why)
    {
        if (!why.IsNone) _hud.Say($"{who.Name}: {why.Text}", true);
    }

    /// <summary>The room the mouse points at.</summary>
    private Zone? PointedRoom => _pointer.Cell is { } c ? _game.RoomAt(c) ?? _game.RoomAt(c + Int3.Up) : null;

    /// <summary>The room under the mouse, or else the one somebody stands in, or else the one that is clicked next.</summary>
    private void SearchHere()
    {
        if (!SomebodyListens() || Chosen.FirstOrDefault() is not { } first) return;
        var own = _game.RoomAt(first.Cell);
        if (PointedRoom is { } pointed) SearchRooms(pointed);
        else if (own != null && !_game.Searched.Contains(own.Name)) SearchRooms(own);
        else
        {
            _seeking = !_seeking;
            if (_seeking) _hud.Say("Click the room that is to be searched. R and V show the other floors.");
        }
    }

    /// <summary>Several chosen share the rooms of a flat.</summary>
    private void SearchRooms(Zone room)
    {
        _seeking = false;
        var rest = _world.Zones.All.Where(z => z.HasTag("room") && z != room && z.Name.StartsWith(room.Name[..room.Name.IndexOf('_')], StringComparison.Ordinal) && !_game.Searched.Contains(z.Name));
        foreach (var (p, z) in Chosen.ToList().Zip(rest.Prepend(room))) Answer(p, _game.Search(p, z));
    }
}
