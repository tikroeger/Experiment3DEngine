using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Opera;
using Sim;

/// <summary>
/// The signs drawn over the house of Full House: an eye over everything It can lay hands on (open and green: somebody sees it; shut and
/// blue: nobody), what trembles, what is called for, who is on the way where, and after a deed the lines of those whose view was missing.
/// It reads the game and changes nothing; that a sign can be clicked is up to <see cref="OperaMain"/>.
/// </summary>
public partial class OperaMarks : Control
{
    public OperaMain Main = null!;
    public OperaGame Game = null!;
    public Camera3D Camera = null!;
    /// <summary>The thing to be drawn larger, with its name.</summary>
    public string? Pointed;

    private static Color Back => Ui.Colours.Panel;
    private readonly Dictionary<string, Vector2> _at = new();
    private readonly List<(Vector2 At, Int3 Cell, Axis Axis, bool Open)> _gaps = new();
    private readonly Vector2[] _hands = new Vector2[3];
    private string _flashed = "";
    private double _flashUntil;
    private (Int3 Cell, int Act)? _watched;
    private readonly double[] _sentUntil = new double[3];
    private readonly Int3[] _sentTo = new Int3[3];

    private static double Now => Time.GetTicksMsec() / 1000.0;
    private static float Beat(double speed) => 0.5f + 0.5f * (float)Math.Sin(Now * speed);

    public void Flash(string key) => (_flashed, _flashUntil) = (key, Now + 2);
    public void Sent(int hand, Int3 cell) => (_sentTo[hand], _sentUntil[hand]) = (cell, Now + 1.2);
    /// <summary>Draws lines from everybody who will see a cell; for this frame.</summary>
    public void ShowWatchers(Int3 cell, int act) => _watched = (cell, act);

    /// <summary>The thing whose sign is at a point of the window.</summary>
    public string? At(Vector2 mouse) => _at.Where(p => p.Value.DistanceTo(mouse) < 17).OrderBy(p => p.Value.DistanceTo(mouse)).Select(p => p.Key).FirstOrDefault();
    public int? HandAt(Vector2 mouse)
    {
        for (int i = 0; i < 3; i++) if (_hands[i] != default && Math.Abs(_hands[i].X - mouse.X) < 38 && Math.Abs(_hands[i].Y - mouse.Y) < 12) return i;
        return null;
    }
    public (Int3 Cell, Axis Axis, bool Open)? GapAt(Vector2 mouse) =>
        _gaps.Where(g => g.At.DistanceTo(mouse) < 22).OrderBy(g => g.At.DistanceTo(mouse)).Select(g => ((Int3, Axis, bool)?)(g.Cell, g.Axis, g.Open)).FirstOrDefault();

    /// <summary>Where the sign of a thing is, for a script that clicks it.</summary>
    public Vector2 SignOf(string key) => _at[key];
    public Vector2 SignOfGap(Int3 cell) => _gaps.First(g => g.Cell == cell).At;

    private Vector2 On(Vector3 at) => Camera.UnprojectPosition(at);
    private static Vector3 Middle(Int3 c, float up) => new(c.X + 0.5f, 1 + up, c.Z + 0.5f);

    public override void _Draw()
    {
        _at.Clear();
        _gaps.Clear();
        if (Game.Phase is Phase.Building or Phase.Show)
        {
            DrawWatched();
            DrawRelics();
            foreach (string key in Game.InPlay) DrawThing(key);
            if (Game.Phase == Phase.Building) DrawGaps();
            else DrawShow();
        }
        _watched = null;
        DrawWhy();
    }

    // ---- the things ----

