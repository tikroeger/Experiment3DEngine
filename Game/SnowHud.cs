using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using SnowDay;

/// <summary>
/// Everything written on the screen of the snow game: what to do now and why, the clock and the bus, how Dad is doing, what a
/// click would do, what just happened. The pages (beginning, help, evening) are in SnowHud.Sheets.cs. It reads the game and
/// changes nothing; what is bought or answered goes to the scene.
/// </summary>
public partial class SnowHud : Control
{
    private static UiColours C => Ui.Colours;
    private static string Tint(Color color, string text) => Ui.Tint(color, text);
    private static string Key(string keys) => Ui.Key(keys);
    private static string Minor(string text) => $"[font_size={Ui.Small}]{text}[/font_size]";

    /// <summary>From so many minutes before the bus on it is time to hurry, and to run.</summary>
    private const int Hurry = 30, Run = 10;

    private RichTextLabel _goals = null!, _hint = null!;
    private PanelContainer _goalsBox = null!, _hintBox = null!;
    private Toast _toast = null!;
    private Sheet _sheet = null!;
    private ActionBar _bar = null!;
    private ClockBar _clock = null!;
    private DadCard _card = null!;
    private readonly List<(PanelContainer Box, RichTextLabel Text)> _pointers = new();
    private string _goalsText = "", _hintText = "";
    private bool _wayFree;
    private double _lookIn;

    /// <summary>The game on show; another one when the family moves.</summary>
    public SnowDayGame Game { get; set; } = null!;
    /// <summary>What the buttons at the bottom right do; to be set before the hud goes on show.</summary>
    public IReadOnlyList<GameAction> Actions { get; set; } = Array.Empty<GameAction>();

