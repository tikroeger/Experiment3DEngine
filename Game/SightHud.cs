using System;
using System.Collections.Generic;
using Godot;
using Sim;
using Sim.Ai;

/// <summary>
/// A small meter above the head of every computer-controlled character that has noticed something: a ring that fills with its
/// awareness, a question mark while it is suspicious, an exclamation mark once it knows of an enemy. Drawn on the screen, so
/// it is equally legible at every zoom. Put it into a <see cref="CanvasLayer"/>.
/// </summary>
public partial class SightHud : Control
{
    private readonly record struct Badge(Vector2 At, float Awareness, AlertLevel Level);

    private SightView _sight = null!;
    private Simulation _sim = null!;
    private List<Badge> _badges = new(), _drawn = new();

    /// <summary>Radius of the ring in pixels.</summary>
    public float Radius { get; set; } = 13;
    /// <summary>The point above which the meter floats; by default where the simulation has the character's head.</summary>
    public Func<Agent, Vector3?> HeadOf { get; set; } = a => new Vector3((float)a.X, (float)a.Y + 1.75f, (float)a.Z);

    public static SightHud Create(Simulation sim, SightView sight)
    {
        var hud = new SightHud { Name = "SightHud", _sight = sight, _sim = sim, MouseFilter = MouseFilterEnum.Ignore, ProcessPriority = 30 };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    public override void _Process(double delta)
    {
        _badges.Clear();
        if (_sim.Npcs is { } npcs && GetViewport().GetCamera3D() is { } camera)
            foreach (var brain in npcs.Brains)
            {
                if (!brain.Driven || _sight.Conceals?.Invoke(brain.Agent) == true) continue;
                float awareness = 0;
                foreach (var p in brain.Percepts) awareness = Math.Max(awareness, p.Detected ? 1 : (float)p.Awareness);
                if (awareness <= 0.01f && brain.Alert == AlertLevel.Calm) continue;
                if (HeadOf(brain.Agent) is not { } head) continue;
                var at = camera.UnprojectPosition(head) - new Vector2(0, Radius + 6);
                _badges.Add(new Badge(at.Round(), MathF.Round(awareness, 2), brain.Alert));
            }
        bool same = _badges.Count == _drawn.Count;
        for (int i = 0; same && i < _badges.Count; i++) same = _badges[i] == _drawn[i];
        if (same) return;
        (_badges, _drawn) = (_drawn, _badges);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        var ink = new Color(0.07f, 0.07f, 0.09f, 0.88f);
        foreach (var (at, awareness, level) in _drawn)
        {
            var color = _sight.Style.Of(level);
            bool alert = level == AlertLevel.Alert;
            DrawCircle(at, Radius + 3, ink, antialiased: true);
            // A little stalk that says whose it is.
            DrawColoredPolygon(new[] { at + new Vector2(-5, Radius + 1), at + new Vector2(5, Radius + 1), at + new Vector2(0, Radius + 9) }, ink);
            if (alert) DrawCircle(at, Radius, color, antialiased: true);
            else
            {
                DrawArc(at, Radius - 1.5f, 0, Mathf.Tau, 40, new Color(1, 1, 1, 0.18f), 3.5f, true);
                if (awareness > 0) DrawArc(at, Radius - 1.5f, -Mathf.Pi / 2, -Mathf.Pi / 2 + Mathf.Tau * awareness, 40, color, 3.5f, true);
            }
            string glyph = alert ? "!" : level == AlertLevel.Suspicious ? "?" : "";
            if (glyph.Length == 0) continue;
            int size = (int)(Radius * 1.45f);
            var extent = font.GetStringSize(glyph, fontSize: size);
            var place = at + new Vector2(-extent.X / 2, size * 0.36f);
            DrawString(font, place, glyph, fontSize: size, modulate: alert ? Colors.White : color);
        }
    }
}
