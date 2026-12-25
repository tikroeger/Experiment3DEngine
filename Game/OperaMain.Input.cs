using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Opera;
using Sim;
using Sim.Levels;

/// <summary>What the mouse is for in the morning.</summary>
public enum Tool { None, Seat, Post, Lamp, Mirror, Wall, Remove }

// What the mouse points at, what a click there does, and the keys.
public partial class OperaMain
{
    private Vector2 _mouse;
    private Pointer _pointer = null!;
    private Tool _tool;
    /// <summary>Quarter turns of what is in the hand.</summary>
    private int _turn;
    /// <summary>Whoever gets the next order; null: whoever is nearest and free.</summary>
    private int? _chosen;
    /// <summary>The next click points the lime light.</summary>
    private bool _pointing;
    private Node3D _ghost = null!;
    private string? _ghostOf;
    private (string, Int3, int, int, int) _addsOf;

    public static string BuildingOf(Tool tool) => tool switch
    {
        Tool.Seat => OperaDefs.Seat, Tool.Post => OperaDefs.Post, Tool.Lamp => OperaDefs.Lamp, Tool.Mirror => OperaDefs.Mirror, Tool.Wall => OperaDefs.Panel, _ => "",
    };

    private void ConnectHud()
    {
        _hud.EyesOn = EyesOn;
        SetActions();
        _hud.ActPicked += act => _act = act;
        _hud.LightPicked += light => _game.SetHouseLight(light);
        _hud.HandPicked += Choose;
        _hud.GoOnAsked += TurnPage;
        _hud.AgainAsked += AnotherSeason;
        _hud.LoadAsked += QuickLoad;
        _hud.ThingPicked += key =>
        {
            if (_game.Phase == Phase.Show) SendToThing(key);
            else _marks.Flash(key);
        };
        _hud.ThingHovered += key => _hovered = key;
    }

    /// <summary>What can be done, as buttons. The keys do the same, see <see cref="Press"/>.</summary>
    private void SetActions()
    {
        GameAction Make(string name, string key, string icon, Tool tool, string tip)
        {
            string def = BuildingOf(tool);
            bool built = def.Length > 0 && tool != Tool.Wall;
            return new(name, key, icon, tip, () => PickTool(tool)) { On = () => _tool == tool, Count = () => built ? $"£{PriceOf(def)}" : "" };
        }
        _hud.BuildActions =
        [
            Make("Seat", "1", "users", Tool.Seat, "One more guest, who pays and sees what lies before the seat."),
            Make("Usher", "2", "eye", Tool.Post, $"Looks one way all evening, where no guest does.\nCosts £{OperaDefs.Upkeep(OperaDefs.Post)} more every evening."),
            Make("Lamp", "3", "lamp", Tool.Lamp, $"Where it is too dark, people see nothing.\nCosts £{OperaDefs.Upkeep(OperaDefs.Lamp)} more every evening."),
            Make("Mirror", "4", "sparkles", Tool.Mirror, "Hangs on a wall. Who looks into it sees round the corner."),
            Make("Walls", "5", "hammer", Tool.Wall, "Take out one of six pieces of wall, or close the gap again.\nPeople see through a gap."),
            Make("Remove", "6", "trash", Tool.Remove, "Take something away. It brings back half its price."),
            new("Undo", "U", "undo-2", "Take back what was built last this morning.", Undo) { Possible = () => _game.UndoCount > 0 },
        ];
        var menu = new GameAction("Menu", "Esc", "menu", "Pause, save, load, help and settings.", () => _menu.Pause());
        _hud.DoorActions = [menu, new("Open the doors", "Enter", "door-open", "The guests come in, and the evening begins.", OpenDoors) { Main = true }];
        _hud.EveningActions =
        [
            new("Lime light", "L", "crosshair", $"Every guest looks where you point it, for {OperaGame.LimeSeconds} seconds.\nIt costs a little applause, and burns only in the acts.", AskLime)
            {
                On = () => _pointing, Possible = () => _game.WhyNotLime().IsNone, Count = () => _game.LimeWait > 0 ? $"{_game.LimeWait:0} s" : "",
            },
            new("Haze", "V", "wind", "The haze lies where nobody looks at this moment.", () => _showSight = !_showSight) { On = () => _showSight },
            new("Faster", "F", "fast-forward", "How fast the evening goes: once, twice or four times.", Faster) { On = () => _speed > 1, NameNow = () => $"Speed {_speed}x" },
            new("Pause", "Space", "pause", "Time stands still. Orders can be given.", TogglePause) { On = () => _paused, NameNow = () => _paused ? "Go on" : "Pause" },
            menu,
        ];
    }

