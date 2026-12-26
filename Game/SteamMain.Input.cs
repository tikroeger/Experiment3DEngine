using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Steam;

// What the mouse points at, what a click does, and the keys.
public partial class SteamMain
{
    private Vector2 _mouse;
    private Entity? _selected, _pointed;
    private bool _onMark;

    private void UpdateHover()
    {
        bool idle = Covered || Pointer.OverControls(_layer, _mouse);
        _pointer.Update(_camera, _mouse);
        if (idle) _pointer.Clear();
        _cursor.Point(idle);
        if (_selected is { Alive: false }) _selected = null;
        bool free = !idle && _cursor.Tool == BuildTool.None;
        _onMark = free && _marks.Meets(_pointer.From, _pointer.Along);
        _pointed = !free || _onMark ? null : _things.Pick(_pointer.From, _pointer.Along) is { } e && _sim.Machines.Of(e) != null ? e : null;
        if (free) _things.Highlight = _pointed?.Id;
        _tags.Framed = null;
        _tags.IsCovered ??= at => _hud.Panels().Any(p => p.At.Intersects(at));
        // Only corners round it, no rim: that would outshine the fire or the hot bearing one is to look at.
        if (_things.Highlight == null && _cursor.Tool == BuildTool.None && SpokenOf() is { } spoken && _sim.Entities.Get(spoken) is { } it)
        {
            // A customer's sign hangs above its cells, and below its wheel there is only the shaft.
            float up = _game.Customers.Any(c => _game.Find(c.Name) == it) ? 0.8f : 0;
            _tags.Framed = (new(new(it.Cell.X, it.Cell.Y + up, it.Cell.Z), new(it.Size.X, it.Size.Y, it.Size.Z)), TitleOf(it).ToLowerInvariant());
        }
        _hud.Hint(idle ? "" : _cursor.Tool != BuildTool.None ? _cursor.Text : _onMark ? MarkHint() : HintOf(_pointed), _mouse);
        _tags.Lines.Clear();
        if (_cursor.Source is { } source && _pointer.Point is { } to) _tags.Lines.Add((Middle(source), to, Ui.Colours.Aim));
        LinksOf(_selected ?? _pointed);
    }

    private static Vector3 Middle(Entity e) => new(e.Cell.X + e.Size.X / 2f, e.Cell.Y + e.Size.Y * 0.6f, e.Cell.Z + e.Size.Z / 2f);

    private string MarkHint() => _marks.Shown is { } set && _game.NextOf(set) is { } piece
        ? $"[b]{Capital(SteamDefs.Title(piece.Thing))}[/b]  {_game.CostOf(piece)} {(_game.CostOf(piece) == 1 ? "crown" : "crowns")}\n" + (_game.IsWaiting(set) ? Ui.Tint(Ui.Colours.Dim, "somebody steps aside first") : Ui.Tint(Ui.Colours.Accent, "Click to build it here")) : "";

    /// <summary>What a regulator goes by and sets.</summary>
    private void LinksOf(Entity? of)
    {
        if (of is not { Alive: true }) return;
        string name = of.Get(InstrumentKeys.Name).AsText;
        foreach (var e in _sim.Entities.All)
        {
            string gauge = e.Get(InstrumentKeys.Gauge).AsText, sets = e.Get(InstrumentKeys.Sets).AsText;
            if (e.Placement != EntityPlacement.Cells || gauge.Length + sets.Length == 0) continue;
            if (gauge.Length > 0 && (e == of || gauge == name) && _game.Find(gauge) is { } g) _tags.Lines.Add((Middle(g), Middle(e), new(0.55f, 0.85f, 1f)));
            if (sets.Length > 0 && (e == of || sets == name) && _game.Find(sets) is { } m) _tags.Lines.Add((Middle(e), Middle(m), Ui.Colours.Good));
        }
    }

    private static string Capital(string words) => char.ToUpperInvariant(words[0]) + words[1..];

    private Customer? CustomerAt(Entity e) => _game.Customers.FirstOrDefault(c => c.Name == e.Get(InstrumentKeys.Name).AsText);

