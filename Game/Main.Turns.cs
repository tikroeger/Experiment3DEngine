using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Sim.Ai;

// Turn mode, guards, fog of war and darkness in the sandbox: keys, help and command-line arguments.
public partial class Main
{
    /// <summary>Light left in the sandbox when it is switched to dark; lamps come on top.</summary>
    private const byte DarkAmbient = 26;

    private static readonly Outfit GuardOutfit = Outfits.Watchman with
    {
        CoatColor = new(0.17f, 0.19f, 0.25f), CoatTrim = new(0.72f, 0.58f, 0.25f), HatColor = new(0.14f, 0.15f, 0.20f),
    };

    /// <summary>The night look is dark by itself, so less is taken away on top of it.</summary>
    private static readonly FogStyle DayFog = new(), NightFog = new() { DarkCover = 0.80f, UnseenCover = 0.92f, RememberedCover = 0.5f };

    private TurnView _turnView = null!;
    private TurnHud _turnHud = null!;
    private SightView _sightView = null!;
    private FogView _fogView = null!;
    /// <summary>The rounds of the guards, by the name of their archetype.</summary>
    private readonly SortedDictionary<string, Waypoint[]> _rounds = new(StringComparer.Ordinal);
    private Agent? _turnSelected;
    /// <summary>The cell taken to be pointed at, for screenshots.</summary>
    private Int3? _pointAt;
    private readonly SortedDictionary<string, (double Sum, double Worst)> _turnCosts = new();
    private int _turnMeasured;

    /// <summary>For arguments: the party are 0 to 2, guards go on from there.</summary>
    private Agent AgentNumbered(string id) => _sim.AgentById(int.Parse(id)) ?? throw new ArgumentException($"There is no character {id}");
    private static bool IsOurs(Agent agent) => agent.Team == Factions.Player;
    private bool IsShown(Agent agent) => !agent.TakenOut && _fogView.Shows(agent);

