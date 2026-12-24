namespace Sim;

public enum MaterialKind : byte
{
    /// <summary>Structure: lives in the solid layer.</summary>
    Solid,
    /// <summary>Snow, sand: lives in the fill layer, piles up.</summary>
    Granular,
    /// <summary>Water: lives in the fill layer, levels out.</summary>
    Liquid,
}

public sealed record MaterialDef(
    string Name,
    MaterialKind Kind,
    float R,
    float G,
    float B,
    bool Destructible = true,
    /// <summary>
    /// Granular only: the height difference, in 1/255 m per metre of distance, that a
    /// pile can hold before it slides. Higher means steeper piles.
    /// </summary>
    byte Repose = 128)
{
    /// <summary>Deepest fill of this material, in 1/255 of a cell, that a character can still wade through.</summary>
    public byte WadeLimit { get; init; } = Kind == MaterialKind.Liquid ? (byte)140 : (byte)200;

    /// <summary>
    /// Colour of a thin layer of this fill; it blends to the main colour as the layer
    /// gets deeper. Null means a slightly darker version of the main colour.
    /// </summary>
    public (float R, float G, float B)? Shallow { get; init; }
}

/// <summary>Material registry. Id 0 is always "air" (nothing).</summary>
public sealed class MaterialTable
{
    public const ushort Air = 0;

    private readonly List<MaterialDef> _defs = new();
    private readonly Dictionary<string, ushort> _byName = new();

    public MaterialTable()
    {
        Add(new MaterialDef("air", MaterialKind.Solid, 0, 0, 0, false));
    }

    public int Count => _defs.Count;
    public MaterialDef this[ushort id] => _defs[id];

    public ushort Add(MaterialDef def)
    {
        if (_byName.ContainsKey(def.Name))
            throw new ArgumentException($"Material '{def.Name}' already exists");
        var id = (ushort)_defs.Count;
        _defs.Add(def);
        _byName[def.Name] = id;
        return id;
    }

    public ushort Id(string name) => _byName[name];
    public bool TryId(string name, out ushort id) => _byName.TryGetValue(name, out id);

    public static MaterialTable CreateDefault()
    {
        var t = new MaterialTable();
        t.Add(new("stone", MaterialKind.Solid, 0.52f, 0.53f, 0.56f));
        t.Add(new("grass", MaterialKind.Solid, 0.36f, 0.58f, 0.30f));
        t.Add(new("wood", MaterialKind.Solid, 0.62f, 0.44f, 0.27f));
        t.Add(new("brick", MaterialKind.Solid, 0.66f, 0.33f, 0.27f));
        t.Add(new("roof", MaterialKind.Solid, 0.30f, 0.32f, 0.40f));
        t.Add(new("snow", MaterialKind.Granular, 0.96f, 0.97f, 1.00f, Repose: 170) { WadeLimit = 100, Shallow = (0.58f, 0.70f, 0.90f) });
        t.Add(new("sand", MaterialKind.Granular, 0.88f, 0.78f, 0.52f, Repose: 110) { Shallow = (0.72f, 0.62f, 0.40f) });
        t.Add(new("water", MaterialKind.Liquid, 0.16f, 0.38f, 0.74f) { Shallow = (0.42f, 0.66f, 0.86f) });
        return t;
    }
}
