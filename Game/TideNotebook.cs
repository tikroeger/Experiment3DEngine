using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Tide;

/// <summary>
/// The party's notebook, open on a sheet: on the left what the clues say, on the right the four people, things and places with
/// room for marks. It crosses out only what a clue says outright, or what was tried; putting two clues together is left to the
/// player, who can cross out and ring names by clicking. The game stands still while it is open.
/// </summary>
public partial class TideNotebook : Control
{
    /// <summary>Paper, ink and two pencils: a page of this game, not a panel of the screen.</summary>
    private static readonly Color Paper = new(0.94f, 0.90f, 0.79f), Pen = new(0.17f, 0.15f, 0.19f), Faded = new(0.40f, 0.35f, 0.32f), Red = new(0.70f, 0.14f, 0.12f), Blue = new(0.10f, 0.32f, 0.60f), Leather = new(0.36f, 0.23f, 0.15f);
    private static readonly string[] Headings = { "Who called the tide?", "With what?", "Where is it bound?" };
    private const float Wide = 1400, Tall = 792, PagePad = 30;

    private TideGame _game = null!;
    private Sheet _sheet = null!;
    private Book? _book;

    /// <summary>Has the party seen where something lies?</summary>
    public Func<Entity, bool> Seen { get; set; } = _ => false;
    /// <summary>The button at its foot was clicked.</summary>
    public event Action? Closed;

    public static TideNotebook Create(TideGame game) => new() { _game = game, Name = "Notebook", Visible = false, MouseFilter = MouseFilterEnum.Ignore };

    public override void _Ready() => AddChild(_sheet = Sheet.Create());

    public void Open()
    {
        Visible = true;
        Fit();
        _book = new Book { Game = _game, Words = Words() };
        _sheet.Show("", _book, Wide, ("Close", "book-open", () => Closed?.Invoke()));
    }

    public void Close() => Visible = false;

    /// <summary>A book does not get narrower where words are set large or the window is small: all of it gets smaller.</summary>
    private void Fit()
    {
        var room = GetViewportRect().Size;
        float scale = Math.Min(1, Math.Min(room.X / (Wide + 90), room.Y / (Tall + 160)));
        Scale = new Vector2(scale, scale);
        Size = room / scale;
    }

    public override void _Process(double delta)
    {
        if (Visible) Fit();
    }

    // For scripts: where a name stands, and whether all that is written can be seen without turning the wheel.
    public Vector2 PlaceOf(Question q, int value) => _book!.PlaceOf(q, value);
    public (float Need, float Room) Lines => _book!.Lines;

    /// <summary>The left page.</summary>
    private string Words()
    {
        static string Small(string text) => $"[font_size={Ui.Small}]{text}[/font_size]";
        var known = _game.Known.ToList();
        int lost = _game.CluesLost, left = Puzzle.Clues - known.Count - lost;
        string text = Ui.Tint(Faded, $"{known.Count} of {Puzzle.Clues} clues read" + (left > 0 ? $", {left} still open" : "") + (lost > 0 ? $", {lost} lost to the sea" : "") + ".") + "\n";
        var lying = _game.World.Entities.All.Where(e => e.Def.Name == TideDefs.Clue && e.Placement == EntityPlacement.Cells && !e.Get(TideKeys.Known).AsBool && Seen(e)).ToList();
        if (lying.Count > 0) text += $"{Ui.Tint(Red, "[b]Found, not yet read:[/b]")} " + string.Join("; ", lying.Select(e => $"{_game.Label(e)} ({_game.RoomAt(e.Cell)})")) + ".\n";
        if (known.Count == 0) text += "\nNothing yet. Papers are hidden in the furniture. Marks, pictures and boxes lie in the open.\n";
        foreach (var clue in known) text += $"{Small(" ")}\n[b]{clue.Title}.[/b] {clue.Text}\n";
        var tried = _game.Tried.ToList();
        if (tried.Count > 0) text += $"{Small(" ")}\n{Ui.Tint(Red, "[b]Tried, and wrong:[/b]")} " + string.Join("; ", tried) + ".\n";
        return text.TrimEnd('\n');
    }

    /// <summary>The two open pages.</summary>
    private partial class Book : Control
    {
        public required TideGame Game;
        public required string Words;
        private const float Block = 244, HeadTall = 36, RowTall = 51, First = 22;
        private RichTextLabel _words = null!;
        private readonly Entry[] _entries = new Entry[12];

