using System;
using System.Collections.Generic;
using System.Linq;
using Brigade;
using Sim;

/// <summary>
/// How it is in each room, in the few numbers that a window tells to somebody in the street: how much burns, how thick the smoke is under
/// the ceiling. Looked at five times a second; the windows, the plan of the house and the smoke outside are drawn from it.
/// </summary>
public sealed class BrigadeRooms
{
    public sealed class Room
    {
        public required Zone Zone { get; init; }
        /// <summary>"s2.left", or "s2.stairwell" for the stairs of a storey.</summary>
        public required string Flat { get; init; }
        /// <summary>0 for the ground floor.</summary>
        public required int Storey { get; init; }
        public bool Stairs { get; init; }
        /// <summary>0 to 1: flames, and embers without air.</summary>
        public float Fire { get; internal set; }
        public float Embers { get; internal set; }
        /// <summary>0 to 1, the mean under the ceiling.</summary>
        public float Smoke { get; internal set; }
        public bool BurntOut { get; internal set; }
        /// <summary>Somebody is awake in there and has lit a lamp.</summary>
        public bool Lamp { get; internal set; }
        /// <summary>The middle of what burns, in cells; the middle of the room if nothing does.</summary>
        public Godot.Vector3 Heart { get; internal set; }
    }

    private readonly BrigadeGame _game;
    private readonly ushort _smoke;
    private readonly Dictionary<Int3, Room> _byCell = new();
    private double _wait;

    public IReadOnlyList<Room> All { get; }
    /// <summary>Goes up with every look.</summary>
    public int Version { get; private set; }

    public BrigadeRooms(BrigadeGame game)
    {
        _game = game;
        _smoke = game.World.Materials.Id("smoke");
        var all = new List<Room>();
        foreach (var zone in game.World.Zones.All.Where(z => z.HasTag("room") || z.HasTag("stairwell")))
        {
            bool stairs = zone.HasTag("stairwell");
            var room = new Room { Zone = zone, Flat = stairs ? zone.Name : zone.Name[..zone.Name.IndexOf('_')], Storey = (zone.Bounds.Min.Y - game.House.Min.Y) / 3, Stairs = stairs };
            all.Add(room);
            foreach (var cell in zone.Cells()) _byCell[cell] = room;
        }
        All = all;
        Look();
    }

    public Room? At(Int3 cell) => _byCell.GetValueOrDefault(cell);

    public void Update(double delta)
    {
        if ((_wait -= delta) > 0) return;
        _wait = 0.2;
        Look();
    }

    private void Look()
    {
        Version++;
        var burning = new Dictionary<Room, (float Flames, float Embers, Godot.Vector3 Sum, int Count)>();
        foreach (var fire in _game.Sim.Fire.Fires)
        {
            if ((At(fire.Cell) ?? At(fire.Cell + Int3.Down)) is not { } room) continue;
            var b = burning.GetValueOrDefault(room);
            // A bed burns more than a yard of plaster.
            float size = fire.Target.Part == FirePart.Entity ? 0.28f : 0.10f;
            burning[room] = (b.Flames + (fire.Choked ? 0 : size), b.Embers + (fire.Choked ? size : 0), b.Sum + new Godot.Vector3(fire.Cell.X + 0.5f, fire.Cell.Y + 0.8f, fire.Cell.Z + 0.5f), b.Count + 1);
        }
        foreach (var room in All)
        {
            var b = burning.GetValueOrDefault(room);
            (room.Fire, room.Embers) = (Math.Min(1, b.Flames), Math.Min(1, b.Embers));
            var box = room.Zone.Bounds;
            room.Heart = b.Count > 0 ? b.Sum / b.Count : new Godot.Vector3((box.Min.X + box.Max.X + 1) / 2f, box.Min.Y + 1, (box.Min.Z + box.Max.Z + 1) / 2f);
            long smoke = 0;
            int cells = 0;
            for (int z = box.Min.Z; z <= box.Max.Z; z++)
            for (int x = box.Min.X; x <= box.Max.X; x++, cells++)
                smoke += _game.World.GetGas(new Int3(x, box.Max.Y, z), _smoke) + _game.World.GetGas(new Int3(x, box.Max.Y - 1, z), _smoke);
            room.Smoke = smoke / (cells * 2 * 255f);
            room.BurntOut = _game.BurntOut.Contains(room.Zone.Name);
            room.Lamp = false;
        }
        foreach (var p in _game.Residents)
            if (p.State == PersonState.Up && p.Leader < 0 && At(p.Cell) is { Stairs: false } there) there.Lamp = true;
    }
}