    private static int PriceOf(string def) => OperaDefs.Buildings.First(d => d.Name == def).Cost[0].Count;

    private void TogglePause() => _paused = !_paused;

    private void AnotherSeason() => Timed("own: another season", Begin);

    /// <summary>The thing whose line in the list the mouse is on.</summary>
    private string? _hovered;

    private void PickTool(Tool tool)
    {
        if (_game.Phase != Phase.Building) return;
        _tool = _tool == tool ? Tool.None : tool;
        if (_tool == Tool.Post) _turn = 2;
    }

    private void Undo()
    {
        var why = _game.Undo();
        if (!why.IsNone) _hud.Say("There is nothing to undo this morning.");
    }

    private void OpenDoors()
    {
        if (_game.Phase != Phase.Building) return;
        _tool = Tool.None;
        _hud.Unseen.Clear();
        Timed("own: the doors", _game.StartShow);
        Teach("show");
    }

    /// <summary>A refusal in words: the game's own, or what the engine calls it.</summary>
    private static string Words(Reason why) => why.Text ?? (why == BuildReason.TooExpensive ? "There is not enough money"
        : why == BuildReason.Unsupported ? "It needs a whole piece of wall to hang on" : why == BuildReason.NoSpace || why == BuildReason.EntityInTheWay ? "Something is in the way" : Capital(why.Name ?? "that does not work"));

    private void Choose(int hand) => _chosen = _chosen == hand ? null : hand;

    private void AskLime()
    {
        var why = _game.WhyNotLime();
        if (!why.IsNone) _hud.Say($"{Words(why)}.");
        else _pointing = !_pointing;
    }

    private void Faster() => _speed = _speed switch { 1 => 2, 2 => 4, _ => 1 };

    // ---- pointing ----

    private Int3? _cell;
    /// <summary>The thing It can lay hands on, or the lamp, that the mouse is on.</summary>
    private string? _onThing;
    private Entity? _onEntity;

    private void UpdateHover()
    {
        bool idle = Reading || _held != null || Pointer.OverControls(_layer, _mouse);
        if (idle) _pointer.Clear();
        else _pointer.Update(_camera, _mouse, people: _game.Phase == Phase.Show);
        _cell = idle ? null : Floor();
        _onEntity = _pointer.Thing;
        _onThing = idle ? null : _marks.At(_mouse) ?? (_onEntity is { } e ? _game.KeyOf(e) : null);
        if (_onThing == null && _pointer.Person?.Agent is { } person && person.Id == _game.Singer.Id) _onThing = Weak.Singer;
        _marks.Pointed = _onThing ?? _hovered;
        bool shows = _tool == Tool.None && (_onThing != null || _onEntity?.Def.Name == OperaDefs.Lamp) || _tool == Tool.Remove && _onEntity != null && _game.CanTakeAway(_onEntity);
        _things.HighlightColor = _tool == Tool.Remove ? Ui.Colours.Bad : Ui.Colours.Accent;
        _things.Highlight = shows ? _onEntity?.Id : null;
        _cursor.Visible = _mirrorFoot.Visible = false;
        // A line of the list tells of its thing, as the thing itself would.
        string? line = Reading || _held != null ? null : _hovered;
        _hud.Hint(line != null ? _game.Phase == Phase.Building ? AboutThing(line) : _game.Phase == Phase.Show ? Goes(_game.PlaceOf(line), OrderAt(line)) : ""
            : idle ? "" : _game.Phase == Phase.Building ? HoverMorning() : _game.Phase == Phase.Show ? HoverShow() : "", _mouse);
        if (idle || _game.Phase != Phase.Building || _tool is Tool.None or Tool.Wall or Tool.Remove) HideGhost();
    }

    /// <summary>The cell of the floor under the mouse, whatever stands on it: the plain of the floor counts, not what was hit.</summary>
    private Int3? Floor()
    {
        if (Mathf.Abs(_pointer.Along.Y) < 0.001f) return null;
        var at = _pointer.From + _pointer.Along * ((1 - _pointer.From.Y) / _pointer.Along.Y);
        var cell = new Int3(Mathf.FloorToInt(at.X), 1, Mathf.FloorToInt(at.Z));
        return _game.IsInside(cell) ? cell : null;
    }

