namespace Sim;

/// <summary>
/// Material tables for games in which things burn and water freezes. The default table has
/// neither, so that no existing scene changes; a game opts in material by material, or starts
/// from <see cref="CreateFlammable"/> and <see cref="Freezing"/>.
/// </summary>
public static class MaterialTables
{
    /// <summary>
    /// A copy of a table with some definitions changed, in the same order, for example
    /// <c>MaterialTables.With(table, d => d.Name == "wood" ? d with { Burn = Flammability.Wood } : d)</c>.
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
    /// Water takes heat to boil here (<see cref="PhaseChange.LatentC"/>).
    /// </summary>
    public static MaterialTable CreateFlammable()
    {
        var t = With(MaterialTable.CreateDefault(), d => d.Name switch
        {
            "wood" => d with { Burn = Flammability.Wood },
            "water" => d with { Boil = d.Boil! with { LatentC = 150 } },
            _ => d,
        });
        AddFuels(t);
        return t;
    }

    /// <summary>
    /// A copy of a table in which <c>water</c> freezes below 0 °C into <c>ice</c>, which is
    /// added, and ice thaws above it (see <see cref="IceSim"/>).
    /// </summary>
    public static MaterialTable Freezing(MaterialTable table)
    {
        var t = With(table, d => d.Name == "water" ? d with { Freeze = new Freezing("ice") } : d);
        if (!t.TryId("ice", out _))
            t.Add(new("ice", MaterialKind.Granular, 0.70f, 0.84f, 0.93f, Repose: 255)
            {
                Shallow = (0.55f, 0.70f, 0.80f), WadeLimit = 140, Rigid = true, Floats = true, Slippery = 80, Bears = 60, Quenches = true,
            });
        return t;
    }

    /// <summary>
    /// Adds two gases that burn and explode to a table, leaving out names it has already:
    /// <c>fuelgas</c>, which rises (lamp gas, firedamp), and <c>vapour</c>, which lies on the ground (spirit, lamp oil).
    /// </summary>
    public static void AddFuelGases(MaterialTable t)
    {
        Add(new("fuelgas", MaterialKind.Gas, 0.80f, 0.78f, 0.55f) { Buoyancy = 40, GasFire = new GasFlammability(500) });
        Add(new("vapour", MaterialKind.Gas, 0.70f, 0.76f, 0.80f) { Buoyancy = -60, GasFire = new GasFlammability(250) { ExplodesFrom = 150, BlastPower = 25 } });

        void Add(MaterialDef def)
        {
            if (!t.TryId(def.Name, out _)) t.Add(def);
        }
    }

    /// <summary>Adds cloth, oil, coal and ash to a table, leaving out names it has already.</summary>
    public static void AddFuels(MaterialTable t)
    {
        Add(new("cloth", MaterialKind.Solid, 0.55f, 0.12f, 0.14f) { Conductivity = 10, Burn = Flammability.Cloth });
        Add(new("oil", MaterialKind.Liquid, 0.20f, 0.15f, 0.08f) { Shallow = (0.38f, 0.30f, 0.14f), Burn = Flammability.Oil });
        Add(new("coal", MaterialKind.Granular, 0.11f, 0.11f, 0.12f, Repose: 170) { Burn = Flammability.Coal });
        Add(new("ash", MaterialKind.Granular, 0.45f, 0.44f, 0.43f, Repose: 90) { Sifts = true });

        void Add(MaterialDef def)
        {
            if (!t.TryId(def.Name, out _)) t.Add(def);
        }
    }
}
