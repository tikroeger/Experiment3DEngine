using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Sim;

// Doors, chests, keys and other entities in the sandbox: placing them, using them, and command-line arguments.
public partial class Main
{
    /// <summary>All locks and keys placed here fit each other.</summary>
    private const string SandboxKey = "sandbox";

    private EntityView _entityView = null!;
    private PopupMenu _verbMenu = null!;
    private List<EntityAction> _offered = new();
    private bool _entityTool;
    private int _entityType, _entityTurn;
    private Entity? _pointed;

    private readonly List<(int Frame, string Argument)> _later = new();
    /// <summary>Where the mouse is taken to be, for screenshots.</summary>
    private Vector2? _mouseAt;
    private int _entityFrames, _entityMeasured;
    private double _entityMs, _entityWorst;

    private EntityDef EntityType => _world.EntityDefs.All[_entityType];

    private void InitEntities()
    {
        // Two types without a model, to show what new content looks like before it has art.
        _world.EntityDefs.Add(new EntityDef("crate")
        {
            BlocksMovement = true, Carriable = true, Weight = 8, Verbs = new VerbDef[] { new(VerbNames.Take, 0.6, 2) },
        });
        _world.EntityDefs.Add(new EntityDef("machine")
        {
            Size = new(2, 2, 1), BlocksMovement = true, BlocksSight = true, Verbs = new VerbDef[] { new(VerbNames.Use, 1.2, 2) },
        });

        _world.EntityDefs.Add(_world.EntityDefs["door"] with { Name = "gate", Size = new(2, 2, 1) });

        _entityView = new EntityView { Name = "EntityView" };
        AddChild(_entityView);
        _entityView.Init(_world, _view, handOf: id => _agentViews.FirstOrDefault(v => v.Agent.Id == id)?.Hand);
        _entityView.Models.Register("gate", _entityView.Models.For(_world.EntityDefs["door"]));

        _verbMenu = new PopupMenu();
        AddChild(_verbMenu);
        _verbMenu.IndexPressed += index =>
        {
            if (index < _offered.Count) Order(_offered[(int)index]);
        };
        _sim.Interacted += (agent, e, verb) => _status = $"{agent.Name}: {verb} {EntityActions.Name(e)}";
    }

