using System;
using Godot;

/// <summary>What just happened, in a line or two near the top, for as long as it takes to read. Two at once stand together.</summary>
public sealed partial class Toast : PanelContainer
{
    private RichTextLabel _text = null!;
    private string _last = "", _before = "";
    private double _left;
    private ulong _saidAt;

    /// <param name="top">Pixels from the top edge.</param>
    public static Toast Create(float top)
    {
        var toast = new Toast { Name = "Toast", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        toast.AddThemeStyleboxOverride("panel", Ui.Box(Ui.Colours.Panel, 12, Ui.Colours.Accent with { A = 0.35f }));
        toast._text = Ui.RichText(0);
        toast._text.HorizontalAlignment = HorizontalAlignment.Center;
        toast.AddChild(toast._text);
        toast.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterTop);
        toast.GrowHorizontal = GrowDirection.Both;
        toast.OffsetTop = toast.OffsetBottom = top;
        return toast;
    }

    /// <param name="text">Bbcode.</param>
    public void Say(string text)
    {
        bool together = _left > 0 && Time.GetTicksMsec() - _saidAt < 600 && _last != text;
        _before = together ? _last + "\n" : "";
        _last = text;
        _saidAt = Time.GetTicksMsec();
        string all = _before + text;
        _left = 4 + all.Length * 0.05;
        _text.Text = all;
        _wide = 0;
        Fit();
        Visible = true;
    }

    /// <summary>Takes back what was said, as when another game is loaded.</summary>
    public void Clear()
    {
        (_left, _last, _before) = (0, "", "");
        Visible = false;
    }

    /// <summary>Panels at the same height, to the left or the right: a message is never so wide that it lies over them.</summary>
    public Control[] Beside { get; set; } = Array.Empty<Control>();

    /// <summary>Pixels that a line of words may take at most.</summary>
    public float Widest { get; set; } = 720;
    private const float Narrowest = 280, Padding = 12;
    private float _wide;

    /// <summary>How wide the words may be, about the middle of the message.</summary>
    private float Room()
    {
        if (Beside.Length == 0) return Widest;
        float middle = GetViewportRect().Size.X / 2 + OffsetLeft, half = Widest / 2 + Padding;
        foreach (var panel in Beside)
        {
            if (!panel.IsVisibleInTree()) continue;
            var at = panel.GetGlobalRect();
            if (at.End.Y < OffsetTop || at.Position.Y > OffsetTop + 120) continue;
            half = Math.Min(half, (at.GetCenter().X < middle ? middle - at.End.X : at.Position.X - middle) - Ui.Gap);
        }
        return Math.Clamp(MathF.Floor(2 * (half - Padding)), Narrowest, Widest);
    }

    /// <summary>
    /// No larger than its words, about the same middle. The words know their height only once they are laid out, so this is asked in
    /// every frame: a size taken when they are set would stay, however tall it was.
    /// </summary>
    private void Fit()
    {
        OffsetLeft = OffsetRight = (OffsetLeft + OffsetRight) / 2;
        OffsetBottom = OffsetTop;
        float room = Room();
        if (room == _wide) return;
        _wide = room;
        // A long line is broken; a short one makes a small panel. Only what can be read counts, not the bbcode.
        bool wraps = Ui.Bold.GetMultilineStringSize(_text.GetParsedText(), fontSize: Ui.Body).X > room;
        _text.AutowrapMode = wraps ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
        _text.CustomMinimumSize = new Vector2(wraps ? room : 0, 0);
        _text.Size = _text.CustomMinimumSize; // at once, or the first picture shows the lines broken as before
    }

    /// <summary>Out of the way, as when a sheet covers the game; what was said waits and has its full time afterwards.</summary>
    public bool Muted { get; set; }

    public override void _Process(double delta)
    {
        if (_left <= 0) return;
        Visible = !Muted;
        if (Muted) return;
        Fit();
        _left -= delta;
        Visible = _left > 0;
        Modulate = new Color(1, 1, 1, (float)Math.Clamp(_left * 2, 0, 1));
    }
}