    private void HideGhost()
    {
        _ghost.Visible = false;
        if (_addsOf == default) return;
        _addsOf = default;
        _adds.Clear();
    }

    private static string Tint(Color color, string text) => Ui.Tint(color, text);
    private static string Small(string text) => $"[font_size={Ui.Small}]{Tint(Ui.Colours.Dim, text)}[/font_size]";

    private string HoverMorning()
    {
        if (_tool == Tool.Remove)
        {
            if (_onEntity is not { } e || !_game.CanTakeAway(e)) return "Click what is to go";
            string back = e.Def.Name == OperaDefs.Panel ? "" : $"\n{Small($"brings back £{_game.Refund(e)}")}";
            return $"Take away {OperaHud.TitleOf(e.Def.Name)}{back}";
        }
        if (_tool == Tool.Wall) return HoverWall();
        if (_tool != Tool.None) return HoverBuild();
        if (_onThing is { } key) return AboutThing(key);
        if (_cell is not { } cell) return Named();
        var forecast = _game.Forecast;
        int n = forecast.CountAt(_act, cell), dark = forecast.DarkAt(_act, cell);
        _marks.ShowWatchers(cell, _act);
        string what = Named() is { Length: > 0 } name ? name + "\n" : "";
        return what + (n > 0 ? $"{Eyes(n)} here in act {_act + 1}\n{Small(_game.RoomAt(cell))}"
            : dark > 0 ? $"{Tint(OperaHud.Violet, $"{dark} look here, but it is too dark in act {_act + 1}")}\n{Small("a lamp would help")}"
            : $"{Tint(OperaHud.Blue, $"Nobody will see this place in act {_act + 1}")}\n{Small(_game.RoomAt(cell))}");
    }

    /// <summary>What a thing under the mouse is, if it is one of those that are built or that It may live in; "" for others.</summary>
    private string Named()
    {
        if (_onEntity is not { } e) return "";
        if (e.Get(OperaKeys.Relic).AsText is { Length: > 0 } relic) return $"[b]{Capital(Relic.Of(relic).Name)}[/b]";
        return e.Def.Name switch
        {
            OperaDefs.Mirror => $"[b]A tall mirror[/b]\n{Small("who looks into it sees round the corner")}",
            OperaDefs.Post => $"[b]An usher's post[/b]\n{Small("somebody in red will stand here and watch")}",
            OperaDefs.Lamp or OperaDefs.Seat => $"[b]{OperaHud.TitleOf(e.Def.Name)}[/b]",
            _ => "",
        };
    }

    /// <summary>Who somebody of the house or of the audience is.</summary>
    private string Named(Agent a) => UsherOf(a) != null ? $"[b]One of your ushers[/b]  {Small("watches")}"
        : GuestOf(a) is { Patron: false } g ? $"[b]A guest in row {OperaGame.RowOf(g.Seat)}[/b]" : "[b]The patron's party[/b]";

    private static string Eyes(int n) => Tint(Ui.Colours.Good, n == 1 ? "1 person will see" : $"{n} people will see");

    private string AboutThing(string key)
    {
        var weak = Weak.Of(key);
        string head = $"[b]{Capital(weak.Name)}[/b]  {Small(_game.InPlay.Contains(key) ? "It needs this to " + string.Join(", or to ", _game.Suspected.Select(Plot.Of).Where(p => p.Things.Contains(key)).Select(p => p.Name)) : "It does not need this tonight")}";
        if (key == Weak.Singer) return head + $"\n{Small("It whispers to her in the pauses, when nobody is with her in her room")}";
        var cell = _game.PlaceOf(key);
        _marks.ShowWatchers(cell, _act);
        for (int act = 0; act < 3; act++)
        {
            int n = _game.Forecast.CountAt(act, cell), dark = _game.Forecast.DarkAt(act, cell);
            head += $"\nAct {act + 1}: " + (n > 0 ? Eyes(n) + " it" : dark > 0 ? Tint(OperaHud.Violet, $"{dark} look there, but it is too dark") : Tint(OperaHud.Blue, "nobody will see it"));
        }
        var seen = Enumerable.Range(0, 3).Select(act => (Now: _game.Forecast.CountAt(act, cell), Dark: _game.Forecast.DarkAt(act, cell))).ToArray();
        if (seen.Any(s => s is (0, 0))) head += "\n" + Small("An usher, a mirror or a gap in a wall can bring eyes here");
        if (seen.Any(s => s is (0, > 0))) head += "\n" + Small("A lamp near it would help");
        if (seen.Any(s => s.Now is 1 or 2)) head += "\n" + Small("One or two are easily made to turn round by a noise");
        return head;
    }

