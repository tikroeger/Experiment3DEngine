using System;
using System.Collections.Generic;
using System.Linq;
using Brigade;
using Godot;

/// <summary>
/// Everything written on the screen of "Hold the Stairs": what to do next, the state of the house and the water, the plan of the house
/// with those who are still in it, the four cards of the crew, what just happened, and what a click would do. It reads the game and
/// changes nothing. The plan is in BrigadePlan.cs, the big sheets are in BrigadeSheets.cs.
/// </summary>
public partial class BrigadeHud : Control
{
    private static UiColours C => Ui.Colours;
    /// <summary>What only this game has: water and air, and the smoke mask.</summary>
    public static readonly Color Water = new(0.45f, 0.75f, 1f);
    private static readonly Color Mask = new(0.80f, 0.72f, 1f);

    /// <summary>How long bad news stays before the next message may take its place.</summary>
    private const double NewsFor = 2.2;
    private const float NextWide = 350, NextNarrow = 300, StateWide = 540, StateNarrow = 410;
    /// <summary>With words set very large there is less room beside each other than the panels like to have.</summary>
    private const float Roomy = 1300;

    private BrigadeGame _game = null!;
    private RichTextLabel _next = null!, _inside = null!, _hint = null!;
    private PanelContainer _nextBox = null!, _insideBox = null!, _hintBox = null!;
    private Toast _toast = null!;
    private ActionBar _bar = null!;
    private StateBar _state = null!;
    private readonly List<CrewCard> _cards = new();
    private readonly List<(string Text, bool Bad, double Since)> _news = new();
    private string _nextText = "", _insideText = "", _hintText = "";
    private double _time, _saidAt = -10;

    /// <summary>A card was clicked.</summary>
    public event Action<int>? Picked;
    /// <summary>What the buttons at the bottom right do; to be set before the hud goes on show.</summary>
    public IReadOnlyList<GameAction> Actions { get; set; } = Array.Empty<GameAction>();
    /// <summary>Is somebody of the crew among those who get the orders?</summary>
    public Func<int, bool> Selected { get; set; } = _ => false;
    /// <summary>Where the mouse is.</summary>
    public Func<Vector2> Mouse { get; set; } = () => Vector2.Zero;
    /// <summary>"Stopped", "Slow", "Fast" or "".</summary>
    public string Pace { get; set; } = "";
    /// <summary>A sheet or the menu is over the game: nothing is said meanwhile.</summary>
    public bool Quiet { get; set; }
    /// <summary>The house on a small sheet, top right.</summary>
    public BrigadePlan Plan { get; private set; } = null!;

