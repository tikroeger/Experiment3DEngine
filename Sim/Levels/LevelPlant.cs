namespace Sim.Levels;

/// <summary>
/// Machines, boxes and pipes from the objects of a level: what <see cref="LevelEntities"/> does, and besides
/// <list type="bullet">
/// <item><c>stock=ore:20,coal:5</c> on a machine or box: the goods it holds at the beginning, and <c>damage=10</c>
/// what is broken about it. Which recipe it works by and whether it is on are its states <c>recipe=</c> and <c>on=</c>;</item>
/// <item><c>count=20</c> on goods that lie about makes a stack;</item>
/// <item>an object whose type is a kind of the networks (<c>object pipe 3,1,4 facing=e length=6</c>) is a run of that
/// kind: from the object's cell on, <c>length</c> pieces (1) the way it faces, or with <c>up=4</c> so many upwards. <c>sides=line</c> makes
/// the pieces of a run join only one another and what is at its ends; <c>closed=true</c> shuts the first one, a valve;</item>
/// <item>an object whose type is a kind of belt (<c>object belt 3,1,4 facing=e length=6</c>) is a run of it, the way it faces; <c>way=up</c> or
/// <c>down</c> makes slopes, <c>lift</c> or <c>drop</c> goes straight up or down; <c>splits=true</c> a splitter, with <c>filter=ore</c>, <c>filter.right=</c> and
/// <c>filter.left=</c>; <c>stock=plate:3</c> lies on the first pieces;</item>
/// <item><c>object site 3,1,4 facing=e what=press</c> is a plan people have to carry out, for the thing the <see cref="Builder"/> knows by that name,
/// with <c>player=2</c>, <c>priority=5</c>, what has been <c>brought=plate:3</c>, and <c>recipe=</c>, <c>on=</c> for the machine it will be;</item>
/// <item><c>object haul 5,1,4 good=coal keep=10 from=bunker to=boiler</c> is something for the <see cref="Crew"/> to carry, with <c>player=</c> and <c>priority=</c>:
/// <c>count=20</c> once, or <c>keep=10</c> so that there are always ten (0: as many as fit). <c>from</c> and <c>to</c> name a machine or box as rules do; without
/// <c>from</c> it is fetched wherever there is some, without <c>to</c> it is brought to the object's cell.</item>
/// </list>
/// All of it turns with a prefab. An object of another reader goes to the factories given to <see cref="Spawn"/>, also one that is
/// called like a kind of the networks but says its kind itself: <c>object pipe 3,1,4 kind=steam_pipe</c> is not a run of the kind "pipe".
/// </summary>
public static class LevelPlant
{
    private const string Stock = "stock", Damage = "damage";

    /// <summary>Builds what it knows of the objects of a level, in the order they are listed, hands the others to <paramref name="others"/> in their turn, and returns those nobody knows. Throws <see cref="InvalidOperationException"/>, naming the object, if one is impossible.</summary>
    public static List<LevelObject> Spawn(Simulation sim, Level level, Action<LevelObject, Entity>? made = null, LevelObjectFactories? others = null)
    {
        if (sim.World != level.World) throw new ArgumentException("The simulation is not one of the level's world", nameof(sim));
        var rest = new List<LevelObject>();
        var hauls = new List<LevelObject>(); // last, for they name things that may be listed after them
        int loads = level.World.LoadCount;
        using var telling = level.World.Telling();
        foreach (var obj in level.ObjectsToBuild())
        {
            if (level.World.LoadCount != loads) break;
            if (level.World.EntityDefs.TryGet(obj.Type, out _))
            {
                var entity = SpawnOne(sim, obj);
                if (entity.Alive) made?.Invoke(obj, entity);
            }
            else if (!obj.Data.ContainsKey("kind") && sim.NetworksIfAny is { } nets && nets.Catalog.TryKindId(obj.Type, out ushort kind)) Lay(nets, kind, obj);
            else if (sim.BeltsIfAny is { } belts && belts.KindOf(obj.Type) != null) LayBelt(belts, obj, level.World);
            else if (obj.Type == "site" && sim.BuildingIfAny is { } building) Plan(building, obj, level.World);
            else if (obj.Type == "haul" && sim.MachinesIfAny != null) hauls.Add(obj);
            else if (others?.TryBuild(level, obj) != true) rest.Add(obj);
        }
        if (level.World.LoadCount == loads) foreach (var obj in hauls) Haul(sim, obj);
        return rest;
    }

