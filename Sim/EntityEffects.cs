namespace Sim;

// Entities that warm, smoke or shine: a type with EntityDef.HeatSource, EmitsGas or
// LightRadius keeps a heat source, a gas emitter or a light registered for as long as an
// entity of it is placed in the world (and switched on, if it has an "on" state). None of
// these are saved; they follow from the entities, which are, and come back when a save is loaded.
public sealed partial class Simulation
{
    private readonly Dictionary<int, (Int3 Cell, bool Heat, ushort Gas, int Light)> _effects = new();
    private LightMap? _lights;

    /// <summary>
    /// The light levels of the world, made at first use: by the game asking for it, or by
    /// the first lamp (an entity whose type has a <see cref="EntityDef.LightRadius"/>) placed
    /// in the world. Lamps keep their lights in it by themselves; a game can add its own
    /// (<see cref="LightMap.AddLight"/>), which like <see cref="LightMap.Ambient"/> are its
    /// to set up again after loading. Ambient starts at 0, a dark world: set it for daylight.
    /// NPCs see by this map unless <see cref="Ai.NpcDirector.Light"/> is given another.
    /// </summary>
    public LightMap Lights
    {
        get
        {
            if (_lights == null)
            {
                _lights = new LightMap(World);
                foreach (var e in World.Entities.All) RefreshEffects(e);
            }
            return _lights;
        }
    }

    /// <summary><see cref="Lights"/> if it exists yet, without making it.</summary>
    public LightMap? LightsIfAny => _lights;

    private void WatchEntityEffects()
    {
        var store = World.Entities;
        store.Added += RefreshEffects;
        store.Moved += RefreshEffects;
        store.Removed += RefreshEffects;
        store.StateChanged += (e, key) =>
        {
            if (key == StateKeys.On) RefreshEffects(e);
        };
        store.Reset += () =>
        {
            foreach (var (_, old) in _effects) Unregister(old);
            _effects.Clear();
            foreach (var e in store.All) RefreshEffects(e);
        };
        foreach (var e in store.All) RefreshEffects(e);
    }

    private void RefreshEffects(Entity e)
    {
        bool had = _effects.Remove(e.Id, out var old);
        if (e.Def.HeatSource == null && e.Def.EmitsGas == null && e.Def.LightRadius <= 0 && !had) return;
        if (had) Unregister(old);

        if (!e.Alive || e.Placement is not (EntityPlacement.Cells or EntityPlacement.Face)) return;
        // A lamp in the world, lit or not, is what makes light and dark matter.
        if (e.Def.LightRadius > 0 && _lights == null) _lights = new LightMap(World);
        if (e.Get(StateKeys.On).Kind != EntityValueKind.None && !e.IsOn) return;

        var cell = e.Placement == EntityPlacement.Face && e.Side == FaceSide.Negative ? new FaceRef(e.Cell, e.Axis).Opposite : e.Cell;
        bool heat = e.Def.HeatSource != null;
        if (heat) Air.Thermal.SetSource(cell, e.Def.HeatSource!.Value);
        ushort gas = MaterialTable.Air;
        if (e.Def.EmitsGas is { } name && e.Def.GasPerStep > 0 && World.Materials.TryId(name, out ushort mat)
            && World.Materials[mat].Kind == MaterialKind.Gas)
        {
            gas = mat;
            Air.Gas.SetEmitter(cell, mat, e.Def.GasPerStep);
        }
        int light = 0;
        if (e.Def.LightRadius > 0)
            light = _lights!.AddLight(cell, Math.Min(e.Def.LightRadius, LightMap.MaxRadius), e.Def.LightIntensity);
        if (heat || gas != MaterialTable.Air || light != 0) _effects[e.Id] = (cell, heat, gas, light);
    }

    private void Unregister((Int3 Cell, bool Heat, ushort Gas, int Light) effect)
    {
        if (effect.Light != 0) _lights?.RemoveLight(effect.Light);
        if (effect.Heat) Air.Thermal.RemoveSource(effect.Cell);
        if (effect.Gas != MaterialTable.Air) Air.Gas.RemoveEmitter(effect.Cell, effect.Gas);
    }
}
