using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

// What the mouse points at, what a click does, and the keys.
public partial class PlantMain
{
    private Vector2 _mouse;
    private Entity? _selected, _pointed;

    // ---- pointing ----

    private void UpdateHover()
    {
        bool idle = Covered || _menu.Visible || Pointer.OverControls(_layer, _mouse);
        _pointer.Update(_camera, _mouse);
        if (idle) _pointer.Clear();
        _cursor.Point(idle);
        if (_selected is { Alive: false }) _selected = null;
        _pointed = _cursor.Tool == BuildTool.None && !idle ? _cursor.Under()?.Entity : null;
        _hud.Hint(idle ? "" : _cursor.Tool != BuildTool.None ? _cursor.Text : HintOf(_pointed), _mouse);

        var goal = !idle && _cursor.Tool == BuildTool.None && _pointer.OnGround && _cursor.Under() == null ? _pointer.Standing() : null;
        _spot.Visible = goal != null;
        if (goal is { } g) _spot.Position = new Vector3(g.X + 0.5f, Nav.FeetHeight(_site.World, g), g.Z + 0.5f);
        foreach (var view in _people) view.Selected = view.Agent == Foreman;

        _tags.Lines.Clear();
        if (_cursor.Source is { } source && _pointer.Point is { } to) _tags.Lines.Add((Middle(source), to, Ui.Colours.Aim));
        LinksOf(_cursor.Source ?? _selected ?? _pointed);
    }

    private static Vector3 Middle(Entity e) => new(e.Cell.X + e.Size.X / 2f, e.Cell.Y + e.Size.Y * 0.6f, e.Cell.Z + e.Size.Z / 2f);

    /// <summary>What a thing goes by and sets, and who sets it; where goods come from and go to.</summary>
    private void LinksOf(Entity? of)
    {
        if (of is not { Alive: true }) return;
        string name = of.Get(InstrumentKeys.Name).AsText;
        // What each kind of line means is known only here: blue for what is read, green for what is set, orange for goods.
        Color reads = new(0.55f, 0.85f, 1f), sets = Ui.Colours.Good, brings = Ui.Colours.Warn;
        foreach (var e in _sim.Entities.All)
        {
            if (e.Placement != EntityPlacement.Cells) continue;
            string gauge = e.Get(InstrumentKeys.Gauge).AsText, machine = e.Get(InstrumentKeys.Sets).AsText;
            if (gauge.Length == 0 && machine.Length == 0) continue;
            if (gauge.Length > 0 && (e == of || gauge == name) && Named(gauge) is { } g) _tags.Lines.Add((Middle(g), Middle(e), reads));
            if (machine.Length > 0 && (e == of || machine == name) && Named(machine) is { } m) _tags.Lines.Add((Middle(e), Middle(m), sets));
        }
        foreach (var haul in _sim.Crew.Hauls)
            if ((haul.From.EntityId == of.Id || haul.To.EntityId == of.Id) && _sim.Entities.Get(haul.From.EntityId) is { } a && _sim.Entities.Get(haul.To.EntityId) is { } b)
                _tags.Lines.Add((Middle(a), Middle(b), brings));
        Entity? Named(string n) => _sim.Entities.All.FirstOrDefault(e => e.Get(InstrumentKeys.Name).AsText == n);
    }

    private string HintOf(Entity? e)
    {
        if (e == null) return "";
        string words = $"[b]{TitleOf(e)}[/b]";
        string more = _selected == null ? "\n" + Ui.Tint(Ui.Colours.Dim, "Right click: what can be done") : "";
        if (_sim.Machines.Of(e) is not { } m) return words + more;
        if (m.Gauge is { } gauge) return $"{words}  {MachineView.Words(gauge.Quantity, _sim.Networks.Read(gauge))}{more}";
        string trouble = MachineView.Trouble(m);
        return words + (trouble != "" ? "\n" + Ui.Tint(Ui.Colours.Warn, trouble) : m.Runs ? "\n" + Ui.Tint(Ui.Colours.Good, "runs") : MachineView.Rests(m) ? "\n" + Ui.Tint(Ui.Colours.Dim, "rests: nobody wants more") : "") + more;
    }

    private static string Capital(string words) => char.ToUpperInvariant(words[0]) + words[1..];

    private static string TitleOf(Entity e) => e.Get(InstrumentKeys.Name) is { Kind: EntityValueKind.Text } name && name.AsText.Replace('_', ' ') != PlantSite.Title(e.Def.Name)
        ? $"{PlantSite.Title(e.Def.Name)} \"{name.AsText}\"" : PlantSite.Title(e.Def.Name);

