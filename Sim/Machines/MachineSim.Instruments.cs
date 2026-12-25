namespace Sim;

/// <summary>
/// State keys of gauges, regulators, handwheels and levers that stand in the world. They name things by the names rules use, so that a
/// level can write them, undoing brings them back, and what is copied together goes on belonging together. <see cref="MachineSim.Point"/> fills them in for a player.
/// </summary>
public static class InstrumentKeys
{
    /// <summary>The name of an entity, for rules and for these keys.</summary>
    public const string Name = Scenarios.Scenario.EntityNameKey;
    /// <summary>Of a regulator: the gauge it goes by.</summary>
    public const string Gauge = "gauge";
    /// <summary>Of a regulator, handwheel or lever: the machine or valve it sets.</summary>
    public const string Sets = PlantHands.Sets;
    /// <summary>Of a regulator: see <see cref="NetworkControl"/>.</summary>
    public const string Target = "target", Band = "band", Above = "above";

    internal static bool Matters(string key) => key is Name or Gauge or Sets or Target or Band or Above;
}

// Gauges and regulators as machines that stand somewhere, and pointing at things.
//
// A gauge reads the pipe, boiler or shaft in its own cell, or else the one in the cell it is turned to; a
// regulator goes by a gauge and sets a machine, both by name. What does the work are the gauges
// and controls of the networks: this only makes them, renames them and takes them away. It is done over (Wire) whenever a
// machine, a name or a pipe has changed or the game has hung up or taken away a gauge of its own, and changes nothing if all is as it should be; so it may be done once more after a load.
public sealed partial class MachineSim
{
    private bool _unwired = true;
    private int _gaugesSeen; // NetworkSim.GaugeRevision when it was last done

    private static bool IsInstrument(Machine m) => m.Type is { Def: { Reads: not null } or { Regulates: true } };

    private void Wire()
    {
        if (!_unwired) return;
        if (!_all.Exists(static m => IsInstrument(m))) { _unwired = false; return; }
        if (_networks().HasPendingState) return; // with the first step
        _unwired = false;
        WireGauges();
        foreach (var m in _all)
            if (m.Type?.Def.Regulates == true && m.Entity != null) WireRegulator(m);
        _gaugesSeen = _networks().GaugeRevision;
    }

    /// <summary>
    /// Hangs the gauges where they belong and gives them their names. First every one lets go of a name it no longer goes by, then they are handed
    /// out: who has the name it wants keeps it, the others get theirs in order of id, with the id behind it as long as it is taken. So nobody
    /// is left waiting for a name given up in the same go, and doing it again, as after a load, gives everybody the same.
    /// </summary>
    private void WireGauges()
    {
        var nets = _networks();
        var hung = new List<(Machine M, NetworkQuantity Quantity, NetworkGauge? Now, Int3 Cell, ushort Kind, string Wanted)>();
        foreach (var m in _all)
        {
            if (m.Type?.Def.Reads is not { } quantity || m.Entity == null) continue;
            var now = m.GaugeName.Length > 0 ? nets.FindGauge(m.GaugeName) : null;
            if (now != null && hung.Exists(h => h.Now == now)) now = null; // two of one gauge: only in a damaged file
            if (now == null) m.GaugeName = "";
            if (!m.Joined) { DropGauge(m); continue; }
            Int3 cell;
            ushort kind;
            if (Watched(m.Cell, m.Rotation, quantity) is var (there, what)) (cell, kind) = (there, what);
            else
            {
                if (now == null) continue;
                // Of a pipe that burst it shows nothing until the pipe is mended; moved away from it, it is without one.
                if (now.Cell != m.Cell && now.Cell != m.Cell + Turning.Ahead(m.Rotation)) { DropGauge(m); continue; }
                if (!nets.Catalog.TryKindId(now.Kind, out kind)) continue;
                cell = now.Cell;
            }
            string wanted = m.Entity.Get(InstrumentKeys.Name).AsText;
            hung.Add((m, quantity, now, cell, kind, wanted.Length > 0 ? wanted : $"{m.TypeName}_{m.Id}"));
        }

        var taken = new HashSet<string>(nets.Gauges.Select(g => g.Name));
        foreach (var h in hung)
            if (h.Now != null && h.Now.Name != h.Wanted) taken.Remove(h.Now.Name);
        foreach (var h in hung)
        {
            if (h.Now?.Name == h.Wanted) continue;
            string name = h.Wanted;
            while (!taken.Add(name)) name = $"{name}_{h.M.Id}";
            h.M.GaugeName = name;
        }
        // Those that are there first, so that a new one finds its name free.
        foreach (var h in hung)
            if (h.Now is { } now && (now.Name != h.M.GaugeName || now.Cell != h.Cell || now.Kind != nets.Catalog.Kinds[h.Kind].Name))
                nets.Regauge(now, h.M.GaugeName, h.Cell, h.Kind);
        foreach (var h in hung)
            if (h.Now == null) nets.AddGauge(h.M.GaugeName, h.Quantity, h.Cell, h.Kind);
    }

