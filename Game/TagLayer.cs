using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>Writes <see cref="Tag"/>s on the screen beside their places in the world, always the same size and upright, and lines between places.</summary>
public sealed partial class TagLayer : Control
{
    public readonly List<Tag> Tags = new();
    /// <summary>Lines from one place to another: what a regulator goes by and sets, where goods are brought.</summary>
    public readonly List<(Vector3 From, Vector3 To, Color Color)> Lines = new();
    /// <summary>What to look at: four corners stand around this box, over everything else, and breathe slowly. Words that would hide it are left out, but for its own name and
    /// for warnings.</summary>
    public Aabb? Framed { get; set; }

    /// <summary>Metres from the top to the bottom of the picture beyond which words of weight 0 and 1 are left out.</summary>
    public Vector2 Far { get; set; } = new(14, 40);
    /// <summary>So many pixels on the left belong to a panel; no words are written there.</summary>
    public float Left { get; set; }

    public TagLayer()
    {
        Name = "Tags";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        if (GetViewport().GetCamera3D() is not { } camera) return;
        foreach (var (from, to, color) in Lines)
        {
            Vector2 a = camera.UnprojectPosition(from), b = camera.UnprojectPosition(to);
            DrawLine(a, b, new Color(0, 0, 0, 0.45f), 5, true);
            DrawLine(a, b, color, 2.2f, true);
            var way = (b - a).Normalized();
            DrawColoredPolygon(new[] { b, b - way * 13 + way.Orthogonal() * 6, b - way * 13 - way.Orthogonal() * 6 }, color);
        }
        var font = Ui.Regular;
        const int size = Ui.Small;
        var taken = new List<Rect2>();
        var room = GetViewportRect();
        var frame = Framed is { } f ? FrameOf(camera, f) : default;
        // Its own name is the one that hangs nearest to it.
        int own = Framed is { } thing ? Enumerable.Range(0, Tags.Count).Where(i => IsPlain(Tags[i]) && !Tags[i].Person && thing.Grow(0.7f).HasPoint(Tags[i].At)).OrderBy(i => Tags[i].At.DistanceSquaredTo(thing.GetCenter())).FirstOrDefault(-1) : -1;
        if (Framed is { } framed) DrawCorners(camera, framed); // before the words, which it must not cross out
        for (int k = 0; k < Tags.Count; k++)
        {
            var tag = Tags[k];
            if (tag.Weight == 0 && camera.Size > Far.X || tag.Weight == 1 && camera.Size > Far.Y) continue;
            float wide = font.GetStringSize(tag.Text, fontSize: size).X;
            var box = new Rect2((camera.UnprojectPosition(tag.At) - new Vector2(wide / 2 + 7, 22)).Round(), new Vector2(wide + 14, 21));
            if (k == own) box.Position = new Vector2(frame.GetCenter().X - box.Size.X / 2, frame.Position.Y - box.Size.Y - 6).Round(); // over the frame, not across the machine
            if (!room.Intersects(box) || box.Position.X < Left) continue;
            if (Framed != null && k != own && IsPlain(tag) && frame.Intersects(box)) continue;
            // One above the other where they would cover each other.
            for (int n = 0; n < 6; n++)
                if (taken.FindIndex(t => t.Intersects(box)) is >= 0 and var i) box.Position = new(box.Position.X, taken[i].Position.Y - 22);
            taken.Add(box);
            DrawRect(box, Ui.Colours.Panel);
            DrawRect(new Rect2(box.Position, new Vector2(3, box.Size.Y)), tag.Color);
            DrawString(font, box.Position + new Vector2(8, 15.5f), tag.Text, fontSize: size, modulate: tag.Color);
        }
    }

    /// <summary>Only a name or a reading: what warns has a strong colour, and what must be seen has the greatest weight.</summary>
    private static bool IsPlain(Tag tag) => tag.Weight < 2 && Mathf.Max(tag.Color.R, Mathf.Max(tag.Color.G, tag.Color.B)) - Mathf.Min(tag.Color.R, Mathf.Min(tag.Color.G, tag.Color.B)) < 0.35f;

    /// <summary>The frame on the screen: around the thing, and never so small that it is lost among everything else.</summary>
    private static Rect2 FrameOf(Camera3D camera, Aabb box)
    {
        var on = new Rect2(camera.UnprojectPosition(box.GetEndpoint(0)), Vector2.Zero);
        for (int i = 1; i < 8; i++) on = on.Expand(camera.UnprojectPosition(box.GetEndpoint(i)));
        on = on.Grow(6);
        const float least = 84;
        var more = new Vector2(Mathf.Max(0, least - on.Size.X), Mathf.Max(0, least - on.Size.Y)) / 2;
        return on.GrowIndividual(more.X, more.Y, more.X, more.Y);
    }

    private void DrawCorners(Camera3D camera, Aabb box)
    {
        var on = FrameOf(camera, box).Grow(3 * Mathf.Sin(Time.GetTicksMsec() / 1000f * Mathf.Tau * 0.6f));
        float arm = Mathf.Clamp(0.28f * Mathf.Min(on.Size.X, on.Size.Y), 9, 26);
        // First dark and wide, then gold: so it is seen before the fire as well as before the night.
        foreach (var (colour, wide) in new[] { (new Color(0, 0, 0, 0.6f), 6f), (Ui.Colours.Accent, 3f) })
            foreach (var (corner, x, y) in new[] { (on.Position, 1, 1), (new Vector2(on.End.X, on.Position.Y), -1, 1), (on.End, -1, -1), (new Vector2(on.Position.X, on.End.Y), 1, -1) })
                DrawPolyline(new[] { corner + new Vector2(x * arm, 0), corner, corner + new Vector2(0, y * arm) }, colour, wide, true);
    }
}
