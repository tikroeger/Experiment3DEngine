namespace Sim;

// Entities that warm, smoke or shine: a type with EntityDef.HeatSource, EmitsGas or
// LightRadius keeps a heat source, a gas emitter or a light registered for as long as an
// entity of it is placed in the world (and switched on, if it has an "on" state). None of
// these are saved for their own sake; they follow from the entities, which are, and come back
// when a save is loaded. Where several entities act on one cell the hottest heat source
// counts and emitters of the same gas add up. A heat source or emitter the game sets itself
// on a cell that an entity also acts on is replaced by the entity's.
public sealed partial class Simulation
{
    private readonly Dictionary<int, (Int3 Cell, int? Heat, ushort Gas, int GasPerStep, int Light)> _effects = new();
    private LightMap? _lights;

    /// <summary>
    /// The light levels of the world, made at first use: by the game asking for it, or by
    /// the first lamp (an entity whose type has a <see cref="EntityDef.LightRadius"/>) placed
    /// in the world. Lamps keep their lights in it by themselves; a game can add its own
    /// (<see cref="LightMap.AddLight"/>), which are saved with the world under the same ids,
    /// as is <see cref="LightMap.Ambient"/>. Ambient starts at 255, full daylight everywhere,
    /// so lamps make no difference until the game turns it down for night or for a cellar;
    /// a file without lights in it goes back to that.
    /// NPCs see by this map unless <see cref="Ai.NpcDirector.Light"/> is given another.
    /// </summary>
    public LightMap Lights
    {
        get
        {
            if (_lights == null)
            {
                CreateLights();
                foreach (var e in World.Entities.All) RefreshEffects(e);
                Fire.SyncLights();
            }
            return _lights!;
        }
    }

    /// <summary><see cref="Lights"/> if it exists yet, without making it.</summary>
    public LightMap? LightsIfAny => _lights;

    private const string LightStateKey = "lights";
    private const int LightStateVersion = 1;
    private static readonly LightMap.Saved NoLights = new(255, 1, new());

    private void CreateLights()
    {
        var map = _lights = new LightMap(World, NoLights.Ambient);
        World.Reloaded += () => map.Restore(NoLights);
        World.AttachState(LightStateKey, LightStateVersion, map.Save, (r, _) =>
        {
            var saved = LightMap.Read(r);
            return () => map.Restore(saved);
        });
    }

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
            var before = _effects.Values.ToList();
            _effects.Clear();
            foreach (var old in before)
            {
                if (old.Light != 0) _lights?.RemoveLight(old.Light);
                Resolve(old.Cell, old.Heat, old.Gas);
            }
            foreach (var e in store.All) RefreshEffects(e);
        };
        foreach (var e in store.All) RefreshEffects(e);
    }

    private void RefreshEffects(Entity e)
    {
        bool had = _effects.Remove(e.Id, out var old);
        if (e.Def.HeatSource == null && e.Def.EmitsGas == null && e.Def.LightRadius <= 0 && !had) return;
        if (had)
        {
            if (old.Light != 0) _lights?.RemoveLight(old.Light);
            Resolve(old.Cell, old.Heat, old.Gas);
        }

        if (!e.Alive || e.Placement is not (EntityPlacement.Cells or EntityPlacement.Face)) return;
        // A lamp in the world, lit or not, is what brings the light map into being.
        if (e.Def.LightRadius > 0 && _lights == null)
        {
            CreateLights();
            Fire.SyncLights();
        }
        if (e.Get(StateKeys.On).Kind != EntityValueKind.None && !e.IsOn) return;

        var cell = e.Placement == EntityPlacement.Face && e.Side == FaceSide.Negative ? new FaceRef(e.Cell, e.Axis).Opposite : e.Cell;
        int? heat = e.Def.HeatSource;
        ushort gas = MaterialTable.Air;
        if (e.Def.EmitsGas is { } name && e.Def.GasPerStep > 0 && World.Materials.TryId(name, out ushort mat)
            && World.Materials[mat].Kind == MaterialKind.Gas)
            gas = mat;
        int light = 0;
        if (e.Def.LightRadius > 0)
            light = _lights!.AddLamp(cell, Math.Min(e.Def.LightRadius, LightMap.MaxRadius), e.Def.LightIntensity);
        if (heat == null && gas == MaterialTable.Air && light == 0) return;
        _effects[e.Id] = (cell, heat, gas, gas == MaterialTable.Air ? 0 : e.Def.GasPerStep, light);
        Resolve(cell, heat, gas);
    }

    /// <summary>
    /// Sets what a cell's heat source and gas emitter come to, given every entity acting
    /// there now: the hottest of several heat sources, the sum of several emitters of one
    /// gas, none where nobody is left. Two candles in a cell keep it warm when one is taken.
    /// </summary>
    private void Resolve(Int3 cell, int? heat, ushort gas)
    {
        if (heat == null && gas == MaterialTable.Air) return;
        int? hottest = null;
        long emitted = 0;
        foreach (var (_, effect) in _effects)
        {
            if (effect.Cell != cell) continue;
            if (effect.Heat is { } target && (hottest == null || target > hottest)) hottest = target;
            if (gas != MaterialTable.Air && effect.Gas == gas) emitted += effect.GasPerStep;
        }
        if (heat != null)
        {
            if (hottest is { } t) Air.Thermal.SetSource(cell, t);
            else Air.Thermal.RemoveSource(cell);
        }
        if (gas != MaterialTable.Air)
        {
            if (emitted > 0) Air.Gas.SetEmitter(cell, gas, (int)Math.Min(emitted, int.MaxValue));
            else Air.Gas.RemoveEmitter(cell, gas);
        }
    }
}