    private static void Haul(Simulation sim, LevelObject obj)
    {
        if (!sim.World.EntityDefs.TryGet(obj.Data.Text("good") ?? "", out var good) || !good.Carriable) throw new InvalidOperationException($"{obj}: good={obj.Data.Text("good")} should name goods");
        bool keep = obj.Data.Text("keep") != null;
        if (keep == (obj.Data.Text("count") != null)) throw new InvalidOperationException($"{obj}: it needs either count= or keep=");
        int count = Number(obj, keep ? "keep" : "count");
        if (count < (keep ? 0 : 1)) throw new InvalidOperationException($"{obj}: there has to be something to bring");
        var from = Place("from", HaulPlace.Anywhere);
        var to = Place("to", obj.Cell);
        if (from == to) throw new InvalidOperationException($"{obj}: from= and to= are the same");
        sim.Crew.Add(good, count, from, to, Number(obj, "priority"), Number(obj, "player"), keep);

        HaulPlace Place(string key, HaulPlace otherwise)
        {
            if (obj.Data.Text(key) is not { } name) return otherwise;
            var found = sim.Entities.All.Where(e => Scenarios.Scenario.HandleOf(e) == name && sim.Machines.Of(e) != null).Take(2).ToList();
            return found.Count == 1 ? found[0] : throw new InvalidOperationException($"{obj}: {key}={name} should be the name of one machine or box, and there {(found.Count == 0 ? "is none" : "are several")}");
        }
    }

    private static int Number(LevelObject obj, string key) => obj.Data.Text(key) is not { } text ? 0
        : int.TryParse(text, out int n) ? n : throw new InvalidOperationException($"{obj}: {key}={text} should be a whole number");

    private static Entity SpawnOne(Simulation sim, LevelObject obj)
    {
        var machine = sim.MachinesIfAny?.DefOf(obj.Type);
        if (machine == null) return LevelEntities.SpawnOne(sim.World, obj);
        var goods = new List<(EntityDef Good, int Count)>();
        foreach (string text in obj.Data.List(Stock))
        {
            if (!GoodsAmount.TryParse(text, out var amount) || !sim.World.EntityDefs.TryGet(amount.Good, out var good))
                throw new InvalidOperationException($"{obj}: '{text}' in stock= should be goods and a number, like ore:20");
            goods.Add((good, amount.Count));
        }
        string? damage = obj.Data.Text(Damage);
        int hurt = 0;
        if (damage != null && (!int.TryParse(damage, out hurt) || hurt < 0 || machine.HitPoints == 0 || (machine.FallsApart && hurt >= machine.HitPoints)))
            throw new InvalidOperationException($"{obj}: damage={damage} should be a number that a '{obj.Type}' can bear");

        var plain = new LevelObject(obj.Type, obj.Cell, obj.Facing, obj.Face, obj.Data.Where(p => p.Key is not (Stock or Damage))) { Line = obj.Line };
        string? wrong = null;
        var made = LevelEntities.SpawnOne(sim.World, plain);
        if (!made.Alive) return made;
        string recipe = made.Get(StateKeys.Recipe).AsText;
        if (recipe.Length > 0 && !machine.Recipes.Any(r => r.Name == recipe)) wrong = $"there is no recipe '{recipe}' (it has: {string.Join(", ", machine.Recipes.Select(r => r.Name))})";
        foreach (var (good, count) in goods)
        {
            if (wrong != null) break;
            int room = sim.Machines.RoomFor(made, good);
            if (room < count) wrong = room == 0 ? $"it does not take '{good.Name}'" : $"it has room for {room} of '{good.Name}', not {count}";
            else sim.Machines.Put(made, good, count);
        }
        if (wrong != null)
        {
            foreach (var (good, _) in goods) sim.Machines.Take(made, good, int.MaxValue);
            sim.Entities.Remove(made);
            throw new InvalidOperationException($"{obj}: {wrong}");
        }
        if (hurt > 0) sim.Machines.Hit(made, hurt);
        return made;
    }

    private static void Plan(Builder building, LevelObject obj, World world)
    {
        string what = obj.Data.Text("what") ?? "";
        if (building.DefOf(what) == null) throw new InvalidOperationException($"{obj}: what={what} should name something that can be built");
        if (obj.Facing is not (null or 0 or 90 or 180 or 270)) throw new InvalidOperationException($"{obj}: it needs facing=n, e, s or w");
        var state = new List<(string, EntityValue)>();
        if (obj.Data.Text(StateKeys.Recipe) is { } recipe) state.Add((StateKeys.Recipe, recipe));
        if (obj.Data.Text(StateKeys.On) != null) state.Add((StateKeys.On, obj.Data.Flag(StateKeys.On)));
        var check = building.Build(new BuildOrder(new BuildItem(what, obj.Cell, (obj.Facing ?? 0) / 90) { State = state })
        {
            AsPlan = true, Player = Number(obj, "player"), Priority = Number(obj, "priority"), Quiet = true,
        });
        if (!check.Ok) throw new InvalidOperationException($"{obj}: {check.First}");
        foreach (string text in obj.Data.List("brought"))
            if (!GoodsAmount.TryParse(text, out var amount) || !world.EntityDefs.TryGet(amount.Good, out var good) || building.Bring(check.Sites[0], good, amount.Count) != amount.Count)
            {
                building.Cancel(check.Sites[0]);
                throw new InvalidOperationException($"{obj}: '{text}' in brought= should be goods it needs, and no more than that, like plate:3");
            }
    }

