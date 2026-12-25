using System;
using System.Collections.Generic;
using System.Linq;
using Sim;

/// <summary>
/// Gives the machines of a simulation their voices, and keeps them as machines come and go. It reads <see cref="MachineSim"/>, its faults and the networks
/// in every frame, so nothing has to be told to it, not even after a load. Knows nothing of Godot; a scene hands it <see cref="SoundStage.Add"/>.
/// A condition it does not know by itself is asked of <see cref="MachineFaults"/> by its name: a new fault needs a line in voices.json and none here.
/// </summary>
public sealed class PlantVoices
{
    /// <summary>What speaks with which voice, by the name of the type. A game may add its own.</summary>
    public Dictionary<string, string> VoiceOf { get; } = new(StringComparer.Ordinal)
    {
        ["steam_pump"] = "steam_pump", ["engine"] = "steam_engine", ["open_engine"] = "steam_engine", ["condensing_engine"] = "steam_engine",
        ["slide_engine"] = "steam_engine", [LargeMachines.Upright] = "steam_engine", ["fast_engine"] = "steam_engine", ["mill_engine"] = "great_engine", ["high_cylinder"] = "great_engine", ["middle_cylinder"] = "great_engine", ["low_cylinder"] = "great_engine",
        ["turbine"] = "turbine", ["condensing_turbine"] = "turbine", ["great_turbine"] = "turbine", ["air_pump"] = "shaft_pump", ["flue_fan"] = "fan", ["great_generator"] = "dynamo", ["belt_drive"] = "belt", ["line_belt"] = "belt", ["storey_belt"] = "belt", ["great_belt"] = "belt", ["furnace"] = "fire",
        ["cornish_boiler"] = "boiler", ["lancashire_boiler"] = "boiler", ["water_tube_boiler"] = "boiler",
        ["generator"] = "dynamo", ["firebox"] = "fire", ["boiler"] = "boiler", ["safety_valve"] = "safety_valve", ["old_safety_valve"] = "safety_valve", ["whistle"] = "whistle",
    };
    /// <summary>A fault that is heard beside the voice of the machine, on whatever has it, with the voice it has.</summary>
    public const string Joint = "leaking_joint", JointVoice = "valve_joint", Room = "boiler_house", FireVoice = "fire";

    /// <summary>Turns a second one sees and hears for each turn a second of the shaft: at 300 a minute the puffs would run into one another.</summary>
    public const double SlowMotion = 0.28;

    private readonly Simulation _sim;
    private readonly Func<string, IMachineSound, Int3, HeardMachine> _add;
    private readonly Action<HeardMachine> _remove;
    /// <summary>By the machine; a boiler with its fire inside speaks with two voices.</summary>
    private readonly Dictionary<(int Machine, bool Inside), Speaker> _speakers = new();
    private readonly Dictionary<int, HeardMachine> _joints = new();
    private readonly Dictionary<int, int> _fires = new();
    private readonly List<int> _gone = new();
    private readonly List<(int, bool)> _silent = new();
    /// <summary>The kinds that hold hot water and may burst.</summary>
    private readonly ushort[] _boilers;
    private HeardMachine? _room;
    private int _round;

    /// <summary>How far the wheel of a machine is drawn turned, in turns, by its number; null for one that has none. The beats keep to it.</summary>
    public Func<int, float?>? Drawn { get; set; }

    /// <param name="add">Voice, machine, place: <see cref="SoundStage.Add"/>.</param>
    public PlantVoices(Simulation sim, Func<string, IMachineSound, Int3, HeardMachine> add, Action<HeardMachine> remove)
    {
        (_sim, _add, _remove) = (sim, add, remove);
        _boilers = sim.Networks.Catalog.Kinds.Where(k => k.Blast > 0).Select(k => sim.Networks.Catalog.KindId(k.Name)).ToArray();
    }

    /// <summary>The voice of a machine, to put an ear to.</summary>
    public HeardMachine? Of(int machine) => _speakers.GetValueOrDefault((machine, false))?.Heard ?? _joints.GetValueOrDefault(machine);

    /// <param name="seconds">Of the game, since the last time: 0 while it waits.</param>
    public void Step(double seconds)
    {
        _round++;
        _fires.Clear();
        Int3? warm = null;
        foreach (var m in _sim.Machines.All)
        {
            if (m.Entity is not { } e) continue;
            if (IsFire(m) && m.Node is { } grate)
                for (int p = 0; p < grate.Def.Ports.Count; p++)
                    if (grate.Def.Ports[p].Medium == PlantKit.Heat && grate.Connected(p) && BoilerAt(grate.Cell + grate.Def.Ports[p].Offset) is >= 0 and var net)
                        _fires[net] = Math.Max(_fires.GetValueOrDefault(net), Burning(m));
            if (VoiceOf.TryGetValue(e.Def.Name, out string? voice))
            {
                Speak(voice, false);
                if (voice != FireVoice && IsFire(m)) Speak(FireVoice, true);
                if (voice == "boiler") warm ??= e.Cell;
            }
            void Speak(string voice, bool inside)
            {
                if (!_speakers.TryGetValue((m.Id, inside), out var s))
                {
                    _speakers[(m.Id, inside)] = s = new Speaker(this, voice);
                    s.Heard = _add(voice, s, e.Cell);
                }
                s.Follow(m, e, seconds);
                s.Round = _round;
            }
            bool leaks = !m.Broken && _sim.Machines.Faults.Value(m, Joint) > 0;
            if (leaks == _joints.ContainsKey(m.Id)) continue;
            if (leaks) _joints[m.Id] = _add(JointVoice, new Leak(_sim, m.Id), e.Cell);
            else Silence(_joints, m.Id);
        }

        _silent.Clear();
        foreach (var (id, s) in _speakers)
            if (s.Round != _round) _silent.Add(id);
        foreach (var id in _silent)
        {
            _remove(_speakers[id].Heard);
            _speakers.Remove(id);
        }
        _gone.Clear();
        foreach (int id in _joints.Keys)
            if (_sim.Entities.Get(id) == null) _gone.Add(id);
        foreach (int id in _gone) Silence(_joints, id);

        if (warm is { } at) _room ??= _add(Room, new MachineValues(), at);
        else if (_room != null)
        {
            _remove(_room);
            _room = null;
        }
    }

