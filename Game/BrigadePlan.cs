using System;
using System.Collections.Generic;
using System.Linq;
using Brigade;
using Godot;
using Sim;

/// <summary>
/// The whole house on one small sheet, storey above storey: where it burns, where the smoke is, which rooms were searched, which doors
/// of flats stand open, where everybody is who is known of, and under each flat who lives there and how many are said to be in it.
/// A click on a storey shows it; the mouse on a flat tells what the neighbours said.
/// </summary>
public sealed partial class BrigadePlan : Control
{
    private const float RowHigh = 64, RoomsHigh = 40, FlatWide = 140, StairWide = 30, Left = 26, Top = 34;
    public const float Wide = Left + 2 * FlatWide + StairWide + 12;
    private static UiColours C => Ui.Colours;
    private static readonly Color Wall = new(0.80f, 0.78f, 0.74f, 0.35f), Floor = new(0.17f, 0.19f, 0.26f), Fume = new(0.56f, 0.53f, 0.51f), Flame = new(1f, 0.50f, 0.12f), Ash = new(0.03f, 0.02f, 0.02f);

    private BrigadeGame _game = null!;
    private BrigadeRooms _rooms = null!;
    private readonly Dictionary<BrigadeRooms.Room, Rect2> _places = new();
    private int _storeys;
    private bool _hover;

    /// <summary>A storey was clicked, 0 for the ground floor.</summary>
    public event Action<int>? Picked;
    /// <summary>The storey on show, -1 for the house from outside.</summary>
    public int Shown { get; set; }

    public static BrigadePlan Create(BrigadeGame game, BrigadeRooms rooms)
    {
        var plan = new BrigadePlan { Name = "Plan", _game = game, _rooms = rooms, _storeys = game.Call.Storeys, MouseDefaultCursorShape = CursorShape.PointingHand };
        plan.Size = new Vector2(Wide, Top + plan._storeys * RowHigh + 6);
        foreach (var room in rooms.All) plan._places[room] = plan.PlaceOf(room);
        plan.MouseEntered += () => plan._hover = true;
        plan.MouseExited += () => plan._hover = false;
        return plan;
    }

    /// <summary>How a storey is called on the plan: "G", "1", "2".</summary>
    public static string Storey(int storey) => storey <= 0 ? "G" : $"{storey}";

    private float RowTop(int storey) => Top + (_storeys - 1 - storey) * RowHigh;

    /// <summary>North, the yard, is above; the bedroom is always at the outer wall.</summary>
    private Rect2 PlaceOf(BrigadeRooms.Room room)
    {
        float y = RowTop(room.Storey);
        if (room.Stairs) return new Rect2(Left + FlatWide, y, StairWide, RoomsHigh);
        bool right = room.Flat.EndsWith("right", StringComparison.Ordinal);
        float x = right ? Left + FlatWide + StairWide : Left;
        if (room.Zone.Name.EndsWith("front", StringComparison.Ordinal)) return new Rect2(x, y + RoomsHigh / 2, FlatWide, RoomsHigh / 2);
        bool outer = room.Zone.Name.EndsWith("bedroom", StringComparison.Ordinal);
        return new Rect2(x + (outer == right ? FlatWide / 2 : 0), y, FlatWide / 2, RoomsHigh / 2);
    }

