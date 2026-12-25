using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

/// <summary>
/// Everything written on the screen of the plant sandbox: the next step top left, the pieces to build below it, iron, time and speed top middle, all about a
/// machine top right, what can be done bottom right, words beside the mouse, and the sheets. It reads the yard and changes nothing.
/// </summary>
public sealed partial class PlantHud : Control
{
    private static UiColours C => Ui.Colours;
    private const float Wide = 320, Inner = Wide - 24, AboutWide = 330;

    /// <summary>How much of the left side belongs to the next step and the pieces.</summary>
    public const float ListWidth = Ui.Margin + Wide + Ui.Gap;

    /// <summary>What the buttons at the bottom right do, and those for pause and speed; to be set before the hud goes on show.</summary>
    public IReadOnlyList<GameAction> Actions { get; set; } = Array.Empty<GameAction>();
    public IReadOnlyList<GameAction> Paces { get; set; } = Array.Empty<GameAction>();
    /// <summary>Where the mouse is.</summary>
    public Func<Vector2> Mouse { get; set; } = () => Vector2.Zero;

    /// <summary>A piece was clicked: the name of what to build.</summary>
    public event Action<string>? Chosen;
    /// <summary>One of the steps was clicked, to be shown.</summary>
    public event Action<int>? TaskChosen;
    /// <summary>The next step is to be done for the player; the menu of the machine on show is asked for; the warning was clicked.</summary>
    public event Action? DoAsked, MenuAsked, WarningClicked;
    /// <summary>A sheet asks for another yard: the finished plant (true) or an empty one.</summary>
    public event Action<bool>? YardAsked;

    private Simulation _sim = null!;
    private Label _fund = null!, _clock = null!, _heading = null!, _unit = null!, _taskHead = null!, _taskTitle = null!, _warnTitle = null!, _warnAbout = null!;
    private RichTextLabel _hint = null!, _about = null!, _piece = null!, _taskHow = null!;
    private PanelContainer _hintBox = null!, _aboutBox = null!, _build = null!, _task = null!, _status = null!, _warn = null!;
    private Button _aboutMenu = null!, _doIt = null!, _all = null!;
    private Control _taskButtons = null!;
    private VBoxContainer _taskRows = null!;
    private Pips _pips = null!;
    private Toast _toast = null!;
    private Sheet _sheet = null!;
    private Action? _answer;
    private ActionBar _bar = null!;
    private readonly List<(IconButton Button, GameAction Action)> _paces = new();
    private readonly List<(IconButton Tab, VBoxContainer Page, string Heading)> _groups = new();
    private readonly Dictionary<string, (Button Button, Label Price, int Group)> _pieces = new();
    private string _hintText = "", _aboutText = "", _chosen = "", _pointed = "", _pieceText = "";
    private int _group;
    private bool _allTasks;

    public static PlantHud Create(Simulation sim)
    {
        var hud = new PlantHud { Name = "PlantHud", MouseFilter = MouseFilterEnum.Ignore, _sim = sim };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    public override void _Ready()
    {
        MakeStatus();
        MakeTask();
        MakeBuild();
        MakeAbout();
        MakeWarning();
        AddChild(_bar = ActionBar.Create(Actions));
        AddChild(_toast = Toast.Create(BelowStatus));
        (_hintBox, _hint) = Ui.TextBox(0, 9);
        _hintBox.Visible = false;
        AddChild(_hintBox);
        AddChild(_sheet = global::Sheet.Create());
        Open(0);
    }

    // ---- small parts ----

    private static Label Line(int size, Color color, bool bold = false)
    {
        var label = new Label { MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        if (bold) label.AddThemeFontOverride("font", Ui.Bold);
        return label;
    }

    private static VBoxContainer Column(int gap) => Spaced(new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore }, gap);
    private static HBoxContainer Row(int gap) => Spaced(new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore }, gap);
    private static T Spaced<T>(T box, int gap) where T : BoxContainer
    {
        box.AddThemeConstantOverride("separation", gap);
        return box;
    }

    private static StyleBoxFlat Low(Color color, Color border, int width = 1)
    {
        var box = Ui.Box(color, 10, border, width);
        box.ContentMarginTop = box.ContentMarginBottom = 4;
        return box;
    }