    public static SnowHud Create(IReadOnlyList<GameAction> actions)
    {
        var hud = new SnowHud { Actions = actions, Name = "SnowHud", MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    public override void _Ready()
    {
        (_goalsBox, _goals) = Ui.TextBox(350);
        _goalsBox.Position = new Vector2(Ui.Margin, Ui.Margin);
        AddChild(_goalsBox);

        _clock = new ClockBar { Hud = this, MouseFilter = MouseFilterEnum.Ignore };
        _clock.SetAnchorsPreset(LayoutPreset.CenterTop);
        _clock.Position = new Vector2(-270, Ui.Margin);
        _clock.Size = new Vector2(540, 88);
        AddChild(_clock);

        _card = new DadCard { Hud = this, MouseFilter = MouseFilterEnum.Ignore };
        _card.SetAnchorsPreset(LayoutPreset.BottomLeft);
        _card.Position = new Vector2(Ui.Margin, -Ui.Margin - DadCard.Tall);
        _card.Size = new Vector2(DadCard.Wide, DadCard.Tall);
        AddChild(_card);

        AddChild(_bar = ActionBar.Create(Actions));
        AddChild(_toast = Toast.Create(118));
        _toast.Beside = new Control[] { _goalsBox };
        (_hintBox, _hint) = Ui.TextBox(0, 9);
        _hintBox.Visible = false;
        AddChild(_hintBox);
        AddChild(_sheet = Sheet.Create());
    }

    /// <summary>A line about what happened, shown for a while.</summary>
    public void Say(string text) => _toast.Say(text);

    /// <summary>Words beside the mouse: what a click there does. Empty for none. Bbcode.</summary>
    public void Hint(string text, Vector2 mouse)
    {
        _hintBox.Visible = text.Length > 0 && !SheetShown;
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

    /// <summary>What the words beside the mouse say; empty if there are none.</summary>
    public string HintNow => _hintBox.Visible ? _hintText : "";

    /// <summary>Points from the edge of the screen to places that are out of view.</summary>
    /// <param name="places">What is there, and where it would be on the screen.</param>
    public void PointOut(IReadOnlyList<(string Name, Vector2 At)> places)
    {
        while (_pointers.Count < places.Count)
        {
            var made = Ui.TextBox(0, 7);
            _pointers.Add(made);
            AddChild(made.Box);
            MoveChild(made.Box, 0);
        }
        var screen = GetViewportRect().Size;
        var taken = new List<Rect2> { _goalsBox.GetRect(), _clock.GetRect(), _card.GetRect(), _bar.GetRect() };
        if (_toast.Visible) taken.Add(_toast.GetRect());
        for (int i = 0; i < _pointers.Count; i++)
        {
            var (box, text) = _pointers[i];
            box.Visible = i < places.Count;
            if (!box.Visible) continue;
            var (name, at) = places[i];
            string arrow = at.X < 40 ? "←" : at.X > screen.X - 40 ? "→" : at.Y < 40 ? "↑" : "↓";
            string words = Tint(C.Good, arrow == "→" ? $"{name} {arrow}" : $"{arrow} {name}");
            if (text.Text != words)
            {
                text.Text = words;
                box.ResetSize();
            }
            var place = at.Clamp(new Vector2(Ui.Margin, Ui.Margin), screen - box.Size - new Vector2(Ui.Margin, Ui.Margin));
            // Off the panels, towards the middle.
            bool down = place.Y < screen.Y / 2;
            for (int n = 0; n < 8 && taken.FindIndex(t => t.Grow(Ui.Gap - 1).Intersects(new Rect2(place, box.Size))) is >= 0 and var hit; n++)
                place.Y = down ? taken[hit].End.Y + Ui.Gap : taken[hit].Position.Y - Ui.Gap - box.Size.Y;
            box.Position = place;
            taken.Add(new Rect2(place, box.Size));
        }
    }

    // ---- per frame ----

    public override void _Process(double delta)
    {
        _toast.Muted = SheetShown;
        if ((_lookIn -= delta) <= 0)
        {
            _lookIn = 0.5; // a look for a way is costly
            _wayFree = Game is { Phase: Phase.Morning, Weekend: false } && Nav.FindPath(Game.World, Game.Dad.Cell, Game.Level.BusStop, wadeBonus: Game.Dad.WadeBonus) != null;
        }
        UpdateGoals();
        _clock.QueueRedraw();
        _card.QueueRedraw();
    }

    /// <summary>What to do now, and why.</summary>
    private (string What, string Why) Goal()
    {
        string bus = SnowDayGame.FormatClock(Game.NextBus);
        int pay = SnowDayGame.Wage(Game.NextBus);
        if (Game.Phase is Phase.Waiting or Phase.Riding)
            return (Game.Phase == Phase.Waiting ? "Wait for the bus" : "Off to work", Game.Late ? $"The {bus} bus pays {pay} today." : $"In time for a full day's pay: {pay}.");
        if (Game.Phase == Phase.DayEnd) return ("Go to bed", "Tomorrow there is new snow.");
        if (Game.Weekend)
            return Game.Board.Jobs.Any(IsOpen) ? ("Help out, or call it a day", "No work today. Odd jobs pay half as much again at weekends.")
                : ("Call it a day", "No work today, and nobody needs help.");
        if (!_wayFree && Game.Energy < Game.ScoopCost)
            return (Game.Level.IsIndoors(Game.Dad.Cell) ? "Rest a while" : "Go indoors and rest", "Too tired to shovel. Energy comes back indoors.");
        return (_wayFree ? "Walk to the bus stop" : "Dig a way to the bus stop",
            Game.Late ? $"The {SnowDayGame.FormatClock(SnowDayGame.WorkStart)} bus is gone. The next one still pays {pay}." : $"The {bus} bus pays for a full day: {pay}. Later ones pay less.");
    }

    public static bool IsOpen(Job job) => job.State is JobState.Offered or JobState.Accepted;

    private void UpdateGoals()
    {
        var (what, why) = Goal();
        string text = $"{Minor(Tint(C.Accent, "[b]NOW[/b]"))}\n[b]{what}[/b]\n{Minor(Tint(C.Dim, why))}";
        var jobs = Game.Phase == Phase.Morning ? Game.Board.Jobs : [];
        for (int i = 0; i < jobs.Count; i++)
        {
            var job = jobs[i];
            text += $"\n[font_size=6] [/font_size]\n" + job.State switch
            {
                JobState.Offered => $"{Key(SnowMain.JobKeys[i].ToString())}  [b]{job.Client} asks for help[/b]\n{Minor(Tint(C.Dim, $"{Sentence(job.Task)}. Pays {job.Pay}."))}",
                JobState.Accepted => $"{Tint(C.Good, $"[b]Promised: {job.Client}[/b]")}\n{Minor(Tint(C.Dim, $"{Sentence(job.Task)}: {job.CellsDone} of {job.Place.Count} done. Pays {job.Pay}."))}",
                _ => Tint(C.Good, $"✓ {job.Client}: {job.Pay} earned"),
            };
        }
        if (text == _goalsText) return;
        _goals.Text = _goalsText = text;
        _goalsBox.ResetSize();
    }

    private static string Sentence(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    public static string Describe(Weather weather) => weather switch
    {
        Weather.Blizzard => "Blizzard: it snows all morning",
        Weather.Thaw => "Thaw: the snow sinks, but it is heavy",
        _ => "Calm weather",
    };

    /// <summary>The day, the clock, and how long until the bus, which changes colour when time gets short.</summary>
    private partial class ClockBar : Control
    {
        public required SnowHud Hud;

        public override void _Draw()
        {
            var game = Hud.Game;
            bool toBus = game.Phase == Phase.Morning && !game.Weekend;
            int minutes = Math.Max(0, (int)Math.Ceiling(game.NextBus - game.Clock));
            var color = !toBus ? game.Late ? C.Bad : C.Good : game.Late || minutes <= Run ? C.Bad : minutes <= Hurry ? C.Warn : C.Good;
            bool alarmed = toBus && color != C.Good;
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), C.Panel, alarmed ? color : C.Edge, alarmed ? 2 : 1);

            string clock = SnowDayGame.FormatClock(game.Clock);
            Ui.Write(this, new Vector2(16, 31), $"{Calendar.Weekday(game.Day)}, day {game.Day}", Ui.Body, C.Dim);
            Ui.Write(this, new Vector2((Size.X - Ui.Bold.GetStringSize(clock, fontSize: Ui.Large).X) / 2, 32), clock, Ui.Large, C.Text, bold: true);
            string right = game.Phase switch
            {
                Phase.Waiting => "At the bus stop",
                Phase.Riding => "On the bus",
                Phase.DayEnd => "The day is over",
                _ when game.Weekend => "No work today",
                _ => $"{(game.Late ? "Next bus" : "Bus")} in {minutes} min",
            };
            Ui.WriteRight(this, new Vector2(Size.X - 16, 32), right, Ui.Large, toBus ? color : C.Text, bold: true);

            // How much of the time is left: until the bus, or on a day off until noon.
            double whole = game.Weekend ? SnowDayGame.TooLate - SnowDayGame.MorningStart : game.Late ? BusService.Interval : SnowDayGame.WorkStart - SnowDayGame.MorningStart;
            double left = (game.Weekend ? SnowDayGame.TooLate : game.NextBus) - game.Clock;
            Ui.DrawBar(this, new Rect2(16, 46, Size.X - 32, 10), (float)(left / whole), color);

            Ui.Write(this, new Vector2(16, 77), Describe(game.Weather), Ui.Small, game.Weather == Weather.Calm ? C.Dim : C.Accent);
            string below = game.Weekend ? $"The morning ends at {SnowDayGame.FormatClock(SnowDayGame.TooLate)}"
                : game.Late ? $"{SnowDayGame.FormatClock(game.NextBus)} bus, wages lost: {game.WagesLost}" : $"{SnowDayGame.FormatClock(game.NextBus)} bus, on time";
            Ui.WriteRight(this, new Vector2(Size.X - 16, 77), below, Ui.Small, game.Late ? C.Bad : C.Dim);
        }
    }

    /// <summary>Dad: what he is doing, how much energy he has, and what he owns.</summary>
    private partial class DadCard : Control
    {
        public const float Wide = 340, Tall = 142;
        public required SnowHud Hud;

        public override void _Draw()
        {
            var game = Hud.Game;
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), C.Panel, C.Edge);
            Ui.Write(this, new Vector2(16, 34), "Dad", Ui.Large, C.Text, bold: true);
            string doing = game.Phase == Phase.DayEnd ? "At home" : game.Phase != Phase.Morning ? "Off to work" : game.Dad.Shovelling ? game.UsingBlower ? "Blowing snow" : "Shovelling"
                : game.Resting ? "Resting indoors" : game.CatchingBreath ? "Catching his breath" : game.Dad.Moving ? "Walking" : "Waiting";
            Ui.WriteRight(this, new Vector2(Size.X - 16, 33), doing, Ui.Body, C.Dim);

            bool spent = game.Energy < game.ScoopCost;
            var color = spent ? C.Bad : game.Energy < game.MaxEnergy * 0.3 ? C.Warn : C.Good;
            Ui.Write(this, new Vector2(16, 60), spent ? "Energy: too tired to shovel" : "Energy", Ui.Small, spent ? C.Bad : C.Dim);
            Ui.WriteRight(this, new Vector2(Size.X - 16, 60), $"{Math.Floor(game.Energy):0} of {game.MaxEnergy:0}", Ui.Small, C.Text);
            Ui.DrawBar(this, new Rect2(16, 68, Size.X - 32, 12), (float)(game.Energy / game.MaxEnergy), color);

            float x = 16;
            void Item(string name, string value, Color ink, float wide)
            {
                Ui.Write(this, new Vector2(x, 102), name, Ui.Small, C.Dim);
                Ui.Write(this, new Vector2(x, 126), value, Ui.Large, ink, bold: true);
                x += wide;
            }
            Item("Money", $"{game.Money}", game.Money < 0 ? C.Bad : C.Accent, 80);
            Item("Shovel level", $"{game.ShovelLevel + 1}", C.Text, 104);
            Item("Salt", $"{game.Salt}", game.Salt == 0 ? C.Dim : C.Text, 58);
            if (game.HasBlower) Item("Fuel", $"{game.Fuel}", game.Fuel == 0 ? C.Bad : C.Text, 60);
        }
    }
}