    private void DrawThing(string key)
    {
        bool morning = Game.Phase == Phase.Building;
        if (key == Weak.Singer && morning) return;
        var cell = Game.PlaceOf(key);
        var at = On(Middle(cell, key == Weak.Singer ? 2.3f : 2.0f));
        _at[key] = at;
        bool pointed = Pointed == key || _flashed == key && Now < _flashUntil;
        if (pointed) DrawArc(at, 19, 0, Mathf.Tau, 32, Ui.Colours.Text, 2, true);
        if (morning)
        {
            int act = Main.Act, n = Game.Forecast.CountAt(act, cell), dark = Game.Forecast.DarkAt(act, cell);
            DrawCircle(at, 14, Back, antialiased: true);
            if (n > 0)
            {
                Eye(at, Ui.Colours.Good, 1);
                Label(at + new Vector2(16, 5), n.ToString(), Ui.Colours.Good);
            }
            else
            {
                var color = dark > 0 ? OperaHud.Violet : OperaHud.Blue;
                DrawArc(at, 14 + 4 * Beat(4), 0, Mathf.Tau, 32, new Color(color, 0.9f - 0.5f * Beat(4)), 2.5f, true);
                Eye(at, color, dark > 0 ? 0.45f : 0);
            }
        }
        else
        {
            bool broken = Game.IsBroken(key), sign = Game.Signs.Contains(key);
            var cue = Game.Cues.FirstOrDefault(c => c.Cue.Thing == key);
            DrawCircle(at, 11, Back, antialiased: true);
            if (sign)
            {
                float done = (float)Math.Clamp(1 - (1 - Game.ProgressOf(key)) * Game.Tonight.WorkSeconds / OperaGame.SignSeconds, 0, 1);
                float beat = Beat(14);
                DrawCircle(at, 17 + 4 * beat, new Color(Ui.Colours.Bad, 0.35f), antialiased: true);
                DrawCircle(at, 13, Back, antialiased: true);
                DrawArc(at, 16, -Mathf.Pi / 2, -Mathf.Pi / 2 + Mathf.Tau * done, 40, Ui.Colours.Bad, 5, true);
                Mark(at, "!", Ui.Colours.Bad);
            }
            else if (broken)
            {
                DrawLine(at + new Vector2(-5, -5), at + new Vector2(5, 5), Ui.Colours.Bad, 3, true);
                DrawLine(at + new Vector2(5, -5), at + new Vector2(-5, 5), Ui.Colours.Bad, 3, true);
            }
            else
            {
                int n = key == Weak.Singer ? Game.WhoSees(key) != null || Game.Act > 0 ? 1 : 0 : Main.EyesOn(cell);
                Eye(at, n > 0 ? Ui.Colours.Good : OperaHud.Blue, n > 0 ? 1 : 0, 0.8f);
            }
            if (cue.Cue != null)
            {
                float left = (float)(cue.Left / OperaGame.CueSeconds);
                DrawArc(at, 23 + 2 * Beat(8), 0, Mathf.Tau, 40, new Color(Ui.Colours.Accent, 0.3f), 5, true);
                DrawArc(at, 23 + 2 * Beat(8), -Mathf.Pi / 2, -Mathf.Pi / 2 + Mathf.Tau * left, 40, Ui.Colours.Accent, 5, true);
                Tag(at + new Vector2(0, -42), Weak.Of(key).Cue, Ui.Colours.Accent);
            }
        }
        // Above it: below stands what a click would do.
        if (pointed) Tag(at + new Vector2(0, Game.Cues.Any(c => c.Cue.Thing == key) ? -68 : -34), Weak.Of(key).Name, Ui.Colours.Text);
    }

    /// <summary>An eye, open so far.</summary>
    private void Eye(Vector2 at, Color color, float open, float size = 1) => DrawEye(this, at, color, open, size);

    /// <summary>The same sign on another control, so that a list shows what hangs over the house.</summary>
    public static void DrawEye(CanvasItem on, Vector2 at, Color color, float open, float size = 1)
    {
        const int n = 12;
        float w = 9 * size, h = 6 * size * open;
        var upper = new Vector2[n + 1];
        var lower = new Vector2[n + 1];
        for (int i = 0; i <= n; i++)
        {
            float t = i / (float)n, x = Mathf.Lerp(-w, w, t), bend = Mathf.Sin(t * Mathf.Pi);
            upper[i] = at + new Vector2(x, -h * bend);
            lower[i] = at + new Vector2(x, Math.Max(h, 3.5f * size) * bend);
        }
        on.DrawPolyline(lower, color, 2, true);
        if (open > 0)
        {
            on.DrawPolyline(upper, color, 2, true);
            on.DrawCircle(at, 3 * size * Math.Min(1, open + 0.3f), color, antialiased: true);
        }
        else for (int i = 0; i < 3; i++) // lashes
        {
            var from = lower[3 + i * 3];
            on.DrawLine(from, from + new Vector2((i - 1) * 2.5f, 4) * size, color, 1.5f, true);
        }
    }

