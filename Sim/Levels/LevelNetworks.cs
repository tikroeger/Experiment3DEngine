using System.Globalization;

namespace Sim.Levels;

/// <summary>
/// Pipes, machines, gauges and controls from the objects of a level. The names of kinds and
/// machines are those of the catalog of <see cref="Simulation.Networks"/>, which is to be filled first.
/// <list type="bullet">
/// <item><c>object pipe 3,1,4 kind=steam_pipe to=9;1;4,9;1;8</c>: segments from the cell to
/// each cell of the list in turn, every stretch along one axis. (Semicolons inside a cell, commas between them.) Without <c>to</c> one segment. In a
/// prefab, which may be put anywhere and turned, <c>facing=n run=f4,r2,u1</c> says the same as steps: forward, back, left, right, up, down. A segment of the kind that is there already stays. With <c>sides=run</c> the pieces join only one another, so that the run can be led past other pipes; machines take from it as from any. <c>put=water units=400 celsius=60</c> fills something in.</item>
/// <item><c>object machine 5,1,4 type=engine name=e1 facing=e open=250 throttle=2 priority=1 off=true</c></item>
/// <item><c>object gauge 3,1,4 name=p1 kind=steam_pipe shows=pressure marks=800:high:normal,1000:danger</c>:
/// each mark a reading, the event at reaching it, and the one at falling below again. <c>shows</c> is a <see cref="NetworkQuantity"/>.</item>
/// <item><c>object control 0,0,0 gauge=n1 sets=e1 target=310 band=30 above=true</c>: see
/// <see cref="NetworkSim.AddControl"/>. Its cell means nothing. Gauge and machine have to be listed before it.</item>
/// </list>
/// </summary>
public static class LevelNetworks
{
    public const string Pipe = "pipe", Machine = "machine", Gauge = "gauge", Control = "control";

    /// <summary>Registers the four object types. What an object says wrong is an <see cref="InvalidOperationException"/> that names it.</summary>
    public static LevelObjectFactories Register(LevelObjectFactories factories, Simulation sim) => factories
        .Register(Pipe, (_, o) => BuildPipe(sim.Networks, o))
        .Register(Machine, (_, o) => BuildMachine(sim.Networks, o))
        .Register(Gauge, (_, o) => BuildGauge(sim.Networks, o))
        .Register(Control, (_, o) => BuildControl(sim.Networks, o));

    private static void BuildPipe(NetworkSim net, LevelObject o)
    {
        Only(o, "kind", "to", "run", "sides", "put", "units", "celsius");
        ushort kind = Kind(net, o);
        // Everything is checked before the first segment is laid.
        var cells = new List<Int3> { o.Cell };
        foreach (string part in o.Data.List("to"))
        {
            var from = cells[^1];
            var to = Cell(o, part);
            var way = to - from;
            if ((way.X != 0 ? 1 : 0) + (way.Y != 0 ? 1 : 0) + (way.Z != 0 ? 1 : 0) != 1) throw Wrong(o, $"to={part} is not straight along one axis from {CellText.Of(from)}");
            int length = Math.Abs(way.X) + Math.Abs(way.Y) + Math.Abs(way.Z);
            if (length > 10_000) throw Wrong(o, $"to={part} is too far away");
            var step = new Int3(Math.Sign(way.X), Math.Sign(way.Y), Math.Sign(way.Z));
            for (int i = 0; i < length; i++) cells.Add(cells[^1] + step);
        }
        foreach (string part in o.Data.List("run"))
        {
            if (o.Facing is not { } facing || facing % 90 != 0) throw Wrong(o, "run= goes by facing=, by quarter turns");
            var step = (part.Length > 0 ? part[0] : ' ') switch
            {
                'f' => new Int3(0, 0, -1), 'b' => new Int3(0, 0, 1), 'l' => new Int3(-1, 0, 0), 'r' => new Int3(1, 0, 0), 'u' => new Int3(0, 1, 0), 'd' => new Int3(0, -1, 0),
                _ => default,
            };
            if (step == default || !Whole(part[1..], out int length) || length is < 1 or > 10_000) throw Wrong(o, $"'{part}' in run= should be f, b, l, r, u or d and a number, as in f4");
            step = NetworkNodeDef.Turn(step, facing / 90);
            for (int i = 0; i < length; i++) cells.Add(cells[^1] + step);
        }
        string? put = o.Data.Text("put");
        int units = Number(o, "units", 0);
        if (put != null && units <= 0) throw Wrong(o, "put= needs units=");
        if (put != null && !net.Catalog.HasMedium(put)) throw Wrong(o, $"there is no medium '{put}'");
        if (o.Data.Text("sides") is not (null or "run")) throw Wrong(o, $"sides={o.Data.Text("sides")} should be sides=run, or be left out");
        var sides = new Dictionary<Int3, NetworkSides>();
        if (o.Data.ContainsKey("sides"))
            for (int i = 1; i < cells.Count; i++)
            {
                var way = cells[i] - cells[i - 1];
                var (on, back) = way.X != 0 ? (NetworkSides.XPos, NetworkSides.XNeg) : way.Y != 0 ? (NetworkSides.YPos, NetworkSides.YNeg) : (NetworkSides.ZPos, NetworkSides.ZNeg);
                if (way.X + way.Y + way.Z < 0) (on, back) = (back, on);
                sides[cells[i - 1]] = sides.GetValueOrDefault(cells[i - 1]) | on;
                sides[cells[i]] = sides.GetValueOrDefault(cells[i]) | back;
            }
        foreach (var cell in cells)
            if (net.NetworkAt(cell, kind) < 0 && !net.AddSegment(cell, kind, sides.TryGetValue(cell, out var only) ? only : NetworkSides.All)) throw Wrong(o, $"no '{o.Data.Text("kind")}' can be laid in {CellText.Of(cell)}");
        if (put != null && net.Put(o.Cell, kind, put, units, o.Data.ContainsKey("celsius") ? Number(o, "celsius", 0) : null) is var went && went < units)
            throw Wrong(o, $"only {went} of {units} units of '{put}' go in: for more there is no room, or it would not stand the pressure");
    }

