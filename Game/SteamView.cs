using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Steam;

/// <summary>
/// Lets the models of <see cref="SteamProps"/> show how the machines of the game are: tells each its signs, by name, out of the simulation. Also puts up what is only to be looked
/// at: chimney, flue and lamps.
/// </summary>
public sealed partial class SteamView : Node3D
{
    private sealed class Shown
    {
        public ulong Body;
        public SteamModel? Model;
        public readonly SteamSigns Signs = new();
        public float Rate, Stroke;
    }

    private readonly Dictionary<int, Shown> _shown = new();
    private readonly List<(SteamModel Model, SteamSigns Signs)> _chimneys = new();
    private SteamGame _game = null!;
    private EntityView _things = null!;
    private SoftPuffs _puffs = null!;

    /// <summary>How fast time goes; 0 while it stands.</summary>
    public float Pace { get; set; } = 1;

    public static void Register(EntityModels models)
    {
        void Machine(string name, Func<SteamModel> build) => models.Register(name, PlantModels.Facing(() => Quiet(build())));
        Machine("boiler", SteamProps.OldBoiler);
        Machine("firebox", SteamProps.OldFirebox);
        Machine(SteamDefs.SmallEngine, SteamProps.OldEngine);
        Machine(SteamDefs.SteamPump, SteamProps.SteamPump);
        Machine("steam_valve", SteamProps.StopValve);
    }

    /// <summary>The sandbox's <see cref="MachineView"/> moves parts that it knows by their names, like "Rod"; these move by themselves.</summary>
    private static SteamModel Quiet(SteamModel model)
    {
        foreach (var part in model.GetChildren()) part.Name = "Steam" + part.Name;
        return model;
    }

    public static SteamView Create(SteamGame game, EntityView things, SoftPuffs puffs)
    {
        var view = new SteamView { Name = "SteamView", _game = game, _things = things, _puffs = puffs };
        view.Dress();
        return view;
    }

    private void Dress()
    {
        void Put(Node3D what, Vector3 at)
        {
            what.Position = at;
            AddChild(what);
        }
        if (_game.LevelName != "steam-washhouse") return;
        Put(SteamProps.Flue(), new(8.5f, 1, 6.5f));
        var chimney = SteamProps.Chimney(5);
        Put(chimney, new(8.5f, 1, 5.5f));
        _chimneys.Add((chimney, new SteamSigns()));
        foreach (var at in new Vector3[] { new(3.6f, 1, 12.4f), new(15.4f, 1, 12.4f), new(22.5f, 1, 17.5f), new(26.2f, 1, 3.9f), new(10.6f, 1, 3.9f) }) Put(SteamHall.LampPost(), at);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta * Pace;
        foreach (var m in _game.Sim.Machines.All)
        {
            if (m.Entity is not { Placement: EntityPlacement.Cells } e || ModelOf(m.Id) is not { Model: { } model } s) continue;
            Tell(m, e, s, dt);
            model.Show(s.Signs, dt, _puffs);
        }
        foreach (var (model, signs) in _chimneys)
        {
            signs["fire"] = _game.Of("firebox").Select(f => FireOf(f)).DefaultIfEmpty(0).Max();
            signs["smoke"] = 0.15f + 0.35f * signs.Fire;
            signs["damper"] = signs.Fire;
            model.Show(signs, dt, _puffs);
        }
        if (_shown.Count > _game.Sim.Machines.All.Count)
            foreach (int gone in _shown.Keys.Where(id => _game.Sim.Entities.Get(id) == null).ToList()) _shown.Remove(gone);
    }

    private Shown? ModelOf(int id)
    {
        if (_things.NodeOf(id) is not { } root) return null;
        var known = _shown.GetValueOrDefault(id);
        // A model that was made anew is the last child; the old one goes at the end of the frame.
        for (int i = root.GetChildCount() - 1; i >= 0; i--)
        {
            if (root.GetChild(i) is not Node3D body || body.IsQueuedForDeletion()) continue;
            if (known?.Body == body.GetInstanceId()) return known;
            known ??= _shown[id] = new Shown();
            (known.Body, known.Model) = (body.GetInstanceId(), Find(body));
            return known;
        }
        return null;

        static SteamModel? Find(Node node) => node as SteamModel ?? node.GetChildren().Select(Find).FirstOrDefault(m => m != null);
    }

    private float FireOf(Machine m) => m.Entity is { } e && _game.CoalOn(e) > 0 ? 0.2f + 0.8f * m.Node!.Opening / 1000f : 0;

    private void Tell(Machine m, Entity e, Shown s, float dt)
    {
        var signs = s.Signs;
        float Towards(float from, float to, float seconds) => Mathf.Lerp(from, to, 1 - Mathf.Exp(-dt / seconds));
        switch (e.Def.Name)
        {
            case "firebox":
                signs["fire"] = Towards(signs["fire"], FireOf(m), 1.5f);
                signs["air"] = 0.45f + 0.1f * m.Node!.Opening / 1000f;
                break;
            case "boiler":
                signs["pressure"] = Towards(signs["pressure"], _game.Pressure / 700f, 0.4f);
                signs["level"] = Towards(signs["level"], _game.WaterLevel / 1000f, 0.4f);
                break;
            case "steam_valve":
                signs["opening"] = Towards(signs["opening"], m.Node!.Opening / 1000f, 0.3f);
                break;
            case SteamDefs.SmallEngine:
                s.Rate = Towards(s.Rate, m.Node!.LastCycles / (float)m.Node.Def.MaxCycles, 0.8f);
                signs["speed"] = 0.75f * s.Rate;
                signs.Turn += dt * 9 * s.Rate;
                break;
            case SteamDefs.SteamPump:
                float at = m.Node!.TotalCycles / 10f;
                s.Stroke = at - s.Stroke > 2 ? at : Towards(s.Stroke, at, 0.12f);
                signs["stroke"] = s.Stroke;
                break;
        }
    }
}
