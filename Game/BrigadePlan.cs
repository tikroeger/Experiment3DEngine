using System;
using System.Collections.Generic;
using System.Linq;
using Brigade;
using Godot;
using Sim;
using static BrigadeHud;

/// <summary>
/// The whole house on one small sheet, storey above storey: where it burns, where the smoke is, which rooms were searched, which doors
/// of flats stand open, and where everybody is who is known of. A click on a storey shows it.
/// </summary>
public sealed partial class BrigadePlan : Control
{
    private const float RowHigh = 46, FlatWide = 104, StairWide = 34, Left = 26, Top = 30;
    private static readonly Color Wall = new(0.80f, 0.78f, 0.74f, 0.9f), Floor = new(0.17f, 0.19f, 0.26f), Fume = new(0.56f, 0.53f, 0.51f), Flame = new(1f, 0.50f, 0.12f);

    private BrigadeGame _game = null!;
    private BrigadeRooms _rooms = null!;
    private readonly Dictionary<BrigadeRooms.Room, Rect2> _places = new();
    private int _storeys;

    /// <summary>A storey was clicked, 0 for the ground floor.</summary>
    public event Action<int>? Picked;
    /// <summary>The storey on show, -1 for the house from outside.</summary>
    public int Shown { get; set; }

    public static BrigadePlan Create(BrigadeGame game, BrigadeRooms rooms)
    {
        var plan = new BrigadePlan { Name = "Plan", _game = game, _rooms = rooms, _storeys = game.Call.Storeys };
        plan.Size = new Vector2(Left + 2 * FlatWide + StairWide + 14, Top + plan._storeys * RowHigh + 10);
        foreach (var room in rooms.All) plan._places[room] = plan.PlaceOf(room);
        return plan;
    }

    /// <summary>North, the yard, is above; the bedroom is always at the outer wall.</summary>
    private Rect2 PlaceOf(BrigadeRooms.Room room)
    {
        float y = Top + (_storeys - 1 - room.Storey) * RowHigh, high = RowHigh - 5;
        if (room.Stairs) return new Rect2(Left + FlatWide, y, StairWide, high);
        bool right = room.Flat.EndsWith("right", StringComparison.Ordinal);
        float x = right ? Left + FlatWide + StairWide : Left;
        if (room.Zone.Name.EndsWith("front", StringComparison.Ordinal)) return new Rect2(x, y + high / 2, FlatWide, high / 2);
        bool outer = room.Zone.Name.EndsWith("bedroom", StringComparison.Ordinal);
        return new Rect2(x + (outer == right ? FlatWide / 2 : 0), y, FlatWide / 2, high / 2);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click) return;
        int row = Mathf.FloorToInt((click.Position.Y - Top) / RowHigh);
        if (row >= 0 && row < _storeys) Picked?.Invoke(_storeys - 1 - row);
        AcceptEvent();
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        var font = GetThemeDefaultFont();
        DrawStyleBox(Panel(Ink), new Rect2(Vector2.Zero, Size));
        DrawString(font, new Vector2(12, 19), "THE HOUSE", fontSize: 13, modulate: Gold);
        DrawString(font, new Vector2(96, 19), "click a floor to look at it", fontSize: 11, modulate: Dim);
        float beat = 0.86f + 0.14f * Mathf.Sin(Time.GetTicksMsec() * 0.009f);
        foreach (var (room, place) in _places)
        {
            var color = Floor.Lerp(Fume, Mathf.Clamp(room.Smoke * 1.4f, 0, 0.9f));
            if (room.BurntOut) color = color.Lerp(new Color(0.03f, 0.02f, 0.02f), 0.75f);
            float fire = Math.Max(room.Fire > 0 ? 0.55f + 0.45f * room.Fire : 0, room.Embers > 0 ? 0.35f : 0);
            DrawRect(place, color.Lerp(Flame * beat, fire) with { A = 1 });
            DrawRect(place, new Color(Wall, 0.35f), filled: false, width: 1);
            if (_game.Searched.Contains(room.Zone.Name))
            {
                var at = place.Position + new Vector2(place.Size.X - 9, 8);
                DrawPolyline(new[] { at + new Vector2(-4, 0), at + new Vector2(-1, 3), at + new Vector2(5, -4) }, Good, 2, true);
            }
        }
        for (int s = 0; s < _storeys; s++)
        {
            float y = Top + (_storeys - 1 - s) * RowHigh;
            DrawString(font, new Vector2(9, y + 26), s == 0 ? "G" : $"{s}", fontSize: 14, modulate: s == Shown ? Gold : Dim);
            var row = new Rect2(Left - 2, y - 2, 2 * FlatWide + StairWide + 4, RowHigh - 1);
            if (s == Shown) DrawRect(row, Gold, filled: false, width: 2);
            FlatDoor(s, "left", new Vector2(Left + FlatWide, y + 31));
            FlatDoor(s, "right", new Vector2(Left + FlatWide + StairWide, y + 31));
        }
        foreach (var p in _game.People)
        {
            if (!p.IsCrew && (p.OnlySaid ? p.SaidAt == null : p.Out || !p.Found)) continue;
            var cell = p.OnlySaid ? p.SaidAt!.Value : p.Cell;
            if (_game.Outside(cell) || _rooms.At(cell) is not { } room) continue;
            var box = room.Zone.Bounds;
            var place = _places[room];
            var at = place.Position + new Vector2((cell.X - box.Min.X + 0.5f) / box.Size.X, (cell.Z - box.Min.Z + 0.5f) / box.Size.Z) * place.Size;
            DrawCircle(at, 5, new Color(0.03f, 0.03f, 0.05f), antialiased: true);
            if (p.OnlySaid) { DrawArc(at, 3.4f, 0, Mathf.Tau, 16, Gold, 1.6f, true); continue; }
            DrawCircle(at, 3.6f, p.State is PersonState.Down or PersonState.Dead ? Bad : p.IsCrew ? BrigadeProps.CrewColors[p.Id] : Paper, antialiased: true);
        }
    }

    /// <summary>A bar across when it is shut, a gap when it stands open.</summary>
    private void FlatDoor(int storey, string side, Vector2 at)
    {
        if (_game.Find($"s{storey + 1}.{side}_door") is not { } door) return;
        if (door.IsOpen) { DrawLine(at + new Vector2(0, -7), at + new Vector2(0, 7), Ink with { A = 1 }, 5); return; }
        string felt = BrigadeDoors.FeltOn(_game, door);
        DrawLine(at + new Vector2(0, -7), at + new Vector2(0, 7), felt == "hot" ? BrigadeDoors.Hot : felt == "warm" ? BrigadeDoors.Warm : felt == "cold" ? BrigadeDoors.Cold : BrigadeDoors.Unknown, 4);
    }
}