    private void DropGauge(Machine m)
    {
        if (m.GaugeName.Length > 0 && _networks().FindGauge(m.GaugeName) is { } gauge) _networks().RemoveGauge(gauge);
        m.GaugeName = "";
    }

    private void WireRegulator(Machine m)
    {
        var nets = _networks();
        var e = m.Entity!;
        var control = FindControl(m);
        var gauge = m.Joined ? nets.FindGauge(e.Get(InstrumentKeys.Gauge).AsText) : null;
        var node = m.Joined && e.Get(InstrumentKeys.Sets).AsText is { Length: > 0 } sets ? nets.FindNode(sets) : null;
        if (gauge == null || node == null || e.Get(InstrumentKeys.Target).Kind != EntityValueKind.Number)
        {
            if (control != null) nets.RemoveControl(control);
            m.ControlId = -1;
            return;
        }
        int target = Whole(InstrumentKeys.Target), band = Whole(InstrumentKeys.Band);
        if (control != null && (control.Gauge != gauge || control.Node != node))
        {
            nets.RemoveControl(control);
            control = null;
        }
        control ??= nets.AddControl(gauge, node, target);
        (control.Target, control.Band, control.OpensAbove, control.Enabled) = (target, band, e.Get(InstrumentKeys.Above).AsBool, m.SwitchedOn && !m.Broken);
        m.ControlId = control.Id;

        int Whole(string key) => (int)Math.Clamp(e.Get(key).AsNumber, -1e9, 1e9);
    }

    /// <summary>What an instrument that is gone leaves behind in the networks, taken away. The networks have to be loaded.</summary>
    private void Unwire(Machine m)
    {
        if (m.GaugeName.Length == 0 && m.ControlId < 0) return;
        _networks().LoadPendingState();
        DropGauge(m);
        if (FindControl(m) is { } control) _networks().RemoveControl(control);
        m.ControlId = -1;
    }

    internal NetworkControl? FindControl(Machine m)
    {
        if (m.ControlId < 0 || _networks().HasPendingState) return null;
        foreach (var c in _networks().Controls) if (c.Id == m.ControlId) return c;
        return null;
    }

    internal NetworkGauge? FindGauge(Machine m) => m.GaugeName.Length == 0 || _networks().HasPendingState ? null : _networks().FindGauge(m.GaugeName);

    /// <summary>The segment a gauge at a place, turned so, would read: in its own cell or in the one it is turned to. Null if there is none that has such a reading.</summary>
    internal (Int3 Cell, ushort Kind)? Watched(Int3 at, int rotation, NetworkQuantity quantity)
    {
        var nets = _networks();
        foreach (var cell in new[] { at, at + Turning.Ahead(rotation) })
            for (ushort kind = 0; kind < nets.Catalog.Kinds.Count; kind++)
                if (nets.Catalog.RootOf(kind) == kind && Has(nets.Catalog.Kinds[kind], quantity) && nets.TryGetSegment(cell, kind, out _)) return (cell, kind);
        return null;
    }

    private static bool Has(NetworkKindDef kind, NetworkQuantity quantity) => quantity switch
    {
        NetworkQuantity.Pressure => kind.Substance != null && !kind.IsFlue,
        NetworkQuantity.Temperature => kind.Substance != null,
        NetworkQuantity.Speed => kind.RatedSpeed > 0,
        NetworkQuantity.Level => kind.RatedSpeed == 0 && kind.VolumePerCell > 0 && !kind.IsFlue,
        NetworkQuantity.Strain => kind.Stands > 0,
        NetworkQuantity.Draught => kind.IsFlue,
        NetworkQuantity.Satisfied => kind.Substance == null && kind.RatedSpeed == 0,
        _ => true,
    };

    private static readonly string[] QuantityNames = Enum.GetNames<NetworkQuantity>().Select(n => n.ToLowerInvariant()).ToArray();
    internal static string NameOf(NetworkQuantity quantity) => QuantityNames[(int)quantity];