    private string HoverBuild()
    {
        if (_cell is not { } cell)
        {
            HideGhost();
            return "";
        }
        string def = BuildingOf(_tool);
        var item = Fit(def, cell);
        var check = _game.Check([item]);
        if (_ghostOf != def)
        {
            foreach (var old in _ghost.GetChildren()) old.QueueFree();
            var model = OperaModels.Ghost(def);
            _ghost.AddChild(model);
            _ghostOf = def;
            if (model.GetNodeOrNull<OmniLight3D>("Light") is { } light) light.Visible = false;
        }
        _ghost.Visible = true;
        (_ghost.Position, _ghost.RotationDegrees) = PlaceOf(def, item);
        foreach (var part in Meshes(_ghost)) part.Transparency = check.Ok ? 0.25f : 0.7f;
        _cursor.Visible = def != OperaDefs.Mirror;
        _cursor.Position = FeetOf(cell);
        _cursor.Color = _mirrorFoot.Color = check.Ok ? Ui.Colours.Good : Ui.Colours.Bad;
        if (def == OperaDefs.Mirror)
        {
            bool across = item.Rotation is 0 or 2;
            _mirrorFoot.Visible = true;
            _mirrorFoot.Position = new Vector3(item.Cell.X + (across ? 1.5f : 0.5f), 1, item.Cell.Z + (across ? 0.5f : 1.5f));
            _mirrorFoot.RotationDegrees = new Vector3(0, across ? 0 : 90, 0);
        }
        int price = PriceOf(def), more = OperaDefs.Upkeep(def);
        string text = $"[b]{OperaHud.TitleOf(def)}[/b]  £{price}" + (more > 0 ? Small($"  and £{more} every evening") : "");
        if (!check.Ok)
        {
            _adds.Clear();
            _addsOf = default;
            return text + "\n" + Tint(Ui.Colours.Bad, Words(check.First)) + (def == OperaDefs.Mirror ? "\n" + Small("A mirror hangs on the wall nearest to the mouse\nand needs 3 m of it") : "");
        }
        var asked = (def, item.Cell, item.Rotation, _act, _game.Forecast.Version);
        if (_addsOf != asked)
        {
            _addsOf = asked;
            Timed("own: what it adds", () => _added = _game.Forecast.Adds(_act, def, item.Cell, item.Rotation));
            _adds.Show(_added);
        }
        if (def == OperaDefs.Seat) text += $"\nup to £{_game.PriceOf(cell)} an evening" + (_game.Seats().Count() >= _game.Demand ? Tint(Ui.Colours.Bad, "  but nobody more wants to come") : "");
        var things = _game.InPlay.Where(k => k != Weak.Singer && _added.Contains(_game.PlaceOf(k))).Select(k => Weak.Of(k).Name).ToArray();
        text += "\n" + (things.Length > 0 ? Tint(Ui.Colours.Good, $"In act {_act + 1} somebody would see {string.Join(" and ", things)}") : _added.Count > 0 ? $"In act {_act + 1} people would see the bright floor as well" : Small($"In act {_act + 1} nobody would see more than now"));
        if (def == OperaDefs.Mirror) text += "\n" + Small("Who looks into it sees round the corner.\nIt hangs on the wall nearest to the mouse");
        if (def == OperaDefs.Post) text += "\n" + Small("R: turn");
        return text;
    }

    private List<Int3> _added = new();

    private static IEnumerable<MeshInstance3D> Meshes(Node node)
    {
        if (node is MeshInstance3D mesh) yield return mesh;
        foreach (var child in node.GetChildren()) foreach (var m in Meshes(child)) yield return m;
    }