    /// <summary>
    /// Things are numbered from 1 in the order they are made.
    /// `--thing=type,x,y,z[,turns|x|z|y][,low|high][,key=value...]` makes one, in a cell or on the face of a cell, with
    /// numbers, true and false understood; walls make way for doors and windows. `--use=n,verb[,item]` has somebody walk
    /// there and do it, `--set=n,key=value` changes its state, `--hold=agent,n` and `--put=container,n` move it,
    /// `--hover=n` highlights it, `--menu=n` shows its menu, `--style=name` picks the style of all, `--reload` saves and loads
    /// in memory, `--many=n` fills the lawn. `--mouse=x,y` points at a pixel, `--click` and `--click=right` click there (at least a frame
    /// later), `--tool=type[,turns]` takes the tool for things in edit mode, `--key=name` presses one of the keys for things,
    /// `--block=material,x,y,z,x2,y2,z2` fills a box with blocks. `--at=frame,argument` does any of these later.
    /// </summary>
    private bool ApplyEntityArgument(string arg, string value)
    {
        var parts = value.Split(',');
        Entity Thing(int part) => _world.Entities.Get(int.Parse(parts[part])) ?? throw new ArgumentException($"There is no thing {parts[part]}: {arg}");
        switch (arg.Split('=')[0])
        {
            case "--at":
                _later.Add((int.Parse(parts[0]), value[(value.IndexOf(',') + 1)..]));
                return true;
            case "--thing":
                GD.Print($"{arg}: {MakeThing(parts)?.ToString() ?? "does not fit"}");
                return true;
            case "--use":
            {
                var target = Thing(0);
                var with = parts.Length > 2 ? Thing(2) : null;
                bool ok = _sim.Agents.Any(a => _sim.OrderInteract(a, target, parts[1], with));
                GD.Print($"{arg}: {(ok ? "ordered" : "refused")}");
                return true;
            }
            case "--set":
                SetValue(Thing(0), parts[1]);
                return true;
            case "--hold":
                GD.Print($"{arg}: {_world.Entities.GiveTo(_sim.Agents[int.Parse(parts[0])], Thing(1))}");
                return true;
            case "--put":
                GD.Print($"{arg}: {_world.Entities.PutInto(Thing(0), Thing(1))}");
                return true;
            case "--hover":
                _entityView.Highlight = Thing(0).Id;
                return true;
            case "--menu":
                Offer(Thing(0), GetViewport().GetVisibleRect().Size / 2);
                return true;
            case "--style":
                _entityView.Models.Style = _entityView.Models.Styles[value];
                _entityView.Rebuild();
                return true;
            case "--reload":
            {
                using var file = new MemoryStream();
                WorldSerializer.Save(_world, file);
                file.Position = 0;
                WorldSerializer.LoadInto(_world, file);
                GD.Print($"reloaded {_world.Entities.Count} things in memory");
                return true;
            }
            case "--block":
            {
                var n = parts.Skip(1).Select(int.Parse).ToArray();
                _world.SetSolidBox(new(n[0], n[1], n[2]), new(n[3], n[4], n[5]), _world.Materials.Id(parts[0]));
                return true;
            }
            case "--mouse":
                _mouseAt = new Vector2(float.Parse(parts[0]), float.Parse(parts[1]));
                return true;
            case "--click":
                if (_mode == Mode.Play) PlayClick(value != "right", false);
                else if (value != "right") Place();
                else Remove();
                GD.Print($"clicked at {_hover?.Cell}, thing {_pointed?.ToString() ?? "none"}: {_status}");
                return true;
            case "--key":
                // Only the keys for things: nothing here can overwrite a saved game.
                GD.Print($"{arg}: {EntityKey(new InputEventKey { Keycode = Enum.Parse<Key>(value) }, 0)}, pointing at {_pointed?.ToString() ?? "nothing"}, "
                    + string.Join(" ", _pointed?.State.Select(v => $"{v.Key}={v.Value}") ?? Array.Empty<string>()));
                return true;
            case "--tool":
                _entityType = _world.EntityDefs.All.ToList().FindIndex(d => d.Name == parts[0]);
                _entityTurn = parts.Length > 1 ? int.Parse(parts[1]) : 0;
                return _entityTool = true;
            case "--many":
                MakeMany(int.Parse(value));
                return true;
        }
        return false;
    }

    private Entity? MakeThing(string[] parts)
    {
        var def = _world.EntityDefs[parts[0]];
        var cell = new Int3(int.Parse(parts[1]), int.Parse(parts[2]), int.Parse(parts[3]));
        string where = parts.Length > 4 ? parts[4] : "";
        Entity? e;
        if (where is "x" or "y" or "z")
        {
            var side = parts.Contains("low") ? FaceSide.Negative : parts.Contains("high") ? FaceSide.Positive : FaceSide.Both;
            e = MakeOnFace(def, new FaceRef(cell, where == "x" ? Axis.X : where == "y" ? Axis.Y : Axis.Z), side);
        }
        else e = MakeInCells(def, cell, int.TryParse(where, out int turns) ? turns : 0);
        if (e != null)
            foreach (var part in parts.Where(p => p.Contains('='))) SetValue(e, part);
        return e;
    }

    private static void SetValue(Entity e, string assignment)
    {
        int at = assignment.IndexOf('=');
        string key = assignment[..at], text = assignment[(at + 1)..];
        e.Set(key, bool.TryParse(text, out bool flag) ? flag : double.TryParse(text, out double number) ? number : text);
    }

    private void MakeMany(int count)
    {
        string[] types = { "door", "chest", "key", "switch", "window", "crate" };
        for (int i = 0, made = 0; made < count && i < 1000; i++)
        {
            var cell = new Int3(1 + i % 30, 1, 17 + i / 30 % 14);
            var def = _world.EntityDefs[types[i % types.Length]];
            var e = i >= 420 ? null : def.FaceMounted
                ? _world.Entities.SpawnOnFace(def.Name, cell, def.Name == "switch" ? Axis.Y : Axis.Z, def.Name == "switch" ? FaceSide.Positive : FaceSide.Both)
                : _world.Entities.Spawn(def.Name, cell, i & 3);
            if (e == null) continue;
            made++;
            if (i % 4 == 0) e.Set(def.Openable ? StateKeys.Open : StateKeys.On, true);
        }
        GD.Print($"{_world.Entities.Count} things in the world");
    }

