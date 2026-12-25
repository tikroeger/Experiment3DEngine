using System.Collections.Generic;
using Godot;

/// <summary>Writes <see cref="Tag"/>s on the screen beside their places in the world, always the same size and upright, and lines between places.</summary>
public sealed partial class TagLayer : Control
{
    public readonly List<Tag> Tags = new();
    /// <summary>Lines from one place to another: what a regulator goes by and sets, where goods are brought.</summary>
    public readonly List<(Vector3 From, Vector3 To, Color Color)> Lines = new();
    /// <summary>Metres from the top to the bottom of the picture beyond which words of weight 0 and 1 are left out.</summary>
    public Vector2 Far { get; set; } = new(14, 40);
    /// <summary>So many pixels on the left belong to a panel; no words are written there.</summary>
    public float Left { get; set; }

    private static readonly Color Back = new(0.05f, 0.06f, 0.10f, 0.78f);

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
        var font = ThemeDB.FallbackFont;
        const int size = 14;
        var taken = new List<Rect2>();
        var room = GetViewportRect();
        foreach (var tag in Tags)
        {
            if (tag.Weight == 0 && camera.Size > Far.X || tag.Weight == 1 && camera.Size > Far.Y) continue;
            float wide = font.GetStringSize(tag.Text, fontSize: size).X;
            var box = new Rect2((camera.UnprojectPosition(tag.At) - new Vector2(wide / 2 + 7, 22)).Round(), new Vector2(wide + 14, 21));
            if (!room.Intersects(box) || box.Position.X < Left) continue;
            // One above the other where they would cover each other.
            for (int n = 0; n < 6; n++)
                if (taken.FindIndex(t => t.Intersects(box)) is >= 0 and var i) box.Position = new(box.Position.X, taken[i].Position.Y - 22);
            taken.Add(box);
            DrawRect(box, Back);
            DrawRect(new Rect2(box.Position, new Vector2(3, box.Size.Y)), tag.Color);
            DrawString(font, box.Position + new Vector2(8, 15.5f), tag.Text, fontSize: size, modulate: tag.Color);
        }
    }
}
