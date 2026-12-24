using Sim;
using Sim.Levels;
using static Sim.Tests.LevelSupport;

namespace Sim.Tests;

/// <summary>The ready-made factory that turns level objects into entities.</summary>
public class LevelEntityTests
{
    /// <summary>The entity types the museum level names, as the heist defines them.</summary>
    private static EntityDefTable MuseumDefs()
    {
        var t = EntityDefTable.CreateDefault();
        t.Add(t["door"] with { Name = "heist.door" });
        t.Add(new EntityDef("heist.case") { BlocksMovement = true, Openable = true, Slots = 1, Capacity = 20 });
        t.Add(new EntityDef("heist.desk") { BlocksMovement = true, Slots = 4, Capacity = 10 });
        t.Add(new EntityDef("heist.artefact") { Carriable = true, Weight = 12 });
        t.Add(new EntityDef("heist.lamp")
        {
            FaceMounted = true, LightRadius = 10, LightIntensity = 230,
            InitialState = new Dictionary<string, EntityValue> { [StateKeys.On] = true },
        });
        t.Add(new EntityDef("heist.switch") { FaceMounted = true, InitialState = new Dictionary<string, EntityValue> { [StateKeys.On] = true } });
        return t;
    }

    private static Level Museum() =>
        LoadFile("heist-museum.level", new LevelReadOptions { NewWorld = materials => new World(materials, MuseumDefs()) });

    [Fact]
    public void TheMuseumsObjectsBecomeTheEntitiesTheHeistSpawnsInCode()
    {
        var level = Museum();
        var made = new List<(LevelObject From, Entity Entity)>();
        var rest = LevelEntities.Spawn(level, (o, e) => made.Add((o, e)));
        var store = level.World.Entities;

        Assert.Empty(rest);
        Assert.Equal(level.Objects.Count, made.Count);
        Entity Tagged(string tag) => store.All.Single(e => e.Get("tag").AsText == tag);

        // Doors hang in the opening, on the faces the code names, two cells high.
        var vault = Tagged("door.vault");
        Assert.Equal((EntityPlacement.Face, new Int3(17, 4, 22), Axis.X, FaceSide.Both), (vault.Placement, vault.Cell, vault.Axis, vault.Side));
        Assert.True(vault.IsLocked);
        Assert.Equal("vault", vault.Get(StateKeys.Key).AsText);
        Assert.Equal(EntityValueKind.Bool, vault.Get(StateKeys.Locked).Kind);
        Assert.Same(vault, Assert.Single(store.OnFace(new Int3(17, 5, 22), Axis.X)));
        var service = Tagged("door.service");
        Assert.Equal((new Int3(19, 1, 6), Axis.Z), (service.Cell, service.Axis));
        Assert.False(service.IsLocked);
        Assert.True(store.FaceBlocksMovement(new Int3(19, 1, 6), Axis.Z));
        var guard = Tagged("door.guard");
        Assert.Equal((new Int3(23, 1, 9), Axis.X), (guard.Cell, guard.Axis));

        // Windows sit in their gaps too.
        var windows = store.All.Where(e => e.Def.Name == "window").ToList();
        Assert.Equal(5, windows.Count);
        Assert.Contains(windows, e => e.Cell == new Int3(10, 2, 24) && e.Axis == Axis.Z && e.Side == FaceSide.Both);
        Assert.Contains(windows, e => e.Cell == new Int3(34, 5, 18) && e.Axis == Axis.X);

        // Lamps hang under the floor above; switches are on the wall of the cell they are listed in.
        var lamps = store.All.Where(e => e.Def.Name == "heist.lamp").ToList();
        Assert.Equal(5, lamps.Count);
        Assert.All(lamps, l => Assert.Equal((Axis.Y, FaceSide.Negative, true), (l.Axis, l.Side, l.IsOn)));
        Assert.Contains(lamps, l => l.Cell == new Int3(19, 4, 9) && l.Get("circuit").AsText == "hall");
        Assert.Contains(lamps, l => l.Cell == new Int3(12, 7, 20) && l.Get("circuit").AsText == "vault");
        var hallSwitch = Tagged("switch.hall");
        Assert.Equal((new Int3(17, 1, 7), Axis.X, FaceSide.Positive), (hallSwitch.Cell, hallSwitch.Axis, hallSwitch.Side));

        // The desk holds the key, the locked case the artefact.
        var desk = Tagged("desk");
        Assert.Equal((EntityPlacement.Cells, new Int3(30, 1, 9)), (desk.Placement, desk.Cell));
        var key = Assert.Single(store.ContentsOf(desk));
        Assert.Equal(("key", "vault", "key.vault"), (key.Def.Name, key.Get(StateKeys.Key).AsText, key.Get("tag").AsText));
        var display = Tagged("case");
        Assert.True(display.IsLocked);
        Assert.Equal("artefact", Assert.Single(store.ContentsOf(display)).Get("tag").AsText);
        Assert.True(store.BlocksCellMovement(new Int3(10, 4, 18)));

        // Entities are saved with the world, places too: the level is complete in one file.
        var loaded = new World(level.World.Materials, MuseumDefs());
        WorldSerializer.LoadInto(loaded, new MemoryStream(Saved(level.World)));
        Assert.Equal(store.Count, loaded.Entities.Count);
        Assert.True(loaded.Zones.Contains("vault", new Int3(10, 4, 18)));
        Assert.Equal(Saved(level.World), Saved(loaded));
    }