    /// <summary>What a thing is called: those of the works by what they are to the player.</summary>
    private string TitleOf(Entity e) => CustomerAt(e) is { } c ? c.Def.Title : e.Get(InstrumentKeys.Name).AsText switch
    {
        "main" => "main valve", "main_2" => "upper main valve", "coal" => "coal box", "ashes" => "ash heap", "safety" => "old safety valve", "pump" => "steam pump", _ => SteamDefs.Title(e.Def.Name),
    };

    private string HintOf(Entity? e)
    {
        if (e == null) return "";
        string words = $"[b]{Capital(TitleOf(e))}[/b]";
        if (_sim.Machines.Of(e) is not { } m) return words;
        if (m.Gauge is { } gauge) return $"{words}  {MachineView.Words(gauge.Quantity, _sim.Networks.Read(gauge))}";
        string trouble = CustomerAt(e) != null ? "" : TroubleOf(m);
        if (Handled(e, m)) words += e.Def.Name == "firebox" && m.Node!.Opening <= Banked ? "  kept low" : m.Node!.Opening == 0 ? "  shut" : $"  {m.Node.Opening / 10} % open";
        return words + (trouble != "" ? "\n" + Ui.Tint(Ui.Colours.Warn, trouble) : "") + (_selected == e ? "" : "\n" + Ui.Tint(Ui.Colours.Dim, "Click to set it or read about it"));
    }

    /// <summary>Has it something that is opened and shut by hand?</summary>
    private bool Handled(Entity e, Machine m) => m.Node != null && e.Def.Verb(PlantHands.OpenMore) != null && m.Def?.Regulates != true && CustomerAt(e) == null;

    /// <summary>An engine on a shaft that is fast enough takes a breath now and then. That is no trouble.</summary>
    private static string TroubleOf(Machine m) => m is { Status: MachineStatus.Blocked, Broken: false, For: "rotation" } ? "" : MachineView.Trouble(m);

    private string SheetOf(Entity? e)
    {
        if (e is not { Alive: true } || _sim.Machines.Of(e) is not { } m) return "";
        var lines = new List<string> { $"[font_size={Ui.Large}][b]{Capital(TitleOf(e))}[/b][/font_size]" };
        if (CustomerAt(e) is { } c)
        {
            lines.Add($"Wants {c.Def.Wants} units of power, {string.Join(" and ", c.Def.Times)}.");
            lines.Add($"Pays up to {c.CrownsAnHour:0.0} crowns an hour. Their shaft has to make {c.Def.From} turns a minute at least.");
            if (c.Signed) lines.Add($"Mood {c.Mood} of 100. Today they paid {c.CentsToday / 100.0:0.0} crowns" + (c.Complaints > 0 ? Ui.Tint(Ui.Colours.Bad, $" and complained {(c.Complaints == 1 ? "once" : $"{c.Complaints} times")}") : "") + ".");
            // What one decides by, also when the card has long moved on.
            if (_game.WishOf(c) is { } wish) lines.Add(Ui.Tint(Ui.Colours.Accent, $"{(wish.State == RushState.Asked ? "They ask for" : "You have promised")} more from {wish.Def.From} to {wish.Def.To}. ") + _game.SumOf(wish));
            return string.Join("\n", lines);
        }
        string trouble = TroubleOf(m);
        if (trouble != "") lines.Add(Ui.Tint(Ui.Colours.Warn, trouble));
        foreach (var (_, fault) in _game.Ails().Where(a => a.Thing == e))
            lines.Add(Ui.Tint(fault.Stage >= FaultStage.Seen ? Ui.Colours.Bad : Ui.Colours.Warn, fault.Name == SteamGame.Joint
                ? "The joint behind it hisses. It costs a little steam now, and more every hour." : fault.Stage >= FaultStage.Seen ? "A bearing smokes, and will seize." : "A bearing chirps, once in every turn: it has run dry."));
        if (e.Def.Name is SteamDefs.SmallEngine or SteamDefs.NewEngine or LargeMachines.Upright && m.Node != null) lines.Add($"Turns {_sim.Networks.Reading(m.Node, 1)} times a minute.");
        if (SteamGame.ColdFor(e) > 0) lines.Add(Ui.Tint(Ui.Colours.Warn, "Cold. First a crack of steam, a quarter open, until no more water comes out."));
        if (e.Def.Name == "firebox") lines.Add(_game.CoalOn(e) is var coal && coal == 0 ? Ui.Tint(Ui.Colours.Bad, "No coal in the fire.") : $"{coal} bucket{(coal == 1 ? "" : "s")} of coal in the fire; at full fire one lasts ten seconds.");
        if (e.Def.Name == "box") lines.Add($"{_sim.Machines.CountOf(e, _game.World.EntityDefs[e.Get(InstrumentKeys.Name).AsText == "coal" ? "coal" : "ash"])} buckets in it. The dealer fills up the coal overnight; you pay for what was burnt.");
        if (m.Gauge is { } gauge) lines.Add($"It shows {MachineView.Words(gauge.Quantity, _sim.Networks.Read(gauge))}.");
        if (m.Control is { } control) lines.Add($"Holds the {control.Gauge.Name} at {MachineView.Words(control.Gauge.Quantity, control.Target)} with the {(control.Node.Name ?? "machine").Replace("_2", ", the second one")}.");
        if (m.Def?.Vessel is { } vessel && _sim.Networks.NetworkAt(e.Cell, _sim.Networks.Catalog.KindId(vessel)) is >= 0 and var net && _sim.Networks.TryGetState(net, out var s))
            lines.Add($"{s.Pressure / 100.0:0.0} bar of {s.Stands / 100.0:0.0} it stands, {s.Celsius:0} °C, {s.Level / 10} % water" + (s.Wear > 0 ? $", worn {s.Wear / 10} %" : "") + ".");
        if (m.Node is { Def.MaxCycles: > 0 } node && e.Def.Name != "firebox") lines.Add($"Works at {node.LastCycles * 100 / node.Def.MaxCycles} %.");
        return string.Join("\n", lines);
    }