    /// <summary>Everything one would want to know about a machine: its state, what is in it, what is in the pipes it is joined to.</summary>
    private string SheetOf(Entity? e)
    {
        if (e is not { Alive: true } || _sim.Machines.Of(e) is not { } m) return "";
        var lines = new List<string> { $"[font_size={Ui.Large}][b]{Capital(TitleOf(e))}[/b][/font_size]" };
        if (_sounds.CanBeHeard && _sounds.Hall.Focused is { } heard && heard == _voices.Of(e.Id)) lines.Add(Ui.Tint(Ui.Colours.Dim, "You are listening to it"));
        string trouble = MachineView.Trouble(m);
        if (trouble != "") lines.Add(Ui.Tint(Ui.Colours.Warn, trouble));
        else if (m.Runs) lines.Add(Ui.Tint(Ui.Colours.Good, m.Length > 0 ? $"makes {m.Running!.Name}, {m.Progress * 100 / m.Length} %" : "runs"));
        else if (MachineView.Rests(m)) lines.Add(Ui.Tint(Ui.Colours.Dim, "rests: nobody wants more"));
        if (m.Gauge is { } gauge) lines.Add($"reads {MachineView.Words(gauge.Quantity, _sim.Networks.Read(gauge))}");
        if (m.Control is { } control) lines.Add($"holds {control.Gauge.Name} at {MachineView.Words(control.Gauge.Quantity, control.Target)} with {control.Node.Name}");
        if (m.Node is { } node)
        {
            if (e.Def.Verb(PlantHands.OpenMore) != null) lines.Add($"{node.Opening / 10} % open");
            if (node.Def.MaxCycles > 0) lines.Add($"works at {node.LastCycles * 100 / node.Def.MaxCycles} %");
        }
        var goods = new List<GoodsAmount>();
        _sim.Machines.GoodsIn(m, goods);
        _sim.Machines.GoodsOut(m, goods);
        if (goods.Count > 0) lines.Add("holds " + string.Join(", ", goods.GroupBy(g => g.Good).Select(g => $"{g.Sum(x => x.Count)} {g.Key}")));
        if (_sim.Building.ThingOf(e) is { } thing)
        {
            var kinds = _sim.Networks.Catalog;
            var told = new HashSet<int>();
            if (m.Def?.Vessel is { } vessel) Tell(e.Cell, vessel);
            foreach (var c in _sim.Building.Connections(thing.Def.Name, e.Cell, e.Rotation))
                if (!c.World && c.Joined)
                    foreach (var kind in kinds.Kinds)
                        if (kinds.RootOf(kinds.KindId(kind.Name)) == kinds.KindId(kind.Name) && (kind.Name == c.Kind || kind.Medium == c.Medium || c.Medium == PlantKit.Heat && kind.Substance != null)) Tell(c.Beyond, kind.Name);

            void Tell(Int3 cell, string kind)
            {
                int net = _sim.Networks.NetworkAt(cell, kinds.KindId(kind));
                if (net < 0 || !told.Add(net) || !_sim.Networks.TryGetState(net, out var s) || !_sim.Networks.TryGetNetwork(net, out var stats)) return;
                var def = kinds.Kinds[kinds.KindId(kind)];
                lines.Add(Ui.Tint(Ui.Colours.Dim, $"{PlantSite.Title(kind)}:") + " " + (def.Substance != null ? $"{s.Pressure / 100.0:0.0} bar, {s.Celsius:0} °C, {s.Level / 10} % water" + (s.Wear > 0 ? $", worn {s.Wear / 10} %" : "")
                    : def.RatedSpeed > 0 ? $"{s.Speed} rpm" : $"{stats.Delivered} of {stats.Demand} used, {stats.Offered} there"));
            }
        }
        foreach (var haul in _sim.Crew.Hauls)
            if (haul.To.EntityId == e.Id) lines.Add($"{haul.Good} is brought here");
        return string.Join("\n", lines);
    }

    // ---- what can be done ----

    private void Order(Entity e, string verb)
    {
        if (Foreman is not { } who || !e.Alive) return;
        var result = _sim.OrderInteract(who, e, verb);
        if (!result) _hud.Say($"{who.Name}: {BuildCursor.Why(result.Why)}");
    }

