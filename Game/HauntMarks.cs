using System.Collections.Generic;
using Godot;

/// <summary>Small signs on the picture of "Notice to Quit": a dot over what can be used, a ring round what matters next, and the names of the rooms.</summary>
public partial class HauntMarks : Control
{
    /// <param name="Next">This is what to try next: a ring goes out from it, and at the edge of the screen an arrow points to it.</param>
    public readonly record struct Mark(Vector3 At, bool Possible, bool Next);

    public readonly List<Mark> Marks = new();
    public readonly List<(Vector3 At, string Name)> Rooms = new();
    public required Camera3D Camera { get; init; }

    private static readonly Color Usable = new(0.98f, 0.90f, 0.70f, 0.90f), Not = new(0.72f, 0.66f, 0.62f, 0.60f), Gold = new(1f, 0.80f, 0.40f), Back = new(0.03f, 0.03f, 0.05f, 0.75f);

    public HauntMarks()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        foreach (var (place, name) in Rooms)
        {
            const int size = 15;
            float wide = font.GetStringSize(name, fontSize: size).X;
            var at = Camera.UnprojectPosition(place) - new Vector2(wide / 2, 0);
            DrawString(font, at + Vector2.One, name, fontSize: size, modulate: new Color(0, 0, 0, 0.6f));
            DrawString(font, at, name, fontSize: size, modulate: new Color(0.80f, 0.80f, 0.86f, 0.55f));
        }
        var inner = new Rect2(Vector2.Zero, GetViewportRect().Size).Grow(-60);
        float beat = Time.GetTicksMsec() % 1600 / 1600f;
        foreach (var (place, possible, next) in Marks)
        {
            var at = Camera.UnprojectPosition(place);
            if (next && !inner.HasPoint(at))
            {
                var middle = inner.GetCenter();
                var way = at - middle;
                float share = Mathf.Min(inner.Size.X / 2 / Mathf.Max(Mathf.Abs(way.X), 0.001f), inner.Size.Y / 2 / Mathf.Max(Mathf.Abs(way.Y), 0.001f));
                var (tip, ahead) = (middle + way * share, way.Normalized() * (12 + 4 * Mathf.Sin(beat * Mathf.Tau)));
                DrawColoredPolygon(new[] { tip + ahead, tip - ahead * 0.5f + ahead.Orthogonal() * 0.7f, tip - ahead * 0.5f - ahead.Orthogonal() * 0.7f }, Gold);
                continue;
            }
            if (next) DrawArc(at, 9 + 15 * beat, 0, Mathf.Tau, 32, new Color(Gold, 1 - beat), 2.5f, true);
            DrawCircle(at, 5.5f, Back, antialiased: true);
            DrawCircle(at, 3, next ? Gold : possible ? Usable : Not, antialiased: true);
        }
    }
}
