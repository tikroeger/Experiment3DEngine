using Sim;
using static Sim.Tests.LevelSupport;

namespace Sim.Tests;

/// <summary>Zones, markers and routes as part of the world: found by cell, and saved with it.</summary>
public class PlacesTests
{
    private static World NewWorld() => new(MaterialTable.CreateDefault());

    private static World WithPlaces()
    {
        var w = NewWorld();
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        w.Zones.Set(new Zone("yard", new[] { new Box3(new Int3(0, 1, 0), new Int3(9, 3, 9)), new Box3(new Int3(-4, 1, 2), new Int3(-1, 1, 2)) },
            new[] { "outdoors", "weather" }, new Dictionary<string, string> { ["plough"] = "440,460", ["gate"] = "@gate" }));
        w.Zones.Set(new Zone("bed", new[] { new Box3(new Int3(4, 1, 4), new Int3(4, 1, 4)) }));
        w.Markers.Set(new Marker("gate", new Int3(-4, 1, 2), 270, new Dictionary<string, string> { ["note"] = "squeaks" }));
        w.Markers.Set(new Marker("well", new Int3(8, 1, 8)));
        w.Routes.Set(new Route("round", new[] { new RoutePoint(new Int3(-4, 1, 2), 270, "gate"), new RoutePoint(new Int3(5, 1, 5), 45), new RoutePoint(new Int3(0, 1, 9)) },
            new Dictionary<string, string> { ["wait"] = "3,0,8" }));
        return w;
    }

    private static string Describe(World w) => string.Join("\n",
        w.Zones.All.Select(z => $"zone {z.Name} [{string.Join(" ", z.Boxes)}] [{string.Join(",", z.Tags)}] [{string.Join(";", z.Data)}]")
            .Concat(w.Markers.All.Select(m => $"marker {m.Name} {m.Cell} {m.Facing} [{string.Join(";", m.Data)}]"))
            .Concat(w.Routes.All.Select(r => $"route {r.Name} [{string.Join(" ", r.Points)}] [{string.Join(";", r.Data)}]")));

    [Fact]
    public void PlacesAreSavedWithTheWorldAndLoadedIntoAnother()
    {
        var first = WithPlaces();
        byte[] save = Saved(first);

        // Into a world that has places of its own: they are replaced, and listeners hear of it.
        var other = NewWorld();
        other.Zones.Set(new Zone("old", new[] { new Box3(Int3.Zero, Int3.Zero) }));
        other.Markers.Set(new Marker("gate", new Int3(1, 1, 1)));
        var changed = new List<string>();
        other.Zones.Changed += changed.Add;
        other.Markers.Changed += changed.Add;
        WorldSerializer.LoadInto(other, new MemoryStream(save));
        Assert.Equal(Describe(first), Describe(other));
        Assert.Equal(new[] { "bed", "old", "yard", "gate", "well" }, changed);
        Assert.False(other.Zones.Contains("old", Int3.Zero));
        Assert.True(other.Zones.Contains("yard", new Int3(-2, 1, 2)));
        Assert.Equal(save, Saved(other));

        // Into a world nobody has asked for places yet: they are there when somebody does.
        var late = NewWorld();
        WorldSerializer.LoadInto(late, new MemoryStream(save));
        Assert.Equal(save, Saved(late)); // carried along untouched
        Assert.Equal(Describe(first), Describe(late));
        Assert.Equal(270, late.Markers["gate"].Facing);
        Assert.Equal("gate", late.Routes["round"].Points[0].Marker);
        Assert.Equal(new[] { 440, 460 }, late.Zones["yard"].Data.Ints("plough"));
        Assert.Equal(save, Saved(late));
    }

    [Fact]
    public void AWorldThatNeverAsksForPlacesSavesNoBlockAndASaveWithoutOneLeavesThemAlone()
    {
        var plain = NewWorld();
        plain.SetSolid(Int3.Zero, plain.Materials.Id("stone"));
        byte[] save = Saved(plain);
        var same = NewWorld();
        same.SetSolid(Int3.Zero, same.Materials.Id("stone"));
        _ = same.Zones.Count; // asking is enough to make them part of the save
        Assert.True(Saved(same).Length > save.Length);

        var w = WithPlaces();
        string before = Describe(w);
        WorldSerializer.LoadInto(w, new MemoryStream(save));
        Assert.Equal(before, Describe(w));
        Assert.Equal(MaterialTable.Air, w.GetSolid(new Int3(5, 0, 5)));
    }

