using System;
using System.Collections.Generic;
using System.Linq;
using Brigade;
using Godot;
using Sim;

/// <summary>
/// Signs over the picture that smoke cannot hide: a number over each of the crew, a head over whoever was found, a call for help
/// where it came from, a question mark in the room where somebody is said to be, and what a hand on a door has told.
/// </summary>
public partial class BrigadeMarks : Control
{
    private static readonly Color Back = new(0.04f, 0.04f, 0.07f, 0.80f);
    private static readonly Color Cold = new(0.50f, 0.78f, 1f), Warm = new(1f, 0.76f, 0.30f), Hot = new(1f, 0.28f, 0.16f);

    public required BrigadeGame Game { get; init; }
    public required IsoCamera Camera { get; init; }
    public required IReadOnlyList<AgentView> People { get; init; }
    /// <summary>Is something on the floor that is shown?</summary>
    public required Func<Int3, bool> OnFloor { get; init; }
    public Func<int, bool> Selected { get; set; } = _ => false;
    public bool Quiet { get; set; }

    public BrigadeMarks()
    {
        Name = "Marks";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        if (Quiet) return;
        foreach (var e in Game.World.Entities.All) if (Game.IsDoor(e) && OnFloor(e.Cell)) Door(e);
        if (Game.Holder == null && Game.HoseUsed < 1) Sign(Game.NozzleCell, "nozzle");
        if (!Game.OnHydrant && Game.Find("hydrant_1") is { } hydrant) Sign(hydrant.Cell, "hydrant");
        foreach (var p in Game.Residents) Resident(p);
        foreach (var p in Game.Crew) CrewSign(p);
    }

    private Vector2 On(Vector3 at) => Camera.UnprojectPosition(at);

    private void Door(Entity e)
    {
        string felt = BrigadeDoors.FeltOn(Game, e);
        if (e.IsOpen || !e.IsLocked && felt.Length == 0) return;
        var at = On(new Vector3(e.Cell.X, e.Cell.Y + 1.55f, e.Cell.Z) + (e.Axis == Axis.X ? new Vector3(0, 0, 0.5f) : new Vector3(0.5f, 0, 0)));
        DrawCircle(at, 11, Back, antialiased: true);
        if (felt.Length > 0)
        {
            // A hand: palm and fingers.
            var tone = felt == "hot" ? Hot : felt == "warm" ? Warm : Cold;
            if (felt == "hot") Text(at + new Vector2(0, -15), "HOT", 14, Hot);
            DrawCircle(at + new Vector2(0, 2.5f), 4.2f, tone, antialiased: true);
            for (int i = 0; i < 4; i++) DrawLine(at + new Vector2(-3.3f + 2.2f * i, 1), at + new Vector2(-4.2f + 2.8f * i, i is 0 or 3 ? -5 : -7), tone, 1.7f, true);
            DrawLine(at + new Vector2(3, 4), at + new Vector2(7, 0.5f), tone, 1.7f, true);
            return;
        }
        DrawRect(new Rect2(at + new Vector2(-4.5f, -1), new Vector2(9, 7)), BrigadeHud.Paper);
        DrawArc(at + new Vector2(0, -1), 3.2f, Mathf.Pi, Mathf.Tau, 10, BrigadeHud.Paper, 1.8f, true);
    }

    /// <summary>The two things in the street that have to be found first.</summary>
    private void Sign(Int3 cell, string word)
    {
        if (!OnFloor(cell)) return;
        var at = On(new Vector3(cell.X + 0.5f, cell.Y + 1.5f, cell.Z + 0.5f)) + new Vector2(0, -3 * Mathf.Abs(Mathf.Sin(Time.GetTicksMsec() * 0.003f)));
        DrawColoredPolygon(new[] { at + new Vector2(-6, -8), at + new Vector2(6, -8), at }, BrigadeHud.Gold);
        Text(at + new Vector2(0, -13), word, 14, BrigadeHud.Gold);
    }

