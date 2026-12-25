using System.Text.RegularExpressions;
using Sim;
using Sim.Ai;
using Sim.Levels;

/// <summary>The parts of the foundation that <see cref="WholeWorld"/> can have.</summary>
[Flags]
public enum Parts
{
    None = 0, Snow = 1, Water = 2, Fire = 4, Gas = 8, Plant = 16, Belts = 32, Workers = 64, Guards = 128,
    Lamps = 256, Ghosts = 512, Traps = 1024, Lifts = 2048, Support = 4096, Dangers = 8192, All = 16383,
}

/// <summary>
/// One world of 128 × 128 × 32 with all parts of the foundation in it, each in an amount a game might have: a house of four floors with
/// doors, stairs and two lifts, a hall with three steam plants and six lines of belts and machines, a yard where 30 people haul, 20 guards on their rounds,
/// four ghosts, 40 lamps, traps, a boulder, a pond with a spring, a heap of sand, falling snow, a wooden house that burns down and a hut that gas
/// leaks into until it goes up. Four people walk about in it. The same each time.
/// </summary>
public sealed class WholeWorld
{
    public const int Size = 128, Ground = 8, HouseAt = 8, HouseSize = 48, Floors = 4, Storey = 4;
    private static readonly Int3 Hut = new(22, Ground, 82), Shed = new(98, Ground, 98);

    private const string PlantText = """
        box # -2,0,-5..17,0,6
        box c 0,1,0..0,1,0
        object pipe 0,2,0 kind=boiler to=1;2;0,1;2;1,0;2;1 put=water units=1000 celsius=150
        object pipe 3,2,0 kind=steam_pipe to=5;2;0
        object pipe 6,3,0 kind=wrapped_steam_pipe to=8;3;0
        object pipe 6,3,0 kind=wrapped_steam_pipe to=6;3;1,3;3;1,3;2;1
        object pipe 10,3,0 kind=water_pipe to=11;3;0 put=water units=30
        object pipe 13,3,0 kind=water_pipe put=water units=20
        object pipe 15,3,0 kind=water_pipe to=15;3;2,10;3;2,10;3;0 put=water units=200
        object pipe 7,2,0 kind=shaft to=7;2;-2
        object pipe 7,2,-2 kind=wire to=2;2;-2,2;2;1
        object pipe 7,2,-2 kind=wire to=12;2;-2,12;2;0,12;3;0
        object machine 0,1,0 type=firebox name=fire facing=s
        object machine 0,2,0 type=safety_valve name=safety
        object machine 2,2,0 type=steam_valve name=main open=0
        object machine 6,2,0 type=engine name=engine
        object machine 7,2,-2 type=generator name=generator
        object machine 9,3,0 type=condenser name=condenser
        object machine 12,3,0 type=electric_pump name=cooling priority=2
        object machine 14,3,0 type=cooling_tower name=tower
        object machine 2,2,1 type=electric_pump name=feed priority=2 facing=s
        object machine 9,2,-2 type=lamps name=lamps
        object gauge 0,2,0 name=boiler kind=boiler shows=pressure marks=400:steam_up,800:danger:safe_again
        object gauge 0,2,0 name=glass kind=boiler shows=level marks=300::low_water,750:high_water
        object control 0,1,0 gauge=boiler sets=fire target=700 band=150
        object control 0,1,0 gauge=glass sets=feed target=700 band=50
        """;

    public Simulation Game { get; }
    public Parts Parts { get; }
    private World W => Game.World;
    private readonly List<Agent> _party = new();
    private readonly List<(Int3 Start, Entity End)> _lines = new();
    private readonly List<(Entity Near, Entity Far)> _pairs = new();
    private Entity? _boulder;