    /// <summary>A button as low as a line of a list.</summary>
    private static Button LowButton(string text, Action click, string? icon = null, int size = Ui.Body)
    {
        var button = Ui.Button(text, click, icon);
        button.AddThemeFontSizeOverride("font_size", size);
        button.AddThemeConstantOverride("icon_max_width", 18);
        button.AddThemeConstantOverride("h_separation", 6);
        button.AddThemeStyleboxOverride("normal", Low(C.Raised, C.Edge));
        button.AddThemeStyleboxOverride("hover", Low(C.Raised.Lightened(0.10f), C.Accent with { A = 0.7f }));
        foreach (string state in new[] { "pressed", "hover_pressed" }) button.AddThemeStyleboxOverride(state, Low(C.Accent.Darkened(0.55f), C.Accent, 2));
        return button;
    }

    private static string Cap(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>A button with a picture that stays lit while it is on. With a name under the picture, or without one and the key beside it.</summary>
    private sealed partial class IconButton : Button
    {
        private const float Picture = 20;
        private readonly Texture2D _picture;
        private readonly string _name, _key;

        public IconButton(Texture2D picture, string name, string key, string tip, Vector2 size, Action click)
        {
            (_picture, _name, _key) = (picture, name, key);
            (ToggleMode, FocusMode, MouseDefaultCursorShape, TooltipText) = (true, FocusModeEnum.None, CursorShape.PointingHand, tip);
            CustomMinimumSize = name.Length > 0 ? size : new Vector2(Ui.Bold.GetStringSize(key, fontSize: 13).X + Picture + 26, size.Y);
            foreach (string state in new[] { "pressed", "hover_pressed" }) AddThemeStyleboxOverride(state, Ui.Box(C.Accent.Darkened(0.62f), 0, C.Accent, 2));
            Pressed += click;
        }

        public override void _Draw()
        {
            var ink = ButtonPressed ? C.Accent : C.Text;
            if (_name.Length > 0)
            {
                DrawTextureRect(_picture, new Rect2((Size.X - Picture) / 2, 8, Picture, Picture), false, ink);
                Ui.Write(this, new Vector2((Size.X - Ui.Regular.GetStringSize(_name, fontSize: Ui.Small).X) / 2, Size.Y - 8), _name, Ui.Small, ink);
                return;
            }
            Ui.Write(this, new Vector2(9, Size.Y / 2 + 5), _key, 13, C.Accent, bold: true);
            DrawTextureRect(_picture, new Rect2(Size.X - Picture - 9, (Size.Y - Picture) / 2, Picture, Picture), false, ink);
        }
    }

    /// <summary>How far one has come: a bar for each step, those done green, the one on show in the colour of the game.</summary>
    private sealed partial class Pips : Control
    {
        public bool[] Done = Array.Empty<bool>();
        public int Now;

        public override void _Draw()
        {
            float wide = (Size.X + 5) / Math.Max(1, Done.Length);
            for (int i = 0; i < Done.Length; i++)
                DrawRect(new Rect2(i * wide, (Size.Y - 6) / 2, wide - 5, 6), Done[i] ? C.Good : i == Now ? C.Accent : C.Dim with { A = 0.35f });
        }
    }

    /// <summary>Pictures that <see cref="UiIcons"/> does not have. From Lucide too (ISC licence, see ui/Lucide-LICENSE.txt), but for the pipe.</summary>
    private static class Pictures
    {
        private static readonly Dictionary<string, Texture2D> Made = new();
        private static readonly Dictionary<string, string> Shapes = new()
        {
            ["zap"] = "<path d='M4 14a1 1 0 0 1-.78-1.63l9.9-10.2a.5.5 0 0 1 .86.46l-1.92 6.02A1 1 0 0 0 13 10h7a1 1 0 0 1 .78 1.63l-9.9 10.2a.5.5 0 0 1-.86-.46l1.92-6.02A1 1 0 0 0 11 14z' />",
            ["gauge"] = "<path d='m12 14 4-4' /> <path d='M3.34 19a10 10 0 1 1 17.32 0' />",
            ["package"] = "<path d='M11 21.73a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16V8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73z' /> <path d='M12 22V12' /> <path d='M3.29 7 12 12l8.71-5' /> <path d='m7.5 4.27 9 5.15' />",
            ["wheel"] = "<circle cx='12' cy='12' r='8' /> <path d='M12 2v7.5' /> <path d='m19 5-5.23 5.23' /> <path d='M22 12h-7.5' /> <path d='m19 19-5.23-5.23' /> <path d='M12 14.5V22' /> <path d='M10.23 13.77 5 19' /> <path d='M9.5 12H2' /> <path d='M10.23 10.23 5 5' /> <circle cx='12' cy='12' r='2.5' />",
            ["pipe"] = "<path d='M2 5h3v8H2' /> <path d='M5 6h9a5 5 0 0 1 5 5v8' /> <path d='M5 12h6a2 2 0 0 1 2 2v5' /> <path d='M11 22v-3h10v3' />",
        };

        public static Texture2D Get(string name)
        {
            if (!Shapes.TryGetValue(name, out string? shape)) return UiIcons.Get(name);
            if (Made.TryGetValue(name, out var known)) return known;
            using var image = new Image();
            image.LoadSvgFromString("<svg xmlns='http://www.w3.org/2000/svg' width='24' height='24' viewBox='0 0 24 24' fill='none' stroke='#ffffff' stroke-width='2' stroke-linecap='round' stroke-linejoin='round'>" + shape + "</svg>", 3);
            image.GenerateMipmaps();
            return Made[name] = ImageTexture.CreateFromImage(image);
        }
    }

    // ---- top middle: iron, time, speed, and the warning ----

    private const float StatusTall = 64, BelowStatus = Ui.Margin + StatusTall + Ui.Gap;

    private static void ToTopMiddle(Control box, float top)
    {
        box.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterTop);
        box.GrowHorizontal = GrowDirection.Both;
        box.OffsetTop = box.OffsetBottom = top;
    }

