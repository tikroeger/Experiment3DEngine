using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Sim;
using Sim.Ai;

/// <summary>Which characters show what they watch.</summary>
public enum ConeMode { All, Hovered, None }

/// <summary>Colours of <see cref="SightView"/> and <see cref="SightHud"/>, as data.</summary>
public sealed record SightStyle
{
    public Color Calm { get; init; } = new(0.98f, 0.93f, 0.62f);
    public Color Suspicious { get; init; } = new(1.0f, 0.62f, 0.12f);
    public Color Alert { get; init; } = new(1.0f, 0.20f, 0.16f);

    /// <summary>What a cone looks like, apart from its colour. The low values are for places where one is hardly noticed: far off, or in the dark.</summary>
    public OverlayStyle Cone { get; init; } = new(Colors.White) { Fill = 0.42f, LowFill = 0.10f, Line = 0.8f, LineWidth = 0.05f, Inset = 0.16f, CellHint = 0, Layer = -1 };

    public Color Of(AlertLevel level) => level switch { AlertLevel.Alert => Alert, AlertLevel.Suspicious => Suspicious, _ => Calm };
}

/// <summary>
/// Shows what computer-controlled characters watch: the cells in which each would notice somebody, in the colour of its
/// alert level, and the place where it believes an enemy to be, or wants to look. <see cref="SightHud"/> draws the meters
/// above their heads.
///
/// The cells come from the simulation (<see cref="NpcBrain.WatchedCells"/>), by the very rules it detects by, and are stronger
/// where the character would notice somebody sooner. They are worked out again when a character has moved half a metre or
/// turned, or something changed that it can see, a few per frame.
/// </summary>
public partial class SightView : Node3D
{
    private sealed class Cone
    {
        public required CellOverlay Overlay;
        public (double X, double Y, double Z, double Facing) Pose = (double.NaN, 0, 0, 0);
        public bool Stale = true, Shown;
        /// <summary>The state of the ground it was painted on, and when.</summary>
        public int Ground;
        public double GroundTime;
        public AlertLevel Level = (AlertLevel)(-1);
    }

    private Simulation _sim = null!;
    private WorldView? _view;
    private SightStyle _style = null!;
    private SightChanges _changes = null!;
    private readonly Dictionary<Agent, Cone> _cones = new();
    private readonly List<Agent> _gone = new();
    private readonly List<KeyValuePair<Int3, double>> _watched = new();
    private readonly List<(GroundMarker Marker, Int3 Cell, Color Color)> _places = new();
    private int _next;
    private (LightMap? Map, long Version) _lightSeen;
    private double _time, _lightTime = double.NegativeInfinity;
    /// <summary>Counts changes of the world; snow that falls does not change what is seen for a while, but the ground to paint on.</summary>
    private int _ground;
    private const double LightInterval = 0.2, GroundInterval = 0.4;

    public SightStyle Style => _style;
    public ConeMode Cones { get; set; } = ConeMode.All;
    /// <summary>The character whose cone is shown in <see cref="ConeMode.Hovered"/>.</summary>
    public Agent? Hovered { get; set; }
    /// <summary>Characters about whom nothing is shown, because the player does not see them, for example. See <see cref="FogView.Shows(Agent)"/>.</summary>
    public Func<Agent, bool>? Conceals { get; set; }
    /// <summary>Mark the places where characters believe an enemy to be, or want to look.</summary>
    public bool ShowPlaces { get; set; } = true;

    /// <summary>How deep those whom the cones concern can wade, see <see cref="Agent.WadeBonus"/>: cells only they can enter are shown too.</summary>
    public int WadeBonus { get; set; }

    /// <summary>Milliseconds per frame for working out cones; at least one is done if any is due.</summary>
    public double BudgetMs { get; set; } = 1;
    public double LastFrameMs { get; private set; }
    /// <summary>Cones worked out so far.</summary>
    public int Computed { get; private set; }

    public static SightView Create(Simulation sim, WorldView? view, SightStyle? style = null)
    {
        var sight = new SightView { Name = "SightView", _sim = sim, _view = view, _style = style ?? new SightStyle(), ProcessPriority = 15 };
        sight._changes = SightChanges.Of(sim);
        sight._changes.Changed += sight.OnChanged;
        sight._changes.Reset += sight.OnReset;
        sim.World.Changed += sight.OnCell;
        return sight;
    }

    public override void _ExitTree()
    {
        _changes.Changed -= OnChanged;
        _changes.Reset -= OnReset;
        _sim.World.Changed -= OnCell;
    }

    private void OnCell(Int3 cell) => _ground++;

    /// <summary>The cells shown for a character at the moment, or null.</summary>
    public IReadOnlyDictionary<Int3, byte>? ConeOf(Agent agent) => _cones.TryGetValue(agent, out var cone) && cone.Shown ? cone.Overlay.Cells : null;

    private void OnReset()
    {
        foreach (var cone in _cones.Values) cone.Stale = true;
    }

    private void OnChanged(Int3 cell, bool structure)
    {
        foreach (var (agent, cone) in _cones)
        {
            if (cone.Stale) continue;
            double dx = cell.X + 0.5 - agent.X, dy = cell.Y + 0.5 - agent.Y, dz = cell.Z + 0.5 - agent.Z;
            double reach = (_sim.Npcs?.BrainOf(agent)?.Senses.ViewRange ?? 0) + 2;
            if (dx * dx + dy * dy + dz * dz <= reach * reach) cone.Stale = true;
        }
    }

