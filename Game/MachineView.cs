using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

/// <summary>A few words to be written beside a place in the world; drawn by a <see cref="TagLayer"/>.</summary>
/// <param name="Weight">0 only when the view is near, 1 usually, 2 always.</param>
/// <param name="Person">The name of somebody, never that of the machine they stand at.</param>
public readonly record struct Tag(Vector3 At, string Text, Color Color, int Weight = 1, bool Person = false);

/// <summary>
/// Moves the machines that an <see cref="EntityView"/> shows: wheels, needles, fires, levels, arms, steam from valves. Everything is read from
/// <see cref="MachineSim"/> and the networks each time, so nothing has to be told to it, not even after a load. The names of the parts are those of
/// <see cref="PlantModels"/>; a model without them stands still. It also knows the words for what a gauge shows and what a machine is waiting for.
/// </summary>
public sealed partial class MachineView : Node3D
{
    private sealed class Parts
    {
        public ulong Body;
        public Node3D Whole = null!;
        public Transform3D WholeAt;
        public bool Wrecked;
        public Node3D? Spin, Rod, Wheel, Throw, Needle, Level, Swing, Load, Fill;
        public Vector3 WheelAt, RodAt;
        public MeshInstance3D? Glow, Skin;
        public OmniLight3D? Light;
        public Int3? Shaft;
        public float Angle, Rate, Opening = -1, Reading = -1, Lit, Filled = -1, SwingWas, SwingNow;
        public string Carries = "", Heap = "";
        public double NextPuff;
    }

    private Simulation _sim = null!;
    private EntityView _things = null!;
    private PipeView _pipes = null!;
    private SoftPuffs _puffs = null!;
    private readonly Dictionary<int, Parts> _parts = new();
    private readonly List<GoodsAmount> _goods = new();
    private readonly Dictionary<string, Mesh> _goodMeshes = new();
    private double _look, _time;
    private long _step = -1;

    /// <summary>How fast the simulation goes compared with the clock: 0 while it is paused.</summary>
    public float Pace { get; set; } = 1;
    /// <summary>How far the picture is between the last two steps of the world, 0 to 1.</summary>
    public float Between { get; set; } = 1;

    /// <summary>How far the wheel of a machine is drawn turned, in turns; null if it has none on a shaft.</summary>
    public float? TurnOf(int machine) => _parts.TryGetValue(machine, out var p) && p.Shaft != null ? p.Angle / Mathf.Tau : null;

    public static MachineView Create(Simulation sim, EntityView things, PipeView pipes, SoftPuffs puffs)
    {
        // After the EntityView, which may have made the nodes only now.
        var view = new MachineView { Name = "Machines", _sim = sim, _things = things, _pipes = pipes, _puffs = puffs, ProcessPriority = 12 };
        sim.Networks.Alarm += view.OnAlarm;
        return view;
    }