    private void Mark(Vector2 at, string text, Color color)
    {
        var font = Ui.Regular;
        DrawString(font, at + new Vector2(-font.GetStringSize(text, fontSize: Ui.Large).X / 2, 7), text, fontSize: Ui.Large, modulate: color);
    }

    private void Label(Vector2 at, string text, Color color)
    {
        DrawStringOutline(Ui.Regular, at, text, fontSize: Ui.Small, size: 5, modulate: Back);
        DrawString(Ui.Regular, at, text, fontSize: Ui.Small, modulate: color);
    }

    private void Tag(Vector2 at, string text, Color color, int size = Ui.Small)
    {
        float wide = Ui.Regular.GetStringSize(text, fontSize: size).X;
        // Whole beside the panel on the left, not half under it.
        float under = OperaHud.LeftEdge + wide / 2 + 10 - at.X;
        if (under > 0 && at.X > OperaHud.LeftEdge) at.X += under;
        DrawRect(new Rect2(at + new Vector2(-wide / 2 - 7, -size * 0.75f), new Vector2(wide + 14, size + 8)), Back);
        DrawString(Ui.Regular, at + new Vector2(-wide / 2, size * 0.55f), text, fontSize: size, modulate: color);
    }

    // ---- the morning ----

    private void DrawWatched()
    {
        if (_watched is not var (cell, act)) return;
        var to = On(Middle(cell, 0.8f));
        int n = 0;
        foreach (int w in Game.Forecast.WhoSees(act, cell))
        {
            if (++n > 40) break;
            var eye = Game.Forecast.Watchers[w].Eye.At;
            DrawLine(On(new((float)eye.X, (float)eye.Y, (float)eye.Z)), to, new Color(Ui.Colours.Good, 0.30f), 1.5f, true);
        }
    }

    private void DrawGaps()
    {
        foreach (var (cell, axis) in Game.Gaps)
        {
            bool open = Game.World.Entities.All.All(e => e.Def.Name != OperaDefs.Panel || e.Cell != cell || e.Axis != axis);
            var at = On(axis == Axis.Z ? new Vector3(cell.X + 1, 1.7f, cell.Z) : new Vector3(cell.X, 1.7f, cell.Z + 1));
            _gaps.Add((at, cell, axis, open));
            if (Main.ToolInHand != Tool.Wall) continue;
            DrawCircle(at, 18, Back, antialiased: true);
            DrawArc(at, 18 + 2 * Beat(5), 0, Mathf.Tau, 32, open ? Ui.Colours.Good : Ui.Colours.Accent, 2.5f, true);
            var color = open ? Ui.Colours.Good : Ui.Colours.Accent;
            DrawRect(new Rect2(at - new Vector2(9, 9), new Vector2(18, 18)), color, filled: false, width: 2);
            if (open) Eye(at, color, 1, 0.7f);
            else foreach (float y in new[] { -3f, 3f }) DrawLine(at + new Vector2(-9, y), at + new Vector2(9, y), color, 1.5f);
        }
    }

    // ---- the evening ----

