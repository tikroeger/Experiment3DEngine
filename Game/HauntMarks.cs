using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>Small signs on the picture of "Notice to Quit": a dot over what can be used, a ring round what matters next, and the names of the rooms.</summary>
public partial class HauntMarks : Control
{
    /// <param name="Next">This is what to try next: a ring goes out from it, and at the edge of the screen an arrow points to it.</param>
    public readonly record struct Mark(Vector3 At, bool Possible, bool Next);

    public readonly List<Mark> Marks = new();
    /// <summary>The names of the rooms; that of the room the next goal is about stands out.</summary>
    public readonly List<(Vector3 At, string Name, bool Next)> Rooms = new();
    /// <summary>Where panels are: no name of a room is written under one.</summary>
    public Func<IEnumerable<Rect2>> Taken { get; init; } = () => Array.Empty<Rect2>();
    public required Camera3D Camera { get; init; }

    private static Color Usable => Ui.Colours.Text;
    private static Color Not => Ui.Colours.Dim with { A = 0.6f };
    private static Color Gold => Ui.Colours.Accent;
    private static Color Back => Ui.Colours.Panel;

    public HauntMarks()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        var taken = Taken().ToList();
        foreach (var (place, name, next) in Rooms)
        {
            const int size = Ui.Body;
            float wide = Ui.Bold.GetStringSize(name, fontSize: size).X;
            var at = (Camera.UnprojectPosition(place) - new Vector2(wide / 2, 0)).Round();
            var box = new Rect2(at - new Vector2(4, size), new Vector2(wide + 8, size + 8));
            if (taken.Any(t => t.Intersects(box))) continue;
            DrawStringOutline(Ui.Bold, at, name, fontSize: size, size: 7, modulate: Ui.Colours.Panel);
            DrawString(Ui.Bold, at, name, fontSize: size, modulate: next ? Ui.Colours.Accent : Ui.Colours.Text);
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