    private void InitTurns(CanvasLayer layer)
    {
        _sim.AgentLeft += agent => _rounds.Remove(GuardKindName(agent));
        _sim.EnableNpcs(seed: 7).TargetSpotted += (guard, target) => _status = $"{guard.Name} has spotted {target.Name}";

        _turnView = TurnView.Create(_sim, _view);
        AddChild(_turnView);
        _fogView = FogView.Create(_sim);
        AddChild(_fogView);
        _fogView.SaveWith("sandbox.seen");
        _turnView.Conceals = c => !_fogView.Knows(c);
        _fogView.KnownChanged += _turnView.Refresh;
        _sightView = SightView.Create(_sim, _view);
        AddChild(_sightView);
        _sightView.Conceals = a => !IsShown(a) || _view.IsHidden(a.Cell);
        _entityView.Shows = _fogView.Shows;
        // How dark it is comes with the save, since guards see by it; the picture has to agree.
        _world.Loaded += () => _fogView.Darkness = _sim.LightsIfAny is { Ambient: < 255 };

        var sightHud = SightHud.Create(_sim, _sightView);
        sightHud.HeadOf = a => _agentViews.FirstOrDefault(v => v.Agent == a) is { } v ? v.Position + new Vector3(0, AgentView.Height + 0.1f, 0) : null;
        layer.AddChild(sightHud);
        _turnHud = TurnHud.Create(_turnView);
        _turnHud.ColorOf = a => IsOurs(a) ? PartyColors[a.Id % PartyColors.Length] : new Color(0.62f, 0.62f, 0.70f);
        _turnHud.Conceals = a => !IsShown(a);
        layer.AddChild(_turnHud);

        // Brains are saved by the name of their archetype, so the rounds have to be known before they come back.
        _world.AttachState("sandbox.guards", w =>
        {
            w.Write(_rounds.Count);
            foreach (var (name, round) in _rounds)
            {
                w.Write(name);
                w.Write(round.Length);
                foreach (var p in round)
                {
                    w.Write(p.Cell.X);
                    w.Write(p.Cell.Y);
                    w.Write(p.Cell.Z);
                    w.Write(p.Wait);
                    w.Write(p.Facing ?? double.NaN);
                }
            }
        }, r =>
        {
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                string name = r.ReadString();
                var round = new Waypoint[r.ReadInt32()];
                for (int i = 0; i < round.Length; i++)
                {
                    var cell = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
                    double wait = r.ReadDouble(), facing = r.ReadDouble();
                    round[i] = new Waypoint(cell, wait, double.IsNaN(facing) ? null : facing);
                }
                GuardKind(name, round);
            }
        });
    }

    /// <summary>
    /// `--turns` enters turn mode, `--endturn` ends a turn, `--point=x,y,z` points at a cell and `--go` sends the active
    /// character there. `--guard=x,y,z[,x,y,z...][,face=degrees]` places a guard who walks from cell to cell, `--many-guards=n`
    /// a crowd of them. `--cones=all|hovered|none`, `--fog`, `--dark[=ambient]`. `--teleport=agent,x,y,z`, `--points=agent,n`,
    /// `--reveal=guard,agent` has a guard know of somebody. `--leave=agent` removes a character for good, `--takeout=agent` and
    /// `--bringback=agent` for a while. `--press=name` presses one of the keys of this part.
    /// All of them also work with `--at=frame,argument`.
    /// </summary>
    private bool ApplyTurnArgument(string arg, string value)
    {
        var parts = value.Split(',');
        Agent Who(int part) => AgentNumbered(parts[part]);
        Int3 Cell(int part) => new(int.Parse(parts[part]), int.Parse(parts[part + 1]), int.Parse(parts[part + 2]));
        switch (arg.Split('=')[0])
        {
            case "--turns":
                _sim.EnterTurnMode();
                return true;
            case "--endturn":
                _sim.EndTurn();
                return true;
            case "--point":
                _pointAt = Cell(0);
                return true;
            case "--go":
                GD.Print($"{arg}: {_turnView.GoThere()}, {_turnView.Route}");
                return true;
            case "--guard":
            {
                double? facing = parts[^1].StartsWith("face=") ? Mathf.DegToRad(float.Parse(parts[^1][5..])) : null;
                int cells = (facing == null ? parts.Length : parts.Length - 1) / 3;
                var round = Enumerable.Range(0, cells).Select(i => new Waypoint(Cell(i * 3), 1.5, cells == 1 ? facing : null)).ToArray();
                var guard = PlaceGuard(round);
                if (facing is { } f) _sim.Npcs!.BrainOf(guard)!.Face(f);
                GD.Print($"{arg}: {guard.Name} is agent {guard.Id}");
                return true;
            }
            case "--many-guards":
                for (int i = 0; i < int.Parse(value); i++)
                    if (Nav.SnapToStandable(_world, new Int3(3 + i * 7 % 26, 1, 18 + i * 5 % 12)) is { } spot) PlaceGuard(RoundFrom(spot));
                return true;
            case "--cones":
                _sightView.Cones = Enum.Parse<ConeMode>(value, ignoreCase: true);
                return true;
            case "--fog":
                return _fogView.FogOfWar = true;
            case "--dark":
                SetDark(true, value.Length > 0 ? byte.Parse(value) : DarkAmbient);
                return true;
            case "--teleport":
                _sim.Teleport(Who(0), Cell(1));
                return true;
            case "--leave":
                GD.Print($"{arg}: {_sim.Despawn(Who(0))}");
                return true;
            case "--takeout":
                GD.Print($"{arg}: {_sim.TakeOut(Who(0))}");
                return true;
            case "--bringback":
                GD.Print($"{arg}: {_sim.BringBack(Who(0))}");
                return true;
            case "--points":
                Who(0).MaxActionPoints = int.Parse(parts[1]);
                return true;
            case "--reveal":
                GD.Print($"{arg}: {_sim.Npcs!.BrainOf(Who(0))!.Reveal(Who(1), Who(1).Cell)}");
                return true;
            case "--press":
                GD.Print($"{arg}: {TurnKey(new InputEventKey { Keycode = Enum.Parse<Key>(value) })}");
                return true;
        }
        return false;
    }

    // ---- keys and clicks ----

    /// <summary>Keys of this part, in play mode. Returns false for all others.</summary>
    private bool TurnKey(InputEventKey key)
    {
        if (key.Echo || _mode != Mode.Play) return false;
        switch (key.Keycode)
        {
            case Key.Y:
                if (_sim.Mode == TimeMode.TurnBased) _sim.LeaveTurnMode();
                else _sim.EnterTurnMode();
                _status = "";
                return true;
            case Key.Enter or Key.KpEnter:
                // Guards end their turns themselves.
                if (_turnView.Waiting != null) _sim.EndTurn();
                return true;
            case Key.U:
                if (PickAgent() is { } picked && !IsOurs(picked.Agent)) _sim.Despawn(picked.Agent);
                else if (MoveTarget() is { } cell && _sim.OccupantOf(cell) == null) PlaceGuard(RoundFrom(cell));
                else _status = "No room for a guard there";
                return true;
            case Key.C:
                _sightView.Cones = (ConeMode)(((int)_sightView.Cones + 1) % 3);
                return true;
            case Key.F:
                _fogView.FogOfWar = !_fogView.FogOfWar;
                return true;
            case Key.M:
                SetDark(!_fogView.Darkness);
                return true;
        }
        return false;
    }

    /// <summary>Left click in turn mode: use the thing there, or send the character whose turn it is. Returns false in real time.</summary>
    private bool TurnClick(bool left)
    {
        if (!left || _sim.Mode != TimeMode.TurnBased) return false;
        if (UseEntity()) return true;
        if (_turnView.Waiting is not { } agent) _status = "Wait for your turn";
        else if (_turnView.Route == null) _status = (_pointAt ?? MoveTarget()) is { } cell && !_fogView.Knows(cell) ? "Nobody has seen that place yet" : "No way there";
        else _status = _turnView.GoThere() ? "" : $"{agent.Name} has too few points left (Enter ends the turn)";
        return true;
    }

    private void SetDark(bool dark, byte ambient = DarkAmbient)
    {
        _fogView.Darkness = dark;
        _sim.Lights.Ambient = dark ? ambient : (byte)255;
    }

    // ---- guards ----

    private static string GuardKindName(Agent guard) => $"sandbox guard {guard.Id}";

    private NpcArchetype GuardKind(string name, Waypoint[] round)
    {
        _rounds[name] = round;
        return _sim.Npcs!.Register(new NpcArchetype
        {
            Name = name,
            ShoutLoudness = 12,
            Behaviours = new Behaviour[] { new Patrol { Waypoints = round }, new Investigate(), new Pursue() },
        });
    }

    private Agent PlaceGuard(Waypoint[] round)
    {
        int guards = _sim.Factions.Define("guards");
        _sim.Factions.Set(guards, Factions.Player, Relation.Hostile);
        var start = round[0].Cell;
        int number = 1;
        while (_sim.Agents.Any(a => a.Name == $"Guard {number}")) number++;
        var guard = _sim.Spawn($"Guard {number}", start);
        guard.Team = guards;
        guard.Speed = 1.8f;
        _sim.Npcs!.Add(guard, GuardKind(GuardKindName(guard), round));
        ShowParty();
        return guard;
    }

    /// <summary>A round of up to four corners, each the farthest place within a few steps in its direction.</summary>
    private Waypoint[] RoundFrom(Int3 cell)
    {
        var near = Nav.NearbyStandable(_world, cell, 110);
        var round = new List<Int3> { cell };
        foreach (var (dx, dz) in new[] { (5, 0), (5, 5), (0, 5) })
        {
            var corner = near.OrderBy(c => Math.Abs(c.X - cell.X - dx) + Math.Abs(c.Z - cell.Z - dz) + 3 * Math.Abs(c.Y - cell.Y)).First();
            if (!round.Contains(corner)) round.Add(corner);
        }
        return round.Select(c => new Waypoint(c, 1.5)).ToArray();
    }

    // ---- per frame ----

    private void UpdateTurns()
    {
        // Whoever's turn it is is selected, and the building it is in is open.
        var active = _sim.ActiveAgent is { } a && IsOurs(a) ? a : null;
        if (active != _turnSelected && active != null && _agentViews.FirstOrDefault(v => v.Agent == active) is { } view) SelectOnly(view);
        _turnSelected = active;

        var fog = _look.Look.Name == Look.Night.Name ? NightFog : DayFog;
        if (_fogView.Style != fog) _fogView.Style = fog;

        bool pointing = _mode == Mode.Play && (_shotPath == null || _mouseAt != null) && _pointed == null && !_verbMenu.Visible;
        _turnView.PointAt(_pointAt ?? (pointing ? MoveTarget() : null));
        if (_sim.Mode == TimeMode.TurnBased && _mode == Mode.Play) _cursor.Visible = false; // the route shows it
        _sightView.Hovered = _sightView.Cones == ConeMode.Hovered && PickAgent() is { } picked ? picked.Agent : null;

        if (!_measure || _frames < 60) return;
        Measure("turn view", _turnView.LastFrameMs);
        Measure("sight view", _sightView.LastFrameMs);
        Measure("fog view", _fogView.LastFrameMs);
        _turnMeasured++;
        if (_frames != _shotFrame - 1) return;
        foreach (var (name, (sum, worst)) in _turnCosts) GD.Print($"{name}: cpu {sum / _turnMeasured:0.000} ms mean, {worst:0.00} ms worst");
        GD.Print($"so far {_turnView.Searches} reachable sets, {_turnView.RouteSearches} routes, {_sightView.Computed} cones, {_fogView.Portions} portions of sight");
    }

    private void Measure(string name, double ms)
    {
        var (sum, worst) = _turnCosts.GetValueOrDefault(name);
        _turnCosts[name] = (sum + ms, Math.Max(worst, ms));
    }

    private string PlayTurnHud()
    {
        string turns = _sim.Mode == TimeMode.TurnBased ? "Click: move the active character · Enter: end turn · Y: back to real time" : "Y: turn mode";
        return $"{turns} · U: place a guard, or take away the one pointed at\n"
            + $"C: what guards watch ({_sightView.Cones.ToString().ToLowerInvariant()}) · F: fog of war ({(_fogView.FogOfWar ? "on" : "off")}) · M: darkness ({(_fogView.Darkness ? "on" : "off")})";
    }
}