    /// <summary>How far the damper stays open when the fire is only to stay in.</summary>
    private const int Banked = 100;
    private static readonly (string Label, int Opening)[] Openings = { ("Shut", 0), ("¼", 250), ("½", 500), ("¾", 750), ("Open", 1000) };

    /// <summary>Everything that can be done with a machine, as rows of buttons.</summary>
    private List<SteamHud.Handle> HandlesOf(Entity e)
    {
        var rows = new List<SteamHud.Handle>();
        if (_sim.Machines.Of(e) is not { } m) return rows;
        string title = TitleOf(e);
        if (CustomerAt(e) is { } c)
        {
            if (_game.IsOffered(c)) rows.Add(new("", ("Sign", false, () => Sign(c))));
            else if (c.Signed) rows.Add(new(c.CutOff && c.Def.Thread > 0 && _game.ShaftTurns < c.Breaks ? $"The shaft makes only {_game.ShaftTurns} turns: their threads would break at once." : "For when there is not enough for everybody:", (c.CutOff ? "Let them on again" : "Cut them off", c.CutOff, () => Act(c.Def.Title, () => { _game.CutOff(c, !c.CutOff); return Reason.None; }))));
            return rows;
        }
        if (m.Broken || m.Damage > 0 || SteamGame.TornPipes(e) > 0) rows.Add(new("The town's fitter does it at once:", ($"Mend it, {_game.MendCost(e)} crowns", false, () => Act($"Mend the {title}", () => _game.Mend(e)))));
        // The heater sits on the old engine and hides it: whoever clicks there may mean what is under it.
        var under = e.Def.Name == SteamDefs.Heater ? _game.World.Entities.At(e.Cell + new Int3(0, -1, 0)).FirstOrDefault(u => u.Def.Name == SteamDefs.SmallEngine) : null;
        foreach (var (ill, fault) in _game.Ails().Where(a => a.Thing == e || a.Thing == under))
        {
            bool busy = _game.InCare(ill);
            (string how, string what) = fault.Name == SteamGame.Joint ? ("With the valve shut and the pipe empty:", "Tighten the joint") : ("It may go on running meanwhile:", "Oil the bearing");
            rows.Add(new(how, (busy ? "Somebody sees to it" : what, busy, () => Act(what, () => _game.Care(ill, fault.Name)))));
        }
        if (e.Def.Name == "firebox") rows.Add(new("", ("Shovel coal", false, () => Act("Shovel coal", () => _game.Stoke(e)))));
        if (m.Def?.Regulates == true && m.Control is { } control)
        {
            int step = control.Gauge.Quantity == NetworkQuantity.Pressure ? 25 : 50, band = control.Gauge.Quantity == NetworkQuantity.Pressure ? 60 : 100;
            rows.Add(new("", ("Less", false, () => Hold(control.Target - step)), ("More", false, () => Hold(control.Target + step)),
                (control.Enabled ? "Switch off" : "Switch on", !control.Enabled, () => _sim.Machines.Switch(e, !control.Enabled))));
            void Hold(int target) => Act("The regulator", () => { _sim.Machines.Regulate(e, Math.Clamp(target, step, control.Gauge.Quantity == NetworkQuantity.Pressure ? 390 : 900), band); return Reason.None; });
        }
        if (Handled(e, m))
        {
            var holder = _game.HolderOf(m);
            var openings = e.Def.Name == "firebox" ? Openings.Select(o => o.Opening == 0 ? (Label: "Low", Opening: Banked) : o).ToArray() : Openings;
            int nearest = openings.MinBy(o => Math.Abs(o.Opening - _game.OpeningAsked(e))).Opening;
            string what = e.Def.Name switch { "firebox" => "Damper", SteamDefs.SmallEngine or SteamDefs.NewEngine or LargeMachines.Upright => "Throttle", _ => "How far it is open" };
            rows.Add(new(holder != null ? $"{what}: a regulator holds it" : _game.IsSent(e) ? $"{what}: somebody goes there" : what, openings.Select(o => (o.Label, holder == null && o.Opening == nearest, (Action)(() => SetByHand(e, m, o.Opening)))).ToArray()));
        }
        if (_sim.Building.ThingOf(e) is { } thing && _sim.Building.CheckTakeDown(new[] { thing }) is { Ok: true } check)
            rows.Add(new("", ($"Take it down, {check.Cost.Sum(g => g.Count)} crowns back", false, () => { _sim.Building.TakeDown(new[] { thing }); _journal.Write(_game, "taken down", title); })));
        return rows;
    }