    [Fact]
    public void FactoriesOfSeveralLayersShareOneLevel()
    {
        var level = Museum();
        int doors = 0, guards = 0;
        level.Add(new LevelObject("guard", new Int3(20, 1, 10), 180));
        var factories = LevelEntities.Register(new LevelObjectFactories(), level.World.EntityDefs, (o, _) => doors += o.Type == "heist.door" ? 1 : 0)
            .Register("guard", (_, _) => guards++);
        Assert.Empty(level.Build(factories));
        Assert.Equal((5, 1), (doors, guards));
        Assert.Equal(level.Objects.Count - 1 + 2, level.World.Entities.Count); // every object but the guard, and two things inside others
    }

    private static Level Room(string objects) => LevelReader.Read(
        "level 1\nsize 6 4 6\nlegend\n# = solid stone\nend\nbox # 0,0,0..5,0,5\nwall brick 1,1,1..4,2,4 around\n" + objects + "\n");

    [Fact]
    public void ADoorCanCutItsOwnDoorwayAndThingsTurnAndStartInAState()
    {
        var level = Room("""
            object door 2,1,1 face=n cut=true open=true
            object door 4,1,3 face=e
            object lamp 2,2,2 face=up on=false level=3
            object lamp 3,1,1 face=n mount=side
            object chest 3,1,3 facing=e holds=key,key holds.2.key=cellar label="old chest"
            object key 2,1,3 key=attic
            """.Replace("\r\n", "\n"));
        Assert.Empty(LevelEntities.Spawn(level));
        var w = level.World;
        var store = w.Entities;
        ushort brick = w.Materials.Id("brick");

        // The first door took the wall out of both cells it covers; the second hangs on a wall that stays.
        Assert.Equal(MaterialTable.Air, w.GetFace(new Int3(2, 1, 1), Axis.Z));
        Assert.Equal(MaterialTable.Air, w.GetFace(new Int3(2, 2, 1), Axis.Z));
        Assert.Equal(brick, w.GetFace(new Int3(3, 1, 1), Axis.Z));
        Assert.Equal(brick, w.GetFace(new Int3(5, 1, 3), Axis.X));
        var open = Assert.Single(store.OnFace(new Int3(2, 1, 1), Axis.Z));
        Assert.True(open.IsOpen);
        Assert.False(store.FaceBlocksMovement(new Int3(2, 1, 1), Axis.Z));
        Assert.Equal(FaceSide.Both, Assert.Single(store.OnFace(new Int3(5, 1, 3), Axis.X)).Side);

        var ceiling = Assert.Single(store.OnFace(new Int3(2, 3, 2), Axis.Y));
        Assert.Equal((FaceSide.Negative, false, 3.0), (ceiling.Side, ceiling.IsOn, ceiling.Get("level").AsNumber));
        var wallLamp = Assert.Single(store.OnFace(new Int3(3, 1, 1), Axis.Z));
        Assert.Equal(FaceSide.Positive, wallLamp.Side);

        var chest = store.All.Single(e => e.Def.Name == "chest");
        Assert.Equal((new Int3(3, 1, 3), 1, "old chest"), (chest.Cell, chest.Rotation, chest.Get("label").AsText));
        var keys = store.ContentsOf(chest);
        Assert.Equal(new[] { "", "cellar" }, keys.Select(k => k.Get(StateKeys.Key).AsText));
        var loose = store.At(new Int3(2, 1, 3)).Single();
        Assert.Equal(("key", "attic"), (loose.Def.Name, loose.Get(StateKeys.Key).AsText));
    }

    [Theory]
    [InlineData("object door 2,1,1", "a 'door' is mounted on a face, so it needs face=")]
    [InlineData("object chest 2,1,1 face=n", "a 'chest' is not mounted on a face")]
    [InlineData("object chest 2,0,1", "a 'chest' does not fit there")]
    [InlineData("object chest 2,1,1 facing=45", "quarter turns only")]
    [InlineData("object chest 2,1,1 holds=anvil", "there is no such entity type")]
    [InlineData("object chest 2,1,1 holds=chest", "a 'chest' does not go into a 'chest'")]
    [InlineData("object chest 2,1,1 holds=key holds.2.key=x", "should read holds.<number>.<key>, with a number from 1 to 1")]
    [InlineData("object door 2,1,1 face=n\nobject door 2,2,1 face=n", "something is on that face already")]
    [InlineData("object lamp 2,1,1 face=n mount=left", "should be mount=both or mount=side")]
    public void AnObjectThatCannotBecomeAnEntitySaysWhy(string objects, string says)
    {
        var level = Room(objects);
        int before = 0;
        var ex = Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var o in level.Objects)
            {
                before = level.World.Entities.Count;
                LevelEntities.SpawnOne(level.World, o);
            }
        });
        Assert.Contains(says, ex.Message);
        Assert.Contains("(line ", ex.Message);
        Assert.Equal(before, level.World.Entities.Count); // nothing half-made is left behind
    }

    [Fact]
    public void ObjectsOfOtherTypesAreLeftForTheGame()
    {
        var level = Room("object chest 2,1,2\nobject guard 3,1,3 facing=s\nobject trapdoor.trigger 2,1,3 fires=once");
        var rest = LevelEntities.Spawn(level);
        Assert.Equal(new[] { "guard", "trapdoor.trigger" }, rest.Select(o => o.Type));
        Assert.Equal(1, level.World.Entities.Count);
    }
}
