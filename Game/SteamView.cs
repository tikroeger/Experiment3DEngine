using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

/// <summary>
/// Shows the machines of a simulation with the models of <see cref="SteamProps"/>: reads what each of them does and what ails it, and tells it to its
/// <see cref="SteamModel"/> as <see cref="SteamSigns"/>. A game registers the models with <see cref="SteamProps.Register"/> and adds this beside its
/// <see cref="MachineView"/>, which goes on with all the others and with wrecks. Nothing is kept here that a load would have to bring back.
/// </summary>
public sealed partial class SteamView : Node3D
{
    private sealed class Shown
    {
        public ulong Body;
        public SteamModel Model = null!;
        public readonly SteamSigns Signs = new();
        public Int3? Drive, Shaft;
        /// <summary>Of the open end of an exhaust: whose steam it is.</summary>
        public Entity? Engine;
        /// <summary>Of a condenser: the pipe with the vacuum before it.</summary>
        public Int3? Before;
        public long CyclesWas, Cycles = -1;
        public int Fuel = -1;
        public float Tended;
        public bool New = true;
    }

    private Simulation _sim = null!;
    private EntityView _things = null!;
    private PipeView _pipes = null!;
    private SoftPuffs _puffs = null!;
    private readonly Dictionary<int, Shown> _shown = new();
    private double _look;
    private long _step = -1;

    /// <summary>How fast the simulation goes compared with the clock: 0 while it is paused.</summary>
    public float Pace { get; set; } = 1;
    /// <summary>How far the picture is between the last two steps of the networks, 0 to 1.</summary>
    public float Between { get; set; } = 1;

    public static SteamView Create(Simulation sim, EntityView things, PipeView pipes, SoftPuffs puffs)
    {
        puffs.Ragged = 1;
        pipes.HaveShafts.UnionWith(SteamProps.OwnShafts);
        return new SteamView { Name = "SteamModels", _sim = sim, _things = things, _pipes = pipes, _puffs = puffs, ProcessPriority = 12 }; // as MachineView
    }

    /// <summary>The model of this kind in the body that an <see cref="EntityView"/> shows, or null.</summary>
    internal static SteamModel? ModelIn(Node body) => body as SteamModel ?? body.GetChildren().Select(ModelIn).FirstOrDefault(m => m != null);