    public static BrigadeHud Create(BrigadeGame game, BrigadeRooms rooms)
    {
        var hud = new BrigadeHud { _game = game, Name = "BrigadeHud", MouseFilter = MouseFilterEnum.Ignore, Plan = BrigadePlan.Create(game, rooms) };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    public override void _Ready()
    {
        (_nextBox, _next) = Ui.TextBox(NextWide);
        _nextBox.Position = new Vector2(Ui.Margin, Ui.Margin);
        AddChild(_nextBox);

        _state = new StateBar { Game = _game, Hud = this, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_state);

        AddChild(Plan);
        (_insideBox, _inside) = Ui.TextBox(BrigadePlan.Wide - 24, 12, Ui.Small);
        AddChild(_insideBox);

        for (int i = 0; i < 4; i++)
        {
            int index = i;
            var card = new CrewCard { Game = _game, Index = i, Hud = this, Size = new Vector2(CrewCard.Wide, CrewCard.Tall), MouseDefaultCursorShape = CursorShape.PointingHand };
            card.Clicked += () => Picked?.Invoke(index);
            AddChild(card);
            _cards.Add(card);
        }

        AddChild(_bar = ActionBar.Create(Actions));
        AddChild(_toast = Toast.Create(Ui.Margin + 84 + 14));
        (_hintBox, _hint) = Ui.TextBox(0, 9);
        AddChild(_hintBox);
    }

    /// <summary>An answer to what the player just did: it is shown at once. Bad news that it hides comes back after it.</summary>
    public void Say(string text, bool bad = false)
    {
        if (_shown is { Bad: true } last && _time - _saidAt < NewsFor && last.Text != text) _news.Insert(0, last);
        Show(text, bad);
    }

    /// <summary>Something that happened. One after the other, so that none is gone before it is read; bad news first.</summary>
    public void Tell(string text, bool bad)
    {
        int at = bad ? _news.FindIndex(n => !n.Bad) : -1;
        _news.Insert(at < 0 ? _news.Count : at, (text, bad, _time));
    }

    private (string Text, bool Bad, double Since)? _shown;

    private void Show(string text, bool bad)
    {
        (_shown, _saidAt) = ((text, bad, _time), _time);
        _toast.Say(bad ? Ui.Tint(C.Bad, text) : text);
    }

    private void UpdateNews()
    {
        // What was not bad and could not be told in time is old by now.
        _news.RemoveAll(n => !n.Bad && _time - n.Since > 7);
        if (_news.Count == 0 || _time - _saidAt < (_shown is { Bad: true } ? NewsFor : 1.4)) return;
        var next = _news[0];
        _news.RemoveAt(0);
        Show(next.Text, next.Bad);
    }

    /// <summary>Words beside the mouse: what a click there does. Empty for none. Bbcode.</summary>
    public void Hint(string text, Vector2 mouse)
    {
        _hintBox.Visible = text.Length > 0 && !Quiet;
        if (!_hintBox.Visible) return;
        if (text != _hintText)
        {
            _hint.Text = _hintText = text;
            _hintBox.ResetSize();
        }
        var room = GetViewportRect().Size;
        var at = mouse + new Vector2(20, 18);
        if (at.X + _hintBox.Size.X > room.X - 8) at.X = mouse.X - _hintBox.Size.X - 14;
        if (at.Y + _hintBox.Size.Y > room.Y - 8) at.Y = mouse.Y - _hintBox.Size.Y - 14;
        _hintBox.Position = at;
    }

    /// <summary>The mouse is on the box with what to do next: it shows all there is to say.</summary>
    public bool NextOpen => _nextBox.GetGlobalRect().HasPoint(Mouse());

    /// <summary>What to do next, top left. Bbcode.</summary>
    public string Next
    {
        get => _nextText;
        set
        {
            if (value == _nextText) return;
            _next.Text = _nextText = value;
            _nextBox.ResetSize();
        }
    }

    public override void _Process(double delta)
    {
        _toast.Muted = Quiet;
        if (!Quiet)
        {
            _time += delta;
            UpdateNews();
        }
        _state.QueueRedraw();
        UpdateInside();
        PlacePanels();
    }

    /// <summary>The cards two by two at the bottom left, or above the buttons if both do not fit side by side; the rest along the top.</summary>
    private void PlacePanels()
    {
        var room = GetViewportRect().Size;
        bool roomy = room.X >= Roomy;
        _state.Size = new Vector2(roomy ? StateWide : StateNarrow, 84);
        _state.Position = new Vector2(roomy ? (room.X - StateWide) / 2 : Ui.Margin + NextNarrow + 24 + Ui.Gap, Ui.Margin);
        if (_next.CustomMinimumSize.X is var now && now != (roomy ? NextWide : NextNarrow))
        {
            _next.CustomMinimumSize = new Vector2(roomy ? NextWide : NextNarrow, 0);
            _nextBox.ResetSize();
        }
        const float wide = 2 * CrewCard.Wide + Ui.Gap;
        float bottom = room.Y - Ui.Margin - (Ui.Margin + wide + Ui.Gap > _bar.Position.X ? _bar.Size.Y + Ui.Gap : 0);
        for (int i = 0; i < _cards.Count; i++)
        {
            _cards[i].Position = new Vector2(Ui.Margin + i % 2 * (CrewCard.Wide + Ui.Gap), bottom - (2 - i / 2) * (CrewCard.Tall + Ui.Gap) + Ui.Gap);
            _cards[i].QueueRedraw();
        }
        Plan.Position = new Vector2(room.X - Ui.Margin - Plan.Size.X, Ui.Margin);
        _insideBox.Position = Plan.Position + new Vector2(0, Plan.Size.Y + 4);

        // A long message goes below whatever it would cover.
        float top = _state.Position.Y + _state.Size.Y + 14;
        if (_toast.Position.X < _nextBox.GetRect().End.X + Ui.Gap) top = Math.Max(top, _nextBox.GetRect().End.Y + Ui.Gap);
        if (_toast.GetRect().End.X > Plan.Position.X - Ui.Gap) top = Math.Max(top, (_insideBox.Visible ? _insideBox : (Control)Plan).GetRect().End.Y + Ui.Gap);
        _toast.OffsetTop = _toast.OffsetBottom = top;
    }

    /// <summary>Under the plan: those who are known by name and still in there, and where. The number of the floor is the one on the plan.</summary>
    private void UpdateInside()
    {
        var known = _game.Residents.Where(r => (r.Found || r.Reported) && r.State != PersonState.Safe).OrderBy(r => r.State == PersonState.Dead).ThenByDescending(r => r.State == PersonState.Down).ThenByDescending(r => r.Cell.Y);
        string text = string.Join("\n", known.Select(p => $"[b]{Ui.Tint(Tone(p), p.Name)}[/b]  {(p.State == PersonState.Dead && p.Found ? Ui.Tint(C.Dim, "dead") : Word(p))}"));
        _insideBox.Visible = text.Length > 0;
        if (text == _insideText) return;
        _inside.Text = _insideText = text;
        _insideBox.ResetSize();

        static Color Tone(Person p) => p.OnlySaid ? C.Accent : p.State switch { PersonState.Dead => C.Dim, PersonState.Down => C.Bad, PersonState.Carried => Water, _ => p.Leader >= 0 ? Water : C.Text };
    }

    private string Word(Person p) => p.State switch
    {
        _ when p.OnlySaid => p.SaidAt is { } said ? $"said to be in the {Place(said)}" : "not where they were said to be",
        PersonState.Carried => $"carried by {_game.People[p.Leader].Name}",
        _ when p.Leader >= 0 => $"with {_game.People[p.Leader].Name}",
        PersonState.Down => $"unconscious, {Place(p.Cell)}",
        _ => Place(p.Cell),
    };

    /// <summary>"kitchen, 2 left": the room, and where to look for it on the plan.</summary>
    private string Place(Sim.Int3 cell)
    {
        string room = _game.PlaceLabel(cell).Split(',')[0];
        if (_game.Outside(cell)) return room;
        string storey = BrigadePlan.Storey((cell.Y - _game.House.Min.Y) / 3);
        return _game.RoomAt(cell) is { } zone ? $"{room}, {storey} {(zone.Name.Contains("right", StringComparison.Ordinal) ? "right" : "left")}" : $"{room}, {storey}";
    }

    /// <summary>For scripts: the panels on show that must not cover each other, by name.</summary>
    public IEnumerable<(string Name, Rect2 At)> Panels()
    {
        yield return ("next", _nextBox.GetGlobalRect());
        yield return ("state", _state.GetGlobalRect());
        yield return ("plan", Plan.GetGlobalRect());
        if (_insideBox.Visible) yield return ("inside", _insideBox.GetGlobalRect());
        if (_toast.Visible) yield return ("toast", _toast.GetGlobalRect());
        for (int i = 0; i < _cards.Count; i++) yield return ($"card {i + 1}", _cards[i].GetGlobalRect());
        yield return ("buttons", _bar.GetGlobalRect());
    }

    /// <summary>Time, how much of the house stands, and the water.</summary>
    private partial class StateBar : Control
    {
        public required BrigadeGame Game;
        public required BrigadeHud Hud;

        public override void _Draw()
        {
            bool stopped = Hud.Pace == "Stopped";
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), C.Panel, stopped ? C.Accent : C.Edge, stopped ? 2 : 1);
            int s = (int)Math.Max(0, Game.Seconds);
            Ui.Write(this, new Vector2(16, 36), $"{s / 60}:{s % 60:00}", Ui.Large, C.Text, bold: true);
            Ui.Write(this, new Vector2(16, 66), Hud.Pace, Ui.Small, C.Accent, bold: true);
            const float first = 100;
            float wide = (Size.X - first - 16 - 20) / 2, second = first + wide + 20;
            Bar(first, "House", wide > 160 ? $"{Game.Standing}% stands" : $"{Game.Standing}%", (Game.Standing - BrigadeGame.LostBelow) / (100f - BrigadeGame.LostBelow), Game.Standing > 80 ? C.Good : Game.Standing > 60 ? C.Warn : C.Bad);
            string water = Game.OnHydrant ? "hydrant" : $"tank {Game.Tank:0} s";
            Bar(second, "Water", water, Game.OnHydrant ? 1 : (float)(Game.Tank / Game.Call.Tank), Game.OnHydrant || Game.Tank > 15 ? Water : C.Bad);
            string below = Game.Standing < BrigadeGame.LostBelow + 15 ? $"lost below {BrigadeGame.LostBelow}%" : "";
            Ui.Write(this, new Vector2(first, 70), below, Ui.Small, C.Bad);
            Ui.Write(this, new Vector2(second, 70), $"hose {Game.HoseUsed:0} of {Game.Call.Hose} m", Ui.Small, C.Dim);

            void Bar(float x, string name, string text, float part, Color color)
            {
                Ui.Write(this, new Vector2(x, 30), name, Ui.Body, C.Dim);
                Ui.WriteRight(this, new Vector2(x + wide, 30), text, Ui.Body, C.Text);
                Ui.DrawBar(this, new Rect2(x, 41, wide, 10), part, color);
            }
        }
    }

    /// <summary>One of the crew: who, how they are, what they are at, what they have in their arms.</summary>
    private partial class CrewCard : Control
    {
        public const float Wide = 236, Tall = 92;
        public required BrigadeGame Game;
        public required BrigadeHud Hud;
        public required int Index;
        public event Action? Clicked;
        private bool _hover;

        public override void _Ready()
        {
            MouseEntered += () => _hover = true;
            MouseExited += () => _hover = false;
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
            Clicked?.Invoke();
            AcceptEvent();
        }

        public override void _Draw()
        {
            var who = Game.People[Index];
            var color = BrigadeProps.CrewColors[Index];
            bool selected = Hud.Selected(Index), gone = !who.OnFeet;
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), selected ? C.Raised : _hover ? C.Panel.Lightened(0.08f) : C.Panel, selected ? color : C.Edge, selected ? 2 : 1);
            Ui.DrawNumber(this, new Vector2(23, 20), 11, $"{Index + 1}", gone ? C.Dim : color);
            Ui.Write(this, new Vector2(42, 26), who.Name, Ui.Body, gone ? C.Dim : C.Text, bold: true);
            var marks = new List<string>();
            if (who.Crawls) marks.Add("crawls");
            if (!who.ShutsDoors) marks.Add("doors open");
            Ui.WriteRight(this, new Vector2(Size.X - 12, 25), marks.Count > 0 && !gone ? string.Join(", ", marks) : who.Profile!.Trade, Ui.Small, marks.Count > 0 && !gone ? C.Accent : C.Dim);
            if (gone)
            {
                Ui.Write(this, new Vector2(12, 62), who.State == PersonState.Dead ? "Dead" : who.State == PersonState.Carried ? "Is carried out" : "Down! Get them out", Ui.Large, C.Bad, bold: true);
                return;
            }
            int health = Game.Health(who), breath = Game.Breath(who), mask = Game.Mask(who), count = who.Profile!.Mask > 0 ? 3 : 2;
            float wide = (Size.X - 24 - (count - 1) * 10) / count;
            Bar(0, "health", health / 100f, health > 60 ? C.Good : health > 30 ? C.Warn : C.Bad);
            Bar(1, "breath", breath / 100f, breath > 40 ? Water : C.Bad);
            if (count == 3) Bar(2, "mask", mask / (float)who.Profile.Mask, Mask);
            Ui.Write(this, new Vector2(12, 80), Doing(who), Ui.Small, who.Task.Kind == TaskKind.None && who.Way.Count == 0 ? C.Dim : C.Text, Size.X - 24);
            if (who.Busy > 0 && who.BusyOf > 0) DrawRect(new Rect2(3, Size.Y - 5, (Size.X - 6) * (1 - who.Busy / (float)who.BusyOf), 3), color);

            void Bar(int column, string name, float part, Color tone)
            {
                float x = 12 + column * (wide + 10);
                Ui.Write(this, new Vector2(x, 48), name, Ui.Small, C.Dim);
                Ui.DrawBar(this, new Rect2(x, 54, wide, 6), part, tone);
            }
        }

        private string Doing(Person p)
        {
            if (p.Carrying >= 0) return $"carries {Game.People[p.Carrying].Name}";
            if (Game.Residents.FirstOrDefault(r => r.Leader == p.Id) is { } led) return $"leads {led.Name}";
            bool there = p.Way.Count == 0;
            string doing = p.Task.Kind switch
            {
                TaskKind.Go => "on the way",
                TaskKind.Search => there ? "searching the room ..." : "going to search",
                TaskKind.Take => $"going for {Game.People[p.Task.Target].Name}",
                TaskKind.Force => there ? "breaking it open ..." : "going to break it open",
                TaskKind.Hydrant => there ? "at the hydrant ..." : "to the hydrant",
                TaskKind.Hatch => there ? "opening the hatch ..." : "to the hatch",
                TaskKind.Cut => there ? "cutting ..." : "going to cut",
                TaskKind.Help => "helps with the hose",
                TaskKind.None => Game.Outside(p.Cell) ? "waits in the street" : "waits",
                _ => "at it",
            };
            if (Game.Holder == p) return Game.Spraying ? "Water!" : p.Task.Kind == TaskKind.Go ? "brings the hose" : "has the nozzle";
            return doing;
        }
    }
}
