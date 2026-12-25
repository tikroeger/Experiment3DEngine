using System.Collections.Generic;
using Godot;

/// <summary>A panel as the 1920s framed things: corners in steps, and two thin lines of brass around it.</summary>
public sealed partial class DecoFrame : StyleBox
{
    private const float Step = 4, Between = 4;
    public Color Fill { get; init; }
    public Color Line { get; init; }

    public static DecoFrame Of(Color fill, Color line, int margin)
    {
        var frame = new DecoFrame { Fill = fill, Line = line };
        frame.SetContentMarginAll(margin + 4); // the inner line must not touch the words
        return frame;
    }

    public override void _Draw(Rid item, Rect2 at)
    {
        if (at.Size.X < 30 || at.Size.Y < 30)
        {
            RenderingServer.CanvasItemAddRect(item, at, Fill);
            return;
        }
        var outer = Outline(at);
        RenderingServer.CanvasItemAddPolygon(item, outer, new[] { Fill });
        Draw(outer, Line);
        Draw(Outline(at.Grow(-Between)), Line with { A = Line.A * 0.45f });
        void Draw(Vector2[] points, Color color)
        {
            var closed = new List<Vector2>(points) { points[0] };
            for (int i = 0; i + 1 < closed.Count; i++) RenderingServer.CanvasItemAddLine(item, closed[i], closed[i + 1], color, 1);
        }
    }

    /// <summary>Round the rectangle, with two steps cut out of each corner.</summary>
    private static Vector2[] Outline(Rect2 at)
    {
        var corner = new Vector2[] { new(0, 2 * Step), new(Step, 2 * Step), new(Step, Step), new(2 * Step, Step), new(2 * Step, 0) };
        var points = new Vector2[20];
        for (int i = 0; i < 5; i++)
        {
            Vector2 p = corner[i], q = corner[4 - i], end = at.End - Vector2.One, start = at.Position + Vector2.One;
            points[i] = start + p;
            points[5 + i] = new(end.X - q.X, start.Y + q.Y);
            points[10 + i] = end - p;
            points[15 + i] = new(start.X + q.X, end.Y - q.Y);
        }
        return points;
    }
}

/// <summary>Half a sun with rays, for over the title of a title screen or a result; not for every panel.</summary>
public sealed partial class DecoSun : Control
{
    private float _radius;

    public static DecoSun Of(float radius) => new() { _radius = radius, CustomMinimumSize = new(radius * 2.2f, radius * 1.05f), MouseFilter = MouseFilterEnum.Ignore };

    public override void _Draw()
    {
        var foot = new Vector2(Size.X / 2, Size.Y);
        var brass = Ui.Colours.Accent;
        const int rays = 13;
        for (int i = 0; i < rays; i++)
        {
            float angle = Mathf.Pi + Mathf.Pi * (i + 0.5f) / rays, half = Mathf.Pi / rays * 0.30f;
            float reach = _radius * (i % 2 == 0 ? 1 : 0.76f);
            Vector2 a = Vector2.FromAngle(angle - half), b = Vector2.FromAngle(angle + half);
            DrawColoredPolygon(new[] { foot + a * _radius * 0.34f, foot + a * reach, foot + b * reach, foot + b * _radius * 0.34f }, brass with { A = i % 2 == 0 ? 0.95f : 0.6f });
        }
        DrawArc(foot, _radius * 0.26f, Mathf.Pi, Mathf.Tau, 24, brass, 2, true);
        DrawLine(new(foot.X - _radius * 1.1f, foot.Y - 1), new(foot.X + _radius * 1.1f, foot.Y - 1), brass, 2);
    }
}