    private void Resident(Person p)
    {
        if (p.OnlySaid)
        {
            // Somebody said so: the room, and no more than that.
            if (p.SaidAt is not { } said) return;
            var all = Game.Residents.Where(r => r.OnlySaid && r.SaidAt == said).ToList();
            if (all[0] != p) return; // one sign for all who are said to be in the same room
            bool there = OnFloor(said);
            var tint = BrigadeHud.Gold with { A = there ? 0.9f : 0.4f };
            var over = On(new Vector3(said.X + 0.5f, said.Y + 1.4f, said.Z + 0.5f));
            DrawCircle(over, 10, Back, antialiased: true);
            DrawArc(over, 10, 0, Mathf.Tau, 24, tint, 1.5f, true);
            Text(over + new Vector2(0, 5), "?", 15, tint);
            if (there) Text(over + new Vector2(0, -14), $"{string.Join(", ", all.Select(r => r.Name))}, they say", 12, tint);
            return;
        }
        if (p.Out) return;
        float beat = Time.GetTicksMsec() % 1200 / 1200f;
        if (!p.Found)
        {
            // Heard, but not seen: only about where, and only for a while.
            if (p.HeardAt < 0 || Game.Sim.Tick - p.HeardAt > 60 * 14) return;
            var about = On(new Vector3(Game.House.Min.X + (p.Cell.X < Game.House.Min.X + 7 ? 3 : 12), p.Cell.Y + 1.4f, Game.House.Min.Z + 5));
            Ripples(about, beat, BrigadeHud.Gold);
            Text(about + new Vector2(0, 5), "?", 18, BrigadeHud.Gold);
            return;
        }
        if (p.State == PersonState.Carried) return;
        var view = People[p.Id];
        var at = On((view.Visible ? view.Position : new Vector3((float)p.Agent.X, (float)p.Agent.Y, (float)p.Agent.Z)) + new Vector3(0, p.OnFeet ? 1.9f : 0.9f, 0));
        bool here = OnFloor(p.Cell);
        var tone = p.State == PersonState.Down ? Hot : p.Leader >= 0 ? Cold : BrigadeHud.Gold;
        if (!here) tone.A = 0.45f;
        if (here && p.Leader < 0) Ripples(at, beat, tone);
        DrawCircle(at, 9, Back, antialiased: true);
        DrawCircle(at + new Vector2(0, -2.5f), 2.7f, tone, antialiased: true);
        DrawArc(at + new Vector2(0, 5.5f), 4, Mathf.Pi, Mathf.Tau, 10, tone, 3, true);
        if (here) Text(at + new Vector2(0, -14), p.Name, 12, tone);
    }

    private void CrewSign(Person p)
    {
        if (p.State is PersonState.Dead) return;
        var tone = BrigadeProps.CrewColors[p.Id];
        bool here = OnFloor(p.Cell) || Game.Outside(p.Cell);
        var at = On(People[p.Id].Position + new Vector3(0, p.OnFeet ? 2.15f : 0.9f, 0));
        if (!here) tone.A = 0.45f;
        if (Selected(p.Id)) DrawCircle(at, 14, new Color(1, 1, 1, 0.9f), antialiased: true);
        DrawCircle(at, 12, Back with { A = 0.95f }, antialiased: true);
        DrawCircle(at, 9, p.OnFeet ? tone : Hot, antialiased: true);
        Text(at + new Vector2(0, 5), $"{p.Id + 1}", 14, new Color(0.05f, 0.06f, 0.1f));
        if (!p.OnFeet) return;
        // Breath runs out around the sign, before one has looked at the card.
        float breath = Game.Breath(p) / 100f;
        if (breath < 0.98f) DrawArc(at, 12.5f, -Mathf.Pi / 2, -Mathf.Pi / 2 + Mathf.Tau * breath, 24, breath > 0.4f ? BrigadeHud.Water : Hot, 3, true);
        if (p.Busy > 0 && p.BusyOf > 20) DrawRect(new Rect2(at + new Vector2(-14, 17), new Vector2(28 * (1 - p.Busy / (float)p.BusyOf), 4)), BrigadeHud.Paper);
        if (Game.Health(p) < 50) Text(at + new Vector2(0, -16), "hurt", 12, Hot);
    }

    private void Ripples(Vector2 at, float beat, Color tone)
    {
        for (int i = 0; i < 2; i++)
        {
            float t = (beat + i * 0.5f) % 1;
            DrawArc(at, 10 + 14 * t, 0, Mathf.Tau, 28, new Color(tone, tone.A * (1 - t)), 2, true);
        }
    }

    private void Text(Vector2 at, string text, int size, Color color)
    {
        var font = ThemeDB.FallbackFont;
        float wide = font.GetStringSize(text, fontSize: size).X;
        at -= new Vector2(wide / 2, 0);
        DrawStringOutline(font, at, text, fontSize: size, size: size > 13 ? 0 : 4, modulate: Back);
        DrawString(font, at, text, fontSize: size, modulate: color);
    }
}