    /// <summary>Whoever takes the wheel switches the regulator off, or it would go back at once.</summary>
    private void SetByHand(Entity e, Machine m, int opening)
    {
        if (_game.HolderOf(m) is { Entity: { } holder })
        {
            _sim.Machines.Switch(holder, false);
            _hud.Say("The regulator lets go of it. Click the regulator to switch it on again");
        }
        Act($"{TitleOf(e)} to {opening / 10} %", () => _game.SetOpening(e, opening));
    }

    private void LeftClick()
    {
        if (_cursor.Press()) return;
        if (_onMark) PlaceNext();
        else
        {
            _selected = _pointed;
            if (_selected != null) _game.Listen(_selected);
            else _journal.Write(_game, "click, nothing");
        }
        _words = 0;
    }

    /// <summary>One step back: what is in hand, the places on the ground, the machine on show.</summary>
    private bool StepBack()
    {
        _words = 0;
        if (_cursor.Cancel()) return true;
        if (_marks.Shown != null) { _marks.Shown = null; return true; }
        if (_hud.Pieces) { TogglePieces(); return true; }
        if (_selected == null) return false;
        _selected = null;
        return true;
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
                if (Covered) break;
                UpdateHover();
                if (left.Pressed) LeftClick();
                else _cursor.Release();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } right:
                _mouse = right.Position;
                if (!Covered) StepBack();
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
        else if (e is InputEventMouseMotion motion) _mouse = motion.Position; // over the panels as well
    }

    private void Press(Key key, bool shift)
    {
        if (_pause.KeyPressed(key)) return;
        if (_hud.SheetShown)
        {
            if (key is Key.Enter or Key.KpEnter or Key.Space) _hud.Answer();
            else if (key == Key.Escape) _hud.StepBack();
            else if (key == Key.H && !_pageShown && !_hud.LeadsAway) _hud.CloseSheet();
            // The evening is when one saves, and whoever has gone under wants back to it. Works that are lost are not kept.
            else if (key == Key.F5 && _pageShown && _game.Phase != SteamPhase.Lost) QuickSave();
            else if (key == Key.F9 && _pageShown) Load(_savePath);
            return;
        }
        switch (key)
        {
            case Key.Escape: if (!StepBack()) _pause.Pause(); break;
            case Key.P: _pause.Pause(); break;
            case Key.Space: Pause(); break;
            case Key.Key1: Go(1); break;
            case Key.Key2: Go(2); break;
            case Key.Key3: Go(4); break;
            case Key.Key4: Go(UntilNeeded); break;
            case Key.N: DoNext("N"); break;
            case Key.O: _hud.Explains = !_hud.Explains; _words = 0; break;
            case Key.C: TogglePieces(); break;
            case Key.R: _cursor.Turn(shift ? 3 : 1); break;
            case Key.T: _cursor.Raise(1); break;
            case Key.G: _cursor.Raise(-1); break;
            case Key.F: _cursor.FollowGround(); break;
            case Key.U: _cursor.Undo(); break;
            case Key.K or Key.Delete: ChooseTakeDown(); break;
            case Key.H or Key.F1: _hud.ShowHelp(); break;
            case Key.F5: QuickSave(); break;
            case Key.F9: Load(_savePath); break;
            case Key.F8: _pause.AskRestart(); break;
        }
    }

    private void Pause()
    {
        _paused = !_paused;
        _journal.Write(_game, "speed", _paused ? "0" : $"{_speed}");
    }

    private void Go(int speed)
    {
        if (speed == UntilNeeded)
        {
            // What waits now, which may be another card than the one still on the screen.
            var now = _game.Advise(_marks.Shown);
            bool other = now.Title != _advice.Title, unread = now.Wants && !IsPassed(now) && (other || Time.GetTicksMsec() - _advisedAt < 1000);
            if (now.Urgent || unread)
            {
                // Sixteen steps for one: what is urgent would be over before one has read it.
                _hud.Say(now.Urgent ? $"Not now: {now.Title.ToLowerInvariant()}. See to that first." : $"New card: {now.Title.ToLowerInvariant()}.");
                if (other) _card.Done();
                _words = 0;
                return;
            }
            _passed[now.Title] = (_game.Day, _sim.Tick);
        }
        (_speed, _paused) = (speed, false);
        _journal.Write(_game, "speed", $"{speed}");
    }

    private void TogglePieces()
    {
        _hud.Pieces = !_hud.Pieces;
        if (!_hud.Pieces) while (_cursor.Cancel()) { }
        _marks.Shown = null;
        _words = 0;
    }

    private void ChooseTakeDown()
    {
        _marks.Shown = null;
        _cursor.ChooseTakeDown();
    }

    private GameAction[] Paces() => new GameAction[]
    {
        new("Pause", "Space", "pause", "The works stand still. You can go on setting and building.", Pause) { On = () => _paused },
        new("1x", "1", "play", "As time goes: an hour in half a minute.", () => Go(1)) { On = () => !_paused && _speed == 1 },
        new("2x", "2", "chevrons-right", "Twice as fast, until something new happens.", () => Go(2)) { On = () => !_paused && _speed == 2 },
        new("4x", "3", "fast-forward", "Four times as fast, until something new happens.", () => Go(4)) { On = () => !_paused && _speed == 4 },
        new("Next", "4", "fast-forward", "On to whatever needs you next: a card with something to do, a question, or the evening. Not while something urgent waits.", () => Go(UntilNeeded)) { On = () => !_paused && _speed == UntilNeeded },
    };

    private GameAction[] Actions() => new GameAction[]
    {
        new("Turn", "R", "rotate-ccw", "Turn the piece in hand a quarter round.", () => _cursor.Turn(1)) { Shown = () => _cursor.Tool == BuildTool.Build },
        new("Pieces", "C", "hammer", "Buy single pieces and build them where you like, instead of whole sets.", TogglePieces) { On = () => _hud.Pieces },
        new("Take down", "K", "trash", "Click on what should go. What came with the works stays.", ChooseTakeDown) { On = () => _cursor.Tool == BuildTool.TakeDown },
        new("Undo", "U", "undo-2", "Undo what was built or taken down last.", () => _cursor.Undo()) { Possible = () => _sim.Building.UndoCount(0) > 0 },
        new("Stop", "Esc", "hand", "Put down what is in hand. A right click does the same.", () => StepBack()) { Shown = () => _cursor.Tool != BuildTool.None || _marks.Shown != null },
        new("Menu", "Esc", "menu", "Wait, save, load, help and settings.", () => _pause.Pause()) { Shown = () => _cursor.Tool == BuildTool.None && _marks.Shown == null },
    };
}
