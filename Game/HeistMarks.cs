using System.Collections.Generic;
using Godot;

/// <summary>
/// Small signs over things that can be used: a padlock for what is locked, a star for what is worth something, else a dot.
/// And at the feet of the guards their names, as in the turn order.
/// </summary>
public partial class HeistMarks : Control
{
    public readonly List<(Camera3D Camera, Vector3 At, bool Locked, bool Possible, bool Precious, bool First)> Marks = new();
    public readonly List<(Camera3D Camera, Vector3 Feet, string Name, Color Color, bool Active)> Names = new();

    private static readonly Color Usable = new(0.75f, 0.95f, 1f, 0.95f), Not = new(0.75f, 0.60f, 0.58f, 0.75f), Gold = new(1f, 0.82f, 0.35f), Back = new(0.04f, 0.05f, 0.09f, 0.75f);

    public HeistMarks()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        foreach (var (camera, world, locked, possible, precious, first) in Marks)
        {
            if (camera.IsPositionBehind(world)) continue;
            var at = camera.UnprojectPosition(world);
            var color = precious && !locked ? Gold : possible ? Usable : Not;
            if (first)
            {
                float beat = Time.GetTicksMsec() % 1400 / 1400f;
                DrawArc(at, 12 + 16 * beat, 0, Mathf.Tau, 32, new Color(Gold, 1 - beat), 3, true);
                color = Gold;
            }
            DrawCircle(at, locked || precious ? 10 : 5.5f, Back, antialiased: true);
            if (locked)
            {
                if (precious) color = Gold;
                DrawRect(new Rect2(at + new Vector2(-4.5f, -1), new Vector2(9, 7)), color);
                DrawArc(at + new Vector2(0, -1), 3.2f, Mathf.Pi, Mathf.Tau, 10, color, 1.8f, true);
            }
            else if (precious)
            {
                var star = new Vector2[10];
                for (int i = 0; i < 10; i++) star[i] = at + Vector2.Up.Rotated(i * Mathf.Pi / 5) * (i % 2 == 0 ? 7.5f : 3.2f);
                DrawColoredPolygon(star, color);
            }
            else DrawCircle(at, 3, color, antialiased: true);
        }
        var font = ThemeDB.FallbackFont;
        foreach (var (camera, feet, name, color, active) in Names)
        {
            if (camera.IsPositionBehind(feet)) continue;
            const int size = 13;
            float wide = font.GetStringSize(name, fontSize: size).X;
            var box = new Rect2(camera.UnprojectPosition(feet).Round() + new Vector2(-(wide + 32) / 2, 14), new Vector2(wide + 32, 20));
            DrawRect(box, Back);
            if (active) DrawRect(box, Colors.White, filled: false, width: 1.5f);
            DrawCircle(box.Position + new Vector2(12, 10), 6.5f, color, antialiased: true);
            DrawString(font, box.Position + new Vector2(24, 15), name, fontSize: size, modulate: Colors.White);
        }
    }
}