    /// <summary>What stirs while It is at home. One of the two is what it is bound to.</summary>
    private void DrawRelics()
    {
        var stirring = Game.Stirring;
        foreach (var relic in Relic.All)
        {
            bool stirs = stirring.Contains(relic.Key), known = Game.RuledOut.Contains(relic.Key);
            var at = On(Middle(Game.RelicOf(relic.Key).Cell, 1.1f));
            if (stirs && !known)
            {
                float beat = (float)(Now * 0.8 % 1);
                DrawArc(at, 10 + 16 * beat, 0, Mathf.Tau, 32, new Color(OperaHud.Pale, 0.9f * (1 - beat)), 2, true);
                Tag(at + new Vector2(0, 30), "stirs", OperaHud.Pale);
            }
            if (known && Game.EveningIndex == Evening.All.Count - 1) Tag(at + new Vector2(0, 30), "not this", Ui.Colours.Dim);
        }
        if (Game.Held > 0)
        {
            var at = On(Middle(Game.RelicOf(Game.Heart.Key).Cell, 1.1f));
            DrawArc(at, 34, -Mathf.Pi / 2, -Mathf.Pi / 2 + Mathf.Tau * (float)Game.Held, 48, Colors.White, 7, true);
        }
    }

    private void DrawShow()
    {
        foreach (var lamp in Game.SignLamps)
        {
            var at = On(Middle(lamp.Cell, 2.1f));
            DrawCircle(at, 10 + 3 * Beat(14), new Color(Ui.Colours.Bad, 0.35f), antialiased: true);
            DrawArc(at, 11, 0, Mathf.Tau, 24, Ui.Colours.Bad, 2.5f, true);
        }
        foreach (var e in Game.World.Entities.All)
            if (e.Def.Name == OperaDefs.Lamp && !e.IsOn)
            {
                var at = On(Middle(e.Cell, 2.0f));
                DrawCircle(at, 8, Back, antialiased: true);
                DrawArc(at, 6, 0, Mathf.Tau, 20, OperaHud.Blue, 2, true);
                DrawLine(at + new Vector2(-5, 5), at + new Vector2(5, -5), OperaHud.Blue, 2, true);
            }
        if (Game.NoiseAt is { } noise)
        {
            var at = On(Middle(noise, 0.5f));
            for (int i = 0; i < 3; i++)
            {
                float t = (float)((Now * 0.9 + i / 3.0) % 1);
                DrawArc(at, 8 + 60 * t, 0, Mathf.Tau, 48, new Color(Ui.Colours.Accent, 0.8f * (1 - t)), 2.5f, true);
            }
        }
        foreach (var g in Game.Guests) if (g is { Fright: > 0, Leaving: false }) Fright(g.AgentId, g.Fright);
        foreach (var u in Game.Ushers) if (u is { Fright: > 0, Leaving: false }) Fright(u.AgentId, u.Fright);
        foreach (var hand in Game.Hands)
        {
            var agent = Game.AgentOf(hand);
            var color = OperaModels.HandColors[hand.Index];
            var feet = On(new((float)agent.X, 1, (float)agent.Z));
            if (Now < _sentUntil[hand.Index] || agent.Moving && hand.Task != HandTask.Idle)
                DrawDashedLine(feet, On(Middle(hand.Task == HandTask.Idle ? _sentTo[hand.Index] : hand.Target, 0.1f)), new Color(color, 0.8f), 2.5f, 8);
            var at = _hands[hand.Index] = feet + new Vector2(0, 14);
            DrawRect(new Rect2(at - new Vector2(37, 10), new Vector2(74, 20)), Back);
            if (Main.Chosen == hand.Index) DrawRect(new Rect2(at - new Vector2(38, 11), new Vector2(76, 22)), Colors.White, filled: false, width: 2);
            DrawCircle(at + new Vector2(-27, 0), 5, color, antialiased: true);
            DrawString(Ui.Regular, at + new Vector2(-17, 5), hand.First, fontSize: Ui.Small, modulate: Colors.White);
            if (hand.Done <= 0) continue;
            double all = hand.Task switch { HandTask.Tend => OperaGame.MendSeconds, HandTask.Relight => OperaGame.RelightSeconds, _ => OperaGame.CalmSeconds };
            DrawArc(On(new((float)agent.X, 3.0f, (float)agent.Z)), 9, -Mathf.Pi / 2, -Mathf.Pi / 2 + Mathf.Tau * (float)(hand.Done / 60.0 / all), 24, color, 5, true);
        }
    }

