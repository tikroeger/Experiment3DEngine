using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>The simulation's light map is saved as far as nothing else says it, and says when its levels may have changed.</summary>
public class LightSaveTests
{
    private static readonly Int3 LampCell = new(WallX, 2, 8);

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    /// <summary>Night, a lamp on the wall, and two lights of the game's own, one of which was moved; a third is gone again.</summary>
    private static (Simulation Sim, int Lantern, int Fire) Night()
    {
        var sim = NewSim(Walled());
        sim.World.Entities.SpawnOnFace("lamp", LampCell, Axis.X);
        var lights = sim.Lights;
        lights.Ambient = 12;
        int lantern = lights.AddLight(new(3, 1, 3), 5, 180);
        int gone = lights.AddLight(new(4, 1, 4), 3, 90);
        int fire = lights.AddLight(new(5, 1, 14), 7, 220);
        lights.RemoveLight(gone);
        lights.MoveLight(lantern, new(3, 1, 5));
        return (sim, lantern, fire);
    }

    private static List<byte> Levels(Simulation sim)
    {
        var levels = new List<byte>();
        for (int z = 0; z < 20; z++)
        for (int x = 0; x < 20; x++)
            levels.Add(sim.Lights.LightAt(new(x, 1, z)));
        return levels;
    }

    /// <summary>A handler of the game that was there before the simulation and its map still hears of a load after them.</summary>
    [Fact]
    public void WhoAsksForLightInTheNewsOfALoadGetsThatOfTheFile()
    {
        var w = Walled();
        Simulation? sim = null;
        var heard = new List<List<byte>>();
        w.Entities.Reset += () => heard.Add(Levels(sim!));
        sim = NewSim(w);
        sim.Lights.Ambient = 12;
        w.Reloaded += () => sim.Lights.Ambient = 12; // (that of the file, and lights that are not lamps, come after the things)
        w.Entities.SpawnOnFace("lamp", LampCell, Axis.X);
        var before = Levels(sim);
        byte[] file = Saved(w);
        for (int y = 1; y < 4; y++) w.SetSolid(LampCell with { X = LampCell.X + 1, Y = y }, w.Materials.Id("stone"));
        w.Entities.SpawnOnFace("lamp", new(WallX, 2, 3), Axis.X);
        Assert.NotEqual(before, Levels(sim));
        WorldSerializer.LoadInto(w, new MemoryStream(file));
        Assert.Equal(2, heard.Count);
        Assert.Equal(before, heard[1]);
        Assert.Equal(before, Levels(sim));
    }

    [Fact]
    public void TheAmbientLevelAndAGamesOwnLightsComeBackUnderTheSameIds()
    {
        var (sim, lantern, fire) = Night();
        byte[] save = Saved(sim.World);

        // Into a fresh game that has not touched its lights, one whose simulation is made afterwards, and a running one with others.
        var fresh = NewSim(new World(MaterialTable.CreateDefault(), Defs()));
        Assert.Null(fresh.LightsIfAny);
        WorldSerializer.LoadInto(fresh.World, new MemoryStream(save));
        var bare = new World(MaterialTable.CreateDefault(), Defs());
        WorldSerializer.LoadInto(bare, new MemoryStream(save));
        var running = NewSim(Walled());
        running.Lights.AddLight(new(9, 1, 9), 9, 255);
        running.Lights.Ambient = 77;
        running.World.Entities.SpawnOnFace("lamp", new(WallX, 2, 2), Axis.X);
        WorldSerializer.LoadInto(running.World, new MemoryStream(save));

        foreach (var other in new[] { fresh, NewSim(bare), running })
        {
            Assert.NotNull(other.LightsIfAny);
            Assert.Equal((12, 3), (other.Lights.Ambient, other.Lights.Count));
            Assert.Equal(Levels(sim), Levels(other));
            Assert.Equal(save, Saved(other.World));
            Assert.True(other.Lights.MoveLight(lantern, new(4, 1, 5)));
            Assert.True(other.Lights.RemoveLight(fire));
            Assert.Equal(fire + 1, other.Lights.AddLight(new(1, 1, 1), 2, 10));
        }
    }