    private void Silence(Dictionary<int, HeardMachine> from, int id)
    {
        _remove(from[id]);
        from.Remove(id);
    }

    /// <summary>What burns, as against what a firebox warms: it has a grate that takes its time.</summary>
    private static bool IsFire(Machine m) => m.Node is { } node && (node.Def.Fire != null || node.Def.Name == "firebox");

    private int BoilerAt(Int3 cell)
    {
        foreach (ushort kind in _boilers)
            if (_sim.Networks.NetworkAt(cell, kind) is >= 0 and var net) return net;
        return -1;
    }

    private static int Burning(Machine m) => m.Broken || !m.Runs || m.Node is not { } fire ? 0 : Math.Max(fire.Speed, 100);

    private sealed class Leak(Simulation sim, int id) : IMachineSound
    {
        public double Phase => 0;
        public float Speed => 0;
        public int Get(string name) => sim.Entities.Get(id) is { } e ? sim.Machines.Faults.Value(e, name) : 0;
    }

    private sealed class Speaker(PlantVoices all, string voice) : IMachineSound
    {
        public HeardMachine Heard = null!;
        public int Round;
        private readonly SteadyPhase _strokes = new();
        private Machine _machine = null!;
        private Int3 _cell;
        private double _turned;
        private float _turns;

        public double Phase => voice == "steam_pump" ? _strokes.Phase : _turned;
        public float Speed => voice == "steam_pump" ? _strokes.Speed : _turns;

        public void Follow(Machine m, Entity e, double seconds)
        {
            (_machine, _cell) = (m, e.Cell);
            if (m.Node is not { } node) return;
            if (voice == "steam_pump")
            {
                _strokes.Follow(node.TotalCycles / (double)PlantKit.SteamPumpStroke, seconds);
                return;
            }
            _turns = 0;
            for (int p = 0; p < node.Def.Ports.Count && !m.Broken; p++)
                if (node.Def.Ports[p].Medium == PlantKit.Rotation && node.Connected(p)) _turns = (float)(all._sim.Networks.Reading(node, p) / 60.0 * SlowMotion);
            if (_turns == 0 || seconds <= 0) return;
            double next = _turned + _turns * seconds;
            // The same number of turns as by the shaft, and the wheel one sees says where in the turn it is.
            if (all.Drawn?.Invoke(m.Id) is { } drawn)
            {
                double off = drawn - next;
                next += off - Math.Round(off);
            }
            _turned = Math.Max(_turned, next);
        }

        public int Get(string name)
        {
            if (_machine.Broken) return 0;
            var node = _machine.Node;
            switch (name)
            {
                case "burning": return Burning(_machine);
                case "blowing": return node == null ? 0 : node.Blowing || voice == "whistle" && node.Flow(0) != 0 ? 700 : 0;
                case "draws_air": return node?.RunsEmpty ?? 0;
                // In good order it makes half of what it can at most. Below a quarter it has trouble with what it lifts, unless it was throttled.
                case "labours": return node is { LastCycles: > 0, RunsEmpty: 0, Opening: >= 500 } ? Math.Clamp((250 - node.Speed) * 4, 0, 1000) : 0;
                // A thousand is just the air it wants; a fire without a flue has none to tell of, but may be slowed by what lies on its grate.
                case "starved": return node == null || Burning(_machine) == 0 ? 0 : Math.Clamp(node.Def.Fire == null ? node.Slowed : (900 - node.Air) * 8 / 5, 0, 1000);
                case "too_much_air": return node?.Def.Fire == null || Burning(_machine) == 0 ? 0 : Math.Clamp((node.Air - 1500) * 3 / 2, 0, 1000);
                // One hears that it slips, whether it is worn or only asked too much of.
                case "slipping_belt": return Math.Max(node?.Slips ?? 0, all._sim.Machines.Faults.Value(_machine, name));
                case "boiling" or "near_limit" or "low_water": break;
                default: return all._sim.Machines.Faults.Value(_machine, name);
            }
            if (all.BoilerAt(_cell) is not (>= 0 and var net) || !all._sim.Networks.TryGetState(net, out var s)) return 0;
            return name switch
            {
                // One that is heated from a flue has no fire of its own that would say how hard it boils.
                "boiling" => (int)(all._fires.GetValueOrDefault(net, 350) * Math.Clamp((s.Celsius - 90) / 10, 0, 1)),
                "near_limit" => Math.Clamp((s.Strain - 750) * 4, 0, 1000),
                _ => s.Celsius < 60 ? 0 : Math.Clamp((200 - s.Level) * 5, 0, 1000),
            };
        }
    }
}