    /// <summary>A post stands as it was turned; a mirror goes to the wall that is nearest to the mouse, its middle where the mouse is.</summary>
    private BuildItem Fit(string def, Int3 cell)
    {
        if (def == OperaDefs.Post) return new(def, cell, _turn);
        if (def != OperaDefs.Mirror) return new(def, cell);
        var at = _pointer.From + _pointer.Along * ((1 - _pointer.From.Y) / _pointer.Along.Y);
        float x = at.X - cell.X, z = at.Z - cell.Z;
        // How far to the wall on each side: 0 north, 1 east, 2 south, 3 west.
        var ways = new[] { z, 1 - x, 1 - z, x }.Select((far, side) => (far, side)).OrderBy(w => w.far).Select(w => w.side);
        BuildItem? first = null;
        foreach (int side in ways)
            foreach (int back in new[] { 1, 0, 2 })
            {
                var item = new BuildItem(def, cell - (side is 0 or 2 ? new Int3(back, 0, 0) : new Int3(0, 0, back)), side);
                first ??= item;
                if (_game.Check([item]).Ok) return item;
            }
        return first!;
    }

    private static (Vector3, Vector3) PlaceOf(string def, BuildItem item)
    {
        var c = item.Cell;
        if (def != OperaDefs.Mirror) return (new(c.X + 0.5f, 1, c.Z + 0.5f), new(0, item.Rotation * 90, 0));
        return item.Rotation switch
        {
            0 => (new(c.X + 1.5f, 1, c.Z), Vector3.Zero),
            1 => (new(c.X + 1, 1, c.Z + 1.5f), new(0, -90, 0)),
            2 => (new(c.X + 1.5f, 1, c.Z + 1), new(0, 180, 0)),
            _ => (new(c.X, 1, c.Z + 1.5f), new(0, 90, 0)),
        };
    }

    private static BuildItem PanelIn(Int3 cell, Axis axis) => new(OperaDefs.Panel, cell, axis == Axis.Z ? 0 : 3);

    private string HoverWall()
    {
        if (_marks.GapAt(_mouse) is not { } gap) return "Click a mark to take that piece of wall out\n" + Small("Guests see through a gap. Each costs a little applause.");
        if (gap.Open && _game.Check([PanelIn(gap.Cell, gap.Axis)]) is { Ok: false } check) return "Close the gap again  £12\n" + Tint(Ui.Colours.Bad, Words(check.First));
        return gap.Open ? $"Close the gap again  £12" : "[b]Take this piece of wall out[/b]\n" + Small("brings £6 for the wood; the house looks shabbier: 4 applause less");
    }

    private string HoverShow()
    {
        if (_pointing) return _cell is { } c ? $"[b]Point the lime light here[/b]\n{Small($"{_game.RoomAt(c)}; every guest looks where it shines")}" : "";
        if (_marks.HandAt(_mouse) is { } h || _pointer.Person?.Agent is { } p && _game.Hands.FirstOrDefault(x => x.AgentId == p.Id)?.Index is { } h2 && (h = h2) >= 0)
            return $"[b]{_game.Hands[h].Name}[/b]\n{Small(_chosen == h ? "chosen: click where to go" : "click: the next order is for " + _game.Hands[h].First)}";
        if (_onThing is { } key) return Goes(_game.PlaceOf(key), OrderAt(key));
        if (_onEntity is { } e && e.Def.Name == OperaDefs.Lamp) return Goes(e.Cell, e.IsOn ? "Go to this lamp" : "Light this lamp again");
        if (_pointer.Person?.Agent is { } guest && (GuestOf(guest) != null || UsherOf(guest) != null))
        {
            int fright = GuestOf(guest)?.Fright ?? UsherOf(guest)!.Fright;
            return Named(guest) + "\n" + Goes(guest.Cell, "Calm them down hereabouts") + (fright > 0 ? "\n" + Tint(Ui.Colours.Accent, $"frightened {fright} of {OperaGame.Enough} times; then they leave") : "");
        }
        if (_chosen is { } who && _cell is { } cell)
        {
            _cursor.Visible = true;
            _cursor.Position = FeetOf(cell);
            _cursor.Color = OperaModels.HandColors[who];
            return $"{_game.Hands[who].First}: stand here and watch";
        }
        return Named();
    }

    private string OrderAt(string key)
    {
        var weak = Weak.Of(key);
        if (_game.Cues.FirstOrDefault(c => c.Cue.Thing == key) is { Cue: not null } cue) return $"{Capital(weak.Cue)} ({cue.Left:0} s)";
        if (_game.IsBroken(key)) return key == Weak.Singer ? "Comfort Ilaria" : _game.CanMend(key) ? $"Put {weak.Name} right ({OperaGame.MendSeconds:0} s, the last spare part)" : $"Watch {weak.Name} (no spare part left tonight)";
        return key == Weak.Singer ? "Stay with Ilaria" : $"Watch {weak.Name}";
    }

