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

    private string Keys() => _cursor.Tool switch
    {
        BuildTool.Build => "Click: build   Right click: back\nR: turn   T / G: higher / lower   F: follow the ground\nU: undo   K: take down",
        BuildTool.TakeDown => "Click, or draw across the ground: take down\nRight click: back   U: undo",
        BuildTool.Point or BuildTool.Haul => "Click on a thing   Right click: back",
        _ => "Click on a machine: about it   Right click: what can be done   On the ground: the foreman goes there   K: take down   U: undo\n"
            + "W A S D: move   Q E: turn   Z X: tilt   wheel: nearer   Space: pause   1 2 3: speed   F5: save   F9: load",
    };

    // ---- pointing ----

    private void UpdateHover()
    {
        bool idle = _menu.Visible || Pointer.OverControls(_layer, _mouse);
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
        if (_cursor.Source is { } source && _pointer.Point is { } to) _tags.Lines.Add((Middle(source), to, new Color(1f, 0.86f, 0.40f)));
        LinksOf(_cursor.Source ?? _selected ?? _pointed);
    }

    private static Vector3 Middle(Entity e) => new(e.Cell.X + e.Size.X / 2f, e.Cell.Y + e.Size.Y * 0.6f, e.Cell.Z + e.Size.Z / 2f);

    /// <summary>What a thing goes by and sets, and who sets it; where goods come from and go to.</summary>
    private void LinksOf(Entity? of)
    {
        if (of is not { Alive: true }) return;
        string name = of.Get(InstrumentKeys.Name).AsText;
        Color reads = new(0.55f, 0.85f, 1f), sets = new(0.55f, 1f, 0.60f), brings = new(1f, 0.74f, 0.40f);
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
        if (_sim.Machines.Of(e) is not { } m) return words;
        if (m.Gauge is { } gauge) return $"{words}  {MachineView.Words(gauge.Quantity, _sim.Networks.Read(gauge))}";
        string trouble = MachineView.Trouble(m);
        return trouble != "" ? $"{words}\n[color=#ffcf70]{trouble}[/color]" : m.Runs ? $"{words}\n[color=#9fe8a8]runs[/color]" : MachineView.Rests(m) ? $"{words}\n[color=#a8adb8]rests: nobody wants more[/color]" : words;
    }

    private static string TitleOf(Entity e) => e.Get(InstrumentKeys.Name) is { Kind: EntityValueKind.Text } name && name.AsText.Replace('_', ' ') != PlantSite.Title(e.Def.Name)
        ? $"{PlantSite.Title(e.Def.Name)} \"{name.AsText}\"" : PlantSite.Title(e.Def.Name);

    /// <summary>Everything one would want to know about a machine: its state, what is in it, what is in the pipes it is joined to.</summary>
    private string SheetOf(Entity? e)
    {
        if (e is not { Alive: true } || _sim.Machines.Of(e) is not { } m) return "";
        var lines = new List<string> { $"[b]{TitleOf(e)}[/b]" };
        string trouble = MachineView.Trouble(m);
        if (trouble != "") lines.Add($"[color=#ffcf70]{trouble}[/color]");
        else if (m.Runs) lines.Add(m.Length > 0 ? $"[color=#9fe8a8]makes {m.Running!.Name}, {m.Progress * 100 / m.Length} %[/color]" : "[color=#9fe8a8]runs[/color]");
        else if (MachineView.Rests(m)) lines.Add("[color=#a8adb8]rests: nobody wants more[/color]");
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
                lines.Add($"[color=#a8adb8]{PlantSite.Title(kind)}:[/color] " + (def.Substance != null ? $"{s.Pressure / 100.0:0.0} bar, {s.Celsius:0} °C, {s.Level / 10} % water" + (s.Wear > 0 ? $", worn {s.Wear / 10} %" : "")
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
        choices.Insert(0, (char.ToUpperInvariant(title[0]) + title[1..], null));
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
                UpdateHover();
                if (left.Pressed) LeftClick();
                else _cursor.Release();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } right:
                _mouse = right.Position;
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
        switch (key)
        {
            case Key.R: _cursor.Turn(shift ? 3 : 1); break;
            case Key.T: _cursor.Raise(1); break;
            case Key.G: _cursor.Raise(-1); break;
            case Key.F: _cursor.FollowGround(); break;
            case Key.U: _cursor.Undo(); break;
            case Key.K or Key.Delete: _cursor.ChooseTakeDown(); break;
            case Key.Escape: if (!_cursor.Cancel()) _selected = null; break;
            case Key.Space: _paused = !_paused; break;
            case Key.Key1: (_speed, _paused) = (1, false); break;
            case Key.Key2: (_speed, _paused) = (3, false); break;
            case Key.Key3: (_speed, _paused) = (8, false); break;
            case Key.N: DoNextTask(); break;
            case Key.H: _hud.TasksShown = !_hud.TasksShown; break;
            case Key.F5: QuickSave(); break;
            case Key.F9: QuickLoad(); break;
            case Key.F7: BeginAnew(PlantSite.Finished()); break;
            case Key.F8: BeginAnew(PlantSite.Empty()); break;
        }
    }
}
