namespace Sim;

/// <summary>
/// Material tables that burn. The default table does not, so that no existing scene changes; a
/// game opts in material by material, or starts from <see cref="CreateFlammable"/>.
/// </summary>
public static class FireMaterials
{
    /// <summary>
    /// A copy of a table with some definitions changed, in the same order, for example
    /// <c>FireMaterials.With(table, d => d.Name == "wood" ? d with { Burn = Flammability.Wood } : d)</c>.
    /// </summary>
    public static MaterialTable With(MaterialTable table, Func<MaterialDef, MaterialDef> change)
    {
        var copy = new MaterialTable();
        for (ushort id = 1; id < table.Count; id++) copy.Add(change(table[id]));
        return copy;
    }

    /// <summary>
    /// The default table with wood that burns, and with generic fuels added: <c>cloth</c> (thin
    /// walls as curtains, thin floors as carpets), <c>oil</c>, <c>coal</c>, and the <c>ash</c> they leave.
    /// </summary>
    public static MaterialTable CreateFlammable()
    {
        var t = With(MaterialTable.CreateDefault(), d => d.Name == "wood" ? d with { Burn = Flammability.Wood } : d);
        AddFuels(t);
        return t;
    }

    /// <summary>Adds cloth, oil, coal and ash to a table, leaving out names it has already.</summary>
    public static void AddFuels(MaterialTable t)
    {
        Add(new("cloth", MaterialKind.Solid, 0.55f, 0.12f, 0.14f) { Conductivity = 10, Burn = Flammability.Cloth });
        Add(new("oil", MaterialKind.Liquid, 0.20f, 0.15f, 0.08f) { Shallow = (0.38f, 0.30f, 0.14f), Burn = Flammability.Oil });
        Add(new("coal", MaterialKind.Granular, 0.11f, 0.11f, 0.12f, Repose: 170) { Burn = Flammability.Coal });
        Add(new("ash", MaterialKind.Granular, 0.45f, 0.44f, 0.43f, Repose: 90));

        void Add(MaterialDef def)
        {
            if (!t.TryId(def.Name, out _)) t.Add(def);
        }
    }
}