    private static void BuildMachine(NetworkSim net, LevelObject o)
    {
        Only(o, "type", "name", "open", "throttle", "priority", "off");
        string type = o.Data.Text("type") ?? throw Wrong(o, "a machine needs type=");
        if (!net.Catalog.TryNode(type, out var def)) throw Wrong(o, $"there is no machine '{type}'");
        int facing = o.Facing ?? 0;
        if (facing % 90 != 0) throw Wrong(o, "a machine turns by quarter turns only");
        string? name = o.Data.Text("name");
        if (name != null && net.FindNode(name) != null) throw Wrong(o, $"there is already a machine named '{name}'");
        int open = Number(o, "open", NetworkNode.Wide), throttle = Number(o, "throttle", def!.MaxCycles), priority = Number(o, "priority", def.Priority);
        var node = net.AddNode(net.Catalog.Turned(def, facing / 90), o.Cell);
        node.Name = name;
        node.Opening = open;
        node.Throttle = throttle;
        node.Enabled = !o.Data.Flag("off");
        if (priority != node.Priority) net.SetPriority(node, priority);
    }

    private static void BuildGauge(NetworkSim net, LevelObject o)
    {
        Only(o, "name", "kind", "shows", "marks");
        ushort kind = Kind(net, o);
        string name = o.Data.Text("name") is { Length: > 0 } n ? n : throw Wrong(o, "a gauge needs name=");
        if (net.FindGauge(name) != null) throw Wrong(o, $"there is already a gauge '{name}'");
        string shows = o.Data.Text("shows") ?? "pressure";
        if (!shows.All(char.IsAsciiLetter) || !Enum.TryParse<NetworkQuantity>(shows, ignoreCase: true, out var quantity))
            throw Wrong(o, $"shows={shows} should be one of {string.Join(", ", Enum.GetNames<NetworkQuantity>()).ToLowerInvariant()}");
        var marks = new List<NetworkMark>();
        foreach (string part in o.Data.List("marks"))
        {
            var fields = part.Split(':');
            if (fields.Length > 3 || !Whole(fields[0], out int at)) throw Wrong(o, $"the mark '{part}' should read reading:event:event");
            marks.Add(new(at, Field(1), Field(2)));
            string? Field(int i) => fields.Length > i && fields[i].Length > 0 ? fields[i] : null;
        }
        net.AddGauge(name, quantity, o.Cell, kind, marks.ToArray());
    }

    private static void BuildControl(NetworkSim net, LevelObject o)
    {
        Only(o, "gauge", "sets", "target", "band", "above");
        string gauge = o.Data.Text("gauge") ?? throw Wrong(o, "a control needs gauge="), sets = o.Data.Text("sets") ?? throw Wrong(o, "a control needs sets=");
        if (!o.Data.ContainsKey("target")) throw Wrong(o, "a control needs target=");
        net.AddControl(net.FindGauge(gauge) ?? throw Wrong(o, $"there is no gauge '{gauge}' before it"),
            net.FindNode(sets) ?? throw Wrong(o, $"there is no machine '{sets}' before it"),
            Number(o, "target", 0), Number(o, "band", 0), o.Data.Flag("above"));
    }

    private static ushort Kind(NetworkSim net, LevelObject o)
    {
        string name = o.Data.Text("kind") ?? throw Wrong(o, $"a {o.Type} needs kind=");
        return net.Catalog.TryKindId(name, out ushort kind) ? kind : throw Wrong(o, $"there is no kind '{name}' of pipe, shaft or wire");
    }

    private static Int3 Cell(LevelObject o, string text)
    {
        var parts = text.Split(';');
        return parts.Length == 3 && Whole(parts[0], out int x) && Whole(parts[1], out int y) && Whole(parts[2], out int z)
            ? new Int3(x, y, z) : throw Wrong(o, $"'{text}' is no cell; write x;y;z, several with commas between them");
    }

    private static int Number(LevelObject o, string key, int otherwise) =>
        o.Data.Text(key) is not { } text ? otherwise : Whole(text, out int n) ? n : throw Wrong(o, $"{key}={text} should be a whole number");

    private static bool Whole(string text, out int n) => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n);

    private static void Only(LevelObject o, params ReadOnlySpan<string> keys)
    {
        foreach (string key in o.Data.Keys)
            if (!keys.Contains(key)) throw Wrong(o, $"a {o.Type} has no {key}=; it knows {string.Join(", ", keys.ToArray())}");
    }

    private static InvalidOperationException Wrong(LevelObject o, string what) => new($"{o}: {what}");
}