    // ---- editing ----

    /// <summary>Keys for things, in both modes. Returns false for all others.</summary>
    private bool EntityKey(InputEventKey key, int number)
    {
        if (key.Echo) return false;
        if (_mode == Mode.Play)
        {
            if (key.Keycode != Key.B) return false;
            PutDown();
            return true;
        }
        if (key.Keycode == Key.P)
        {
            _entityTool = !_entityTool;
            _heatTool = false;
            return true;
        }
        if (key.Keycode == Key.H) _entityTool = false;
        if (!_entityTool) return false;
        if (number > 0)
        {
            if (number <= _world.EntityDefs.Count) _entityType = number - 1;
            return true;
        }
        switch (key.Keycode)
        {
            case Key.R:
                if (_pointed is { } turned) Turn(turned);
                else _entityTurn = (_entityTurn + 1) % 4;
                return true;
            case Key.K:
                if (_pointed is { } lockable && lockable.Def.Openable && !lockable.IsOpen) lockable.Set(StateKeys.Locked, !lockable.IsLocked);
                return true;
            case Key.J:
                if (_pointed is { } styled) styled.Set("style", NextStyle(_entityView.Models.StyleOf(styled)).Name);
                else
                {
                    _entityView.Models.Style = NextStyle(_entityView.Models.Style);
                    _entityView.Rebuild();
                }
                return true;
        }
        return false;
    }

    private static Furnishing NextStyle(Furnishing style) => Furnishing.All[(Furnishing.All.ToList().IndexOf(style) + 1) % Furnishing.All.Count];

    /// <summary>A quarter turn in a cell; in an opening, the next way for a door to hang.</summary>
    private void Turn(Entity e)
    {
        if (e.Placement == EntityPlacement.Cells) _world.Entities.PlaceInCells(e, e.Cell, e.Rotation + 1);
        else if (e.Placement == EntityPlacement.Face && e.Def.Openable)
        {
            var hang = DoorHang.Of(e, _world);
            int next = ((hang.HingeHigh ? 1 : 0) + (hang.SwingHigh ? 2 : 0) + 1) % 4;
            Hang(e, next);
        }
    }

    private static void Hang(Entity e, int way)
    {
        e.Set("hinge", (way & 1) != 0 ? "high" : "low");
        e.Set("swing", (way & 2) != 0 ? "high" : "low");
    }

    /// <summary>Left click with the tool for things. Returns false if another tool is in use.</summary>
    private bool PlaceEntity()
    {
        if (!_entityTool) return false;
        if (_hover is not { } hit || _view.IsHidden(hit.OpenCell)) return true;
        var def = EntityType;
        Entity? e;
        if (def.FaceMounted)
        {
            var (face, side) = FaceFor(def, hit);
            e = MakeOnFace(def, face, side);
        }
        else
        {
            bool intoFill = !hit.IsFace && _world.GetSolid(hit.Cell) == MaterialTable.Air;
            e = MakeInCells(def, intoFill ? hit.Cell : hit.OpenCell, _entityTurn);
        }
        _status = e == null ? $"No room for a {def.Name} there" : "";
        return true;
    }

    /// <summary>Right click with the tool for things.</summary>
    private bool RemoveEntity()
    {
        if (!_entityTool) return false;
        if (_pointed != null) _world.Entities.Remove(_pointed);
        return true;
    }

    /// <summary>Doors, windows and bars go into the wall, everything else onto it.</summary>
    private static bool FillsOpening(EntityDef def) => def.FaceMounted && def.BlocksMovement;