    private void Fright(int id, int times)
    {
        var agent = Game.Sim.AgentById(id)!;
        var at = On(new((float)agent.X, 2.5f, (float)agent.Z));
        Label(at + new Vector2(-3 * times, 0), new string('!', times), times >= OperaGame.Enough - 1 ? Ui.Colours.Bad : Ui.Colours.Accent);
    }

    // ---- whose view was missing ----

    /// <summary>
    /// The moment the game is about: after a deed, a line from everybody who would have seen it, and what kept them from it: turned round
    /// (gold, with an arrow for where they look instead), too dark (violet), or nobody that way at all (grey, ending where the wall is).
    /// </summary>
    private void DrawWhy()
    {
        if (Main.LastWhy is not { } why) return;
        var to = On(Middle(why.Cell, 0.9f));
        float beat = Beat(6);
        DrawArc(to, 24 + 5 * beat, 0, Mathf.Tau, 40, Ui.Colours.Bad, 3, true);
        int n = 0;
        foreach (var (id, eye, by) in why.Lookers)
        {
            if (++n > 24) break;
            var from = On(new((float)eye.X, (float)eye.Y, (float)eye.Z));
            var color = by switch { MissedBy.TurnedAway => Ui.Colours.Accent, MissedBy.TooDark => OperaHud.Violet, _ => new Color(0.75f, 0.76f, 0.82f) };
            DrawCircle(from, 5, color, antialiased: true);
            var along = to - from;
            if (by == MissedBy.Elsewhere)
            {
                DrawDashedLine(from, from + along * 0.5f, new Color(color, 0.7f), 1.5f, 5);
                var stop = from + along * 0.5f;
                var across = along.Normalized().Orthogonal() * 7;
                DrawLine(stop - across, stop + across, color, 3, true);
            }
            else DrawDashedLine(from, to, new Color(color, 0.85f), 2, by == MissedBy.TooDark ? 4 : 9);
            if (by == MissedBy.TurnedAway && Game.Sim.AgentById(id) is { } agent)
            {
                var ahead = On(new((float)(eye.X + Math.Sin(agent.Facing) * 1.3), (float)eye.Y, (float)(eye.Z + Math.Cos(agent.Facing) * 1.3)));
                DrawLine(from, ahead, color, 3, true);
                var back = (from - ahead).Normalized() * 8;
                DrawLine(ahead, ahead + back.Rotated(0.5f), color, 3, true);
                DrawLine(ahead, ahead + back.Rotated(-0.5f), color, 3, true);
            }
        }
        if (Main.LastWhyIsSmall) return;
        // Beside the house, where it covers nothing, with a line to the place.
        var room = GetViewportRect().Size;
        const int wide = 290;
        var box = new Vector2(room.X - wide - 14, Math.Max(room.Y * 0.36f, 300));
        DrawLine(new Vector2(box.X, box.Y + 20), to + (new Vector2(box.X, box.Y + 20) - to).Normalized() * 28, new Color(Ui.Colours.Bad, 0.7f), 1.5f, true);
        var font = Ui.Regular;
        float title = Ui.Bold.GetMultilineStringSize(Main.LastWhyTitle, width: wide - 24, fontSize: Ui.Body).Y;
        float high = title + font.GetMultilineStringSize(why.Text, width: wide - 24, fontSize: Ui.Small).Y;
        DrawRect(new Rect2(box, new Vector2(wide, high + 34)), Back);
        DrawRect(new Rect2(box, new Vector2(wide, high + 34)), Ui.Colours.Bad, filled: false, width: 2);
        DrawMultilineString(Ui.Bold, box + new Vector2(12, 28), Main.LastWhyTitle, width: wide - 24, fontSize: Ui.Body, modulate: Ui.Colours.Bad);
        DrawMultilineString(font, box + new Vector2(12, 32 + title), why.Text, width: wide - 24, fontSize: Ui.Small, modulate: Ui.Colours.Text);
    }
}