    public WholeWorld(Parts parts)
    {
        Parts = parts;
        string text = $"level 1\nsize {Size} 32 {Size}\nambient 1\nlegend\n# = solid stone\nc = fill coal 250\nend\n";
        if (Has(Parts.Plant))
            for (int i = 0; i < 3; i++) text += Plant(i, PlantAt(i));
        var level = LevelReader.Read(text, new LevelReadOptions { Materials = Materials(), NewWorld = m => new World(m, Defs()) });
        BuildGround(level.World);
        BuildHouse(level.World);
        BuildHall(level.World);
        BuildShed(level.World);
        BuildHut(level.World);
        if (Has(Parts.Water)) BuildPond(level.World);
        Game = Start(level.World, parts);
        if (Has(Parts.Plant))
        {
            level.Build(LevelNetworks.Register(new LevelObjectFactories(), Game));
            for (int i = 0; i < 433 * Simulation.MaterialInterval; i++) Game.Step(); // until there is steam
            for (int i = 0; i < 3; i++) Game.Networks.FindNode($"p{i}_main")!.Opening = 1000;
        }
        if (Has(Parts.Belts)) AddLines();
        if (Has(Parts.Workers)) AddWorkers();
        if (Has(Parts.Lamps)) AddLamps();
        if (Has(Parts.Lifts)) AddLifts();
        for (int i = 0; i < 4; i++) _party.Add(Game.Spawn("p" + i, new(HouseAt + 3 + i, Ground, HouseAt + 26)));
        if (Has(Parts.Guards)) AddGuards();
        if (Has(Parts.Ghosts)) AddGhosts();
        if (Has(Parts.Traps)) AddTraps();
        if (Has(Parts.Water)) Game.Materials.WakeAll();
        level.World.TakeDirty();
    }

    /// <summary>Where the floor under a plant's firebox is.</summary>
    private static Int3 PlantAt(int number) => new(68 + 26 * (number % 2), Ground - 1, 15 + 14 * (number / 2));

    /// <summary>The text of a plant that stands somewhere, with names of its own.</summary>
    private static string Plant(int number, Int3 at)
    {
        string text = Regex.Replace(PlantText, @"(-?\d+)([,;])(-?\d+)[,;](-?\d+)", m => $"{int.Parse(m.Groups[1].Value) + at.X}{m.Groups[2]}{int.Parse(m.Groups[3].Value) + at.Y}{m.Groups[2]}{int.Parse(m.Groups[4].Value) + at.Z}");
        return Regex.Replace(text, "(name|gauge|sets)=", $"$1=p{number}_") + "\n";
    }

    private bool Has(Parts part) => (Parts & part) != 0;

    // ---- what a game defines at every start ----

    private static MaterialTable Materials()
    {
        var m = MaterialTables.Freezing(MaterialTables.CreateFlammable());
        MaterialTables.AddFuelGases(m);
        return m;
    }

    private static EntityDefTable Defs()
    {
        var t = EntityDefTable.CreateDefault();
        VerbDef[] take = { new(VerbNames.Take, 0.2, 1) }, verbs = { new(VerbNames.Load, 0.5, 1), new(VerbNames.Unload, 0.5, 1) };
        t.Add(new EntityDef("ore") { Carriable = true, Weight = 1, Stack = 20, Verbs = take });
        t.Add(new EntityDef("sheet") { Carriable = true, Weight = 1, Stack = 20, Verbs = take });
        t.Add(new EntityDef("box") { BlocksMovement = true, Weight = 400, Verbs = verbs });
        t.Add(new EntityDef("mill") { BlocksMovement = true, Weight = 400, Verbs = verbs });
        t.Add(new EntityDef("arm") { BlocksMovement = true, Weight = 400 });
        t.Add(new EntityDef("bulb") { LightRadius = 7, LightIntensity = 220 });
        t.Add(new EntityDef("boulder") { BlocksMovement = true, Weight = 1500, Rolls = new RollRules() });
        t.Add(new EntityDef("plate") { Senses = new SenseRules { Weight = 30 } });
        t.Add(new EntityDef("wire") { Senses = new SenseRules { Crossed = true } });
        t.Add(new EntityDef("dart") { Carriable = true, FaceMounted = true, Weight = 0.1, Flies = new FlightRules { Gravity = 0, SticksFrom = 10 } });
        return t;
    }

