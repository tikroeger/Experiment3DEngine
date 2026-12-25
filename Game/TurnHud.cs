using System;
using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>
/// The screen side of turn-based mode: who acts in what order, as a strip at the bottom, the action points of the active
/// character with those the way pointed at would take, and the price next to the cell pointed at. Everything is read from the
/// simulation and a <see cref="TurnView"/> and redrawn only when it changes. Put it into a <see cref="CanvasLayer"/>.
/// </summary>
public partial class TurnHud : Control
{
    private const float ChipWidth = 92, ChipHeight = 40, ActiveWidth = 118, ActiveHeight = 52, Gap = 6;

    private TurnView _turns = null!;
    private Simulation _sim = null!;
    private Vector2 _priceAt;
    private int _shown;
    private bool _wasTurns;

    /// <summary>Colour of a character's chip.</summary>
    public Func<Agent, Color> ColorOf { get; set; } = a => Color.FromHsv(a.Id * 0.381966f % 1, 0.55f, 0.85f);
    /// <summary>The short name on a character's chip; by default the first word of a name that is too long.</summary>
    public Func<Agent, string>? NameOf { get; set; }
    /// <summary>Characters who are not shown in the order, or not by name; by default all are.</summary>
    public Func<Agent, bool>? Conceals { get; set; }
    /// <summary>The most characters in the strip; what comes later is only counted.</summary>
    public int MaxChips { get; set; } = 9;
    /// <summary>
    /// The room at the bottom of the screen, from left to right, that other panels leave; null for all of it. Where it is too
    /// narrow for the strip, the strip stands above those panels.
    /// </summary>
    public Func<(float Left, float Right)>? Room { get; set; }
    /// <summary>What a point is called.</summary>
    public string Unit { get; set; } = "AP";
    /// <summary>What a round is called.</summary>
    public string RoundWord { get; set; } = "Round";

    public Color Ink { get; set; } = Ui.Colours.Panel;
    public Color Point { get; set; } = new(0.36f, 0.80f, 1.0f);
    public Color Spending { get; set; } = Ui.Colours.Aim;
    public Color TooMuch { get; set; } = Ui.Colours.Bad;

    public static TurnHud Create(TurnView turns)
    {
        var hud = new TurnHud { Name = "TurnHud", _turns = turns, _sim = turns.Sim, MouseFilter = MouseFilterEnum.Ignore, ProcessPriority = 30 };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        turns.Changed += hud.QueueRedraw;
        return hud;
    }

    public override void _ExitTree() => _turns.Changed -= QueueRedraw;

    /// <summary>Draws again, after something was changed here that the simulation knows nothing of.</summary>
    public void Refresh() => QueueRedraw();

