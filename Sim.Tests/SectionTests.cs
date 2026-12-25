using System.Runtime.InteropServices;
using Sim;

namespace Sim.Tests;

/// <summary>The upright cut (<see cref="Section"/>): what is drawn, what is clicked and what is redrawn follow the same plane.</summary>
public class SectionTests
{
    private static readonly Int3 Someone = new(12, 1, 12);

    private static Cutaway Cut(Section s) => Cutaway.None with { Front = s };

    public static IEnumerable<object[]> Planes()
    {
        foreach (var across in new[] { Axis.X, Axis.Z })
            foreach (var side in new[] { ViewSide.LowXLowZ, ViewSide.HighXLowZ, ViewSide.LowXHighZ, ViewSide.HighXHighZ })
                yield return new object[] { across, side };
    }

    [Theory, MemberData(nameof(Planes))]
    public void EverythingBeforeThePlaneIsGoneAndNothingBehindIt(Axis across, ViewSide side)
    {
        var w = DemoWorld.Create();
        var section = Section.Before(Someone, across, side);
        var cut = Cut(section);
        bool high = across == Axis.X ? side.HighX() : side.HighZ();
        int own = across == Axis.X ? Someone.X : Someone.Z;
        Assert.False(cut.IsHidden(Someone));
        for (int y = 0; y < 9; y++)
        for (int z = 6; z < 20; z++)
        for (int x = 6; x < 20; x++)
        {
            int i = across == Axis.X ? x : z;
            Assert.Equal(high ? i > own : i < own, cut.IsHidden(new(x, y, z)));
            // Walls across the plane end at it, and the one right on it is out of the way.
            int first = high ? own + 1 : own;
            bool gone = high ? i >= first : i < first || i == first;
            Assert.Equal(gone, cut.IsWallHidden(new(x, y, z), across));
            Assert.Equal(gone, cut.IsWallOpen(new(x, y, z), across));
            Assert.False(cut.IsWallLow(new(x, y, z), across));
        }
        // No corner of any mesh on the viewer's side, but for the thickness of walls and the rounding of heaps at the plane.
        float plane = section.At;
        int seen = 0;
        foreach (var cc in w.Chunks.Keys)
        {
            var at = ChunkMesher.Build(w, cc, cut).Positions;
            for (int i = 0; i < at.Count; i += 3)
            {
                float beyond = (across == Axis.X ? at[i] : at[i + 2]) - plane;
                Assert.True((high ? beyond : -beyond) < 0.3f, $"{at[i]}, {at[i + 1]}, {at[i + 2]}");
                seen++;
            }
        }
        Assert.True(seen > 1000);
    }

    [Theory, MemberData(nameof(Planes))]
    public void AClickGoesThroughWhatIsLeftOut(Axis across, ViewSide side)
    {
        var w = DemoWorld.Create();
        var cut = Cut(Section.Before(Someone, across, side));
        bool high = across == Axis.X ? side.HighX() : side.HighZ();
        double way = high ? 1 : -1;
        // Something in between, on whichever side the house may be open.
        var before = Someone + (across == Axis.X ? new Int3((int)way * 2, 0, 0) : new Int3(0, 0, (int)way * 2));
        w.SetSolidBox(before, before + new Int3(0, 3, 0), w.Materials.Id("stone"));
        // From far outside and a little above, towards the floor someone stands on.
        double ox = Someone.X + 0.5, oy = Someone.Y + 6.2, oz = Someone.Z + 0.5;
        if (across == Axis.X) ox += way * 9; else oz += way * 9;
        double dx = Someone.X + 0.5 - ox, dy = Someone.Y + 0.01 - oy, dz = Someone.Z + 0.5 - oz;
        var hit = GridRaycast.Cast(w, ox, oy, oz, dx, dy, dz, 40, cut);
        Assert.NotNull(hit);
        Assert.Equal(Someone, hit.Value.OpenCell);
        Assert.NotEqual(Someone, GridRaycast.Cast(w, ox, oy, oz, dx, dy, dz, 40, Cutaway.None)!.Value.OpenCell);
    }

    /// <summary>Someone walks, and the plane with them: only what changes is drawn again, and all of it.</summary>
    [Fact]
    public void AStepRedrawsAllThatChangesAndLittleElse()
    {
        var w = DemoWorld.Create();
        var tracker = new MeshTracker(w);
        w.MarkAllDirty();
        tracker.Take();
        var shown = w.Chunks.Keys.ToDictionary(cc => cc, cc => Bytes(w, cc, Cutaway.None));
        var cut = Cutaway.None;
        foreach (var next in new[] { 12, 13, 14, 15, 16, 17, 16 }.Select(z => Cut(Section.Before(new(12, 1, z), Axis.Z, ViewSide.HighXHighZ)))
            .Append(Cut(Section.Before(Someone, Axis.X, ViewSide.LowXLowZ))).Append(new Cutaway(4)).Append(Cutaway.None))
        {
            tracker.Recut(cut, next);
            var told = tracker.Take().Select(t => t.Chunk).ToHashSet();
            if (cut.Front is { Across: Axis.Z } a && next.Front is { Across: Axis.Z } b)
                Assert.All(told, cc => Assert.True((cc.Z << Chunk.Bits) - 8 <= Math.Max(a.At, b.At) && (cc.Z << Chunk.Bits) + Chunk.Mask + 8 >= Math.Min(a.At, b.At), $"{cc} is far from {a.At} and {b.At}"));
            foreach (var cc in w.Chunks.Keys)
            {
                var now = Bytes(w, cc, next);
                if (!told.Contains(cc)) Assert.True(shown[cc].AsSpan().SequenceEqual(now), $"{cc} looks different under {next.Front}, and nobody said so");
                shown[cc] = now;
            }
            cut = next;
        }
        tracker.Dispose();
    }