    private static Simulation Start(World world, Parts parts)
    {
        var sim = new Simulation(world) { WeatherArea = (0, 0, Size - 1, Size - 1, 31) };
        sim.Materials.Bounds = (0, 0, Size - 1, Size - 1);
        if ((parts & Parts.Plant) != 0)
        {
            PlantKit.AddTo(sim.Networks.Catalog);
            sim.Networks.Catalog.AddNode(new NetworkNodeDef("lamps", 16, NetworkPortDef.In("power", 1)));
        }
        if ((parts & (Parts.Belts | Parts.Workers)) != 0)
        {
            sim.Machines.Add(new MachineDef("box") { Slots = 4 });
            sim.Machines.Add(new MachineDef("arm") { Arm = new ArmDef(new(0, 0, 1), new(0, 0, -1)) { Count = 2, Seconds = 0.6 } });
            sim.Machines.Add(new MachineDef("mill") { Recipes = new Recipe[] { new("roll") { In = new GoodsAmount[] { new("ore", 1) }, Out = new GoodsYield[] { new("sheet", 1) }, Seconds = 0.8 } } });
            sim.Belts.AddKind(new BeltDef("belt"));
        }
        if ((parts & Parts.Support) != 0) _ = sim.Structure;
        if ((parts & Parts.Dangers) != 0)
        {
            sim.Falls.Enabled = true;
            sim.Hazards.Define("person", new HazardLimits());
            sim.Hazards.Everyone = "person";
        }
        return sim;
    }

    /// <summary>The same game, gone on with from a file.</summary>
    public static Simulation Load(byte[] file, Parts parts)
    {
        var sim = Start(new World(Materials(), Defs()), parts);
        if ((parts & (Parts.Guards | Parts.Ghosts)) != 0)
        {
            var npcs = sim.EnableNpcs(5);
            npcs.Register(Guard);
            npcs.Register(Ghost);
        }
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        return sim;
    }

    private static readonly NpcArchetype Guard = new() { Name = "guard", ShoutLoudness = 16, Behaviours = [new Patrol(), new Investigate(), new Pursue()] };
    private static readonly NpcArchetype Ghost = new() { Name = "ghost", Behaviours = [new Haunt { Radius = 20, Height = 8 }, new Stalk()] };

    // ---- the place ----

