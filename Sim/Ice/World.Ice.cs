namespace Sim;

public sealed partial class World
{
    /// <summary>
    /// Ice that is not a fill of its own: lids on liquid and sheets on the ground. Null as long
    /// as there is none, so that such a world costs nothing extra to query.
    /// </summary>
    public IceSim? Ice { get; internal set; }

    /// <summary>Loose fill at least this deep on ice gives a grip: sand strewn on a pavement, or snow.</summary>
    public const int GripDepth = 8;

    /// <summary>
    /// How slippery it is to stand with one's feet in a cell, 0 (not at all) to 100: the
    /// <see cref="MaterialDef.Slippery"/> of the ice in the cell or under it, unless sand or snow
    /// covers it. Navigation avoids such cells a little; whether somebody falls is the game's rule.
    /// </summary>
    public byte SlipperyAt(Int3 feet)
    {
        if (!Materials.AnySlippery) return 0;
        var (mat, amt) = GetFill(feet);
        if (amt > 0)
        {
            var def = Materials[mat];
            if (def.Slippery > 0) return def.Slippery;
            if (def.Kind == MaterialKind.Granular && amt >= GripDepth) return 0;
        }
        if (Ice is { } ice)
        {
            if (ice.SheetIn(feet, out ushort sheet) > 0) return Materials[sheet].Slippery;
            int lid = ice.LidIn(feet);
            if (lid > 0 && lid >= Math.Min((int)amt, IceSim.CarriesGrains)) return SlipperyWhenFrozen(mat);
        }
        if (HasFloorIn(feet)) return 0;
        var below = feet + Int3.Down;
        (mat, amt) = GetFill(below);
        if (amt == 0) return 0;
        if (Materials[mat].Slippery > 0) return Materials[mat].Slippery;
        return Ice?.LidIn(below) >= IceSim.CarriesGrains ? SlipperyWhenFrozen(mat) : (byte)0;
    }

    private byte SlipperyWhenFrozen(ushort liquid) =>
        Materials[liquid].Freeze is { } freeze && Materials.TryId(freeze.Into, out ushort ice) ? Materials[ice].Slippery : (byte)0;

    /// <summary>
    /// Can somebody with their feet in this cell walk on ice there: a lid on liquid, or a block
    /// of ice, thick enough to be walked on (half of <see cref="MaterialDef.Bears"/>)? On less than all of
    /// it one must not stay: see <see cref="IceSim.Cracking"/>.
    /// </summary>
    public bool IceCarries(Int3 feet) => IceUnder(feet, out _, out int thickness, out int bears) && thickness >= (bears + 1) / 2;

    /// <summary>
    /// The ice that somebody with their feet in a cell stands on, if it is ice that holds them
    /// up: its cell, its thickness in 1/255 m (two cells deep at most; <see cref="int.MaxValue"/> if it reaches the ground),
    /// and what one person needs.
    ///
    /// Where the liquid is shallow enough to stand in, the feet are in its cell and the ice is
    /// there; where it is deeper, one stands in the cell above.
    /// </summary>
    internal bool IceUnder(Int3 feet, out Int3 cell, out int thickness, out int bears)
    {
        cell = feet;
        thickness = 0;
        bears = 0;
        if (HasFloorIn(feet)) return false;
        var below = feet + Int3.Down;
        if (IsFullSolid(below)) return false;
        int own = IceIn(feet, out int amount, out bears, out int wade);
        if (own == 0 || amount > wade)
        {
            cell = below;
            own = IceIn(below, out amount, out bears, out wade);
            if (own == 0 || amount <= wade) return false;
        }
        thickness = own;
        if (own < amount) return true;
        // Ice through and through: what is under it counts too.
        if (OnFirmGround(cell)) thickness = int.MaxValue;
        else thickness += IceIn(cell + Int3.Down, out _, out _, out _);
        return true;
    }

    /// <summary>Does what is in a cell lie on the ground: a floor, a full block, or sand and snow that reach down to one?</summary>
    internal bool OnFirmGround(Int3 c)
    {
        for (int depth = 0; depth < 256; depth++)
        {
            if (HasFloorIn(c)) return true;
            c += Int3.Down;
            if (IsFullSolid(c)) return true;
            var (mat, amt) = GetFill(c);
            if (amt == 0 || Materials[mat] is not { Kind: MaterialKind.Granular, Rigid: false }) return false;
        }
        return false;
    }

    /// <summary>Units of ice in a cell that belong to its fill: all of a fill of ice, or the lid on a liquid.</summary>
    private int IceIn(Int3 c, out int amount, out int bears, out int wade)
    {
        var (mat, amt) = GetFill(c);
        amount = amt;
        bears = wade = 0;
        if (amt == 0) return 0;
        var def = Materials[mat];
        wade = def.WadeLimit;
        if (def.Rigid)
        {
            bears = def.Bears;
            return amt;
        }
        if (def.Freeze is not { } freeze || Ice is not { } ice || ice.LidIn(c) is not (> 0 and var lid)) return 0;
        bears = Materials.TryId(freeze.Into, out ushort id) ? Materials[id].Bears : 0;
        return lid;
    }
}
