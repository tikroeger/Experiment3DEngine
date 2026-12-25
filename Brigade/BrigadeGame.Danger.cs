using Sim;
using Sim.Rules;

namespace Brigade;

// How bad it is to be somewhere, and what the fire does to the house and to whoever stands on it.
//
// The engine takes a floor away and lets fall who stood on it. That the boards creak before, what a fall does to somebody,
// and that a window breaks in the heat are rules of this game.
public sealed partial class BrigadeGame
{
    /// <summary>What it is like in a cell for somebody who stands in it.</summary>
    /// <param name="Hot">The hotter of feet and head, in °C.</param>
    /// <param name="Smoke">At the head, 0 to 255.</param>
    /// <param name="Low">Smoke at the feet: what one breathes crawling.</param>
    public readonly record struct Danger(short Hot, byte Smoke, byte Low, byte Flames, bool Creaks);

    /// <summary>Above this a window breaks.</summary>
    private const int GlassC = 700;
    /// <summary>A floor or a tread creaks when this much of it has burnt, in percent.</summary>
    private const int CreaksAt = 72;
    /// <summary>What a fall costs, for each storey.</summary>
    private const int FallDamage = 24;
    /// <summary>Millimetres one can come down without harm: off a step that is gone.</summary>
    private const int HarmlessFall = 1100;

    /// <summary>World steps from the beginning of the fire until ceilings begin to give, and how hot it has to be under them.</summary>
    private const int PlasterHolds = 2100, SmoulderC = 520;
    private RandomStream _embers = null!;

    private ushort _smoke, _water;
    private Danger[] _danger = [];
    private Int3 _dangerMin, _dangerSize;
    private long _dangerFire = -1, _dangerGas = -1, _dangerHeat = -1;
    private readonly SortedSet<Piece> _creaking = new();

    /// <summary>Pieces of floor and stairs that will not hold much longer: to be shown before they go.</summary>
    public IReadOnlyCollection<Piece> Creaking => _creaking;
    /// <summary>Raised when a piece of the house has come down.</summary>
    public event Action<BrokenEvent>? CameDown;

    private void SetUpDanger()
    {
        _smoke = World.Materials.Id("smoke");
        _water = World.Materials.Id("water");
        _dangerMin = new Int3(House.Min.X - 1, House.Min.Y, House.Min.Z - 1);
        _dangerSize = new Int3(House.Max.X + 2, House.Max.Y + 2, House.Max.Z + 2) - _dangerMin;
        _danger = new Danger[_dangerSize.X * _dangerSize.Y * _dangerSize.Z];
        Sim.Hazards.Define("anybody", new HazardLimits { HotC = null, Gases = [], Blast = null, Flames = 1, Debris = 1, Every = 1, Linger = 1 });
        Sim.Hazards.Everyone = "anybody";
        Sim.Hazards.Exposed += e => { if (e.Kind == HazardKind.Debris && PersonOf(e.Agent) is { } p) StruckBy(p, e.Strength); };
        Sim.Structure.Broken += OnBroken;
        SetUpFalls();
        _embers = Rules.Chance.Stream("embers");
    }

    /// <summary>
    /// How bad it is in a cell now. Outside the house nothing is dangerous. The map is made anew when fire,
    /// smoke or heat have changed; it follows from the state of the world alone and is not saved.
    /// </summary>
    public Danger DangerAt(Int3 cell)
    {
        if (_dangerFire != Sim.Fire.Version || _dangerGas != World.GasVersion || _dangerHeat != World.TemperatureVersion) MapDanger();
        var d = cell - _dangerMin;
        if (d.X < 0 || d.Y < 0 || d.Z < 0 || d.X >= _dangerSize.X || d.Y >= _dangerSize.Y || d.Z >= _dangerSize.Z) return new(20, 0, 0, 0, false);
        var here = _danger[(d.Y * _dangerSize.Z + d.Z) * _dangerSize.X + d.X];
        return _creaking.Count > 0 && Creaks(cell) ? here with { Creaks = true } : here;
    }

    private void MapDanger()
    {
        (_dangerFire, _dangerGas, _dangerHeat) = (Sim.Fire.Version, World.GasVersion, World.TemperatureVersion);
        int i = 0;
        for (int y = 0; y < _dangerSize.Y; y++)
        for (int z = 0; z < _dangerSize.Z; z++)
        for (int x = 0; x < _dangerSize.X; x++, i++)
        {
            var feet = new Int3(_dangerMin.X + x, _dangerMin.Y + y, _dangerMin.Z + z);
            var head = feet + Int3.Up;
            int hot = Math.Max(World.GetTemperatureUnits(feet), World.GetTemperatureUnits(head)) / World.TemperatureScale;
            _danger[i] = new((short)Math.Clamp(hot, -99, 9999), World.GetGas(head, _smoke), World.GetGas(feet, _smoke), 0, false);
        }
        // A burning thing is bad for whoever stands in its cell or beside it; a floor that burns for those above and below.
        foreach (var fire in Sim.Fire.Fires)
        {
            if (fire.Choked) continue;
            var at = fire.Cell;
            if (fire.Target.Part == FirePart.Entity && World.Entities.Get(fire.Target.EntityId) is { } thing && !thing.Def.FaceMounted)
            {
                foreach (var c in World.Entities.CellsOf(thing))
                    foreach (var (dx, dz) in Around)
                    {
                        // Not through a wall or a shut door.
                        var beside = new Int3(c.X + dx, c.Y, c.Z + dz);
                        if (beside == c || !World.WallBetween(c, beside) && DoorBetween(c, beside) is not { IsOpen: false }) Burns(beside);
                    }
                continue;
            }
            // Not through to the other side yet: only this one has flames.
            if (fire.Side != FaceSide.Both) { Burns(at); continue; }
            // A floor burns from below: whoever stands on it feels that only when half of it is gone.
            if (fire.Target.IsFace && fire.Target.Axis == Axis.Y && fire.Burnt * 2 < fire.Fuel) { Burns(at + Int3.Down); continue; }
            Burns(at);
            if (!fire.Target.IsFace) continue;
            if (fire.Target.Axis == Axis.X) Burns(new Int3(at.X - 1, at.Y, at.Z));
            else if (fire.Target.Axis == Axis.Z) Burns(new Int3(at.X, at.Y, at.Z - 1));
        }

        void Burns(Int3 c)
        {
            // Whoever stands in the cell or in the one below, with the head in it.
            for (int down = 0; down < 2; down++)
            {
                var d = new Int3(c.X, c.Y - down, c.Z) - _dangerMin;
                if (d.X < 0 || d.Y < 0 || d.Z < 0 || d.X >= _dangerSize.X || d.Y >= _dangerSize.Y || d.Z >= _dangerSize.Z) continue;
                ref var here = ref _danger[(d.Y * _dangerSize.Z + d.Z) * _dangerSize.X + d.X];
                if (here.Flames < 200) here = here with { Flames = (byte)(here.Flames + 1) };
            }
        }
    }

