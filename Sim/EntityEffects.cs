namespace Sim;

// Entities that warm or smoke: a type with EntityDef.HeatSource or EmitsGas keeps a heat
// source or a gas emitter registered with the atmosphere for as long as an entity of it is
// placed in the world (and switched on, if it has an "on" state). Sources and emitters are
// not saved; they follow from the entities, which are, and come back when a save is loaded.
public sealed partial class Simulation
{
    private readonly Dictionary<int, (Int3 Cell, bool Heat, ushort Gas)> _effects = new();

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
        if (e.Def.HeatSource == null && e.Def.EmitsGas == null && !had) return;
        if (had) Unregister(old);

        if (!e.Alive || e.Placement is not (EntityPlacement.Cells or EntityPlacement.Face)) return;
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
        if (heat || gas != MaterialTable.Air) _effects[e.Id] = (cell, heat, gas);
    }

    private void Unregister((Int3 Cell, bool Heat, ushort Gas) effect)
    {
        if (effect.Heat) Air.Thermal.RemoveSource(effect.Cell);
        if (effect.Gas != MaterialTable.Air) Air.Gas.RemoveEmitter(effect.Cell, effect.Gas);
    }
}
