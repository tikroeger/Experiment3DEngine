namespace Sim;

// Entities that warm, smoke or shine: a type with EntityDef.HeatSource, EmitsGas or
// LightRadius keeps a heat source, a gas emitter or a light registered for as long as an
// entity of it is placed in the world (and switched on, if it has an "on" state). None of
// these are saved for their own sake; they follow from the entities, which are, and come back
// when a save is loaded. Where several entities act on one cell the hottest heat source
// counts and emitters of the same gas add up. A heat source or emitter the game sets itself
// on a cell that an entity also acts on is replaced by the entity's.
//
// Light has one way for things that are placed and things that are carried: RefreshEffects,
// asked whenever anything about an entity changes. One in somebody's hand (not in a bag) shines from
// where its bearer is; the light then goes with Agent.Cell by itself, so no step has to move
// it. It is out while the bearer is taken out. Whether a thing gives light at all, and how
// much, is said in one place, LightOf; for a torch that is whether it burns (Fire.LampChanged tells). Heat and gas are only for things that are placed.
public sealed partial class Simulation
{
    private readonly Dictionary<int, (Int3 Cell, int? Heat, ushort Gas, int GasPerStep, int Light, Agent? Bearer)> _effects = new();
    private LightMap? _lights;

    /// <summary>
    /// The light levels of the world, made at first use: by the game asking for it, or by
    /// the first lamp (an entity whose type has a <see cref="EntityDef.LightRadius"/>) placed
    /// in the world or taken in hand. Lamps keep their lights in it by themselves, carried ones too; a game can add its own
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
        store.Now += (what, e, key) =>
        {
            LampNews(what, e, key);
            if (what != World.Event.State || key == StateKeys.On) RefreshEffects(e);
        };
        store.ResetNow += () =>
        {
            var before = _effects.Values.ToList();
            _effects.Clear();
            foreach (var old in before)
            {
                PutOut(old.Light, old.Bearer);
                Resolve(old.Cell, old.Heat, old.Gas);
            }
            FindLightPlays();
            foreach (var e in store.All) RefreshEffects(e);
        };
        FindLightPlays();
        Fire.LampChanged = BurningLampChanged;
        // The file's entities came before its fires: only now is it certain which torches burn.
        World.Loaded += () =>
        {
            foreach (var e in store.All)
                if (e.Def.ShinesAsItBurns || e.Placement == EntityPlacement.None && e.Def.IsLamp) RefreshEffects(e);
        };
        foreach (var e in store.All) RefreshEffects(e);
    }

    /// <summary>
    /// Does this entity light its surroundings now, standing somewhere or in somebody's hand?
    /// For a view that draws the flame.
    /// </summary>
    public bool Shines(Entity e) => _effects.TryGetValue(e.Id, out var effect) && effect.Light != 0;

    /// <summary>The light a thing gives in the state it is in, wherever it is: (0, 0) for none.</summary>
    private (int Radius, byte Intensity) LightOf(Entity e) =>
        e.Def.ShinesAsItBurns && Fire.IsBurning(e) ? (e.Def.Burn!.LightRadius, e.Def.Burn.LightIntensity)
        : SwitchedOff(e) ? default : (Math.Clamp(e.Def.LightRadius, 0, LightMap.MaxRadius), e.Def.LightIntensity);

    private static bool SwitchedOff(Entity e) => e.Get(StateKeys.On).Kind != EntityValueKind.None && !e.IsOn;

    private void PutOut(int light, Agent? bearer)
    {
        if (light == 0) return;
        _lights?.RemoveLight(light);
        bearer?.Lamps?.Ids.Remove(light);
    }

    /// <summary>The lights in an agent's hands, after it has come, gone, or been taken out or brought back.</summary>
    private void RefreshCarried(Agent agent)
    {
        var held = World.Entities.HeldBy(agent);
        for (int i = 0; i < held.Count; i++)
            if (held[i].Def.IsLamp) RefreshEffects(held[i]);
    }

    /// <summary>The light of something that has begun to fly, has come into another cell on its way, or flies no more.</summary>
    internal void RefreshFlying(Entity e)
    {
        if (e.Def.IsLamp) RefreshEffects(e);
    }

    /// <summary>The same for everybody, when a file has replaced the agents.</summary>
    private void RefreshCarried()
    {
        foreach (var e in World.Entities.All)
            if (e.Placement == EntityPlacement.Held && e.Def.IsLamp) RefreshEffects(e);
    }

    private void RefreshEffects(Entity e)
    {
        bool had = _effects.Remove(e.Id, out var old);
        if (e.Def.HeatSource == null && e.Def.EmitsGas == null && !e.Def.IsLamp && !had) return;
        if (had)
        {
            PutOut(old.Light, old.Bearer);
            Resolve(old.Cell, old.Heat, old.Gas);
        }

        bool held = e.Placement == EntityPlacement.Held;
        var flying = e.Placement == EntityPlacement.None && e.Def.IsLamp ? _flights?.CellOf(e.Id) : null;
        if (!e.Alive || !(held || flying != null || e.Placement is EntityPlacement.Cells or EntityPlacement.Face)) return;
        if (held && !e.Def.IsLamp) return;
        // A lamp in the world or in a hand, lit or not, is what brings the light map into being.
        if (e.Def.IsLamp && _lights == null)
        {
            CreateLights();
            Fire.SyncLights();
        }
        var (radius, intensity) = LightOf(e);
        if (held)
        {
            if (radius == 0 || AgentById(e.HolderId) is not { Present: true } bearer) return;
            if (bearer.Lamps?.Map != _lights) bearer.Lamps = new CarriedLamps(_lights!, World, bearer);
            var place = bearer.Lamps!.PlaceOf(bearer.Cell);
            int id = _lights!.AddLamp(place, radius, intensity, bearer);
            bearer.Lamps.Ids.Add(id);
            _effects[e.Id] = (place, null, MaterialTable.Air, 0, id, bearer);
            if (_lightPlays?.Of(e) is { } carried) _lights.Follow(id, carried);
            return;
        }
        if (flying is { } passing)
        {
            if (radius > 0)
            {
                int passingLight = _lights!.AddLamp(passing, radius, intensity);
                _effects[e.Id] = (passing, null, MaterialTable.Air, 0, passingLight, null);
                if (_lightPlays?.Of(e) is { } passingPlay) _lights.Follow(passingLight, passingPlay);
            }
            return;
        }
        if (SwitchedOff(e)) return;

        var cell = e.Placement == EntityPlacement.Face && e.Side == FaceSide.Negative ? new FaceRef(e.Cell, e.Axis).Opposite : e.Cell;
        int? heat = e.Def.HeatSource;
        ushort gas = MaterialTable.Air;
        if (e.Def.EmitsGas is { } name && e.Def.GasPerStep > 0 && World.Materials.TryId(name, out ushort mat)
            && World.Materials[mat].Kind == MaterialKind.Gas)
            gas = mat;
        int light = 0;
        if (radius > 0) light = _lights!.AddLamp(cell, radius, intensity);
        if (light != 0 && _lightPlays?.Of(e) is { } play) _lights!.Follow(light, play);
        if (heat == null && gas == MaterialTable.Air && light == 0) return;
        _effects[e.Id] = (cell, heat, gas, gas == MaterialTable.Air ? 0 : e.Def.GasPerStep, light, null);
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