    private void ReadInstrument(Machine m)
    {
        if (m.Type!.Def.Reads is { } quantity)
        {
            bool reads = FindGauge(m) is { } gauge && _networks().Catalog.TryKindId(gauge.Kind, out ushort kind) && _networks().NetworkAt(gauge.Cell, kind) >= 0;
            SetStatus(m, reads ? MachineStatus.Runs : MachineStatus.Waits, reads ? "" : NameOf(quantity));
            return;
        }
        if (m.ControlId >= 0) { SetStatus(m, MachineStatus.Runs); return; }
        var e = m.Entity!;
        SetStatus(m, MachineStatus.Waits, _networks().FindGauge(e.Get(InstrumentKeys.Gauge).AsText) == null ? "gauge"
            : e.Get(InstrumentKeys.Sets).AsText is not { Length: > 0 } sets || _networks().FindNode(sets) == null ? "machine" : "target");
    }

    // ---- pointing ----

    /// <summary>There is nothing about the one that the other could be pointed at for.</summary>
    public static readonly Reason NoSuchLink = new("nothing to link");

    /// <summary>
    /// Whether <see cref="Point"/> would link two things: a regulator to a gauge or to a machine or valve, a handwheel or lever to a
    /// machine or valve. For the cursor of whoever is choosing.
    /// </summary>
    public Reason WhyNotPoint(Entity from, Entity at) => LinkOf(from, at) == null ? NoSuchLink : Reason.None;

    private string? LinkOf(Entity from, Entity at)
    {
        if (!from.Alive || !at.Alive || from == at || Of(at) is not { Type: { } type } to) return null;
        bool regulator = Of(from) is { Type.Def.Regulates: true };
        if (regulator && type.Def.Reads != null) return InstrumentKeys.Gauge;
        return (regulator || from.Def.Name is PlantHands.Handwheel or PlantHands.Lever) && type.OwnCycle && to.Joined ? InstrumentKeys.Sets : null;
    }

    /// <summary>
    /// Links two things as a player points at them, first the one and then the other: tells a regulator which gauge to go by and which machine or valve to
    /// set, a handwheel or lever what it turns. Something without a name gets one, like "steam_valve_2". A regulator
    /// that has no target yet holds what the gauge shows at this moment, if it shows anything; <see cref="Regulate"/> says otherwise.
    /// </summary>
    public Reason Point(Entity from, Entity at)
    {
        if (LinkOf(from, at) is not { } key) return NoSuchLink;
        _networks().LoadPendingState();
        var to = Of(at)!;
        _world.InOneGo(() =>
        {
            if (!Finds(at.Get(InstrumentKeys.Name).AsText)) at.Set(InstrumentKeys.Name, FreeName(at.Def.Name));
            from.Set(key, at.Get(InstrumentKeys.Name).AsText);
            if (key == InstrumentKeys.Gauge && from.Get(InstrumentKeys.Target).Kind == EntityValueKind.None && FindGauge(to) is { } gauge && _networks().Read(gauge) is > 0 and var shown)
            {
                from.Set(InstrumentKeys.Target, shown);
                from.Set(InstrumentKeys.Band, Math.Max(1, shown / 10));
            }
        });
        Refresh();
        return Reason.None;

        // Does its name lead to it, and not to an older one that is called the same?
        bool Finds(string name) => name.Length > 0 && (key == InstrumentKeys.Gauge ? _networks().FindGauge(name) is not { } g || g == FindGauge(to) : _networks().FindNode(name) is not { } n || n == to.Node);
    }

    /// <summary>What a regulator holds: shut from <paramref name="target"/> on, wide open <paramref name="band"/> below it, or with <paramref name="above"/> the other way round. The same as setting its state.</summary>
    public void Regulate(Entity regulator, int target, int band = 0, bool above = false)
    {
        if (Require(regulator).Def?.Regulates != true) throw new ArgumentException($"{regulator} is no regulator", nameof(regulator));
        _world.InOneGo(() =>
        {
            regulator.Set(InstrumentKeys.Target, target);
            regulator.Set(InstrumentKeys.Band, band);
            regulator.Set(InstrumentKeys.Above, above);
        });
    }

    /// <summary>The first of "valve_1", "valve_2" … that nothing is called.</summary>
    internal string FreeName(string stem, HashSet<string>? besides = null)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in _world.Entities.All)
            if (e.Get(InstrumentKeys.Name).AsText is { Length: > 0 } name) taken.Add(name);
        if (_networks() is { } nets)
        {
            foreach (var node in nets.Nodes) if (node.Name != null) taken.Add(node.Name);
            foreach (var gauge in nets.Gauges) taken.Add(gauge.Name);
        }
        int cut = stem.LastIndexOf('_');
        if (cut > 0 && cut < stem.Length - 1 && stem.AsSpan(cut + 1).IndexOfAnyExceptInRange('0', '9') < 0) stem = stem[..cut]; // the copy of valve_1 is valve_2
        for (int i = 1; ; i++)
            if ($"{stem}_{i}" is var free && !taken.Contains(free) && besides?.Contains(free) != true) return free;
    }
}