    private static void BuildGround(World w)
    {
        ushort stone = w.Materials.Id("stone"), grass = w.Materials.Id("grass");
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, Ground - 2, Size - 1), stone);
        w.SetSolidBox(new(0, Ground - 1, 0), new(Size - 1, Ground - 1, Size - 1), grass);
    }

    /// <summary>Rooms of 8 × 8 on each floor, doorways between all, a door in every third, stairs in two corners by turns.</summary>
    private static void BuildHouse(World w)
    {
        ushort brick = w.Materials.Id("brick"), wood = w.Materials.Id("wood"), stone = w.Materials.Id("stone");
        int end = HouseAt + HouseSize, doors = 0;
        for (int f = 0; f < Floors; f++)
        {
            int y0 = Ground + f * Storey;
            for (int line = 0; line <= HouseSize; line += 8)
            for (int i = 0; i < HouseSize; i++)
            {
                bool outer = line is 0 or HouseSize, way = i % 8 == 4 && (!outer || f == 0 && i == 20);
                for (int y = y0; y < y0 + Storey; y++)
                {
                    if (way && y < y0 + 2 || outer && f > 0 && i % 8 == 2 && y == y0 + 1) continue;
                    w.SetFace(new(HouseAt + line, y, HouseAt + i), Axis.X, brick);
                    w.SetFace(new(HouseAt + i, y, HouseAt + line), Axis.Z, brick);
                }
                if (!way || ++doors % 3 != 0) continue;
                var door = w.Entities.Create("door");
                w.Entities.PlaceOnFace(door, doors % 2 == 0 ? new(HouseAt + line, y0, HouseAt + i) : new(HouseAt + i, y0, HouseAt + line), doors % 2 == 0 ? Axis.X : Axis.Z);
            }
            for (int x = HouseAt; x < end; x++)
            for (int z = HouseAt; z < end; z++) w.SetFace(new(x, y0 + Storey, z), Axis.Y, wood);
        }
        for (int f = 0; f + 1 < Floors; f++)
        for (int s = 0; s < 8; s++)
        for (int side = 0; side < 2; side++)
        {
            int y0 = Ground + f * Storey, x = side == 0 ? HouseAt + s : end - 1 - s, z = (side == 0 ? HouseAt : end - 8) + (f % 2 == 0 ? 1 : 6), y = y0 + s / 2;
            if (s / 2 > 0) w.SetSolidBox(new(x, y0, z), new(x, y - 1, z), stone);
            w.SetSolid(new(x, y, z), stone, s % 2 == 0 ? CellShape.Slab : CellShape.Full);
            w.SetFace(new(x, y0 + Storey, z), Axis.Y, 0);
        }
    }

    /// <summary>A hall for the works, open to the yard.</summary>
    private static void BuildHall(World w)
    {
        ushort brick = w.Materials.Id("brick"), wood = w.Materials.Id("wood");
        for (int i = 62; i < 122; i++)
        for (int y = Ground; y < Ground + 8; y++)
        {
            w.SetSolid(new(i, y, 6), brick);
            if (i % 10 is not (4 or 5) || y > Ground + 3) w.SetSolid(new(i, y, 56), brick);
            if (i < 112) { w.SetSolid(new(62, y, i - 56), brick); w.SetSolid(new(121, y, i - 56), brick); }
        }
        w.SetSolidBox(new(62, Ground + 8, 6), new(121, Ground + 8, 56), wood);
        for (int x = 71; x < 121; x += 10) w.SetSolidBox(new(x, Ground, 38), new(x, Ground + 7, 38), brick); // pillars
    }

    /// <summary>Two storeys of wood, as in the measurement of fire alone.</summary>
    private static void BuildShed(World w)
    {
        ushort wood = w.Materials.Id("wood"), cloth = w.Materials.Id("cloth");
        const int size = 12;
        var (o, p) = (Shed.X, Shed.Z);
        for (int storey = 0; storey < 2; storey++)
        {
            int y0 = Ground + storey * 3;
            for (int y = y0; y < y0 + 3; y++)
            for (int i = 0; i < size; i++)
            {
                bool opening = y == y0 + 1 && i % 4 == 2 || storey == 0 && i == 5 && y < y0 + 2;
                if (!opening) { w.SetFace(new(o + i, y, p), Axis.Z, wood); w.SetFace(new(o + i, y, p + size), Axis.Z, wood); }
                w.SetFace(new(o, y, p + i), Axis.X, wood);
                w.SetFace(new(o + size, y, p + i), Axis.X, wood);
                if (i is not (2 or 3)) w.SetFace(new(o + i, y, p + 6), Axis.Z, y == y0 + 2 ? wood : cloth);
            }
            for (int x = 0; x < size; x++)
            for (int z = 0; z < size; z++)
                if (storey == 1 || x > 1 || z > 3) w.SetFace(new(o + x, y0 + 3, p + z), Axis.Y, wood);
        }
    }

    /// <summary>10 × 10 × 5 inside, of brick, with a doorway.</summary>
    private static void BuildHut(World w)
    {
        ushort brick = w.Materials.Id("brick");
        w.SetSolidBox(Hut + new Int3(-1, 0, -1), Hut + new Int3(10, 5, 10), brick);
        w.SetSolidBox(Hut, Hut + new Int3(9, 4, 9), 0);
        w.SetSolidBox(Hut + new Int3(4, 0, 10), Hut + new Int3(4, 1, 10), 0);
    }

    private static void BuildPond(World w)
    {
        ushort water = w.Materials.Id("water"), stone = w.Materials.Id("stone");
        for (int x = 64; x < 88; x++)
        for (int z = 100; z < 124; z++)
        {
            w.SetSolid(new(x, Ground - 1, z), 0);
            w.SetSolid(new(x, Ground - 2, z), 0);
            w.SetFill(new(x, Ground - 2, z), water, 255);
            w.SetFill(new(x, Ground - 1, z), water, 180);
        }
        for (int s = 0; s < 5; s++) w.SetSolidBox(new(72 - s, Ground, 90 - s), new(78 + s, Ground + 4 - s, 92 + s), stone); // a rock the spring comes out of
    }

    // ---- those and what is in it ----

    private void AddLines()
    {
        for (int i = 0; i < 6; i++)
        {
            int z = 40 + 2 * i;
            for (int x = 66; x < 86; x++) Game.Belts.Add(new(x, Ground, z), "belt", 1);
            Put("arm", new(86, Ground, z), 1);
            Put("mill", new(87, Ground, z));
            Put("arm", new(88, Ground, z), 1);
            for (int x = 89; x < 114; x++) Game.Belts.Add(new(x, Ground, z), "belt", 1);
            Put("arm", new(114, Ground, z), 1);
            _lines.Add((new(66, Ground, z), Put("box", new(115, Ground, z))));
        }
    }

    private Entity Put(string type, Int3 cell, int rotation = 0) => W.Entities.Spawn(type, cell, rotation) ?? throw new InvalidOperationException($"no room for a {type} at {cell}");

    /// <summary>50 pairs of boxes, one asking for what the other has.</summary>
    private void AddWorkers()
    {
        var ore = W.EntityDefs["ore"];
        for (int i = 0; i < 50; i++)
        {
            var near = Put("box", new(60 + i % 25 * 2, Ground, 60 + i / 25 * 3));
            var far = Put("box", new(12 + i * 7 % 25 * 2, Ground, 62 + i / 25 * 5));
            Game.Machines.Put(near, ore, 60);
            Game.Crew.Add(ore, 20, near, far, keep: true);
            _pairs.Add((near, far));
        }
        for (int i = 0; i < 30; i++) Game.Crew.Enlist(Game.Spawn("w" + i, new(20 + 3 * i, Ground, 70)));
    }

    private void AddLamps()
    {
        Game.Lights.Ambient = 40;
        for (int i = 0; i < 40; i++)
        {
            var lamp = Put("bulb", new(HouseAt + 6 + i % 5 * 8, Ground + i / 10 * Storey, HouseAt + 3 + i % 10 / 5 * 24));
            if (i % 3 == 0) Game.LightPlays.Play(lamp, "flicker", 7 * i);
        }
    }

    private void AddLifts()
    {
        ushort wood = W.Materials.Id("wood");
        for (int i = 0; i < 2; i++)
        {
            var at = new Int3(HouseAt + 18 + 16 * i, Ground, HouseAt + 34);
            for (int f = 1; f < Floors; f++)
            for (int x = 0; x < 2; x++)
            for (int z = 0; z < 2; z++) W.SetFace(at + new Int3(x, f * Storey, z), Axis.Y, 0);
            var points = Enumerable.Range(0, Floors).Select(f => new MoverPoint(at + new Int3(0, f * Storey, 0), "f" + f, 90)).ToArray();
            if (Game.Movers.Add(new MoverSpec("lift" + i, MoverBody.Platform(2, 2, wood), points) { Schedule = MoverSchedule.BackAndForth }) == null) throw new InvalidOperationException("no room for a lift");
        }
    }

    private void AddGuards()
    {
        var npcs = Game.EnableNpcs(5);
        int team = Game.Factions.Define("guards");
        Game.Factions.Set(team, 0, Relation.Hostile);
        for (int i = 0; i < 20; i++)
        {
            int n = i;
            bool inside = i < 14;
            int y = inside ? Ground + i % Floors * Storey : Ground;
            Int3 At(int k) => inside ? new(HouseAt + 4 + (n * 3 + k * 2) % 6 * 8, y, HouseAt + 4 + (n + k * (k + 1) / 2) % 6 * 8) : new(10 + (n * 31 + k * 37) % 108, y, 58 + (k + n) % 2 * 18);
            var guard = Game.Spawn("g" + i, At(0));
            guard.Team = team;
            npcs.Add(guard, Guard, new NpcParameters { Waypoints = Enumerable.Range(0, 4).Select(k => new Waypoint(At(k), 1)).ToArray() });
        }
    }

    private void AddGhosts()
    {
        var npcs = Game.EnableNpcs(5);
        for (int i = 0; i < 4; i++)
        {
            var ghost = Game.Spawn("ghost" + i, new(HouseAt + 10 + 8 * i, Ground, HouseAt + 13));
            ghost.Team = 9;
            Game.Spirits.SetBody(ghost, new AgentBody { Walls = true, Floors = true, Things = true, Floats = true, Traceless = true });
            npcs.Add(ghost, Ghost, new NpcParameters { Centre = new(HouseAt + 24, Ground, HouseAt + 24) });
            Game.Sight.Watch(new("sees" + i, Viewers.Team(0), ghost));
        }
        for (int i = 0; i < 16; i++) Game.Sight.Watch(new("place" + i, Viewers.Team(0), new Int3(HouseAt + 4 + i % 4 * 8, Ground + i / 4 * Storey, HouseAt + 12)));
    }

    private void Trap(string text) => Game.Traps.Add(TrapText.ReadTrap(text + "\nend", default));

    private void AddTraps()
    {
        for (int i = 0; i < 12; i++)
        {
            var at = new Int3(HouseAt + 4 + i % 6 * 8, Ground + i / 6 * Storey, HouseAt + 28);
            Put(i % 2 == 0 ? "plate" : "wire", at).Set("name", "t" + i);
            Trap($"trap t{i} when=t{i} reset=4s hidden=true notice=2\nshoot dart {at.X},{at.Y + 1},{at.Z - 3} dir=s speed=15");
        }
        Trap($"trap blades every=2s area=60,{Ground},70..61,{Ground},71\nstrike 60,{Ground},70..61,{Ground},71 strength=1 for=0.5s");
        Trap($"trap sand every=20s\npour sand 40,{Ground + 12},100..42,{Ground + 12},102 amount=60 for=5s");
        _boulder = Put("boulder", new(30, Ground, 74));
    }

    // ---- what goes on, tick by tick ----

    /// <summary>What the game itself does before a tick.</summary>
    public void Before(int tick)
    {
        bool world = tick % Simulation.MaterialInterval == 0;
        if (Has(Parts.Snow) && tick == 0) Game.Weather.Add(new Precipitation("snow") { Rate = 60 });
        if (Has(Parts.Water) && world) Game.Materials.Deposit(75, 91, 31, W.Materials.Id("water"), 40);
        if (Has(Parts.Water) && world && tick < 1200) Game.Materials.Deposit(100, 80, 31, W.Materials.Id("sand"), 60);
        if (Has(Parts.Fire) && tick == 60) Game.Fire.Ignite(FireTarget.Face(new Int3(Shed.X + 4, Ground, Shed.Z + 6), Axis.Z));
        if (Has(Parts.Gas) && world && tick < 1500) W.SetGas(Hut + new Int3(5, 0, 5), W.Materials.Id("fuelgas"), 255);
        if (Has(Parts.Gas) && tick == 1800) Game.GasFire.Ignite(Hut + new Int3(5, 3, 5));
        if (Has(Parts.Support) && tick == 2400) Game.Structure.QueueExplosion(new(HouseAt + 40, Ground + 1, HouseAt + 40), 4, 400);
        if (Has(Parts.Plant) && tick % 300 == 0) // somebody shovels: a little coal in, and the ash and what has slid out away
            for (int i = 0; i < 3; i++)
            {
                var fire = PlantAt(i) + Int3.Up;
                for (int z = -1; z <= 1; z++)
                for (int x = -1; x <= 1; x++)
                    if ((x, z) != (0, 0)) W.SetFill(fire + new Int3(x, 0, z), 0, 0);
                if (W.GetFill(fire).Amt < 40) W.SetFill(fire, W.Materials.Id("coal"), 60);
            }
        if (Has(Parts.Workers) && world) // what was hauled is used up, and there is more to haul
        {
            var (near, far) = _pairs[tick / Simulation.MaterialInterval % _pairs.Count];
            Game.Machines.Put(near, W.EntityDefs["ore"], Game.Machines.Take(far, W.EntityDefs["ore"], 20));
        }
        if (Has(Parts.Belts) && world)
            foreach (var (start, end) in _lines)
            {
                if (tick % 18 == 0) Game.Belts.Put(start, W.EntityDefs["ore"]);
                if (tick % 1200 == 0) Game.Machines.Take(end, W.EntityDefs["sheet"], 80); // a cart comes for them
            }
        if (_boulder is { Alive: true } && tick % 600 == 300) Game.Rolling.Push(_boulder, new(tick % 1200 == 300 ? 1 : -1, 0, 0), 5000);
        for (int i = 0; i < _party.Count; i++)
            if ((tick + 53 * i) % 420 == 0)
            {
                int n = tick / 420 + i;
                Game.OrderMove(_party[i], new(HouseAt + 4 + n * 3 % 6 * 8, Ground + n * 3 % Floors * Storey, HouseAt + 4 + (n * 2 + i) % 6 * 8));
            }
    }
}