    /// <summary>The face an entity goes onto when somebody clicks there.</summary>
    private (FaceRef Face, FaceSide Side) FaceFor(EntityDef def, RayHit hit)
    {
        FaceRef face;
        if (hit.IsFace) face = new(hit.FaceCell, hit.FaceAxis);
        else if (hit.Normal != Int3.Zero && _world.IsFullSolid(hit.Cell)) face = FaceRef.Between(hit.Cell, hit.OpenCell);
        else face = new(hit.OpenCell, Axis.Y);

        var front = hit.OpenCell;
        if (face.Axis == Axis.Y)
        {
            if (!FillsOpening(def)) return (face, front == face.Cell ? FaceSide.Positive : FaceSide.Negative);
            // On the floor: across the nearest edge of the cell, which may be a gap in a wall.
            var (cell, axis) = NearestEdge(front, _rayOrigin + _rayDir * (float)hit.Distance);
            return (new(cell, axis), FaceSide.Both);
        }

        int floor = front.Y;
        while (floor > front.Y - 4 && !HasGround(front with { Y = floor })) floor--;
        if (FillsOpening(def))
        {
            // What is as tall as a person stands on the floor.
            if (def.Size.Y > 1) face = face with { Cell = face.Cell with { Y = floor } };
            return (face, FaceSide.Both);
        }
        // At hand height rather than at the foot of the wall.
        var side = front == face.Cell ? FaceSide.Positive : FaceSide.Negative;
        if (front.Y == floor && def.Size.Y == 1)
        {
            var above = face with { Cell = face.Cell + Int3.Up };
            if (_world.GetFace(above.Cell, above.Axis) != MaterialTable.Air || _world.IsFullSolid(side == FaceSide.Positive ? above.Opposite : above.Cell)) face = above;
        }
        return (face, side);
    }

    private bool HasGround(Int3 cell) => _world.GetFace(cell, Axis.Y) != MaterialTable.Air || _world.GetSolid(cell + Int3.Down) != MaterialTable.Air;

    private Entity? MakeOnFace(EntityDef def, FaceRef at, FaceSide side)
    {
        var store = _world.Entities;
        if (!store.CanPlaceOnFace(def, at.Cell, at.Axis, side)) return null;
        if (FillsOpening(def))
        {
            // The wall makes way: a thin one there, and blocks on either side.
            var faces = new List<FaceRef>();
            EntityStore.Faces(def, at.Cell, at.Axis, faces);
            foreach (var f in faces)
            {
                if (_world.GetFace(f.Cell, f.Axis) != MaterialTable.Air) _world.SetFace(f.Cell, f.Axis, MaterialTable.Air);
                if (f.Axis == Axis.Y) continue;
                foreach (var c in new[] { f.Cell, f.Opposite })
                    if (_world.IsFullSolid(c) && _world.Materials[_world.GetSolid(c)].Destructible) _world.SetSolid(c, MaterialTable.Air);
            }
        }
        var e = store.SpawnOnFace(def.Name, at.Cell, at.Axis, side);
        if (e != null) SetUp(e);
        if (e != null && def.Openable && _entityTurn > 0) Hang(e, _entityTurn);
        return e;
    }

    private Entity? MakeInCells(EntityDef def, Int3 cell, int turns)
    {
        var cells = new List<Int3>();
        EntityStore.Footprint(def, cell, turns, cells);
        if (def.BlocksMovement && _sim.Agents.Any(a => cells.Contains(a.Cell))) return null;
        var e = _world.Entities.Spawn(def.Name, cell, turns);
        if (e != null) SetUp(e);
        return e;
    }

    private static void SetUp(Entity e)
    {
        if (e.Def.Openable || e.Def.Name == "key") e.Set(StateKeys.Key, SandboxKey);
    }

    // ---- using things ----

    /// <summary>
    /// Left click in play mode: the nearest selected character who can does what there is to do; if there are several
    /// possibilities, a menu asks. Returns false if there is nothing under the mouse.
    /// </summary>
    private bool UseEntity()
    {
        if (_pointed is not { Alive: true } e) return false;
        if (SelectedViews.Any()) Offer(e, _mouseAt ?? GetViewport().GetMousePosition());
        return true;
    }

    private void Offer(Entity e, Vector2 at)
    {
        _offered = Helpers(e).SelectMany(a => EntityActions.For(_sim, a, e)).DistinctBy(a => (a.Label, a.Target)).ToList();
        if (_offered.Count == 0) _status = $"Nothing to be done with the {EntityActions.Describe(e)}";
        else if (_offered.Count == 1) Order(_offered[0]);
        else
        {
            _verbMenu.Clear();
            foreach (var action in _offered) _verbMenu.AddItem(action.Label);
            _verbMenu.ResetSize();
            _verbMenu.Position = (Vector2I)at;
            _verbMenu.Popup();
        }
    }