    public static IEnumerable<object[]> BadBlocks()
    {
        object[] Case(string what, int version, Action<BinaryWriter> write) => new object[] { what, version, write };
        void Zone(BinaryWriter w, string name, int boxes = 1, bool backwards = false)
        {
            w.Write(name);
            w.Write(0); // tags
            w.Write(0); // data
            w.Write(boxes);
            for (int i = 0; i < boxes; i++)
            {
                w.Write(backwards ? 5 : 0); w.Write(0); w.Write(0);
                w.Write(1); w.Write(1); w.Write(1);
            }
        }

        yield return Case("empty", 1, _ => { });
        yield return Case("a negative count", 1, w => w.Write(-1));
        yield return Case("more zones than bytes", 1, w => w.Write(1_000_000));
        yield return Case("cut off inside a zone", 1, w => { w.Write(1); w.Write("yard"); w.Write(0); });
        yield return Case("markers and routes missing", 1, w => { w.Write(1); Zone(w, "yard"); });
        yield return Case("a zone twice", 1, w => { w.Write(2); Zone(w, "yard"); Zone(w, "yard"); w.Write(0); w.Write(0); });
        yield return Case("a zone without a name", 1, w => { w.Write(1); Zone(w, ""); w.Write(0); w.Write(0); });
        yield return Case("a zone without boxes", 1, w => { w.Write(1); Zone(w, "yard", boxes: 0); w.Write(0); w.Write(0); });
        yield return Case("a box the wrong way round", 1, w => { w.Write(1); Zone(w, "yard", backwards: true); w.Write(0); w.Write(0); });
        yield return Case("a direction of 400 degrees", 1, w =>
        {
            w.Write(0);
            w.Write(1); w.Write("gate"); w.Write(0); w.Write(0); w.Write(0); w.Write(400); w.Write(0);
            w.Write(0);
        });
        yield return Case("a route without points", 1, w => { w.Write(0); w.Write(0); w.Write(1); w.Write("round"); w.Write(0); w.Write(0); });
        yield return Case("bytes left over", 1, w => { w.Write(0); w.Write(0); w.Write(0); w.Write((byte)7); });
        yield return Case("a newer layout", 2, w => { w.Write(0); w.Write(0); w.Write(0); });
    }

    [Theory]
    [MemberData(nameof(BadBlocks))]
    public void ADamagedPlacesBlockFailsTheLoadAndChangesNothing(string what, int version, Action<BinaryWriter> write)
    {
        // A file whose places block holds something else.
        var donor = NewWorld();
        donor.SetSolid(new Int3(3, 3, 3), donor.Materials.Id("brick"));
        donor.AttachState(World.PlacesStateKey, version, write, (_, _) => () => { });
        byte[] bad = Saved(donor);

        var w = WithPlaces();
        byte[] before = Saved(w);
        string places = Describe(w);
        var ex = Assert.ThrowsAny<InvalidDataException>(() => WorldSerializer.LoadInto(w, new MemoryStream(bad)));
        Assert.False(string.IsNullOrEmpty(ex.Message), what);
        Assert.Equal(places, Describe(w));
        Assert.Equal(before, Saved(w));
        Assert.Equal(MaterialTable.Air, w.GetSolid(new Int3(3, 3, 3)));

        // Loaded before anybody asked, the bad block fails at the first question, and again at the next.
        var late = NewWorld();
        WorldSerializer.LoadInto(late, new MemoryStream(bad));
        Assert.ThrowsAny<InvalidDataException>(() => late.Zones);
        Assert.ThrowsAny<InvalidDataException>(() => late.Markers);
    }

    [Fact]
    public void ACutFileFailsTheLoadAndKeepsThePlaces()
    {
        var w = WithPlaces();
        byte[] save = Saved(w);
        string places = Describe(w);
        foreach (int length in new[] { 0, 10, save.Length / 2, save.Length * 3 / 4 })
        {
            Assert.ThrowsAny<Exception>(() => WorldSerializer.LoadInto(w, new MemoryStream(save, 0, length)));
            Assert.Equal(places, Describe(w));
            Assert.Equal(save, Saved(w));
        }
    }