    public override void _Process(double delta)
    {
        bool turns = _sim.Mode == TimeMode.TurnBased;
        if (!turns && !_wasTurns) return;
        // The order may change length without an event, when somebody comes into view.
        int shown = 0;
        foreach (var a in _sim.TurnOrder) shown = shown * 31 + (Conceals?.Invoke(a) == true ? 1 : 2);
        var at = _priceAt;
        if (_turns.Route is { } route && GetViewport().GetCamera3D() is { } camera)
        {
            var goal = route.Cells[^1];
            var world = _sim.World;
            at = camera.UnprojectPosition(new Vector3(goal.X + 0.5f, Nav.FeetHeight(world, goal) + world.GetFill(goal).Amt / 255f, goal.Z + 0.5f)).Round();
        }
        if (at == _priceAt && shown == _shown && turns == _wasTurns) return;
        (_priceAt, _shown, _wasTurns) = (at, shown, turns);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_sim.Mode != TimeMode.TurnBased || _sim.ActiveAgent is not { } active) return;
        DrawStrip(active);
        if (_turns.Route is { } route) DrawPrice(route);
    }

    private void DrawStrip(Agent active)
    {
        // Whoever has had a turn in this round has left the strip: it starts with the active one.
        var order = new List<Agent>();
        int at = 0;
        while (at < _sim.TurnOrder.Count && _sim.TurnOrder[at] != active) at++;
        for (int i = at; i < _sim.TurnOrder.Count; i++)
            if (_sim.TurnOrder[i] == active || Conceals?.Invoke(_sim.TurnOrder[i]) != true) order.Add(_sim.TurnOrder[i]);
        const float titleWidth = 86;
        var (from, to) = Room?.Invoke() ?? (0, Size.X);
        bool above = to - from < titleWidth + ActiveWidth + 3 * (ChipWidth + Gap) + 64;
        if (above) to = Size.X;
        int Fitting(float beside) => Math.Clamp((int)((to - from - titleWidth - ActiveWidth - beside) / (ChipWidth + Gap)) + 1, 1, MaxChips);
        // Only where some are left out is there a number that needs room as well.
        int most = Fitting(20);
        if (order.Count > most) most = Fitting(80);
        int more = Math.Max(0, order.Count - most);
        if (more > 0) order.RemoveRange(most, more);

        float width = titleWidth + ActiveWidth + (order.Count - 1) * (ChipWidth + Gap) + (more > 0 ? 44 : 0) + 20;
        float middleX = Mathf.Round((from + to) / 2), bottom = Size.Y - (above ? 100 : 0);
        var corner = new Vector2(Mathf.Round(middleX - width / 2), bottom - ActiveHeight - 58);
        Panel(new Rect2(corner - new Vector2(4, 8), new Vector2(width, ActiveHeight + 16)), Ink, 12);
        Write(corner + new Vector2(10, 24), $"{RoundWord}", 15, new Color(1, 1, 1, 0.65f));
        Write(corner + new Vector2(10, 46), $"{_sim.Round}", 22, Colors.White);

        float x = corner.X + titleWidth;
        bool hiddenActive = Conceals?.Invoke(active) == true;
        for (int i = 0; i < order.Count; i++)
        {
            var agent = order[i];
            bool first = i == 0;
            var size = first ? new Vector2(ActiveWidth, ActiveHeight) : new Vector2(ChipWidth, ChipHeight);
            var box = new Rect2(new Vector2(x, corner.Y + (ActiveHeight - size.Y) / 2), size);
            var color = first && hiddenActive ? new Color(0.5f, 0.5f, 0.55f) : ColorOf(agent);
            Panel(box, first ? color.Darkened(0.35f) : new Color(1, 1, 1, 0.10f), 8, first ? Colors.White : null);
            float dot = first ? 11 : 8;
            var middle = new Vector2(box.Position.X + dot + 7, box.Position.Y + box.Size.Y / 2);
            DrawCircle(middle, dot, first ? Colors.White : color, antialiased: true);
            string name = first && hiddenActive ? "?" : NameOf?.Invoke(agent) ?? agent.Name;
            string initial = name.Length > 0 ? name[..1] : "?";
            var letter = Ui.Regular.GetStringSize(initial, fontSize: (int)(dot * 1.4f));
            Write(middle + new Vector2(-letter.X / 2, dot * 0.5f), initial, (int)(dot * 1.4f), first ? color.Darkened(0.4f) : new Color(0.08f, 0.08f, 0.1f));
            float textX = middle.X + dot + 6;
            Write(new Vector2(textX, box.Position.Y + box.Size.Y / 2 + 5), Short(name, first ? 18 : 15, box.End.X - textX - 4), first ? 18 : 15, Colors.White);
            x += size.X + Gap;
        }
        if (more > 0) Write(new Vector2(x + 4, corner.Y + ActiveHeight / 2 + 5), $"+{more}", 15, new Color(1, 1, 1, 0.7f));
        if (!hiddenActive) DrawPoints(active, new Vector2(middleX, bottom - 28));
    }

    /// <summary>One pip per action point: left, about to be spent, gone. A number if there are too many to count at a glance.</summary>
    private void DrawPoints(Agent agent, Vector2 middle)
    {
        int left = agent.ActionPoints, most = Math.Max(agent.MaxActionPoints, left);
        int spend = _turns.Waiting == agent && _turns.Route is { } route ? route.WithinCost : 0;
        string text = spend > 0 ? $"{left} {Unit}  → {left - spend}" : $"{left} {Unit}";
        const float pip = 11, step = 15;
        bool pips = most <= 24;
        float textWidth = Ui.Regular.GetStringSize(text, fontSize: 15).X;
        float width = textWidth + (pips ? most * step + 12 : 0) + 24;
        var corner = new Vector2(middle.X - width / 2, middle.Y - 12);
        Panel(new Rect2(corner, new Vector2(width, 26)), Ink, 9);
        float x = corner.X + 12;
        for (int i = 0; pips && i < most; i++, x += step)
        {
            var color = i >= left ? new Color(1, 1, 1, 0.16f) : i >= left - spend ? Spending : Point;
            Panel(new Rect2(x, corner.Y + 8, pip, 10), color, 3);
        }
        Write(new Vector2(x + (pips ? 10 : 0), corner.Y + 18), text, 15, Colors.White);
    }

    private void DrawPrice(MoveRoute route)
    {
        if (_turns.Waiting is not { } agent) return; // under way: the points are being spent, the strip shows it
        int left = agent.ActionPoints;
        string text = route.Cost <= left ? $"{route.Cost} {Unit}" : $"{route.Cost} / {left} {Unit}";
        var size = Ui.Regular.GetStringSize(text, fontSize: 16);
        var box = new Rect2(_priceAt + new Vector2(22, -40), new Vector2(size.X + 18, 26));
        var color = route.Complete ? Spending : TooMuch;
        Panel(box, Ink, 8, color with { A = 0.9f });
        Write(box.Position + new Vector2(9, 19), text, 16, color);
    }

    // ---- drawing ----

    private readonly Dictionary<(Color, int, Color?), StyleBoxFlat> _boxes = new();

    private void Panel(Rect2 box, Color color, int radius, Color? border = null)
    {
        if (!_boxes.TryGetValue((color, radius, border), out var style))
        {
            style = new StyleBoxFlat { BgColor = color, AntiAliasing = true };
            style.SetCornerRadiusAll(radius);
            if (border is { } line)
            {
                style.BorderColor = line;
                style.SetBorderWidthAll(2);
            }
            _boxes[(color, radius, border)] = style;
        }
        DrawStyleBox(style, box);
    }

    private void Write(Vector2 at, string text, int size, Color color) => Ui.Write(this, at, text, size, color);

    /// <summary>What of a name fits: all of it, else its first word, else the beginning of that.</summary>
    private static string Short(string name, int size, float width)
    {
        bool Fits(string text) => Ui.Regular.GetStringSize(text, fontSize: size).X <= width;
        if (Fits(name)) return name;
        name = name.Split(' ')[0];
        if (Fits(name)) return name;
        while (name.Length > 1 && !Fits(name + "…")) name = name[..^1];
        return name + "…";
    }
}