    /// <summary>The selected characters, nearest first.</summary>
    private IEnumerable<Agent> Helpers(Entity e)
    {
        var at = new Vector3(e.Cell.X + 0.5f, e.Cell.Y, e.Cell.Z + 0.5f);
        return SelectedViews.OrderBy(v => v.Position.DistanceSquaredTo(at)).Select(v => v.Agent);
    }

    private void Order(EntityAction action)
    {
        // Only those for whom it makes sense: the one with the key, or with the thing to put in.
        bool ordered = action.Target.Alive && Helpers(_world.Entities.Outermost(action.Target)).Any(a =>
            (action.With == null || _world.Entities.CarrierOf(action.With) == a.Id)
            && (action.Verb is not (VerbNames.Lock or VerbNames.Unlock) || _world.Entities.CanUnlock(a, action.Target))
            && action.Order(_sim, a));
        _status = ordered ? "" : $"Cannot get there to {action.Label}";
    }

    private void PutDown()
    {
        foreach (var view in SelectedViews)
            if (_world.Entities.HeldBy(view.Agent) is { Count: > 0 } held)
            {
                string name = EntityActions.Name(held[0]);
                _status = _sim.Drop(view.Agent, held[0]) ? $"{view.Agent.Name} puts down: {name}" : $"No room to put down the {name}";
                return;
            }
        _status = "Nobody selected carries anything";
    }

    // ---- per frame ----

    private void UpdateEntities()
    {
        _entityFrames++;
        foreach (var (_, argument) in _later.Where(l => l.Frame == _entityFrames).ToList())
            if (!ApplyEntityArgument(argument, argument[(argument.IndexOf('=') + 1)..])
                && !ApplyFireIceArgument(argument, argument[(argument.IndexOf('=') + 1)..])
                && !ApplyTurnArgument(argument, argument.Contains('=') ? argument[(argument.IndexOf('=') + 1)..] : "")) GD.PrintErr($"cannot do later: {argument}");

        if (_measure && _entityFrames >= 60)
        {
            _entityMs += _entityView.LastFrameMs;
            _entityWorst = Math.Max(_entityWorst, _entityView.LastFrameMs);
            _entityMeasured++;
            if (_frames == _shotFrame - 1)
                GD.Print($"entity view: {_entityView.Count} things, cpu {_entityMs / _entityMeasured:0.000} ms mean, {_entityWorst:0.00} ms worst, {_entityView.WorstFrameMs:0.0} ms with the first second; "
                    + $"{RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} draw calls");
        }
        if (_shotPath != null && _mouseAt == null) return;

        bool look = _mode == Mode.Play ? PickAgent() == null : _entityTool;
        _pointed = look && !_verbMenu.Visible ? _entityView.Pick(_rayOrigin, _rayDir) : null;
        _entityView.Highlight = _pointed?.Id;
        if (_pointed != null) _cursor.Visible = false;
    }

    private string PlayEntityHud()
    {
        string held = string.Join(", ", SelectedViews.SelectMany(v => _world.Entities.HeldBy(v.Agent)).Select(EntityActions.Name));
        return $"Click a door, chest, key or switch: use it · B: put down{(held.Length > 0 ? $" (carrying {held})" : "")}"
            + (_pointed != null ? $"   ► {EntityActions.Describe(_pointed)}" : "");
    }

    private string EditEntityHud()
    {
        if (!_entityTool) return "P: place doors, chests and other things";
        string types = string.Join("  ", _world.EntityDefs.All.Select((d, i) => i == _entityType ? $"[{i + 1} {d.Name}]" : $"{i + 1} {d.Name}"));
        return $"THINGS   {types}   turned {_entityTurn}   {(_pointed != null ? $"► {EntityActions.Describe(_pointed)}" : "")}\n"
            + $"Left click place · Right click remove · 1–9 type · R turn (doors: hinge and side) · K lock or unlock · J style ({_entityView.Models.Style.Name}) · P back to materials";
    }
}