    private static Simulation Scene(bool populate)
    {
        var w = NewWorld();
        if (populate)
        {
            ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
            w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), stone);
            for (int z = 2; z <= 12; z++)
            for (int x = 2; x <= 12; x++)
                w.SetFill(new(x, 1 + (x + z) % 3, z), snow, (byte)(40 + (x * 7 + z * 13) % 200));
            w.Zones.Set(new Zone("field", new[] { new Box3(new Int3(2, 1, 2), new Int3(12, 3, 12)) }, new[] { "weather" }));
            w.Markers.Set(new Marker("middle", new Int3(7, 1, 7), 90));
            w.Routes.Set(new Route("across", new[] { new RoutePoint(new Int3(2, 1, 2)), new RoutePoint(new Int3(12, 1, 12), 180) }));
        }
        var sim = new Simulation(w) { WeatherArea = (0, 0, 15, 15, 8) };
        sim.Materials.Bounds = (0, 0, 15, 15);
        sim.Snowfall = 2;
        return sim;
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(45, 60)]
    public void ASaveWithPlacesContinuesExactly(int before, int after)
    {
        void Run(Simulation sim, int steps)
        {
            for (int i = 0; i < steps * Simulation.MaterialInterval; i++) sim.Step();
        }

        var straight = Scene(populate: true);
        Run(straight, before + after);

        var first = Scene(populate: true);
        Run(first, before);
        var resumed = Scene(populate: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(Saved(first.World)));
        Run(resumed, after);

        Assert.Equal(Saved(straight.World), Saved(resumed.World));
        Assert.Equal(Describe(straight.World), Describe(resumed.World));
        Assert.True(resumed.World.Zones.Contains("field", new Int3(7, 2, 7)));
    }

    [Fact]
    public void LookingUpACellAgreesWithAskingEveryZone()
    {
        var rng = new Random(7);
        var w = NewWorld();
        Int3 Any() => new(rng.Next(-40, 90), rng.Next(-10, 30), rng.Next(-40, 90));
        string[] tags = { "room", "trigger", "weather" };
        for (int i = 0; i < 60; i++)
        {
            var boxes = Enumerable.Range(0, rng.Next(1, 4)).Select(_ =>
            {
                var a = Any();
                return Box3.Of(a, a + new Int3(rng.Next(0, 30), rng.Next(0, 6), rng.Next(0, 30)));
            });
            w.Zones.Set(new Zone($"z{i:00}", boxes, new[] { tags[i % 3] }));
        }

        void Check()
        {
            var found = new List<Zone>();
            for (int i = 0; i < 4000; i++)
            {
                var cell = new Int3(rng.Next(-45, 125), rng.Next(-12, 38), rng.Next(-45, 125));
                found.Clear();
                w.Zones.At(cell, found);
                var all = w.Zones.All.Where(z => z.Contains(cell)).ToList();
                Assert.Equal(all, found); // the same zones, in name order
                Assert.Same(all.FirstOrDefault(z => z.HasTag("room")), w.Zones.FirstAt(cell, "room"));
            }
        }

        Check();
        w.Zones.Remove("z07");
        w.Zones.Set(new Zone("z03", new[] { new Box3(new Int3(100, 30, 100), new Int3(120, 36, 120)) }, new[] { "room" }));
        w.Zones.Set(new Zone("a-new-one", new[] { new Box3(new Int3(-45, -12, -45), new Int3(124, 37, 124)) }));
        Check();
        w.Zones.Clear();
        var none = new List<Zone>();
        w.Zones.At(Int3.Zero, none);
        Assert.Empty(none);
    }

    [Fact]
    public void MarkersAndRoutesAreKeptByNameLikeZones()
    {
        var w = NewWorld();
        var changed = new List<string>();
        w.Markers.Changed += changed.Add;
        w.Markers.Set(new Marker("well", new Int3(1, 0, 1)));
        w.Markers.Set(new Marker("bed", new Int3(2, 0, 2), -90));
        w.Markers.Set(new Marker("well", new Int3(3, 0, 3)));
        Assert.Equal(new[] { "bed", "well" }, w.Markers.All.Select(m => m.Name));
        Assert.Equal(new Int3(3, 0, 3), w.Markers["well"].Cell);
        Assert.Equal(270, w.Markers["bed"].Facing);
        Assert.Equal(-Math.PI / 2, w.Markers["bed"].FacingRadians!.Value, 12);
        Assert.True(w.Markers.TryGet("bed", out _));
        Assert.False(w.Markers.TryGet("nowhere", out _));
        Assert.Throws<KeyNotFoundException>(() => w.Markers["nowhere"]);
        Assert.True(w.Markers.Remove("bed"));
        Assert.False(w.Markers.Remove("bed"));
        Assert.Equal(new[] { "well", "bed", "well", "bed" }, changed);

        Assert.Throws<ArgumentException>(() => new Route("empty", Array.Empty<RoutePoint>()));
        Assert.Throws<ArgumentException>(() => new Marker("", Int3.Zero));
        w.Routes.Set(new Route("r", new[] { new RoutePoint(new Int3(1, 0, 1), 180) }));
        Assert.Equal(0.0, w.Routes["r"].Points[0].FacingRadians!.Value, 12);
        Assert.Throws<KeyNotFoundException>(() => w.Routes["nowhere"]);
    }
}