    private void OpenMenu(Entity e)
    {
        var m = _sim.Machines.Of(e);
        var choices = new List<(string, Action?)>();
        // What a regulator holds would go back at once: whoever takes the wheel switches it off.
        void ByHand()
        {
            if (PlantTasks.Holder(_sim, m) is not { Entity: { } holder }) return;
            _sim.Machines.Switch(holder, false);
            _hud.Say("The regulator lets go of it. Right click on the regulator to switch it on again");
        }
        void Offer(string label, Action act) => choices.Add((label, () => { if (e.Alive) act(); }));
        bool regulator = m?.Def?.Regulates == true;
        if (regulator || e.Def.Name is PlantHands.Handwheel or PlantHands.Lever) Offer("Point it at ...", () => _cursor.ChoosePoint(e));
        if (e.Def.Verb(PlantHands.OpenMore) != null)
        {
            Offer(regulator ? "Hold more" : "Open a quarter more", () => { ByHand(); Order(e, PlantHands.OpenMore); });
            Offer(regulator ? "Hold less" : "Shut a quarter", () => { ByHand(); Order(e, PlantHands.OpenLess); });
            if (m?.Node is { } node)
            {
                // As long as a regulator holds it, it may be open now and shut in a moment.
                bool held = PlantTasks.Holder(_sim, m) != null;
                if (held || node.Opening < PlantSite.Open) Offer("Open it at once", () => { ByHand(); node.Opening = PlantSite.Open; });
                if (held || node.Opening > 0) Offer("Shut it at once", () => { ByHand(); node.Opening = 0; });
            }
        }
        // What has a wheel is shut by it; two lines for the same would only puzzle.
        if (e.Def.Verb(VerbNames.Toggle) != null && (regulator || m?.Node == null || m.Status == MachineStatus.Off || e.Def.Verb(PlantHands.OpenMore) == null)) Offer(m?.Status == MachineStatus.Off ? "Switch on" : "Switch off", () => { if (m != null && !regulator) _sim.Machines.Switch(e, m.Status == MachineStatus.Off); else Order(e, VerbNames.Toggle); });
        if (m != null)
        {
            var goods = new List<GoodsAmount>();
            _sim.Machines.GoodsOut(m, goods);
            foreach (string good in goods.Select(g => g.Good).Concat(m.Def?.Recipes.SelectMany(r => r.Out.Select(o => o.Good)) ?? Array.Empty<string>()).Concat(m.Def?.Intake is { } takes ? new[] { _site.World.EntityDefs[takes.Good].Name } : Array.Empty<string>()).Distinct())
                Offer($"Have {good} brought from here to ...", () => _cursor.ChooseHaul(e, good));
            foreach (var haul in _sim.Crew.Hauls.Where(h => h.To.EntityId == e.Id || h.From.EntityId == e.Id).ToList())
                Offer(haul.To.EntityId == e.Id ? $"Bring no more {haul.Good} here" : $"Take no more {haul.Good} away", () => _sim.Crew.Cancel(haul));
            if (m.Damage > 0 || m.Broken) Offer("Mend it", () => { if (Foreman is { } who && _sim.OrderWork(who, JobNames.Repair, e) is { Accepted: false } not) _hud.Say($"{who.Name}: {BuildCursor.Why(not.Why)}"); });
        }
        if (_sim.Building.ThingOf(e) is { } thing)
        {
            Offer("Turn it round", () => { if (_sim.Building.Move(e, e.Cell, e.Rotation + 1) is { Ok: false } not) _hud.Say(BuildCursor.Why(not.First)); });
            Offer("Take it down", () => { if (_sim.Building.TakeDown(new[] { thing }) is { Ok: false } not) _hud.Say(BuildCursor.Why(not.First)); });
        }
        if (choices.Count == 0) return;
        string title = TitleOf(e);
        choices.Insert(0, (Capital(title), null));
        _menu.Open(_mouse + new Vector2(16, 12), choices);
    }

    private void LeftClick()
    {
        if (_cursor.Press()) return;
        if (_pointed is { } e)
        {
            _selected = _selected == e ? null : e;
            // Something that is pointed at others and is not yet: that is what one clicks on it for.
            if (_sim.Machines.Of(e) is { Def.Regulates: true, Control: null } || e.Def.Name is PlantHands.Handwheel or PlantHands.Lever && e.Get(PlantHands.Sets).AsText.Length == 0) _cursor.ChoosePoint(e);
            return;
        }
        _selected = null;
        if (_pointer.OnGround && Foreman is { } who && _pointer.Standing() is { } goal && !_sim.OrderMove(who, goal)) _hud.Say("No way there");
    }