    private static byte[] Bytes(World w, Int3 cc, Cutaway cut)
    {
        var m = ChunkMesher.Build(w, cc, cut);
        return MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(m.Positions)).ToArray().Concat(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(m.Colors)).ToArray()).ToArray();
    }

    [Theory, MemberData(nameof(Planes))]
    public void ARoomLosesOnlyItsNearWall(Axis across, ViewSide side)
    {
        var room = Footprint.Box(5, 7, 14, 9);
        var cut = Cut(Section.AtNearEnd(room, across, side));
        for (int z = room.MinZ; z <= room.MaxZ; z++)
        for (int x = room.MinX; x <= room.MaxX; x++) Assert.False(cut.IsHidden(new(x, 3, z)));
        var near = across == Axis.X ? new Int3(side.HighX() ? 15 : 5, 3, 8) : new Int3(8, 3, side.HighZ() ? 10 : 7);
        var far = across == Axis.X ? new Int3(side.HighX() ? 5 : 15, 3, 8) : new Int3(8, 3, side.HighZ() ? 7 : 10);
        Assert.True(cut.IsWallHidden(near, across));
        Assert.False(cut.IsWallHidden(far, across));
    }

    /// <summary>What is drawn as a section is where the plane goes through something: in the plane, facing the viewer. Without a cut there is none.</summary>
    [Theory, MemberData(nameof(Planes))]
    public void SlicesLieInThePlaneAndFaceTheViewer(Axis across, ViewSide side)
    {
        var w = DemoWorld.Create();
        var section = Section.Before(Someone, across, side);
        int found = 0;
        foreach (var cc in w.Chunks.Keys)
        {
            Assert.Empty(ChunkMesher.BuildStructure(w, cc, Cutaway.None).Slices);
            var m = ChunkMesher.BuildStructure(w, cc, Cut(section));
            int axis = across == Axis.X ? 0 : 2;
            foreach (int first in m.Slices)
            {
                found++;
                for (int i = first; i < first + 4; i++)
                {
                    Assert.InRange(m.Positions[3 * i + axis], section.At - ChunkMesher.WallHalf - 0.001f, section.At + ChunkMesher.WallHalf + 0.001f);
                    Assert.Equal(section.High ? 1f : -1f, m.Normals[3 * i + axis]);
                }
            }
        }
        Assert.True(found > 0, "nothing was cut");
    }

    /// <summary>A room in solid rock, cut open from above around somebody in it: the rock beside it is cut away sideways too, but by no upright plane.</summary>
    [Fact]
    public void ARoomInRockHasSlicesOnlyWhereAPlaneCutsIt()
    {
        var w = new World(MaterialTable.CreateDefault(), EntityDefTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(15, 6, 15), w.Materials.Id("stone"));
        w.SetSolidBox(new(4, 1, 4), new(7, 3, 7), MaterialTable.Air);
        var inside = new Int3(5, 1, 5);
        var around = Cutaway.Around(w, inside);
        Assert.Null(around.Front);
        Assert.NotNull(around.Area);
        Assert.All(w.Chunks.Keys, cc => Assert.Empty(ChunkMesher.BuildStructure(w, cc, around).Slices));

        var section = Section.Before(inside, Axis.Z, ViewSide.HighXHighZ);
        int found = 0;
        foreach (var cc in w.Chunks.Keys)
        {
            var m = ChunkMesher.BuildStructure(w, cc, around with { Front = section });
            foreach (int first in m.Slices)
                for (int i = first; i < first + 4; i++, found++) Assert.Equal((float)section.At, m.Positions[3 * i + 2]);
        }
        Assert.True(found > 0, "nothing was cut");
    }

    /// <summary>Dirt gathers where something upright meets the ground: the feet of blocks and walls are named, higher faces are not, and the first two corners are the lower ones.</summary>
    [Fact]
    public void FeetAreWhereUprightFacesMeetTheGround()
    {
        var w = new World(MaterialTable.CreateDefault(), EntityDefTable.CreateDefault());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), stone);
        w.SetSolidBox(new(4, 1, 4), new(5, 3, 5), stone); // a pillar three high
        for (int y = 1; y <= 2; y++) w.SetFace(new(10, y, 8), Axis.X, stone); // a piece of wall two high
        var lows = new System.Collections.Generic.List<float>();
        foreach (var cc in w.Chunks.Keys)
        {
            var m = ChunkMesher.BuildStructure(w, cc, Cutaway.None);
            foreach (int first in m.Feet)
            {
                float low = m.Positions[3 * first + 1];
                Assert.Equal(low, m.Positions[3 * first + 4]);
                Assert.True(m.Positions[3 * first + 7] > low && m.Positions[3 * first + 10] > low);
                Assert.Equal(0f, m.Normals[3 * first + 1]);
                lows.Add(low);
            }
        }
        Assert.All(lows, low => Assert.Equal(1f, low));
        Assert.Equal(8 + 2 + 6, lows.Count); // the pillar's eight, both sides of the wall, three sides of each of its two posts
    }

    [Fact]
    public void OnlyUprightPlanes() => Assert.Throws<ArgumentException>(() => Section.Before(Someone, Axis.Y, ViewSide.Any));
}