    /// <summary>What a machine is showing now, for a page that explains it; null if it has another kind of model.</summary>
    public SteamSigns? SignsOf(Entity e) => _shown.GetValueOrDefault(e.Id)?.Signs;

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        bool look = (_look -= delta) <= 0;
        if (look) _look = 0.15;
        long step = _sim.Tick / Simulation.MaterialInterval;
        bool stepped = step != _step;
        _step = step;
        foreach (var m in _sim.Machines.All)
        {
            if (m.Entity is not { } e || _things.NodeOf(m.Id) is not { } root || MachineView.BodyOf(root) is not { } body) continue;
            if (!_shown.TryGetValue(m.Id, out var s) || s.Body != body.GetInstanceId())
            {
                if (!look && s == null) continue; // most machines are not of this kind; no need to ask them in every frame
                if (ModelIn(body) is not { } model) { _shown.Remove(m.Id); continue; }
                _shown[m.Id] = s = new Shown { Body = body.GetInstanceId(), Model = model };
            }
            bool belt = IsBelt(m);
            if (m.Broken && !belt) continue;
            s.Signs["thrown"] = m.Broken ? 1 : 0; // a broken belt is no wreck: it lies there and wants to be put on again
            if (look || s.New) Look(m, e, s);
            Tell(m, e, s, s.New ? 1000 : dt * Pace, stepped);
            s.New = false;
            s.Model.Show(s.Signs, dt * Pace, Pace > 0 && root.Visible ? _puffs : null);
        }
        if (look && _shown.Count > 0)
            foreach (int gone in _shown.Keys.Where(id => _sim.Entities.Get(id) == null).ToList()) _shown.Remove(gone);
    }

    /// <summary>One that is broken is no wreck: it has jumped off and lies on the floor, as its model shows.</summary>
    internal static bool IsBelt(Machine m) => m.Node?.Def.Link is { Slips: true };

    /// <summary>What need not be known in every frame: its shaft, and what ails it.</summary>
    private void Look(Machine m, Entity e, Shown s)
    {
        s.Shaft = MachineView.ShaftOf(_sim, _pipes, e);
        if (IsBelt(m))
        {
            var ends = _sim.Building.Connections(e).Where(c => c.Medium == PlantKit.Rotation).Select(c => c.Beyond).ToArray();
            if (ends.Length == 2) (s.Drive, s.Shaft) = (ends[0], ends[1]);
        }
        s.Before = e.Def.Name == "surface_condenser" && _sim.Networks.Catalog.TryKindId(PlantKit.ExhaustPipe.Name, out ushort wide)
            ? _sim.Building.Connections(e).Select(c => (Int3?)c.Beyond).FirstOrDefault(c => _sim.Networks.NetworkAt(c!.Value, wide) >= 0) : null;
        if (e.Def.Name == "exhaust_head") s.Engine = Behind(e.Cell);
        foreach (var fault in _sim.Machines.Faults.Defs) s.Signs[fault.Name] = _sim.Machines.Faults.Value(m, fault.Name) / 1000f;
    }

    /// <summary>The engine whose spent steam goes into the pipe at this cell, or null.</summary>
    private Entity? Behind(Int3 pipe)
    {
        var nets = _sim.Networks;
        for (ushort kind = 0; kind < nets.Catalog.Kinds.Count; kind++)
        {
            if (nets.NetworkAt(pipe, kind) is not (>= 0 and var net)) continue;
            foreach (var m in _sim.Machines.All)
                if (m.Node is { Def.Expansion: { } fall } node && nets.NetworkAt(node.Cell + node.Def.Ports[fall.Exhaust].Offset, kind) == net) return m.Entity;
        }
        return null;
    }

    private void Tell(Machine m, Entity e, Shown s, float dt, bool stepped)
    {
        var signs = s.Signs;
        void Go(string name, float to, float aSecond) => signs[name] = Mathf.MoveToward(signs[name], to, aSecond * dt);

        if (m.Def?.Vessel is { } vessel)
        {
            // A tall boiler has its water at the top.
            var at = m.Def.VesselCells is { Count: > 0 } cells ? e.Cell + Turning.Cell(cells[0], e.Def.Size, e.Rotation) : e.Cell;
            var state = _sim.Networks.StateAt(at, _sim.Networks.Catalog.KindId(vessel));
            Go("pressure", state.Stands > 0 ? state.Pressure / (float)state.Stands : 0, 0.5f);
            Go("level", state.Level / 1000f, 0.5f);
        }
        if (m.Node is not { } node) return;
        Go("opening", node.Opening / 1000f, 0.9f);
        Go("wanted", node.Opening / 1000f, 0.4f); // of one who takes power or steam, the opening is how much

        if (s.Drive is { } drive)
        {
            signs["drive"] = _pipes.AngleAt(drive) ?? signs["drive"];
            signs.Turn = s.Shaft is { } driven && _pipes.AngleAt(driven) is { } turned ? turned : signs.Turn;
            Go("slips", m.Broken ? 0 : node.Slips / 1000f, 2);
            return;
        }
        if (node.Def.Chimney is { Height: > 0 })
        {
            // It smokes as black as its fires burn badly; and while nothing draws through it, not at all.
            float warm = _sim.Networks.Reading(node, 0);
            Go("fire", Mathf.Clamp((warm - 45) / 150, 0, 1), 0.3f);
            Go("smoke", node.Smoke / 1000f, 0.5f);
            Go("damper", node.Opening / 1000f, 0.9f);
            return;
        }

        if (e.Def.Name == "exhaust_head")
        {
            Go("blows", Mathf.Sqrt(Mathf.Clamp(node.Flow(0) / 480f, 0, 1)), 1.5f); // so that a small engine shows as well
            signs["strokes"] = s.Engine is { } engine && !engine.Def.Name.Contains("turbine") ? 1 : 0;
            if (s.Engine is { } by && MachineView.ShaftOf(_sim, _pipes, by) is { } its && _pipes.AngleAt(its) is { } now) signs.Turn = now;
            return;
        }

        // How much of what it can use comes: for those who live by steam and shaft.
        if (e.Def.Name == "exhaust_heater")
            Go("served", Mathf.Clamp((_sim.Networks.StateAt(e.Cell, _sim.Networks.Catalog.KindId(PlantKit.WaterPipe.Name)).Celsius - 15) / 80, 0, 1), 0.4f); // how warm the water in it is
        else if (node.Def.MaxCycles > 0)
        {
            float share = node.LastCycles / (float)node.Def.MaxCycles;
            Go("served", e.Def.Name == "town_main" ? Mathf.Sqrt(share) : share, 0.4f); // the hand of a meter shows a trickle as well
        }

        // What has no shaft of its own, such as a pump with a motor, turns while it works.
        if (s.Shaft == null && node.Def.MaxCycles > 0)
        {
            float pace = node.LastCycles / (float)node.Def.MaxCycles;
            Go("speed", 0.75f * pace, 1.5f);
            signs.Turn = (signs.Turn + (dt < 100 ? dt : 0) * Mathf.Tau * 1.2f * signs.Speed) % Mathf.Tau;
        }
        for (int port = 0; port < node.Def.Ports.Count; port++)
        {
            var def = node.Def.Ports[port];
            if (def.Medium == PlantKit.Rotation)
            {
                // The shaft tells how fast; what it is made for is three quarters of the way to where it flies apart.
                int rated = _sim.Networks.Catalog.Kinds[_sim.Networks.Catalog.KindId(PlantKit.Shaft.Name)].RatedSpeed;
                Go("speed", 0.75f * _sim.Networks.Reading(node, port) / rated, 1.5f);
                if (s.Shaft is { } shaft && _pipes.AngleAt(shaft) is { } angle) signs.Turn = angle;
            }
            // The dial of an engine is made for what it needs.
            else if (def.Medium == PlantKit.Steam && def.Role == NetworkPortRole.Input && def.Full > 0 && e.Def.Name is ("condensing_engine" or "condensing_turbine" or LargeMachines.Engine or LargeMachines.Upright))
                Go("pressure", Mathf.Clamp(0.60f * _sim.Networks.Reading(node, port) / def.Full, 0, 1), 0.5f);
            else if (def.Medium == PlantKit.Heat && def.Role == NetworkPortRole.Output && !def.World && (node.Def.Fire?.Heat == port || m.Def?.Name is "firebox" or LargeMachines.Boiler)) Fire(e, s, node, dt);
        }

        // That of a condenser tells how far the pipe before it is below the air outside.
        if (s.Before is { } before) Go("vacuum", Mathf.Clamp(-_sim.Networks.StateAt(before, _sim.Networks.Catalog.KindId(PlantKit.ExhaustPipe.Name)).Pressure / 100f, 0, 1), 0.5f);

        if (e.Def.Name == "steam_pump")
        {
            if (s.Cycles < 0 || node.TotalCycles < s.Cycles) s.CyclesWas = s.Cycles = node.TotalCycles;
            else if (stepped) (s.CyclesWas, s.Cycles) = (s.Cycles, node.TotalCycles);
            signs["stroke"] = (float)Mathf.PosMod(Mathf.Lerp(s.CyclesWas, (double)s.Cycles, Between) / PlantKit.SteamPumpStroke, 1.0);
            Go("runs_empty", node.RunsEmpty / 1000f, 2);
        }
    }

    /// <summary>The fire as it burns up and down, and its door: that stands open for a moment whenever there is more coal on the grate than before.</summary>
    private void Fire(Entity e, Shown s, NetworkNode node, float dt)
    {
        float burns = node.Speed / 1000f * (0.35f + 0.65f * node.Opening / 1000f);
        s.Signs["fire"] = Mathf.MoveToward(s.Signs.Fire, burns, 0.4f * dt);
        int fuel = 0; // the grate lies in another corner of it depending on how it is turned
        foreach (var cell in _sim.World.Entities.CellsOf(e)) fuel += _sim.World.GetFill(cell).Amt;
        if (s.Fuel >= 0 && fuel > s.Fuel) s.Tended = 1.6f;
        s.Fuel = fuel;
        s.Tended -= dt;
        s.Signs["door"] = Mathf.MoveToward(s.Signs.Door, s.Tended > 0 ? 1 : 0, 2.5f * dt);
        s.Signs["damper"] = node.Opening / 1000f;
        // One with a stack of its own shows from afar that it burns; fresh coal makes it dark for a while.
        s.Signs["smoke"] = Mathf.MoveToward(s.Signs["smoke"], s.Tended > 0 ? 0.80f : 0.44f, (s.Tended > 0 ? 0.5f : 0.05f) * dt);
        // One on a flue shows by its colour what air it gets: 0.5 is just right.
        if (node.Def.Fire != null && node.Air > 0)
            s.Signs["air"] = Mathf.MoveToward(s.Signs.Air, node.Air <= 1000 ? 0.10f + 0.40f * (node.Air - NetworkSim.Smoulders) / (1000f - NetworkSim.Smoulders) : Mathf.Min(1, 0.5f + 0.4f * (node.Air - 1000) / 1000f), 0.5f * dt);
    }
}