    [Fact]
    public void AFileWithoutLightsMeansDaylightAndNoLightsOfTheGame()
    {
        var plain = NewSim(Walled());
        Assert.DoesNotContain(plain.World.CollectState(), b => b.Key == "lights"); // no light map, no block
        byte[] save = Saved(plain.World);
        var (sim, _, _) = Night();
        WorldSerializer.LoadInto(sim.World, new MemoryStream(save));
        Assert.Equal((255, 0), (sim.Lights.Ambient, sim.Lights.Count));
        Assert.Equal(1, sim.Lights.AddLight(new(1, 1, 1), 2, 10));
    }

    [Fact]
    public void LampsDoNotUseUpTheIdsOfAGamesLights()
    {
        var with = NewSim(Walled());
        for (int z = 2; z < 6; z++) with.World.Entities.SpawnOnFace("lamp", new(WallX, 2, z), Axis.X);
        Assert.Equal(1, with.Lights.AddLight(new(1, 1, 1), 2, 10));
        Assert.Equal(5, with.Lights.Count);
    }

    [Fact]
    public void ADamagedBlockFailsTheLoadAndChangesNothing()
    {
        var (sim, _, _) = Night();
        var blocks = sim.World.CollectState();
        byte[] good = blocks.Single(b => b.Key == "lights").Bytes;
        byte[] File(byte[] lights) => OldFormats.Write(sim.World, 5, blocks.Where(b => b.Key != "lights").Append(("lights", 1, lights)).ToArray());

        var withMap = Night().Sim;
        var without = NewSim(Walled());
        foreach (var target in new[] { withMap, without })
        {
            byte[] before = Saved(target.World);
            void Fails(byte[] lights)
            {
                Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(target.World, new MemoryStream(File(lights))));
                Assert.Equal(before, Saved(target.World));
            }
            byte[] With(int at, params byte[] value) { var copy = (byte[])good.Clone(); value.CopyTo(copy, at); return copy; }
            for (int length = 0; length < good.Length; length++) Fails(good[..length]);
            Fails(good.Append((byte)0).ToArray());
            Fails(With(1, 0, 0, 0, 0));          // the next id is 0
            Fails(With(1, 2, 0, 0, 0));          // a light has an id not given yet
            Fails(With(5, 255, 255, 255, 255));  // a negative count
            Fails(With(9, 0, 0, 0, 0));          // id 0
            Fails(With(9, 3, 0, 0, 0));          // two lights with one id
            Fails(With(25, 0));                  // radius 0
            Fails(With(25, LightMap.MaxRadius + 1));
            WorldSerializer.LoadInto(target.World, new MemoryStream(File(good)));
            Assert.Equal(Saved(sim.World), Saved(target.World));
        }
    }

    [Fact]
    public void TheVersionGoesUpWheneverALevelReadBeforeMayBeWrong()
    {
        var (sim, lantern, _) = Night();
        var lights = sim.Lights;
        var w = sim.World;
        void Changes(Action act)
        {
            var before = Levels(sim); // everything has been read, as a view does
            long version = lights.Version;
            Assert.Equal(before, Levels(sim));
            Assert.Equal(version, lights.Version); // reading is no change
            act();
            Assert.NotEqual(before, Levels(sim));
            Assert.True(lights.Version > version);
        }
        Changes(() => lights.Ambient = 40);
        Changes(() => lights.MoveLight(lantern, new(8, 1, 8)));
        Changes(() => w.SetSolid(new(8, 1, 9), w.Materials.Id("stone"))); // a shadow
        Changes(() => lights.AddLight(new(2, 1, 17), 4, 200));
        Changes(() => lights.RemoveLight(lantern));
        Changes(() => w.Entities.All.First().Set(StateKeys.On, false));
        long quiet = lights.Version;
        lights.Ambient = 40;
        w.SetSolid(new(400, 1, 400), w.Materials.Id("stone")); // far from every light
        Assert.Equal(quiet, lights.Version);
        byte[] save = Saved(w);
        lights.Ambient = 41;
        Changes(() => WorldSerializer.LoadInto(w, new MemoryStream(save)));
    }
}