    private int? StoreyAt(Vector2 at)
    {
        int row = Mathf.FloorToInt((at.Y - Top + 3) / RowHigh);
        return row >= 0 && row < _storeys ? _storeys - 1 - row : null;
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click) return;
        if (StoreyAt(click.Position) is { } storey) Picked?.Invoke(storey);
        AcceptEvent();
    }

    public override string _GetTooltip(Vector2 at)
    {
        if (StoreyAt(at) is not { } storey) return "The house from the street. A ring is somebody who is said to be in there.";
        string look = "Click to look at this floor.";
        if (at.X > Left + FlatWide && at.X < Left + FlatWide + StairWide) return $"The stairs. {look}";
        string flat = $"s{storey + 1}.{(at.X < Left + FlatWide ? "left" : "right")}";
        string said = string.Join("\n", _game.Setup.Words.Where(w => w.Flat == flat).Select(w => $"The neighbours: \"{w.Text}\""));
        int searched = Searched(flat);
        return $"{(said.Length > 0 ? said : $"{char.ToUpperInvariant(CallSetup.FlatLabel(flat)[0])}{CallSetup.FlatLabel(flat)[1..]}: nobody has said anything about it.")}\n{searched} of 3 rooms searched. {look}";
    }

    public override void _Process(double delta) => QueueRedraw();

    private int Searched(string flat) => _game.Searched.Count(r => r.StartsWith(flat + "_", StringComparison.Ordinal));

    public override void _Draw()
    {
        Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), C.Panel, C.Edge);
        Ui.Write(this, new Vector2(12, 22), "THE HOUSE", Ui.Small, C.Accent, bold: true);
        const string legend = "said to be in there";
        Ui.WriteRight(this, new Vector2(Wide - 12, 22), legend, Ui.Small, C.Dim);
        Ring(new Vector2(Wide - 12 - Ui.Regular.GetStringSize(legend, fontSize: Ui.Small).X - 11, 17));

        float beat = 0.86f + 0.14f * Mathf.Sin(Time.GetTicksMsec() * 0.009f);
        foreach (var (room, place) in _places)
        {
            var color = Floor.Lerp(Fume, Mathf.Clamp(room.Smoke * 1.4f, 0, 0.9f));
            if (room.BurntOut) color = color.Lerp(Ash, 0.75f);
            float fire = Math.Max(room.Fire > 0 ? 0.55f + 0.45f * room.Fire : 0, room.Embers > 0 ? 0.35f : 0);
            DrawRect(place, color.Lerp(Flame * beat, fire) with { A = 1 });
            DrawRect(place, Wall, filled: false, width: 1);
            if (_game.Searched.Contains(room.Zone.Name)) Tick(place.Position + new Vector2(place.Size.X - 9, 8));
        }
        int? pointed = _hover ? StoreyAt(GetLocalMousePosition()) : null;
        for (int s = 0; s < _storeys; s++)
        {
            float y = RowTop(s);
            Ui.Write(this, new Vector2(10, y + 26), Storey(s), Ui.Small, s == Shown ? C.Accent : C.Dim, bold: true);
            if (s == Shown || s == pointed) DrawRect(new Rect2(4, y - 4, Wide - 8, RowHigh - 1), s == Shown ? C.Accent : C.Dim, filled: false, width: s == Shown ? 2 : 1);
            foreach (string side in new[] { "left", "right" })
            {
                float x = side == "left" ? Left : Left + FlatWide + StairWide;
                FlatDoor(s, side, new Vector2(side == "left" ? Left + FlatWide : x, y + RoomsHigh * 0.75f));
                Household($"s{s + 1}.{side}", new Vector2(x, y + RoomsHigh + 15));
            }
        }
        foreach (var p in _game.People)
        {
            if (!p.IsCrew && (p.OnlySaid ? p.SaidAt == null : p.Out || !p.Found)) continue;
            var cell = p.OnlySaid ? p.SaidAt!.Value : p.Cell;
            if (_game.Outside(cell) || _rooms.At(cell) is not { } room) continue;
            var box = room.Zone.Bounds;
            var place = _places[room];
            var at = place.Position + new Vector2((cell.X - box.Min.X + 0.5f) / box.Size.X, (cell.Z - box.Min.Z + 0.5f) / box.Size.Z) * place.Size;
            DrawCircle(at, 6, C.Panel with { A = 1 }, antialiased: true);
            if (p.OnlySaid) Ring(at);
            else DrawCircle(at, 4.5f, p.State is PersonState.Down or PersonState.Dead ? C.Bad : p.IsCrew ? BrigadeProps.CrewColors[p.Id] : C.Text, antialiased: true);
        }
    }

    /// <summary>Who lives in a flat, as far as somebody has spoken of them, and a ring for each who is said to be in there and has not been found.</summary>
    private void Household(string flat, Vector2 at)
    {
        var words = _game.Setup.Words.Where(w => w.Flat == flat).ToList();
        int said = words.Sum(w => w.Count), known = _game.Residents.Count(r => r.Flat == flat && (r.Found || r.Reported));
        if (words.Count == 0 && known == 0) return;
        bool through = Searched(flat) >= 3 && !_game.StillInside.Any(p => p.Flat == flat);
        int missing = through ? 0 : Math.Max(0, said - known);
        Ui.Write(this, at + new Vector2(2, 0), _game.Setup.Families[flat], Ui.Small, missing > 0 || !through && said > 0 ? C.Text : C.Dim);
        if (said == 0 && known == 0) Ui.WriteRight(this, at + new Vector2(FlatWide - 2, 0), "away", Ui.Small, C.Dim);
        else if (through) Tick(at + new Vector2(FlatWide - 9, -5));
        for (int i = 0; i < missing; i++) Ring(at + new Vector2(FlatWide - 7 - 13 * i, -5));
    }

    private void Ring(Vector2 at) => DrawArc(at, 4, 0, Mathf.Tau, 20, C.Accent, 1.8f, true);

    private void Tick(Vector2 at) => DrawPolyline(new[] { at + new Vector2(-4, 0), at + new Vector2(-1, 3), at + new Vector2(5, -4) }, C.Good, 2, true);

    /// <summary>A bar across when it is shut, a gap when it stands open.</summary>
    private void FlatDoor(int storey, string side, Vector2 at)
    {
        if (_game.Find($"s{storey + 1}.{side}_door") is not { } door) return;
        if (door.IsOpen) { DrawLine(at + new Vector2(0, -7), at + new Vector2(0, 7), C.Panel with { A = 1 }, 5); return; }
        string felt = BrigadeDoors.FeltOn(_game, door);
        DrawLine(at + new Vector2(0, -7), at + new Vector2(0, 7), felt == "hot" ? BrigadeDoors.Hot : felt == "warm" ? BrigadeDoors.Warm : felt == "cold" ? BrigadeDoors.Cold : BrigadeDoors.Unknown, 4);
    }
}