    public override void _ExitTree() => _sim.Networks.Alarm -= OnAlarm;

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _time += delta;
        bool look = (_look -= delta) <= 0;
        if (look) _look = 0.15;
        long step = _sim.Tick / Simulation.MaterialInterval;
        bool stepped = step != _step;
        _step = step;
        foreach (var m in _sim.Machines.All)
        {
            if (m.Entity is not { } e || _things.NodeOf(m.Id) is not { } root) continue;
            if (PartsOf(m, root) is not { } p) continue;
            if (look) Look(m, e, p);
            Move(m, e, p, root, dt, stepped);
        }
        if (look && _parts.Count > _sim.Machines.All.Count)
            foreach (int gone in _parts.Keys.Where(id => _sim.Entities.Get(id) == null).ToList()) _parts.Remove(gone);
    }

    private Parts? PartsOf(Machine m, Node3D root)
    {
        if (BodyOf(root) is not { } body) return null;
        if (_parts.TryGetValue(m.Id, out var p) && p.Body == body.GetInstanceId()) return p;
        // The parts of a SteamModel are moved by a SteamView, whatever they are called; only wrecks are made here.
        bool own = SteamView.ModelIn(body) == null;
        T? Find<T>(string name) where T : Node => own ? body.FindChild(name, true, false) as T : null;
        p = new Parts
        {
            Body = body.GetInstanceId(), Whole = body, WholeAt = body.Transform, Spin = Find<Node3D>("Spin"), Rod = Find<Node3D>("Rod"), Wheel = Find<Node3D>("Wheel"), Throw = Find<Node3D>("Throw"), Needle = Find<Node3D>("Needle"),
            Level = Find<Node3D>("Level"), Swing = Find<Node3D>("Swing"), Load = Find<Node3D>("Load"), Fill = Find<Node3D>("Fill"), Glow = Find<MeshInstance3D>("Glow"), Skin = Find<MeshInstance3D>("Skin"), Light = Find<OmniLight3D>("Light"),
        };
        if (p.Wheel != null) p.WheelAt = p.Wheel.Position;
        if (p.Rod != null) p.RodAt = p.Rod.Position;
        p.SwingWas = p.SwingNow = (float)m.Swing;
        _parts[m.Id] = p;
        Look(m, m.Entity!, p);
        return p;
    }

    /// <summary>The model under the node of an entity. One that was made anew is the last child; the old one goes at the end of the frame.</summary>
    internal static Node3D? BodyOf(Node3D root)
    {
        for (int i = root.GetChildCount() - 1; i >= 0; i--)
            if (root.GetChild(i) is Node3D n && !n.IsQueuedForDeletion()) return n;
        return null;
    }

    /// <summary>By the name of a type: from so many things on it is drawn full. Without it, once there is no more room.</summary>
    public Dictionary<string, int> FullAt { get; } = new();

    /// <summary>A cell of the shaft that a machine turns or is turned by.</summary>
    internal static Int3? ShaftOf(Simulation sim, PipeView pipes, Entity e)
    {
        Int3? shaft = null;
        foreach (var c in sim.Building.Connections(e))
            if (c.Medium == PlantKit.Rotation) shaft ??= c.Kind == PlantKit.Shaft.Name && pipes.AngleAt(c.Cell) != null ? c.Cell : c.Beyond;
        return shaft;
    }

    /// <summary>What need not be known in every frame.</summary>
    private void Look(Machine m, Entity e, Parts p)
    {
        if (p.Spin != null && m.Node != null) p.Shaft = ShaftOf(_sim, _pipes, e);
        p.Rate = m.Running != null && m.Runs ? 1.4f : 0;
        if (m.Broken != p.Wrecked) Wreck(m, p);
        if (p.Fill != null) ShowGoods(m, e, p);
        if (p.Load != null)
        {
            _goods.Clear();
            _sim.Machines.GoodsAtWork(m, _goods);
            string now = _goods.Count > 0 ? _goods[0].Good : "";
            if (now != p.Carries)
            {
                p.Carries = now;
                foreach (var child in p.Load.GetChildren()) child.QueueFree();
                if (now != "") p.Load.AddChild(new MeshInstance3D { Mesh = MeshOf(now) });
            }
        }
    }

    private static readonly StandardMaterial3D Soot = new() { AlbedoColor = new Color(0.03f, 0.025f, 0.02f, 0.78f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 1 };

    /// <summary>What is broken is pressed together, stands askew and is black, and a boiler is torn open; mended it is as it was.</summary>
    private void Wreck(Machine m, Parts p)
    {
        p.Wrecked = m.Broken;
        if (SteamView.IsBelt(m) && SteamView.ModelIn(p.Whole) != null) return;
        if (m.Def?.Vessel == "boiler") // the only one there is a torn model of
        {
            // Torn open, not pressed: the whole one is hidden and there again once it is mended.
            foreach (var part in p.Whole.GetChildren().OfType<Node3D>()) part.Visible = !m.Broken;
            if (m.Broken) p.Whole.AddChild(m.Def.Name == LargeMachines.Boiler && SteamView.ModelIn(p.Whole) != null ? SteamProps.TornDrumBoiler() : PlantModels.TornBoiler());
            else if (p.Whole.GetNodeOrNull("Torn") is { } torn)
            {
                p.Whole.RemoveChild(torn);
                torn.QueueFree();
            }
            _things.PartsChanged(m.Id); // it is mended and taken down by pointing at it
            return;
        }
        float lean = m.Id % 2 == 0 ? 0.16f : -0.13f;
        p.Whole.Transform = m.Broken ? p.WholeAt * new Transform3D(Basis.FromEuler(new Vector3(lean, 0.22f, lean * 0.7f)).Scaled(new Vector3(1.04f, 0.62f, 1.04f)), Vector3.Zero) : p.WholeAt;
        Cover(p.Whole);
        void Cover(Node node)
        {
            if (node is GeometryInstance3D shape) shape.MaterialOverlay = p.Wrecked ? Soot : null;
            foreach (var child in node.GetChildren()) Cover(child);
        }
    }

    /// <summary>The model of some goods as one mesh, shared.</summary>
    public Mesh MeshOf(string good)
    {
        if (_goodMeshes.TryGetValue(good, out var mesh)) return mesh;
        var node = PlantModels.Good(good);
        _goodMeshes[good] = mesh = node.Mesh;
        node.Free();
        return mesh;
    }

    private void ShowGoods(Machine m, Entity e, Parts p)
    {
        _goods.Clear();
        _sim.Machines.GoodsIn(m, _goods);
        _sim.Machines.GoodsOut(m, _goods);
        int most = 0, all = 0;
        string what = "";
        foreach (var (good, count) in _goods)
        {
            all += count;
            if (count > most) (most, what) = (count, good);
        }
        int room = FullAt.TryGetValue(e.Def.Name, out int enough) ? enough : Math.Max(1, m.Def?.Slots ?? 1) * Math.Max(1, what == "" ? 100 : _sim.World.EntityDefs[what].Stack);
        // A few things are to be seen as well.
        float full = all == 0 ? 0 : 0.15f + 0.85f * Mathf.Clamp(all / (float)room, 0, 1);
        if (Mathf.Abs(full - p.Filled) < 0.005f && p.Heap == what) return;
        (p.Filled, p.Heap) = (full, what);
        p.Fill!.Visible = full > 0;
        p.Fill.Scale = new Vector3(1, Mathf.Max(full, 0.01f), 1);
        if (e.Def.Name == "box" && p.Fill is MeshInstance3D { Mesh: { } mesh } && mesh.SurfaceGetMaterial(0) is StandardMaterial3D paint) paint.AlbedoColor = PlantModels.HeapColor(what);
    }

    private void Move(Machine m, Entity e, Parts p, Node3D root, float dt, bool stepped)
    {
        var node = m.Node;
        if (p.Spin != null)
        {
            if (p.Shaft is { } shaft) p.Angle = _pipes.AngleAt(shaft) ?? p.Angle;
            else p.Angle = (p.Angle + p.Rate * Mathf.Tau * dt * Pace) % Mathf.Tau;
            p.Spin.Rotation = new Vector3(p.Angle, 0, 0);
            if (p.Rod != null) p.Rod.Position = p.RodAt + new Vector3(0.11f * Mathf.Sin(p.Angle), 0, 0);
        }

        float opening = node != null ? node.Opening / 1000f : e.Def.Name is PlantHands.Handwheel or PlantHands.Lever && _sim.Networks.FindNode(e.Get(PlantHands.Sets).AsText) is { } far ? far.Opening / 1000f : 0;
        if (m.Control is { } control) opening = control.Node.Opening / 1000f;
        p.Opening = p.Opening < 0 ? opening : Mathf.MoveToward(p.Opening, opening, dt * 0.9f);
        if (p.Wheel != null) (p.Wheel.Position, p.Wheel.Rotation) = (p.WheelAt + new Vector3(0, 0.07f * p.Opening, 0), new Vector3(0, 3.25f * Mathf.Pi * p.Opening, 0));
        if (p.Throw != null) p.Throw.Rotation = new Vector3(Mathf.Lerp(-0.7f, 0.7f, p.Opening), 0, 0);

        if (m.Def?.Reads is { } quantity)
        {
            float shown = m.Gauge is { } gauge ? Mathf.Clamp(_sim.Networks.Read(gauge) / (float)Full(quantity), 0, 1.04f) : 0;
            p.Reading = p.Reading < 0 ? shown : Mathf.Lerp(p.Reading, shown, 1 - Mathf.Exp(-8 * dt));
            if (p.Needle != null) p.Needle.Rotation = new Vector3(0, 0, Mathf.DegToRad(Mathf.Lerp(PlantModels.DialReach, -PlantModels.DialReach, p.Reading)));
            if (p.Level != null) p.Level.Scale = new Vector3(1, Mathf.Max(0.65f * p.Reading, 0.01f), 1);
        }
        else if (p.Needle != null) p.Needle.Rotation = new Vector3(0, 0, Mathf.DegToRad(Mathf.Lerp(120, -120, p.Opening)));
        else if (p.Level != null && m.Def?.Vessel is { } vessel)
            p.Level.Scale = new Vector3(1, Mathf.Max(0.01f, _sim.Networks.StateAt(e.Cell, _sim.Networks.Catalog.KindId(vessel)).Level / 1000f), 1);

        if (p.Glow != null)
        {
            float lit = m.Def?.Regulates == true ? (m.Control != null ? 0.25f + 0.75f * p.Opening : 0)
                : !m.Runs ? 0 : p.Light != null && node != null ? 0.45f + 0.55f * node.Opening / 1000f : 1; // (a fire has a cycle only now and then)
            p.Lit = Mathf.MoveToward(p.Lit, lit, dt * 1.5f);
            float flicker = p.Light != null ? 0.86f + 0.10f * Mathf.Sin((float)_time * 9.1f + m.Id) + 0.07f * Mathf.Sin((float)_time * 23.7f) : 1;
            ((StandardMaterial3D)p.Glow.Mesh.SurfaceGetMaterial(0)).EmissionEnergyMultiplier = 2.2f * p.Lit * flicker;
            if (p.Light != null) (p.Light.Visible, p.Light.LightEnergy) = (p.Lit > 0.01f, 1.6f * p.Lit * flicker);
        }
        if (p.Skin != null && m.Def?.Vessel is { } hot)
        {
            // Full red where it gives way, and with water in it, 190 °C at most in a plain one, not at all.
            ushort kind = _sim.Networks.Catalog.KindId(hot);
            float end = _sim.Networks.Catalog.Kinds[kind].StandsHeat is > 0 and var stands ? stands : 400, from = Mathf.Min(230, 0.8f * end);
            float heat = Mathf.Clamp((_sim.Networks.StateAt(e.Cell, kind).Celsius - from) / (end - from), 0, 1);
            var paint = (StandardMaterial3D)p.Skin.Mesh.SurfaceGetMaterial(0);
            (paint.Emission, paint.EmissionEnergyMultiplier) = (new Color(1f, 0.25f, 0.06f), 1.3f * heat * heat);
        }

        if (p.Swing != null)
        {
            if (stepped) (p.SwingWas, p.SwingNow) = (p.SwingNow, (float)m.Swing);
            p.Swing.Rotation = new Vector3(0, -Mathf.Pi * Mathf.SmoothStep(0, 1, Mathf.Lerp(p.SwingWas, p.SwingNow, Between)), 0);
        }
        if (Pace > 0 && _time >= p.NextPuff) Puff(m, e, p, root);
    }

    // ---- steam and smoke ----

    private static readonly Color Steam = new(0.95f, 0.96f, 0.98f, 0.62f), Smoke = new(0.22f, 0.21f, 0.22f, 0.55f);

    private void Puff(Machine m, Entity e, Parts p, Node3D root)
    {
        p.NextPuff = _time + 0.12;
        Vector3 At(float x, float y, float z) => root.Transform * new Vector3(e.Rotation % 2 == 1 ? -x : x, y, e.Rotation % 2 == 1 ? -z : z);
        if (m.Broken && SteamView.IsBelt(m)) return;
        if (m.Broken)
        {
            bool large = m.Def?.Vessel != null || e.Size.X > 1;
            p.NextPuff = _time + (large ? 0.16 : 0.35);
            bool black = PlantSite.IsBoiler(_sim, m.Def);
            _puffs.Add(At(0, 0.6f, 0), black ? new Color(0.10f, 0.09f, 0.09f, 0.7f) : Smoke, large ? 1.0f : 0.5f, black ? 4.5f : large ? 3.0f : 1.3f, black ? 4.0f : large ? 3.2f : 2.2f);
            return;
        }
        if (m.Node is not { } node) return;
        switch (e.Def.Name)
        {
            case "safety_valve" or "old_safety_valve" when node.Blowing:
            case "whistle" when node.Flow(0) != 0:
                p.NextPuff = _time + 0.05;
                _puffs.Add(At(0, 0.75f, 0), Steam, 0.55f, 2.6f, 1.2f);
                break;
            case "open_engine" when node.LastCycles > 0:
                p.NextPuff = _time + 0.3; // one for each stroke
                _puffs.Add(At(-0.5f, 1.5f, 0), Steam, 0.42f, 1.2f, 1.3f);
                break;
            case "cooling_tower" when m.Runs:
                p.NextPuff = _time + 0.2;
                _puffs.Add(At(0, 2.0f, 0) + new Vector3(0.25f * Mathf.Sin((float)_time * 5), 0, 0.25f * Mathf.Cos((float)_time * 7)), new Color(Steam, 0.85f), 1.05f, 2.4f, 3.4f);
                break;
            case "firebox" when m.Runs:
                p.NextPuff = _time + 0.4;
                _puffs.Add(At(-0.5f, 0.5f, 1.15f), new Color(Smoke, 0.4f), 0.45f, 1.9f, 2.6f);
                break;
        }
    }

    /// <summary>A pipe or a shaft that bursts. For what explodes see <see cref="BlastView"/>.</summary>
    private void OnAlarm(NetworkAlarm alarm)
    {
        if (alarm.What != NetworkAlarmKind.Burst) return;
        var at = new Vector3(alarm.Cell.X + 0.5f, alarm.Cell.Y + 0.5f, alarm.Cell.Z + 0.5f);
        var kind = _sim.Networks.Catalog.Kinds[alarm.Kind];
        if (kind.Blast > 0) return;
        var color = kind.Medium == PlantKit.Steam ? Steam : kind.Medium == PlantKit.Water ? new Color(0.45f, 0.68f, 0.95f, 0.8f) : Smoke;
        for (int i = 0; i < 14; i++)
            _puffs.Add(at + Vector3.Right.Rotated(Vector3.Up, i * 2.4f) * 0.5f * Mathf.Sqrt(i / 14f), color, 0.6f, 1.2f, 1.4f, delay: 0.012f * i);
        var flash = new OmniLight3D { Position = at + Vector3.Up * 0.5f, LightColor = new Color(1f, 0.70f, 0.40f), OmniRange = 4, LightEnergy = 2 };
        AddChild(flash);
        var fade = CreateTween();
        fade.TweenProperty(flash, "light_energy", 0.0, 0.4);
        fade.TweenCallback(Callable.From(flash.QueueFree));
    }

    // ---- words ----

    /// <summary>What a dial shows at the end of its scale. Its last quarter is red.</summary>
    public static int Full(NetworkQuantity quantity) => quantity switch { NetworkQuantity.Pressure => 1200, NetworkQuantity.Speed => 600, NetworkQuantity.Temperature => 400, NetworkQuantity.Draught => 400, _ => 1000 };

    public static string Words(NetworkQuantity quantity, int value) => quantity switch
    {
        NetworkQuantity.Pressure => $"{value / 100.0:0.0} bar", NetworkQuantity.Temperature => $"{value} °C", NetworkQuantity.Speed => $"{value} rpm", NetworkQuantity.Draught => $"{value / 10.0:0} mm", _ => $"{value / 10.0:0} %",
    };

    /// <summary>A pump, a well or a generator that nobody wants anything of at the moment. That is no trouble.</summary>
    public static bool Rests(Machine m) => m.Status == MachineStatus.Blocked && !m.Broken && m.Def?.Recipes.Count == 0 && m.Entity?.Def.Name is ("well" or "pump" or "electric_pump" or "hand_pump" or "generator");

    /// <summary>What there is to say about a machine that does not do its work, and nothing about others.</summary>
    public static string Trouble(Machine m) => m.Status switch
    {
        _ when m.Broken => "broken",
        _ when Rests(m) => "",
        MachineStatus.Waits when m.Def?.Reads != null => "nothing to read",
        MachineStatus.Waits when m.Def?.Regulates == true => m.For == "gauge" ? "point it at a gauge" : m.For == "machine" ? "point it at a machine" : "no target",
        MachineStatus.Waits => m.For == "" ? "waits" : $"needs {m.For.Replace('_', ' ')}",
        MachineStatus.Blocked when m.Def?.Recipes.Count > 0 && m.For != "" => $"{m.For.Replace('_', ' ')} to be taken away",
        MachineStatus.Blocked => m.For == "" ? "blocked" : $"no way out for {m.For.Replace('_', ' ')}",
        MachineStatus.Off => "off",
        _ => "",
    };

    /// <summary>What one does not know at sight has its name over it.</summary>
    private static readonly HashSet<string> Named = new() { "engine", "open_engine", "turbine", "generator", "condenser", "cooling_tower", "lathe", "well", "steam_valve" };

    /// <summary>Words over everything that has something to say: readings, what is held, what is missing.</summary>
    public IEnumerable<Tag> Tags()
    {
        foreach (var m in _sim.Machines.All)
        {
            if (m.Entity is not { Placement: EntityPlacement.Cells } e) continue;
            var top = new Vector3(e.Cell.X + e.Size.X / 2f, e.Cell.Y + e.Size.Y + 0.12f, e.Cell.Z + e.Size.Z / 2f);
            if (m.Def?.Reads is { } quantity && m.Gauge is { } gauge)
            {
                int value = _sim.Networks.Read(gauge);
                bool red = quantity is NetworkQuantity.Pressure or NetworkQuantity.Speed && value > Full(quantity) * 3 / 4;
                string of = quantity switch { NetworkQuantity.Level => "water", NetworkQuantity.Satisfied => "power", _ => gauge.Name.Contains(e.Def.Name) ? "" : gauge.Name };
                yield return new(top, $"{of} {Words(quantity, value)}".Trim(), red ? new(1f, 0.45f, 0.36f) : new(0.95f, 0.94f, 0.88f),
                    quantity == NetworkQuantity.Level && value >= 300 ? 0 : 1); // enough water is no news from afar
                continue;
            }
            if (m.Control is { } control)
            {
                yield return new(top, $"{control.Node.Name}: holds {Words(control.Gauge.Quantity, control.Target)}", new(0.66f, 0.94f, 0.70f), 0); // three of them side by side hide each other from afar
                continue;
            }
            string trouble = Trouble(m);
            // A pump or well that has nothing to do at the moment is no trouble; near by it is told all the same.
            if (trouble != "") yield return new(top, m.Def?.Recipes.Count > 0 ? $"{PlantSite.Title(e.Def.Name)}: {trouble}" : trouble, m.Broken ? new(1f, 0.40f, 0.32f) : new(1f, 0.80f, 0.36f), m.Broken ? 2 : m.Def?.Recipes.Count > 0 || m.Def?.Regulates == true || m.Def?.Reads != null ? 1 : 0);
            else if (m.Def is { Slots: > 0, Recipes.Count: 0, Intake: null, Outlet: null } && e.Get(InstrumentKeys.Name) is { Kind: EntityValueKind.Text } name) yield return new(top, name.AsText, new(0.86f, 0.88f, 0.92f));
            else if (Named.Contains(e.Def.Name)) 
            {
                bool main = e.Get(InstrumentKeys.Name).AsText == "main";
                if (e.Def.Name == "steam_valve") top.Y += 0.85f; // over its wheel and not across it
                yield return new(top, main ? "main valve" : PlantSite.Title(e.Def.Name), main ? new(1f, 0.83f, 0.40f) : new(0.70f, 0.74f, 0.82f));
            }
        }
        foreach (var net in _sim.Networks.Networks)
            if (_sim.Networks.TryGetState(net.Id, out var state) && (state.Creaking || state.Dry || state.Blocked))
                yield return new(new(state.WeakSpot.X + 0.5f, state.WeakSpot.Y + 1.1f, state.WeakSpot.Z + 0.5f), state.Dry ? "runs dry!" : state.Blocked ? "frozen" : "creaks!", new(1f, 0.40f, 0.32f), 2);
    }
}