    private static void LayBelt(BeltSim belts, LevelObject obj, World world)
    {
        if (obj.Facing is not (0 or 90 or 180 or 270)) throw new InvalidOperationException($"{obj}: a belt needs facing=n, e, s or w");
        int rotation = obj.Facing.Value / 90, length = 1;
        if (obj.Data.Text("length") is { } text && (!int.TryParse(text, out length) || length is < 1 or > 1024)) throw new InvalidOperationException($"{obj}: length={text} should be a number from 1 to 1024");
        var way = obj.Data.Text("way") switch
        {
            null => BeltWay.Ahead, "up" => BeltWay.Up, "down" => BeltWay.Down, "lift" => BeltWay.Lift, "drop" => BeltWay.Drop,
            var other => throw new InvalidOperationException($"{obj}: way={other} should be up, down, lift or drop, or be left out"),
        };
        bool splits = obj.Data.Flag("splits");
        if (splits && way != BeltWay.Ahead) throw new InvalidOperationException($"{obj}: only a flat belt can split");
        var step = (way is BeltWay.Lift or BeltWay.Drop ? default : Turning.Ahead(rotation)) + (way is BeltWay.Up or BeltWay.Lift ? Int3.Up : way is BeltWay.Down or BeltWay.Drop ? Int3.Down : default);
        var cells = new List<Int3>();
        for (var cell = obj.Cell; cells.Count < length; cell += step)
        {
            if (!belts.Add(cell, obj.Type, rotation, way, splits)) throw new InvalidOperationException($"{obj}: a piece of it does not fit at {CellText.Of(cell)}; the cell is solid or has one already");
            cells.Add(cell);
        }
        foreach (var (key, turn) in new[] { ("filter", 0), ("filter.right", 1), ("filter.left", 3) })
            if (obj.Data.Text(key) is { } filter)
            {
                if (!splits || !world.EntityDefs.TryGet(filter, out var good) || !good.Carriable) throw new InvalidOperationException($"{obj}: {key}={filter} should name goods, on a belt with splits=true");
                foreach (var cell in cells) belts.SetFilter(cell, turn, good);
            }
        int at = 0;
        foreach (string stock in obj.Data.List(Stock))
        {
            if (!GoodsAmount.TryParse(stock, out var amount) || !world.EntityDefs.TryGet(amount.Good, out var good)) throw new InvalidOperationException($"{obj}: '{stock}' in stock= should be goods and a number, like ore:2");
            for (int i = 0; i < amount.Count; i++)
                if (at >= cells.Count || !belts.Put(cells[at++], good)) throw new InvalidOperationException($"{obj}: stock= can have one thing for each piece of belt");
        }
    }

    private static void Lay(NetworkSim nets, ushort kind, LevelObject obj)
    {
        int length = Number("length"), up = Number("up");
        if (length > 0 && up > 0) throw new InvalidOperationException($"{obj}: length= is along the way it faces, up= is upwards; it needs one of them");
        if (length > 1 && obj.Facing is not (0 or 90 or 180 or 270)) throw new InvalidOperationException($"{obj}: a run needs facing=n, e, s or w");
        var step = up > 0 ? Int3.Up : Turning.Ahead((obj.Facing ?? 0) / 90);
        var sides = obj.Data.Text("sides") switch
        {
            null => NetworkSides.All,
            "line" => up > 0 ? NetworkSides.AlongY : step.X != 0 ? NetworkSides.AlongX : NetworkSides.AlongZ,
            var other => throw new InvalidOperationException($"{obj}: sides={other} should be sides=line, or be left out"),
        };
        var cell = obj.Cell;
        for (int i = 0; i < Math.Max(1, Math.Max(length, up)); i++, cell += step)
            if (!nets.AddSegment(cell, kind, sides))
                throw new InvalidOperationException($"{obj}: a piece of it does not fit at {CellText.Of(cell)}; the cell is solid or has one already");
        if (obj.Data.Flag("closed")) nets.SetClosed(obj.Cell, kind, true);

        int Number(string key) => obj.Data.Text(key) is not { } text ? 0
            : int.TryParse(text, out int n) && n is > 0 and <= 1024 ? n : throw new InvalidOperationException($"{obj}: {key}={text} should be a number from 1 to 1024");
    }
}