    private string Goes(Int3 cell, string what) => Nearest(cell) is { } hand ? $"[b]{what}[/b]\n{Tint(OperaModels.HandColors[hand.Index], hand.First)} {Small($"goes, {Far(hand, cell)} m")}" : what;

    private Guest? GuestOf(Agent a) => _game.Guests.FirstOrDefault(g => g.AgentId == a.Id);
    private Usher? UsherOf(Agent a) => _game.Ushers.FirstOrDefault(u => u.AgentId == a.Id);
    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];
    private int Far(Hand hand, Int3 cell) => Math.Abs(_game.AgentOf(hand).Cell.X - cell.X) + Math.Abs(_game.AgentOf(hand).Cell.Z - cell.Z);

    /// <summary>Who gets an order there: the one who was chosen, or else the nearest who is at nothing that must not be left.</summary>
    private Hand? Nearest(Int3 cell)
    {
        if (_chosen is { } h) return _game.Hands[h];
        return _game.Hands.OrderBy(x => Busy(x) ? 1 : 0).ThenBy(x => Far(x, cell)).First();
    }

    private bool Busy(Hand h) => h.Task switch
    {
        HandTask.Idle => false,
        HandTask.Tend => _game.AgentOf(h).Moving || h.Done > 0 || _game.Cues.Any(c => c.Cue.Thing == h.Thing) || _game.Signs.Contains(h.Thing),
        HandTask.Relight => _world.Entities.Get(h.LampId) is { IsOn: false },
        _ => true,
    };

    // ---- clicks ----

    private void SendToThing(string key) => Send(_game.PlaceOf(key), hand => _game.SendToThing(hand, key));

    private void Send(Int3 cell, Func<Hand, Reason> order)
    {
        if (Nearest(cell) is not { } hand) return;
        var why = order(hand);
        if (!why.IsNone) _hud.Say($"{Words(why)}.");
        else _marks.Sent(hand.Index, cell);
        _chosen = null;
    }

    private void LeftClick()
    {
        if (_game.Phase == Phase.Building) ClickMorning();
        else if (_game.Phase == Phase.Show) ClickShow();
    }

    private void ClickMorning()
    {
        switch (_tool)
        {
            case Tool.None: return;
            case Tool.Remove:
                if (_onEntity is { } e && _game.CanTakeAway(e)) TakeAway(e);
                return;
            case Tool.Wall:
                if (_marks.GapAt(_mouse) is not { } gap) return;
                if (!gap.Open) TakeAway(_world.Entities.All.First(p => p.Def.Name == OperaDefs.Panel && p.Cell == gap.Cell && p.Axis == gap.Axis));
                else Build(PanelIn(gap.Cell, gap.Axis));
                return;
        }
        if (_cell is { } cell) Build(Fit(BuildingOf(_tool), cell));
    }

    private void Build(BuildItem item)
    {
        var check = _game.Build([item]);
        if (!check.Ok) _hud.Say($"{Words(check.First)}.");
    }

    private void TakeAway(Entity e)
    {
        var why = _game.TakeAway(e);
        if (!why.IsNone) _hud.Say($"{Words(why)}.");
    }

    private void ClickShow()
    {
        if (_pointing)
        {
            if (_cell is not { } place) return;
            var why = _game.PointLime(place);
            if (!why.IsNone) _hud.Say($"{Words(why)}.");
            _pointing = false;
            return;
        }
        if (_marks.HandAt(_mouse) is { } h) { Choose(h); return; }
        if (_pointer.Person?.Agent is { } p && _game.Hands.FirstOrDefault(x => x.AgentId == p.Id) is { } mate) { Choose(mate.Index); return; }
        if (_onThing is { } key) { SendToThing(key); return; }
        if (_onEntity is { } e && e.Def.Name == OperaDefs.Lamp) { Send(e.Cell, hand => _game.SendToLamp(hand, e)); return; }
        if (_pointer.Person?.Agent is { } guest && (GuestOf(guest) != null || UsherOf(guest) != null)) { Send(guest.Cell, hand => _game.SendToCalm(hand, guest.Cell)); return; }
        if (_chosen is null || _cell is not { } cell) return;
        Send(cell, hand => _game.SendTo(hand, cell));
    }

    /// <summary>Goes on from whatever was to be read.</summary>
    private void TurnPage()
    {
        if (!_hud.SheetShown)
        {
            _held = null;
            _hud.Teach(null);
            return;
        }
        if (_hud.HelpShown && _game.Phase is Phase.Bill or Phase.Over)
        {
            // Back to the page the help was opened over.
            if (_game.Over) ShowEnd();
            else _hud.ShowBill();
            return;
        }
        if (_game.Over) return;
        _hud.CloseSheet();
        if (_game.Phase == Phase.Bill)
        {
            Timed("own: next morning", _game.NextMorning);
            (_act, _why, _whyLeft, _held) = (0, null, 0, null);
            _hud.Teach(null);
            _hud.ShowMorning();
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        // During a scripted run nobody's hand on the mouse may get in the way.
        if (_play != "" && e.Device != ScriptDevice) return;
        switch (e)
        {
            case InputEventMouseMotion motion: _mouse = motion.Position; break;
            case InputEventMouseButton { Pressed: true, AltPressed: false } button:
                _mouse = button.Position;
                if (Reading) break; // its buttons answer
                if (button.ButtonIndex == MouseButton.Left)
                {
                    if (_held != null) TurnPage();
                    else
                    {
                        UpdateHover();
                        LeftClick();
                    }
                }
                else if (button.ButtonIndex == MouseButton.Right) Cancel();
                break;
            case InputEventKey { Pressed: true, Echo: false } key: Press(key); break;
        }
    }

    public override void _Input(InputEvent e)
    {
        // The mouse is followed over the panels too, so that hints there go away.
        if (e is InputEventMouseMotion motion && (_play == "" || e.Device == ScriptDevice)) _mouse = motion.Position;
    }

    /// <summary>Puts away what is in the hand; false if there was nothing.</summary>
    private bool Cancel()
    {
        if (_pointing) _pointing = false;
        else if (_chosen != null) _chosen = null;
        else if (_tool != Tool.None) _tool = Tool.None;
        else return false;
        return true;
    }

    private void Press(InputEventKey key)
    {
        if (_menu.KeyPressed(key.Keycode)) return;
        switch (key.Keycode)
        {
            case Key.F5: QuickSave(); return;
            case Key.F9: QuickLoad(); return;
            case Key.F8: _menu.AskRestart(); return;
            case Key.H or Key.F1:
                if (_hud.HelpShown) TurnPage();
                else _hud.ShowHelp();
                return;
        }
        // The help goes back to the bill or to the end, if it was opened there; those pages stay, and Escape opens the menu.
        bool stays = _game.Phase is Phase.Bill or Phase.Over && !_hud.HelpShown;
        if (key.Keycode == Key.Escape && stays)
        {
            _menu.Pause();
            return;
        }
        if (_game.Over && stays)
        {
            if (key.Keycode is Key.R or Key.Enter) AnotherSeason();
            return;
        }
        if (_held != null || Reading)
        {
            if (key.Keycode is Key.Space or Key.Enter or Key.Escape) TurnPage();
            return;
        }
        switch (key.Keycode)
        {
            case Key.Escape: if (!Cancel()) _menu.Pause(); break;
            case Key.V: _showSight = !_showSight; break;
            case Key.Home: (_camera.Target, _camera.Yaw, _camera.Pitch, _camera.SizeGoal) = (Middle, 0, 56, View); break;
        }
        if (_game.Phase == Phase.Building)
            switch (key.Keycode)
            {
                case Key.Key1: PickTool(Tool.Seat); break;
                case Key.Key2: PickTool(Tool.Post); break;
                case Key.Key3: PickTool(Tool.Lamp); break;
                case Key.Key4: PickTool(Tool.Mirror); break;
                case Key.Key5: PickTool(Tool.Wall); break;
                case Key.Key6: PickTool(Tool.Remove); break;
                case Key.R: _turn = (_turn + (key.ShiftPressed ? 1 : 3)) & 3; break;
                case Key.Tab: _act = (_act + 1) % 3; break;
                case Key.U: Undo(); break;
                case Key.Z when key.CtrlPressed || key.MetaPressed: Undo(); break;
                case Key.Enter: OpenDoors(); break;
            }
        else
            switch (key.Keycode)
            {
                case Key.Key1: Choose(0); break;
                case Key.Key2: Choose(1); break;
                case Key.Key3: Choose(2); break;
                case Key.L: AskLime(); break;
                case Key.F: Faster(); break;
                case Key.Space or Key.P: TogglePause(); break;
            }
    }
}
