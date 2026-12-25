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
        // A long line is broken; a short one makes a small panel. Only what can be read counts, not the bbcode.
        bool wraps = Ui.Bold.GetMultilineStringSize(_text.GetParsedText(), fontSize: Ui.Body).X > Widest;
        _text.AutowrapMode = wraps ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
        _text.CustomMinimumSize = new Vector2(wraps ? Widest : 0, 0);
        _text.Size = _text.CustomMinimumSize; // at once, or the first picture shows the lines broken as before
        Fit();
        Visible = true;
    }

    private const float Widest = 720;

    /// <summary>
    /// No larger than its words, about the same middle. The words know their height only once they are laid out, so this is asked in
    /// every frame: a size taken when they are set would stay, however tall it was.
    /// </summary>
    private void Fit()
    {
        OffsetLeft = OffsetRight = (OffsetLeft + OffsetRight) / 2;
        OffsetBottom = OffsetTop;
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