    private static readonly (int X, int Z)[] Around = [(0, 0), (1, 0), (-1, 0), (0, 1), (0, -1)];

    private bool Creaks(Int3 cell) => _creaking.Contains(Piece.Face(cell, Axis.Y)) || _creaking.Contains(Piece.Block(cell));

    /// <summary>Windows break in the heat, and let out smoke and let in air.</summary>
    private void BreakGlass()
    {
        if (WorldSteps % 5 != 0) return;
        foreach (var e in World.Entities.All.Where(e => e.Def.Name is BrigadeDefs.Window or BrigadeDefs.Skylight && !e.IsOpen).ToArray())
        {
            var face = new FaceRef(e.Cell, e.Axis);
            if (Math.Max(World.GetTemperature(face.Cell), World.GetTemperature(face.Opposite)) < GlassC) continue;
            Smash(e);
        }
    }

    private static void Smash(Entity e)
    {
        e.Set(BrigadeKeys.Broken, true);
        e.Set(StateKeys.Open, true);
    }

    /// <summary>Which floors and stairs creak: those mostly burnt, and those that have lost what held them.</summary>
    private void WatchFloors()
    {
        if (WorldSteps % 5 != 0) return;
        _creaking.Clear();
        foreach (var fire in Sim.Fire.Fires)
        {
            if (fire.Fuel <= 0 || fire.Burnt * 100 < (long)fire.Fuel * CreaksAt) continue;
            if (fire.Target.Part == FirePart.Block) _creaking.Add(Piece.Block(fire.Target.Cell));
            else if (fire.Target.IsFace && fire.Target.Axis == Axis.Y) _creaking.Add(Piece.Face(fire.Target.Cell, Axis.Y));
        }
        if (Sim.Structure.UnstableCount == 0) return;
        foreach (var cell in House.Cells())
        {
            foreach (var piece in new[] { Piece.Block(cell), Piece.Face(cell, Axis.Y) })
                if (Sim.Structure.IsUnstable(piece)) _creaking.Add(piece);
        }
    }

    /// <summary>
    /// The plaster under a floor holds for a while; then the boards above a burning room take fire here and there. (By itself fire
    /// climbs only right above a piece of furniture that burns, and floors would hardly ever come down.)
    /// </summary>
    private void Smoulder()
    {
        if (WorldSteps < PlasterHolds || WorldSteps % 30 != 0) return;
        foreach (var room in _rooms)
        {
            var b = room.Bounds;
            var under = new Int3(b.Min.X + _embers.Next(b.Size.X), b.Max.Y, b.Min.Z + _embers.Next(b.Size.Z));
            if (World.GetTemperature(under) >= SmoulderC) Sim.Fire.Ignite(FireTarget.Face(under + Int3.Up, Axis.Y), under);
        }
    }

    private void OnBroken(BrokenEvent e)
    {
        CameDown?.Invoke(e);
    }

    /// <summary>
    /// The engine lets fall whoever and whatever has no floor any more (<see cref="FallSim"/>), and tells how deep. What
    /// that does to somebody is decided here. Whoever is carried is not in the house for the engine, and shares the fall.
    /// </summary>
    private void SetUpFalls()
    {
        Sim.Falls.Enabled = true;
        Sim.Falls.Started += f =>
        {
            if (PersonOf(f.Agent) is not { } p) return;
            p.Path.Clear();
            (p.Task, p.Busy, p.Feeling, p.DoorBehind) = (PersonTask.None, 0, false, -1);
            if (Holder == p) DropNozzle();
        };
        Sim.Falls.Landed += f =>
        {
            if (PersonOf(f.Agent) is not { } p || f.Millimetres < HarmlessFall) return;
            Tell($"{p.Name} has fallen through the floor!", f.To, bad: true);
            Remember($"{p.Name} fell through the floor", f.To, bad: true);
            int points = FallDamage * f.Millimetres / 3000;
            Hurt(p, points);
            if (p.Carrying >= 0) Hurt(_people[p.Carrying], points);
        };
        Sim.Falls.Struck += (f, agent) => { if (PersonOf(agent) is { } p) StruckBy(p, 60 + f.Millimetres / 20); };
    }

    private void StruckBy(Person p, int strength)
    {
        if (p.Out) return;
        Hurt(p, Math.Clamp(strength / 12, 3, 20));
        if (p.IsCrew) Tell($"Something came down on {p.Name}", p.Cell, bad: true);
    }
}