        public override void _Ready()
        {
            CustomMinimumSize = new Vector2(Wide, Tall);
            MouseFilter = MouseFilterEnum.Ignore;
            _words = Ui.RichText(0);
            (_words.FitContent, _words.ScrollActive, _words.MouseFilter, _words.AutowrapMode) = (false, true, MouseFilterEnum.Stop, TextServer.AutowrapMode.WordSmart);
            _words.Position = new Vector2(PagePad, First + HeadTall + 6);
            _words.Size = new Vector2(Wide / 2 - 2 * PagePad, Tall - First - HeadTall - 6 - 16);
            _words.AddThemeColorOverride("default_color", Pen);
            _words.Text = Words;
            AddChild(_words);
            for (int i = 0; i < 12; i++)
            {
                var entry = new Entry { Game = Game, Which = (Question)(i / 4), Value = i % 4, Position = new Vector2(Wide / 2 + PagePad - 10, First + i / 4 * Block + HeadTall + i % 4 * RowTall), Size = new Vector2(Wide / 2 - 2 * PagePad + 20, RowTall - 2) };
                entry.Marked += QueueRedraw;
                AddChild(_entries[i] = entry);
            }
        }

        public Vector2 PlaceOf(Question q, int value)
        {
            var entry = _entries[4 * (int)q + value];
            return entry.GetGlobalTransform() * (entry.Size / 2);
        }

        public (float, float) Lines => (_words.GetContentHeight(), _words.Size.Y);

        public override void _Draw()
        {
            DrawStyleBox(Ui.Box(Leather, 0), new Rect2(-8, -8, Wide + 16, Tall + 16));
            DrawStyleBox(Ui.Box(Paper, 0), new Rect2(0, 0, Wide, Tall));
            // The fold: both pages go down into it.
            for (int i = 0; i < 26; i++)
            {
                var shade = Leather with { A = 0.20f * (1 - i / 26f) * (1 - i / 26f) };
                DrawRect(new Rect2(Wide / 2 - i - 1, 0, 1, Tall), shade);
                DrawRect(new Rect2(Wide / 2 + i, 0, 1, Tall), shade);
            }
            Head(PagePad, First, "What we know");
            for (int q = 0; q < 3; q++)
            {
                float top = First + q * Block;
                Head(Wide / 2 + PagePad, top, Headings[q]);
                var open = Enumerable.Range(0, 4).Where(v => !Game.CrossedOut((Question)q, v) && Game.MarkOf((Question)q, v) != 1).ToList();
                var ringed = open.Where(v => Game.MarkOf((Question)q, v) == 2).ToList();
                var (word, ink) = ringed.Count == 1 ? ($"your answer: {Lore.Short((Question)q, ringed[0])}", Blue)
                    : open.Count == 1 ? ($"only {Lore.Short((Question)q, open[0])} is left", Blue) : ($"{open.Count} still open", Faded);
                Ui.WriteRight(this, new Vector2(Wide - PagePad, top + 24), word, Ui.Body, ink, bold: true);
            }
            Ui.Write(this, new Vector2(Wide / 2 + PagePad, Tall - 16), "Click a name to cross it out, again to ring it, again to clear it. Crossed out in red: a clue says so.", Ui.Small, Faded);
        }

        private void Head(float x, float top, string text) => DrawString(Ui.TitleFace, new Vector2(x, top + 25), text, fontSize: (int)(Ui.Large * Ui.Style.TitleScale), modulate: Red);
    }

    /// <summary>One name with what is known about it, and the player's mark.</summary>
    private partial class Entry : Control
    {
        public required TideGame Game;
        public required Question Which;
        public required int Value;
        public event Action? Marked;
        private bool _hover;

        public override void _Ready()
        {
            MouseDefaultCursorShape = CursorShape.PointingHand;
            MouseEntered += () => Hover(true);
            MouseExited += () => Hover(false);
        }

        private void Hover(bool on)
        {
            _hover = on;
            QueueRedraw();
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } button) return;
            Game.SetMark(Which, Value, Game.MarkOf(Which, Value) + (button.ButtonIndex == MouseButton.Left ? 1 : -1));
            AcceptEvent();
            QueueRedraw();
            Marked?.Invoke();
        }

        public override void _Draw()
        {
            var subject = Lore.Of(Which)[Value];
            bool outright = Game.CrossedOut(Which, Value);
            int mark = Game.MarkOf(Which, Value);
            string name = char.ToUpperInvariant(subject.Name[0]) + subject.Name[1..];
            if (_hover) DrawStyleBox(Ui.Box(Leather with { A = 0.12f }, 0), new Rect2(Vector2.Zero, Size));
            bool off = outright || mark == 1;
            float wide = Ui.Write(this, new Vector2(18, 24), name, Ui.Large, off ? Faded : Pen, bold: !off);
            Ui.Write(this, new Vector2(18, 43), subject.About, Ui.Small, Faded, Size.X - 24);
            if (off) DrawLine(new Vector2(11, 19), new Vector2(26 + wide, 14), outright ? Red : Blue, 2.5f, true);
            if (mark != 2) return;
            var ring = new Vector2[33];
            for (int i = 0; i < ring.Length; i++) ring[i] = new Vector2(18 + wide / 2, 16) + new Vector2(MathF.Cos(i * MathF.Tau / 32) * (wide / 2 + 13), MathF.Sin(i * MathF.Tau / 32) * 14);
            DrawPolyline(ring, Blue, 2.4f, true);
        }
    }
}