    private void RightClick()
    {
        if (_cursor.Cancel()) return;
        if (_pointed is { } e) OpenMenu(e);
        else _selected = null;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseMotion motion:
                _mouse = motion.Position;
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, AltPressed: false } left:
                _mouse = left.Position;
                if (Covered) break; // its buttons answer
                UpdateHover();
                if (left.Pressed) LeftClick();
                else _cursor.Release();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } right:
                _mouse = right.Position;
                if (Covered) break;
                UpdateHover();
                RightClick();
                break;
            case InputEventKey { Pressed: true, Echo: false } key:
                Press(key.Keycode, key.ShiftPressed);
                break;
        }
    }

    public override void _Input(InputEvent e)
    {
        // In a scripted run the real mouse and keyboard are left out.
        if (_scripted && e.Device != ScriptDevice && e is (InputEventMouse or InputEventKey)) GetViewport().SetInputAsHandled();
        else if (e is InputEventMouseMotion motion) _mouse = motion.Position; // over the list as well
    }

    private void Press(Key key, bool shift)
    {
        if (_pause.KeyPressed(key)) return;
        if (_hud.SheetShown)
        {
            if (key is Key.Enter or Key.KpEnter or Key.Space) _hud.Answer();
            else if (key is Key.Escape or Key.H or Key.P) _hud.CloseSheet();
            return;
        }
        switch (key)
        {
            case Key.R: _cursor.Turn(shift ? 3 : 1); break;
            case Key.T: _cursor.Raise(1); break;
            case Key.G: _cursor.Raise(-1); break;
            case Key.F: _cursor.FollowGround(); break;
            case Key.U: _cursor.Undo(); break;
            case Key.K or Key.Delete: _cursor.ChooseTakeDown(); break;
            case Key.Escape:
                if (_cursor.Cancel()) break;
                if (_selected != null) _selected = null;
                else _pause.Pause();
                break;
            case Key.P: _pause.Pause(); break;
            case Key.Space: _paused = !_paused; break;
            case Key.Key1: Go(1); break;
            case Key.Key2: Go(3); break;
            case Key.Key3: Go(8); break;
            case Key.N: DoNextTask(); break;
            case Key.O: _hud.AllTasks = !_hud.AllTasks; break;
            case Key.H or Key.F1: _hud.ShowHelp(); break;
            case Key.F5: QuickSave(); break;
            case Key.F9: QuickLoad(); break;
            case Key.F7: _hud.AskForYard(finished: true); break;
            case Key.F8: _hud.AskForYard(finished: false); break;
        }
    }

    // ---- what keys and buttons do ----

    private void Go(int speed) => (_speed, _paused) = (speed, false);

    private GameAction[] Paces() => new GameAction[]
    {
        new("Pause", "Space", "pause", "The yard stands still. You can go on building.", () => _paused = !_paused) { On = () => _paused },
        new("Normal", "1", "play", "As time goes.", () => Go(1)) { On = () => !_paused && _speed == 1 },
        new("Fast", "2", "chevrons-right", "Three times as fast.", () => Go(3)) { On = () => !_paused && _speed == 3 },
        new("Very fast", "3", "fast-forward", "Eight times as fast.", () => Go(8)) { On = () => !_paused && _speed == 8 },
    };

    private GameAction[] Actions()
    {
        bool Building() => _cursor.Tool == BuildTool.Build;
        return new GameAction[]
        {
            new("Turn", "R", "rotate-ccw", "Turn the piece a quarter round. With Shift the other way.", () => _cursor.Turn(1)) { Shown = Building },
            new("Higher", "T", "arrow-up", "One level up, for pipes in the air.", () => _cursor.Raise(1)) { Shown = Building },
            new("Lower", "G", "arrow-down", "One level down.", () => _cursor.Raise(-1)) { Shown = Building },
            new("Ground", "F", "footprints", "Follow the ground again.", () => _cursor.FollowGround()) { Shown = Building, Possible = () => _cursor.Level != null },
            new("Take down", "K", "trash", "Click on what should go, or draw over the ground. It gives iron back.", () => _cursor.ChooseTakeDown()) { On = () => _cursor.Tool == BuildTool.TakeDown },
            new("Undo", "U", "undo-2", "Undo what was built or taken down last.", () => _cursor.Undo()) { Possible = () => _sim.Building.UndoCount(0) > 0 },
            // One place for both, as Escape does one or the other.
            new("Stop", "Esc", "hand", "Stop what you have in hand. A right click does the same.", () => _cursor.Cancel()) { Shown = () => _cursor.Tool != BuildTool.None },
            new("Menu", "Esc", "menu", "Wait, save, load, help and settings.", () => _pause.Pause()) { Shown = () => _cursor.Tool == BuildTool.None },
        };
    }
}