    public override void _Process(double delta)
    {
        long start = Stopwatch.GetTimestamp();
        _time += delta;
        UpdateCones(start);
        UpdateGround();
        UpdatePlaces();
        LastFrameMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    private bool Wants(NpcBrain brain) => brain.Driven && !brain.Agent.TakenOut && Conceals?.Invoke(brain.Agent) != true && Cones switch
    {
        ConeMode.All => true,
        ConeMode.Hovered => brain.Agent == Hovered,
        _ => false,
    };

    private void UpdateCones(long start)
    {
        var brains = _sim.Npcs?.Brains ?? Array.Empty<NpcBrain>();
        // Characters that have left, or lost their brain, or are other objects after a load.
        if (_cones.Count > 0)
        {
            _gone.Clear();
            foreach (var agent in _cones.Keys)
                if (_sim.Npcs?.BrainOf(agent) == null) _gone.Add(agent);
            foreach (var agent in _gone)
            {
                _cones[agent].Overlay.QueueFree();
                _cones.Remove(agent);
            }
        }

        var light = _sim.Npcs?.Light;
        // Snow falling around a lamp changes the levels all the time; a few looks a second will do.
        bool relit = _lightSeen != (light, light?.Version ?? 0) && (_lightSeen.Map != light || _time - _lightTime >= LightInterval);
        if (relit) (_lightSeen, _lightTime) = ((light, light?.Version ?? 0), _time);

        foreach (var brain in brains)
        {
            bool wanted = Wants(brain);
            if (!_cones.TryGetValue(brain.Agent, out var cone))
            {
                if (!wanted) continue;
                cone = new Cone { Overlay = CellOverlay.Create(_sim.World, _view, _style.Cone) };
                _cones[brain.Agent] = cone;
                AddChild(cone.Overlay);
            }
            if (wanted != cone.Shown)
            {
                cone.Shown = wanted;
                cone.Stale = wanted;
                if (!wanted) cone.Overlay.Clear();
            }
            if (!wanted) continue;
            cone.Stale |= relit || Moved(brain.Agent, cone);
            if (cone.Level != brain.Alert)
            {
                cone.Level = brain.Alert;
                cone.Overlay.Style = _style.Cone with { Color = _style.Of(brain.Alert) };
            }
        }

        // Round and round, so that everybody gets their turn when time is short.
        for (int i = 0; i < brains.Count; i++)
        {
            var brain = brains[_next++ % brains.Count];
            if (!_cones.TryGetValue(brain.Agent, out var cone) || !cone.Shown || !cone.Stale) continue;
            cone.Stale = false;
            var a = brain.Agent;
            cone.Pose = (a.X, a.Y, a.Z, a.Facing);
            brain.WatchedCells(_watched, WadeBonus);
            cone.Overlay.Show(_watched.Select(c => KeyValuePair.Create(c.Key, (float)c.Value)));
            Repaint(cone);
            Computed++;
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds >= BudgetMs) break;
        }
    }

    /// <summary>Snow under a cone that keeps its cells: one cone per frame at most is painted anew.</summary>
    private void UpdateGround()
    {
        // The one that has waited longest, so that with many of them all get their turn.
        Cone? due = null;
        foreach (var cone in _cones.Values)
            if (cone.Shown && cone.Ground != _ground && _time - cone.GroundTime >= GroundInterval && (due == null || cone.GroundTime < due.GroundTime)) due = cone;
        if (due != null) Repaint(due);
    }

    private void Repaint(Cone cone)
    {
        cone.Overlay.Refresh();
        (cone.Ground, cone.GroundTime) = (_ground, _time);
    }

    /// <summary>While walking every half metre and every few degrees will do; at rest it is exact.</summary>
    private static bool Moved(Agent agent, Cone cone)
    {
        var (x, y, z, facing) = cone.Pose;
        double d2 = (agent.X - x) * (agent.X - x) + (agent.Y - y) * (agent.Y - y) + (agent.Z - z) * (agent.Z - z);
        double turn = Math.Abs(Math.IEEERemainder(agent.Facing - facing, 2 * Math.PI));
        return agent.Moving ? !(d2 < 0.25) || turn > 0.05 : !(d2 < 1e-6) || turn > 1e-4;
    }

    // ---- where they think somebody is ----

    /// <summary>The cell a character has in mind: where it last knew its enemy to be while it does not see it, or what it wants to look at.</summary>
    public static Int3? PlaceInMind(NpcBrain brain) =>
        brain.Threat is { } threat ? threat.Visible ? null : threat.LastKnownCell : brain.Interest?.Cell;

    private void UpdatePlaces()
    {
        int used = 0;
        if (ShowPlaces && _sim.Npcs is { } npcs)
            foreach (var brain in npcs.Brains)
            {
                if (!brain.Driven || PlaceInMind(brain) is not { } cell || Conceals?.Invoke(brain.Agent) == true || _view?.IsHidden(cell) == true) continue;
                Mark(used++, cell, _style.Of(brain.Alert));
            }
        for (int i = _places.Count - 1; i >= used; i--)
        {
            _places[i].Marker.QueueFree();
            _places.RemoveAt(i);
        }
    }

    private void Mark(int index, Int3 cell, Color color)
    {
        if (index == _places.Count)
        {
            var marker = GroundMarker.Create(color, new Vector2(0.96f, 0.96f), corner: 0.48f, fill: 0.35f);
            AddChild(marker);
            _places.Add((marker, cell with { Y = int.MinValue }, color));
        }
        var (node, shown, _) = _places[index];
        if (shown == cell && node.Color == color) return;
        node.Color = color;
        node.Position = new Vector3(cell.X + 0.5f, Nav.FeetHeight(_sim.World, cell), cell.Z + 0.5f);
        _places[index] = (node, cell, color);
    }
}