    private void MakeStatus()
    {
        _status = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new(0, StatusTall) };
        AddChild(_status);
        ToTopMiddle(_status, Ui.Margin);
        var row = Row(8);
        _status.AddChild(row);
        row.AddChild(new TextureRect { Texture = Pictures.Get("coins"), CustomMinimumSize = new(24, 24), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, Modulate = C.Accent, MouseFilter = MouseFilterEnum.Ignore });
        row.AddChild(_fund = Line(Ui.Large, C.Text, bold: true));
        _fund.CustomMinimumSize = new(100, 0);
        row.AddChild(_clock = Line(Ui.Large, C.Dim));
        _clock.CustomMinimumSize = new(70, 0);
        foreach (var pace in Paces)
        {
            var button = new IconButton(Pictures.Get(pace.Icon), "", pace.Key, $"{pace.Name}  ({pace.Key})\n{pace.Tip}", new(0, 40), pace.Do) { Name = pace.Name };
            row.AddChild(button);
            _paces.Add((button, pace));
        }
    }

    private void MakeWarning()
    {
        _warn = new PanelContainer { Name = "Warning", MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.PointingHand, Visible = false };
        _warn.AddThemeStyleboxOverride("panel", Ui.Box(C.Bad.Darkened(0.55f) with { A = 0.97f }, 14, C.Bad, 3));
        AddChild(_warn);
        ToTopMiddle(_warn, BelowStatus);
        var column = Column(2);
        _warn.AddChild(column);
        column.AddChild(_warnTitle = Line(Ui.Large + 6, C.Text, bold: true));
        column.AddChild(_warnAbout = Line(Ui.Body, C.Text));
        foreach (var line in new[] { _warnTitle, _warnAbout }) line.HorizontalAlignment = HorizontalAlignment.Center;
        _warn.GuiInput += e =>
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
            _warn.AcceptEvent();
            WarningClicked?.Invoke();
        };
    }

    /// <summary>A boiler that will blow, over everything else until it is safe again; empty for none.</summary>
    public void Warn(string title, string about)
    {
        _warn.Visible = title.Length > 0;
        if (title == _warnTitle.Text && about == _warnAbout.Text) return;
        (_warnTitle.Text, _warnAbout.Text) = (title, about);
        _warn.ResetSize();
    }

    public bool Warns => _warn.Visible;

    // ---- top left: the next step ----

    private void MakeTask()
    {
        _task = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Position = new(Ui.Margin, Ui.Margin), CustomMinimumSize = new(Wide, 0) };
        AddChild(_task);
        var column = Column(8);
        _task.AddChild(column);
        column.AddChild(_taskHead = Line(Ui.Small, C.Accent, bold: true));
        column.AddChild(_taskTitle = Line(Ui.Large, C.Text, bold: true));
        (_taskTitle.AutowrapMode, _taskTitle.CustomMinimumSize) = (TextServer.AutowrapMode.WordSmart, new(Inner, 0));
        column.AddChild(_taskHow = Ui.RichText(Inner));
        var buttons = Row(8);
        column.AddChild(_taskButtons = buttons);
        buttons.AddChild(LowButton("Show me", () => TaskChosen?.Invoke(_taskNow), "eye", Ui.Small));
        buttons.AddChild(_doIt = LowButton("Do it for me (N)", () => DoAsked?.Invoke(), "wrench", Ui.Small));
        column.AddChild(_taskRows = Column(4));
        var progress = Row(10);
        column.AddChild(progress);
        progress.AddChild(_pips = new Pips { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill });
        progress.AddChild(_all = LowButton("All (O)", () => AllTasks = !AllTasks, "list-checks", Ui.Small));
    }

    private int _taskNow = -1;

    /// <summary>All the steps on show, to choose one, instead of the one that comes next.</summary>
    public bool AllTasks
    {
        get => _allTasks;
        set
        {
            _allTasks = value;
            _all.Text = value ? "Only the next (O)" : "All (O)";
            LayOutTask();
        }
    }

    /// <summary>What is worth trying: one in full, and how many of the others are done.</summary>
    public void Tasks(PlantTasks tasks, int now)
    {
        if (_taskRows.GetChildCount() == 0)
            for (int i = 0; i < tasks.All.Count; i++)
            {
                int which = i;
                var row = LowButton("", () =>
                {
                    AllTasks = false;
                    TaskChosen?.Invoke(which);
                }, size: Ui.Small);
                (row.Alignment, row.ClipText) = (HorizontalAlignment.Left, true);
                _taskRows.AddChild(row);
            }
        _taskNow = now;
        int done = Enumerable.Range(0, tasks.All.Count).Count(tasks.IsDone);
        _taskHead.Text = $"{tasks.Heading.ToUpperInvariant()}   {done} of {tasks.All.Count} done";
        for (int i = 0; i < tasks.All.Count; i++)
        {
            var row = (Button)_taskRows.GetChild(i);
            row.Text = $"{i + 1}  {tasks.All[i].Title}";
            row.Icon = tasks.IsDone(i) ? UiIcons.Get("list-checks") : null;
            row.AddThemeColorOverride("font_color", tasks.IsDone(i) ? C.Good : i == now ? C.Accent : C.Text);
        }
        _taskTitle.Text = now < 0 ? "All of it done" : tasks.All[now].Title;
        string how = now < 0 ? "The yard is yours: build on as you like. The menu has the other yard." : tasks.All[now].How;
        if (_taskHow.Text != how) _taskHow.Text = how;
        _doIt.Visible = now >= 0 && now == tasks.Next;
        _pips.Done = Enumerable.Range(0, tasks.All.Count).Select(tasks.IsDone).ToArray();
        _pips.Now = now;
        _pips.QueueRedraw();
        LayOutTask();
    }

    /// <summary>Where words are set large or the window is low, the explanation is only there while the mouse is on the panel.</summary>
    private void LayOutTask()
    {
        bool cramped = GetViewportRect().Size.Y < 900 && !_task.GetGlobalRect().HasPoint(Mouse());
        _taskRows.Visible = AllTasks;
        _taskTitle.Visible = !AllTasks;
        _taskHow.Visible = !AllTasks && !cramped;
        _taskButtons.Visible = !AllTasks && _taskNow >= 0;
        _task.ResetSize();
    }

    // ---- bottom left: what can be built ----

    /// <summary>A short name and a picture for each heading of <see cref="PlantSite.Catalogue"/>, in its order.</summary>
    private static readonly (string Name, string Icon)[] Groups = { ("Fire", "flame"), ("Power", "zap"), ("Water", "droplets"), ("Pipes", "pipe"), ("Valves", "wheel"), ("Gauges", "gauge"), ("Goods", "package") };

    private void MakeBuild()
    {
        _build = new PanelContainer { Name = "Build", MouseFilter = MouseFilterEnum.Stop, CustomMinimumSize = new(Wide, 0) };
        AddChild(_build);
        _build.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomLeft);
        _build.GrowVertical = GrowDirection.Begin;
        (_build.OffsetLeft, _build.OffsetTop, _build.OffsetBottom) = (Ui.Margin, -Ui.Margin, -Ui.Margin);
        var column = Column(8);
        _build.AddChild(column);
        var tabs = new GridContainer { Columns = 4, MouseFilter = MouseFilterEnum.Ignore };
        foreach (string way in new[] { "h_separation", "v_separation" }) tabs.AddThemeConstantOverride(way, 6);
        column.AddChild(tabs);
        var head = Row(0);
        column.AddChild(head);
        head.AddChild(_heading = Line(Ui.Small, C.Accent, bold: true));
        _heading.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(_unit = Line(Ui.Small, C.Dim));
        _unit.Text = PlantSite.Money + "  ";
        // As high as the longest of them, so that nothing moves when another is opened.
        var pages = new Control { MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new(Inner, 8 * 34 - 4) };
        column.AddChild(pages);
        for (int g = 0; g < PlantSite.Catalogue.Length; g++)
        {
            int group = g;
            var (heading, things) = PlantSite.Catalogue[g];
            var tab = new IconButton(Pictures.Get(Groups[g].Icon), Groups[g].Name, "", heading, new((Inner - 18) / 4, 52), () => Open(group));
            tabs.AddChild(tab);
            var page = Column(4);
            page.SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide);
            pages.AddChild(page);
            _groups.Add((tab, page, heading));
            foreach (string name in things)
            {
                if (_sim.Building.DefOf(name) is not { } def) continue;
                var button = LowButton(Cap(PlantSite.Title(name)), () =>
                {
                    _chosen = name; // at once, or the group that is opened next would be shut again
                    Chosen?.Invoke(name);
                });
                (button.ToggleMode, button.Alignment, button.CustomMinimumSize) = (true, HorizontalAlignment.Left, new(0, 30));
                button.MouseEntered += () => ShowPiece(name);
                button.MouseExited += () => { if (_pointed == name) ShowPiece(""); };
                var price = Line(Ui.Body, C.Text);
                price.Text = string.Join(" ", def.Cost.Select(c => c.Count));
                (price.HorizontalAlignment, price.VerticalAlignment) = (HorizontalAlignment.Right, VerticalAlignment.Center);
                price.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
                price.OffsetRight = -10;
                button.AddChild(price);
                page.AddChild(button);
                _pieces[name] = (button, price, g);
            }
        }
        _piece = Ui.RichText(Inner, Ui.Small);
        _piece.CustomMinimumSize = new(Inner, 80);
        column.AddChild(_piece);
    }

    private void Open(int group)
    {
        _group = group;
        for (int g = 0; g < _groups.Count; g++)
        {
            _groups[g].Page.Visible = g == group;
            _groups[g].Tab.SetPressedNoSignal(g == group);
        }
        _heading.Text = _groups[group].Heading;
        ShowPiece("");
    }

    private bool CanPay(BuildDef def) => _sim.Building.Funds is not { } funds || def.Cost.All(c => funds.Has(0, c.Good) >= c.Count);

    /// <summary>A line about the piece the mouse is on, or else the one in hand.</summary>
    private void ShowPiece(string pointed)
    {
        _pointed = pointed;
        string name = pointed.Length > 0 ? pointed : _pieces.ContainsKey(_chosen) ? _chosen : "";
        string text = Ui.Tint(C.Dim, "Point at a piece to read what it does. Click it, then click where it should stand.");
        if (name.Length > 0 && _sim.Building.DefOf(name) is { } def)
        {
            bool line = def.Form == BuildForm.Pipe || def is { Form: BuildForm.Belt, Way: BeltWay.Ahead, Splits: false };
            string price = string.Join(", ", def.Cost.Select(c => $"{c.Count} {c.Good}")) + (line ? " each" : "");
            text = $"[b]{Cap(PlantSite.Title(name))}[/b]  " + (CanPay(def) ? Ui.Tint(C.Good, price) : Ui.Tint(C.Bad, $"{price}, not enough")) + "\n" + About(name);
        }
        if (text != _pieceText) _piece.Text = _pieceText = text;
    }

    /// <summary>What a piece does and needs. All numbers are those of <see cref="PlantKit"/>, <see cref="PlantMachines"/> and <see cref="PlantSite"/>.</summary>
    private static string About(string name) => name switch
    {
        "firebox" => "Burns coal and heats the boiler on top of it. The ash comes out in front.",
        "boiler" => "Makes steam. Stands on a firebox and needs water. Blows up beyond 12 bar, or if it runs dry over the fire.",
        "electric_heater" => "Sits on top of what it warms, up to 95 °C. Needs power.",
        "safety_valve" => "Sits on top of the boiler. Lets steam out at 8.5 bar, until it is down to 7.5.",
        "whistle" => "Sits on top of the boiler. Sounds while it is open, and uses up steam.",
        "coal_hopper" => "Holds coal and pours it into the firebox in front of it. A belt can fill it.",
        "ash_pan" => "Goes in front of a firebox and gathers its ash.",
        "engine" => "Turns a shaft with steam: from 1 bar, best from 5. Needs a pipe on top for the used steam.",
        "open_engine" => "Turns a shaft with steam: from 1 bar, best from 5. Puffs the used steam into the open.",
        "turbine" => "A strong engine: from 4 bar, best from 9, and slow to start. Needs a pipe on top for the used steam.",
        "generator" => "Makes power from a turning shaft, in full from 280 turns a minute.",
        "clutch" => "Joins two shafts. How far it is open is how firmly it grips.",
        "gearbox_up" => "Joins two shafts. The one on its right turns twice as fast as the one on its left.",
        "gearbox_down" => "Joins two shafts. The one on its right turns half as fast as the one on its left.",
        "well" => "Goes on the pond and lifts its water into a pipe.",
        "pump" => "Pushes water from its left to its right, up to 11 bar. Needs a turning shaft.",
        "electric_pump" => "Pushes water from its left to its right, up to 11 bar. Needs power.",
        "hand_pump" => "Pushes water from its left to its right, up to 4 bar. Slow, but needs no power.",
        "tank" => "Holds water. It is open at the top.",
        "tap" => "Lets water out of its pipe, onto the ground in front.",
        "condenser" => "Turns the steam on its left back into water. The water on its right takes the heat.",
        "cooling_tower" => "Cools the water that runs through it, from left to right. Needs open sky above.",
        "water_pipe" => "Carries water. Stands 8 bar. Click where it begins and where it ends.",
        "thin_water_pipe" => "Carries less water. Joins a thick pipe only with a thin fitting.",
        "steam_pipe" => "Carries steam and loses heat on the way. Stands 12 bar.",
        "wrapped_steam_pipe" => "A steam pipe that loses only a quarter of the heat. Joins the bare one.",
        "radiator" => "Gives off the heat of steam. Stands 6 bar. Joins a steam pipe with a radiator valve.",
        "shaft" => "Carries the turning of an engine. Breaks beyond 450 turns a minute.",
        "wire" => "Carries power, and loses a little on the way.",
        "steam_valve" => "Goes between two steam pipes, or a boiler and a pipe. It is built shut: right click to open it.",
        "water_valve" => "Goes between two water pipes. It is built shut: right click to open it.",
        "one_way_valve" => "Lets water through from its left to its right, but not back.",
        "reducing_valve" => "Lets steam through as long as there is less than 2 bar on its right. It is built shut.",
        "radiator_valve" => "Joins a radiator to a steam pipe, in the same place. It is built shut.",
        "thin_fitting" => "Joins a thin water pipe to a thick one, in the same place.",
        "steam_trap" => "Lets the water out of a steam pipe or radiator.",
        "pressure_gauge" => "Reads the pressure in the boiler or pipe it is on. A regulator can go by it.",
        "water_glass" => "Reads how full of water a boiler or tank is. A regulator can go by it.",
        "thermometer" => "Reads the temperature in the boiler or pipe it is on. A regulator can go by it.",
        "tachometer" => "Reads how fast a shaft turns. A regulator can go by it.",
        "power_meter" => "Reads how much of the power that is wanted is there. A regulator can go by it.",
        "regulator" => "Point it at a gauge, then at a machine: it opens and shuts the machine by the gauge.",
        "handwheel" => "Point it at a machine or valve: opens and shuts it a quarter at a time.",
        "lever" => "Point it at a machine or valve: opens it all the way, or shuts it.",
        "box" => "Holds goods. Right click on it to have them brought somewhere.",
        "arm" => "Takes goods from behind it and puts them down in front.",
        "belt" => "Carries goods. Click where it begins and where it ends.",
        "belt_up" => "A slope: carries goods one cell ahead and one up.",
        "belt_down" => "A slope: carries goods one cell ahead and one down.",
        "belt_lift" => "Carries goods straight up.",
        "belt_splitter" => "Hands goods on by turns: ahead, to the right and to the left.",
        "lathe" => "Makes a part out of an iron in 3 seconds. Needs power, and somebody who brings the iron.",
        _ => "",
    };

    /// <summary>Where the button of a piece's group is, and its own once that is open; for a script that clicks on them.</summary>
    public Rect2 TabOf(string piece) => _groups[_pieces[piece].Group].Tab.GetGlobalRect();
    public Rect2 PlaceOf(string piece) => _pieces[piece].Button is { } button && button.IsVisibleInTree() ? button.GetGlobalRect() : throw new InvalidOperationException($"{piece} is not on show");
    public Rect2 BuildPanel => _build.GetGlobalRect();
    public IEnumerable<string> Pieces => _pieces.Keys;
    public string PieceText => _pieceText;

    // ---- top right: about a machine ----

    private void MakeAbout()
    {
        _aboutBox = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        AddChild(_aboutBox);
        _aboutBox.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight);
        _aboutBox.GrowHorizontal = GrowDirection.Begin;
        (_aboutBox.OffsetLeft, _aboutBox.OffsetRight, _aboutBox.OffsetTop, _aboutBox.OffsetBottom) = (-Ui.Margin, -Ui.Margin, Ui.Margin, Ui.Margin);
        var column = Column(10);
        _aboutBox.AddChild(column);
        column.AddChild(_about = Ui.RichText(AboutWide - 24));
        column.AddChild(_aboutMenu = LowButton("What can be done ...", () => MenuAsked?.Invoke(), "hand"));
    }

    /// <summary>All about one machine; empty for nothing. Only the one that was clicked has a button for its menu, for the mouse can get there.</summary>
    public void AboutMachine(string text, bool clicked)
    {
        _aboutBox.Visible = text.Length > 0;
        if (text == _aboutText && _aboutMenu.Visible == clicked) return;
        _about.Text = _aboutText = text;
        _aboutMenu.Visible = clicked;
        _aboutBox.ResetSize();
    }

    // ---- words that come and go ----

    public void Say(string text) => _toast.Say(Cap(text));

    /// <summary>Words beside the mouse; bbcode, empty for none.</summary>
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
        var at = mouse + new Vector2(22, 20);
        if (at.X + _hintBox.Size.X > room.X - 8) at.X = mouse.X - _hintBox.Size.X - 14;
        if (at.Y + _hintBox.Size.Y > room.Y - 8) at.Y = mouse.Y - _hintBox.Size.Y - 14;
        _hintBox.Position = at;
    }

    // ---- sheets ----

    public bool SheetShown => _sheet.Visible;
    public void CloseSheet() => _sheet.Close();
    /// <summary>What the first button of the sheet does.</summary>
    public void Answer() => _answer?.Invoke();

    private void Page(string title, string text, float width, params (string Label, string Icon, Action Do)[] answers)
    {
        _answer = answers[0].Do;
        _sheet.Show(title, text, width, answers);
    }

    private (string, string, Action) Yard(string label, bool finished) => (label, finished ? "eye" : "hammer", () =>
    {
        CloseSheet();
        YardAsked?.Invoke(finished);
    });

    private static string Lead(string words) => Ui.Tint(C.Accent, $"[b]{words}[/b]");

    /// <param name="finished">Is it the finished plant that one sees?</param>
    public void ShowIntro(PlantTasks tasks, bool finished)
    {
        if (finished)
        {
            Page("The Steam Plant", $"{tasks.About}\n\n{Lead("Look around:")} click a machine to read about it. Right click it for what can be done with it.\n"
                + $"{Lead("Try something:")} the top left corner always has a thing worth trying.", 760, ("Begin", "play", CloseSheet), Yard("Build one myself", false));
            return;
        }
        Page("The Steam Plant", $"{tasks.About} You pay with the iron in the box \"depot\".\n\n"
            + $"{Lead("Your people:")} the foreman, in the ring, goes where you click. The other four carry coal, iron and parts once you tell them from where to where.\n"
            + $"{Lead("Start here:")} choose the firebox at the bottom left and put it on the ground near the pond. The top left corner always has the next step.\n"
            + $"{Lead("Watch the pressure:")} a boiler stands 12 bar. Then it blows up.", 820, ("Begin", "play", CloseSheet), Yard("See a finished plant", true));
    }

    /// <param name="finished">Which yard the first button is for.</param>
    public void AskForYard(bool finished)
    {
        var (first, second) = (Yard("Empty yard", false), Yard("Finished plant", true));
        if (finished) (first, second) = (second, first);
        Page("Start again?", "[center]This yard will be gone, unless you have saved it.[/center]", 640, first, second, ("Go back", "undo-2", CloseSheet));
    }

    public void ShowHelp()
    {
        string Row(string key, string what) => $"[cell]{Ui.Key(key)}    [/cell][cell]{what}      [/cell]";
        Page("Help",
            "[b]Click[/b] a machine to read about it, or the ground to send the foreman there. [b]Right click[/b] a machine or a box for what can be done with it.\n\n"
            + "[table=4]"
            + Row("Space", "pause") + Row("1 2 3", "speed: normal, 3 times, 8 times")
            + Row("R", "turn the piece in hand") + Row("Shift+R", "turn it the other way")
            + Row("T  G", "one level higher, lower") + Row("F", "follow the ground again")
            + Row("K", "take down; draw over many") + Row("U", "undo")
            + Row("N", "have the next step done") + Row("O", "all steps, or only the next")
            + Row("W A S D", "move the view") + Row("Wheel", "nearer or farther")
            + Row("Q E", "turn the view") + Row("Z X", "tilt the view")
            + Row("F5", "save") + Row("F9", "load")
            + Row("F7", "the finished plant, as new") + Row("F8", "the empty yard")
            + "[/table]\n\n"
            + $"{Lead("Pipes, shafts, wires, belts:")} click where they begin and where they end, and on from there. Right click to stop.\n"
            + $"{Lead("Goods:")} right click on a box to have something brought from it to a machine. Your people keep at it.\n"
            + $"{Lead("Pressure:")} a safety valve lets steam out at 8.5 bar. One is enough for one firebox.\n"
            + $"{Lead("Regulators")} hold a machine by a gauge. Open or shut that machine by hand, and its regulator lets go.\n"
            + $"{Lead("Broken?")} Right click on it: Mend it.",
            900, ("Go on", "play", CloseSheet));
    }

    // ---- per frame ----

    /// <param name="chosen">The piece in hand; empty for none.</param>
    public void Show(string fund, string clock, string chosen)
    {
        (_fund.Text, _clock.Text) = (fund, clock);
        if (chosen != _chosen)
        {
            _chosen = chosen;
            if (_pieces.TryGetValue(chosen, out var piece) && piece.Group != _group) Open(piece.Group);
        }
        foreach (var (name, (button, price, _)) in _pieces)
        {
            bool can = CanPay(_sim.Building.DefOf(name)!);
            button.SetPressedNoSignal(name == chosen);
            button.AddThemeColorOverride("font_color", can ? C.Text : C.Dim);
            price.AddThemeColorOverride("font_color", can ? C.Text : C.Bad);
        }
        ShowPiece(_pointed);
    }

    /// <summary>What is on show and where, by name; a script looks whether anything covers anything else.</summary>
    public IEnumerable<(string Name, Rect2 At)> Panels()
    {
        foreach (var (name, box) in new (string, Control)[] { ("step", _task), ("pieces", _build), ("status", _status), ("warning", _warn), ("message", _toast), ("machine", _aboutBox), ("actions", _bar) })
            if (box.Visible) yield return (name, box.GetGlobalRect());
    }

    public override void _Process(double delta)
    {
        _toast.Muted = SheetShown;
        _toast.OffsetTop = _toast.OffsetBottom = BelowStatus + (_warn.Visible ? _warn.Size.Y + Ui.Gap : 0);
        // In the middle, or where words are set large, beside the column on the left; what is about a machine goes below it then.
        float half = GetViewportRect().Size.X / 2;
        foreach (var box in new Control[] { _status, _warn, _toast }) box.OffsetLeft = box.OffsetRight = Math.Max(0, ListWidth + box.GetCombinedMinimumSize().X / 2 - half);
        _aboutBox.OffsetTop = _aboutBox.OffsetBottom = half < 700 ? BelowStatus : Ui.Margin;
        if (_warn.Visible) _warn.SelfModulate = Colors.White.Lerp(new Color(1.5f, 1.2f, 1.2f), 0.5f + 0.5f * Mathf.Sin(Time.GetTicksMsec() * 0.007f));
        foreach (var (button, action) in _paces) button.SetPressedNoSignal(action.On?.Invoke() ?? false);
        LayOutTask();
    }
}
