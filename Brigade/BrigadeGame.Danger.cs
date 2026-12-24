using Sim;

namespace Brigade;

// How bad it is to be somewhere, and what the fire does to the house and to whoever stands on it.
//
// The engine only takes a floor away. That the boards creak before, that somebody who stood on them falls,
// and that a window breaks in the heat are rules of this game.
public sealed partial class BrigadeGame
{
    /// <summary>What it is like in a cell for somebody who stands in it.</summary>
    /// <param name="Hot">The hotter of feet and head, in °C.</param>
    /// <param name="Smoke">At the head, 0 to 255.</param>
    /// <param name="Low">Smoke at the feet: what one breathes crawling.</param>
    public readonly record struct Danger(short Hot, byte Smoke, byte Low, byte Flames, bool Creaks);

    /// <summary>Above this a window breaks.</summary>
    private const int GlassC = 260;
    /// <summary>A floor or a tread creaks when this much of it has burnt, in percent.</summary>
    private const int CreaksAt = 72;
    /// <summary>What a fall costs, for each storey.</summary>
    private const int FallDamage = 24;

    private ushort _smoke, _water;
    private Danger[] _danger = [];
    private Int3 _dangerMin, _dangerSize;
    private long _dangerFire = -1, _dangerGas = -1, _dangerHeat = -1;
    private readonly SortedSet<Piece> _creaking = new();
    private readonly List<Int3> _fallenCells = new();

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
                    foreach (var (dx, dz) in Around) Burns(new Int3(c.X + dx, c.Y, c.Z + dz));
                continue;
            }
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

    private void OnBroken(BrokenEvent e)
    {
        CameDown?.Invoke(e);
    }

    /// <summary>
    /// Whoever has no floor under them any more falls to the next one. The engine leaves an agent standing in
    /// the air when what it stood on is gone; this is the one place that puts that right.
    /// </summary>
    private void LetFall()
    {
        foreach (var p in _people)
        {
            if (p.State is PersonState.Carried or PersonState.Dead && p.Leader >= 0) continue;
            var agent = p.Agent;
            var cell = agent.Cell;
            if (cell.Y <= House.Min.Y || HoldsUp(cell)) continue;
            var to = cell;
            while (to.Y > House.Min.Y && !HoldsUp(to)) to = new Int3(to.X, to.Y - 1, to.Z);
            int storeys = Math.Max(1, (cell.Y - to.Y + 1) / 3);
            if (!Nav.IsStandable(World, to, ignoreFill: true) && Nav.SnapToStandable(World, to, 3) is { } beside) to = beside;
            Sim.Teleport(agent, to);
            p.Path.Clear();
            (p.Task, p.Busy, p.DoorBehind) = (PersonTask.None, 0, -1);
            if (Holder == p) DropNozzle();
            Tell($"{p.Name} has fallen through the floor!", to, bad: true);
            Hurt(p, FallDamage * storeys);
            if (p.Carrying >= 0) Hurt(_people[p.Carrying], FallDamage * storeys);
        }

        // Furniture and rubble hold somebody up as well as a floor does.
        bool HoldsUp(Int3 c) => World.GetFace(c, Axis.Y) != MaterialTable.Air || World.GetSolid(c) != MaterialTable.Air
            || World.GetSolid(new Int3(c.X, c.Y - 1, c.Z)) != MaterialTable.Air || Nav.IsStandable(World, c, ignoreFill: true);
    }

    private void StruckBy(Person p, int strength)
    {
        if (p.Out) return;
        Hurt(p, Math.Clamp(strength / 12, 3, 20));
        if (p.IsCrew) Tell($"Something came down on {p.Name}", p.Cell, bad: true);
    }
}
