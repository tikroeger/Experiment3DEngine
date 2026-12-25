using System;
using System.Collections.Generic;
using System.Linq;
using Brigade;
using Godot;
using Sim;

// What the mouse points at, what a click there does, and the keys.
public partial class BrigadeMain
{
    private static readonly Color WalkHere = new(0.45f, 1f, 0.65f), WaterHere = BrigadeHud.Water;

    private Vector2 _mouse;
    private Pointer _pointer = null!;
    /// <summary>The door whose board is pointed at, where the pointer itself sees only the floor beside it.</summary>
    private Entity? _door;
    private Entity? PointedThing => _pointer.Thing ?? _door;
    private bool OnGround => _pointer.OnGround && _door == null;
    /// <summary>The list of calls or the question whether to end is answered by keys; other sheets close with anything.</summary>
    private bool _asksEnd;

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
    }

    // ---- pointing ----

    private void UpdateHover()
    {
        bool idle = _sheets.Shown || _menu.Visible || Pointer.OverControls(_layer, _mouse);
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

    private static string Tint(string color, string text) => $"[color={color}]{text}[/color]";
    private static string NameOf(Person p) => p.IsCrew ? $"[color=#{BrigadeProps.CrewColors[p.Id].ToHtml(false)}]{p.Name}[/color]" : p.Name;

    private string HintFor(Int3? goal, bool more)
    {
        string text = "";
        var click = ClickNow(more);
        if (Storey() is { } storey)
            return $"{Capital(StoreyName(storey))}\n{click.Words}{(Chosen.Contains(_game.Holder) ? Tint("#73bfff", "\nright click: water here") : "")}";
        if (_pointer.Person is { } view && _game.PersonOf(view.Agent) is { } person)
        {
            text = person.IsCrew ? $"{NameOf(person)}, {person.Profile!.Trade}" : $"{person.FullName}: {StateOf(person)}";
        }
        else if (PointedThing is { } thing) text = (_game.IsDoor(thing) ? $"{Capital(BrigadeGame.Label(thing))} of {_game.DoorPlace(thing)}" : Capital(BrigadeGame.Label(thing))) + DoorState(thing);
        if (click.Words.Length > 0) text += (text.Length > 0 ? "\n" : "") + click.Words;
        if (Aim() is { } at && Chosen.Contains(_game.Holder) && _game.Holder is { } holder)
        {
            var (hit, arrives) = _game.Stream(holder.Cell, at, _game.SprayReach);
            text += (text.Length > 0 ? "\n" : "") + (arrives ? Tint("#73bfff", "right click: water here") : Tint("#a8adb8", hit == holder.Cell ? "right click: water, but something is in the way" : "right click: water, falls short"));
        }
        else if (text.Length > 0 && Choices().Count > 1) text += Tint("#a8adb8", "\nright click: more");
        if (text.Length == 0 && goal is { } cell && Leader != null)
        {
            var room = _game.RoomAt(cell);
            text = Capital(_game.PlaceLabel(cell)) + (room != null ? _game.Searched.Contains(room.Name) ? Tint("#86e58f", "\nsearched") : Tint("#a8adb8", "\nF: search this room") : "");
        }
        return text;
    }

    private static string StateOf(Person p) => p.State switch
    {
        PersonState.Asleep => "asleep",
        PersonState.Hiding => "hides",
        PersonState.Down => Tint("#ff7a62", "unconscious"),
        PersonState.Dead => "dead",
        PersonState.Safe => Tint("#86e58f", "safe"),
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
        var best = Best();
        // With somebody else chosen a click on the one with the nozzle is to help them; on all others of the crew it chooses.
        if (_pointer.Person is { } view && _game.PersonOf(view.Agent) is { IsCrew: true, OnFeet: true } mate && (more || best == null || mate != _game.Holder || _selected.Contains(mate.Id)))
        {
            bool chosen = _selected.Contains(mate.Id);
            string words = more ? !chosen ? "click: choose as well" : _selected.Count > 1 ? "click: leave out" : "" : !chosen || _selected.Count > 1 ? "click: choose" : "";
            return new(words.Length > 0 ? Tint("#a8adb8", words) : "", () => Select(mate.Id, more));
        }
        if (Storey() is { } storey) return new("click: look inside", () => _floor = storey);
        if (best != null)
            return new(best.WhyNot.IsNone ? $"{NameOf(best.Who)}: {best.Label}{(best.Note.Length > 0 ? Tint("#a8adb8", "  - " + best.Note) : "")}"
                : $"{best.Label}: {Tint("#ff9a80", best.WhyNot.Text ?? "")}", () => Do(best));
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
            UpdateHover(); // for exactly where the click was, not where the mouse was a frame ago
            if (_sheets.Shown) CloseSheet();
            else if (button.ButtonIndex == MouseButton.Left) LeftClick(button.ShiftPressed);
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

    private void CloseSheet()
    {
        // The result stays, and a call has to be chosen.
        if (_game.Over || _sheets.Choosing) return;
        _asksEnd = false;
        _sheets.Close();
        // Time stands still until the first orders are given: see BrigadeAdvice.
        if (_game.Seconds < 1) _paused = true;
    }

    private void KeyPressed(InputEventKey key)
    {
        if (_sheets.Shown && SheetKey(key.Keycode)) return;
        if (key.Keycode is Key.C or Key.T or Key.L or Key.F or Key.O or Key.G or Key.Backspace && !SomebodyListens()) return;
        switch (key.Keycode)
        {
            case >= Key.Key1 and <= Key.Key4: Select((int)(key.Keycode - Key.Key1), key.ShiftPressed); break;
            case Key.Key5: foreach (var p in _game.Crew.Where(c => c.OnFeet)) _selected.Add(p.Id); break;
            case Key.Space: _paused = !_paused; break;
            case Key.Comma: _pace = Math.Max(0, _pace - 1); break;
            case Key.Period: _pace = Math.Min(Paces.Length - 1, _pace + 1); break;
            case Key.C:
                bool crawl = Chosen.Any(p => !p.Crawls);
                foreach (var p in Chosen) _game.SetCrawling(p, crawl);
                _hud.Say(crawl ? "Crawling: slow, but there is more air near the floor." : "On their feet again.");
                break;
            case Key.T:
                bool shut = Chosen.Any(p => !p.ShutsDoors);
                foreach (var p in Chosen) _game.SetShutsDoors(p, shut);
                _hud.Say(shut ? "Doors are shut behind." : "Doors are left open behind.");
                break;
            case Key.L: foreach (var p in Chosen.ToList()) Answer(p, _game.GoOut(p)); break;
            case Key.F: SearchHere(); break;
            case Key.O:
                if ((Chosen.OrderBy(p => p.Profile!.Axe).FirstOrDefault()) is { } opener) Answer(opener, _game.OpenHatch(opener));
                break;
            case Key.G:
                foreach (var p in Chosen.ToList())
                    if (_game.Holder == p) _game.DropNozzle();
                    else if (p.Carrying >= 0 || _game.Residents.Any(r => r.Leader == p.Id)) _game.LetGo(p);
                    else _hud.Say($"{p.Name} has nothing to put down.");
                break;
            case Key.Backspace: foreach (var p in Chosen.ToList()) _game.Halt(p); break;
            case Key.Tab: _floor = null; break;
            case Key.Pageup or Key.R: _floor = Math.Min(ShownFloor + 1, _game.Call.Storeys - 1); break;
            case Key.Pagedown or Key.V: _floor = Math.Max((_closed ? 1 : ShownFloor) - 1, 0); break;
            case Key.B: _highWalls = !_highWalls; break;
            case Key.H or Key.F1: _sheets.ShowHelp(_game); break;
            case Key.F5: QuickSave(); break;
            case Key.F8: _sheets.ShowCalls(Godot.FileAccess.FileExists(_savePath)); break;
            case Key.F9: QuickLoad(); break;
            case Key.Enter or Key.KpEnter when _game.CanEnd && _game.Seconds > 5:
                _asksEnd = true;
                _sheets.AskEnd(_game);
                break;
            case Key.Enter or Key.KpEnter: _hud.Say("The call can be ended when the whole crew is outside: 5 chooses all four, L gets them out."); break;
        }
    }

    /// <summary>Keys that mean something while a sheet is up. Any other closes it.</summary>
    private bool SheetKey(Key key)
    {
        if (key == Key.F9) { QuickLoad(); return true; }
        if (key == Key.F8) { _sheets.ShowCalls(Godot.FileAccess.FileExists(_savePath)); return true; }
        if (_sheets.Choosing)
        {
            var calls = CallBook.Load().Calls;
            if (key >= Key.Key1 && key < Key.Key1 + calls.Length) Begin(new BrigadeOptions { Call = calls[key - Key.Key1].Name, Seed = NewSeed() });
            else if (key == Key.Escape && _game.Seconds > 1 && !_game.Over) _sheets.Close();
            return true;
        }
        if (_game.Over)
        {
            if (key == Key.R) Begin(_game.Options);
            if (key == Key.N) Begin(_game.Options with { Seed = NewSeed() });
            return true;
        }
        bool end = _asksEnd && key is Key.Enter or Key.KpEnter;
        CloseSheet();
        if (end) _game.EndCall();
        return true;
    }

    private void Answer(Person who, Reason why)
    {
        if (!why.IsNone) _hud.Say($"{who.Name}: {why.Text}", true);
    }

    /// <summary>The room under the mouse, or else the one somebody stands in.</summary>
    private void SearchHere()
    {
        if (Chosen.FirstOrDefault() is not { } first) return;
        var room = _pointer.Cell is { } c && (_game.RoomAt(c) ?? _game.RoomAt(c + Int3.Up)) is { } pointed ? pointed : _game.RoomAt(first.Cell);
        if (room == null) { _hud.Say("F searches the room under the mouse. Look at another floor with R and V."); return; }
        // Several chosen share the rooms of a flat.
        var rest = _world.Zones.All.Where(z => z.HasTag("room") && z != room && z.Name.StartsWith(room.Name[..room.Name.IndexOf('_')], StringComparison.Ordinal) && !_game.Searched.Contains(z.Name));
        foreach (var (p, z) in Chosen.ToList().Zip(rest.Prepend(room))) Answer(p, _game.Search(p, z));
    }
}
