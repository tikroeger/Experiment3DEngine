using Sim;

namespace Sim.Tests;

public class PerceptionTests
{
    private const double Full = 2 * Math.PI;

    private static World Floor(int size = 24)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        return w;
    }

    /// <summary>A thin wall three cells high on the plane x = <paramref name="x"/>, from z0 to z1.</summary>
    private static void WallX(World w, int x, int z0, int z1)
    {
        ushort brick = w.Materials.Id("brick");
        for (int y = 1; y <= 3; y++)
        for (int z = z0; z <= z1; z++)
            w.SetFace(new(x, y, z), Axis.X, brick);
    }

    /// <summary>A thin wall three cells high on the plane z = <paramref name="z"/>, from x0 to x1.</summary>
    private static void WallZ(World w, int z, int x0, int x1)
    {
        ushort brick = w.Materials.Id("brick");
        for (int y = 1; y <= 3; y++)
        for (int x = x0; x <= x1; x++)
            w.SetFace(new(x, y, z), Axis.Z, brick);
    }

    /// <summary>A closed thin-walled room with a ceiling, cells x0..x1 by z0..z1, three cells high.</summary>
    private static void Room(World w, int x0, int z0, int x1, int z1)
    {
        WallX(w, x0, z0, z1);
        WallX(w, x1 + 1, z0, z1);
        WallZ(w, z0, x0, x1);
        WallZ(w, z1 + 1, x0, x1);
        for (int z = z0; z <= z1; z++)
        for (int x = x0; x <= x1; x++)
            w.SetFace(new(x, 4, z), Axis.Y, w.Materials.Id("wood"));
    }

    private static Vec3d Eye(World w, int x, int z, int y = 1) => Perception.EyePosition(w, new Int3(x, y, z));

    // ---- line of sight ----

    [Fact]
    public void EyeSitsAboveTheFeet()
    {
        var w = Floor();
        Assert.Equal(new Vec3d(3.5, 2.6, 4.5), Perception.EyePosition(w, new Int3(3, 1, 4)));

        w.SetSolid(new(6, 1, 6), w.Materials.Id("wood"), CellShape.Slab);
        Assert.Equal(3.1, Perception.EyePosition(w, new Int3(6, 1, 6)).Y, 9);

        var agent = new Agent { Id = 0, Name = "guard" };
        agent.X = 7.25; agent.Y = 1; agent.Z = 8.75;
        Assert.Equal(new Vec3d(7.25, 2.6, 8.75), Perception.EyePosition(agent));
    }

    [Fact]
    public void SightIsBlockedByAThinWallAndPassesThroughADoorway()
    {
        var w = Floor();
        WallX(w, 8, 0, 23);
        var a = Eye(w, 6, 10);
        var b = Eye(w, 10, 10);
        Assert.True(Perception.HasLineOfSight(w, a, Eye(w, 7, 10)));
        Assert.False(Perception.HasLineOfSight(w, a, b));

        // A doorway two cells high.
        w.SetFace(new(8, 1, 10), Axis.X, 0);
        w.SetFace(new(8, 2, 10), Axis.X, 0);
        Assert.True(Perception.HasLineOfSight(w, a, b));
        // Only through the opening, not past it.
        Assert.False(Perception.HasLineOfSight(w, a, Eye(w, 10, 14)));
        Assert.False(Perception.HasLineOfSight(w, Eye(w, 6, 6), Eye(w, 10, 14).With(y: 3.4)));
    }

    [Fact]
    public void SightIsBlockedBySolidsSlabsAndDeepSnow()
    {
        var w = Floor();
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow"), water = w.Materials.Id("water");

        w.SetSolidBox(new(8, 1, 5), new(8, 2, 5), stone);
        Assert.False(Perception.HasLineOfSight(w, Eye(w, 5, 5), Eye(w, 11, 5)));
        Assert.True(Perception.HasLineOfSight(w, Eye(w, 5, 6), Eye(w, 11, 6)));
        // Over the top of the two-cell pillar.
        Assert.True(Perception.HasLineOfSight(w, new(5.5, 3.2, 5.5), new(11.5, 3.2, 5.5)));

        // A slab hides only its lower half.
        w.SetSolid(new(8, 1, 12), stone, CellShape.Slab);
        Assert.False(Perception.HasLineOfSight(w, new(5.5, 1.3, 12.5), new(11.5, 1.3, 12.5)));
        Assert.True(Perception.HasLineOfSight(w, new(5.5, 1.7, 12.5), new(11.5, 1.7, 12.5)));

        // A drift one and a half cells deep: opaque below its surface, clear above.
        w.SetFill(new(8, 1, 18), snow, 255);
        w.SetFill(new(8, 2, 18), snow, 128);
        Assert.False(Perception.HasLineOfSight(w, new(5.5, 2.3, 18.5), new(11.5, 2.3, 18.5)));
        Assert.True(Perception.HasLineOfSight(w, new(5.5, 2.7, 18.5), new(11.5, 2.7, 18.5)));

        // Water does not hide anything.
        w.SetFill(new(8, 1, 21), water, 255);
        Assert.True(Perception.HasLineOfSight(w, new(5.5, 1.5, 21.5), new(11.5, 1.5, 21.5)));
    }

    [Fact]
    public void SightIsBlockedByTheFloorBetweenStoreysButNotThroughTheStairwell()
    {
        var w = DemoWorld.Create();
        var below = Eye(w, 12, 12);
        var above = Eye(w, 12, 12, DemoWorld.UpperY);
        Assert.False(Perception.HasLineOfSight(w, below, above));
        Assert.False(Perception.HasLineOfSight(w, below, Eye(w, 15, 14, DemoWorld.UpperY)));

        // Standing on the first step, looking straight up the open stairwell.
        var onStep = Eye(w, 11, 16);
        Assert.True(Perception.HasLineOfSight(w, onStep, new Vec3d(11.5, 5.6, 16.5)));
        // The roof closes the house.
        Assert.False(Perception.HasLineOfSight(w, onStep, new Vec3d(11.5, 8.5, 16.5)));
    }

    [Fact]
    public void NoPeekingThroughAWallCorner()
    {
        // Two walls meeting at the point (8, 8): one on x = 8 south of it, one on z = 8 east of it.
        // The diagonal from cell (7,7) to cell (8,8) passes exactly through their shared corner post.
        var w = Floor();
        WallX(w, 8, 7, 7);
        WallZ(w, 8, 8, 8);
        Assert.False(Perception.HasLineOfSight(w, Eye(w, 7, 7), Eye(w, 8, 8)));
        Assert.False(Perception.HasLineOfSight(w, Eye(w, 8, 8), Eye(w, 7, 7)));
        Assert.False(Perception.HasLineOfSight(w, Eye(w, 5, 5), Eye(w, 11, 11)));
        // The other diagonal through the same point is shut too: the corner post is there.
        Assert.False(Perception.HasLineOfSight(w, Eye(w, 7, 8), Eye(w, 8, 7)));
        // A diagonal that misses the corner is fine.
        Assert.True(Perception.HasLineOfSight(w, Eye(w, 6, 7), Eye(w, 7, 8)));

        // A single wall ending at a point also blocks the exact diagonal through its end.
        var w2 = Floor();
        WallX(w2, 8, 0, 7);
        Assert.False(Perception.HasLineOfSight(w2, Eye(w2, 7, 7), Eye(w2, 8, 8)));
        Assert.True(Perception.HasLineOfSight(w2, Eye(w2, 7, 8), Eye(w2, 8, 9)));

        // Two blocks touching only along an edge leave no gap either.
        var w3 = Floor();
        ushort stone = w3.Materials.Id("stone");
        w3.SetSolidBox(new(8, 1, 7), new(8, 3, 7), stone);
        w3.SetSolidBox(new(7, 1, 8), new(7, 3, 8), stone);
        Assert.False(Perception.HasLineOfSight(w3, Eye(w3, 7, 7), Eye(w3, 8, 8)));
        Assert.False(Perception.HasLineOfSight(w3, Eye(w3, 4, 4), Eye(w3, 11, 11)));
    }

    [Fact]
    public void AnEnclosedCornerIsSealedFromEveryAngle()
    {
        // Walls along x = 8 and z = 8 enclose the quadrant x < 8, z < 8 (the world edge does the rest;
        // rays stay below the wall tops).
        var w = Floor();
        WallX(w, 8, 0, 7);
        WallZ(w, 8, 0, 7);

        var inside = new List<Vec3d>();
        var outside = new List<Vec3d>();
        // Quarter-cell steps, so that many rays run exactly through cell corners and along diagonals.
        for (int i = 2; i <= 54; i++)
        for (int k = 2; k <= 54; k++)
        {
            double x = i * 0.25, z = k * 0.25;
            if (x == 8 || z == 8) continue;
            if ((i * 7 + k * 3) % 5 != 0) continue; // thin the grid deterministically
            (x < 8 && z < 8 ? inside : outside).Add(new Vec3d(x, 2.6, z));
        }
        Assert.True(inside.Count > 50 && outside.Count > 50);

        foreach (var a in inside)
        foreach (var b in outside)
            Assert.False(Perception.HasLineOfSight(w, a, b), $"{a} sees {b}");
    }

    [Fact]
    public void LineOfSightIsSymmetric()
    {
        var w = DemoWorld.Create();
        var rng = new Random(20261224);
        int clear = 0, blocked = 0;
        for (int i = 0; i < 4000; i++)
        {
            Vec3d a, b;
            if (i % 2 == 0)
            {
                // Cell centres and corners: the awkward exact cases.
                a = new(rng.Next(12, 44) * 0.5, rng.Next(2, 14) * 0.5 + 0.1, rng.Next(12, 40) * 0.5);
                b = new(rng.Next(12, 44) * 0.5, rng.Next(2, 14) * 0.5 + 0.1, rng.Next(12, 40) * 0.5);
            }
            else
            {
                a = new(6 + rng.NextDouble() * 18, 1 + rng.NextDouble() * 6, 6 + rng.NextDouble() * 14);
                b = new(6 + rng.NextDouble() * 18, 1 + rng.NextDouble() * 6, 6 + rng.NextDouble() * 14);
            }
            bool ab = Perception.HasLineOfSight(w, a, b);
            Assert.Equal(ab, Perception.HasLineOfSight(w, b, a));
            if (ab) clear++; else blocked++;
        }
        Assert.True(clear > 200 && blocked > 200, $"clear {clear}, blocked {blocked}");
    }

    // ---- field of view ----

    [Fact]
    public void ViewConeHasEdgesAndRange()
    {
        var w = Floor();
        var eye = Eye(w, 10, 10);
        double fov = Math.PI / 2; // 45° either side

        Vec3d At(double degrees, double dist) =>
            new(eye.X + Math.Sin(degrees * Math.PI / 180) * dist, eye.Y, eye.Z + Math.Cos(degrees * Math.PI / 180) * dist);

        // Facing 0 looks along +Z.
        Assert.True(Perception.CanSee(w, eye, 0, fov, 8, At(0, 5)));
        Assert.True(Perception.CanSee(w, eye, 0, fov, 8, At(44, 5)));
        Assert.True(Perception.CanSee(w, eye, 0, fov, 8, At(-44, 5)));
        Assert.False(Perception.CanSee(w, eye, 0, fov, 8, At(46, 5)));
        Assert.False(Perception.CanSee(w, eye, 0, fov, 8, At(-46, 5)));
        Assert.False(Perception.CanSee(w, eye, 0, fov, 8, At(180, 5)));

        // Range.
        Assert.True(Perception.CanSee(w, eye, 0, fov, 8, At(10, 7.9)));
        Assert.False(Perception.CanSee(w, eye, 0, fov, 8, At(10, 8.1)));

        // Facing a quarter turn looks along +X; the wedge wraps correctly past ±180°.
        Assert.True(Perception.CanSee(w, eye, Math.PI / 2, fov, 8, new Vec3d(eye.X + 5, eye.Y, eye.Z)));
        Assert.False(Perception.CanSee(w, eye, Math.PI / 2, fov, 8, new Vec3d(eye.X, eye.Y, eye.Z + 5)));
        Assert.True(Perception.CanSee(w, eye, Math.PI, fov, 8, At(-170, 5)));
        Assert.True(Perception.CanSee(w, eye, -Math.PI, fov, 8, At(170, 5)));

        // Inside the wedge but behind a wall.
        WallZ(w, 13, 0, 23);
        Assert.False(Perception.CanSee(w, eye, 0, fov, 8, At(0, 5)));
        Assert.True(Perception.CanSee(w, eye, 0, fov, 8, At(0, 2)));
    }

    [Fact]
    public void VisibleCellsMatchTheSingleTargetTest()
    {
        var w = DemoWorld.Create();
        var eye = Eye(w, 13, 12);
        double facing = 0.7, fov = 2.0, range = 9;

        var cells = Perception.VisibleCells(w, eye, facing, fov, range);
        Assert.NotEmpty(cells);
        Assert.Equal(cells.Count, new HashSet<Int3>(cells).Count);
        foreach (var c in cells)
        {
            Assert.True(Perception.InViewCone(eye, facing, fov, range, Vec3d.CentreOf(c)), $"{c} outside the cone");
            Assert.True(Perception.CanSeeCell(w, eye, c));
            Assert.False(w.IsFullSolid(c));
        }

        // Nothing in the cone was missed.
        var set = new HashSet<Int3>(cells);
        for (int y = 1; y <= 3; y++)
        for (int z = 4; z <= 22; z++)
        for (int x = 4; x <= 22; x++)
        {
            var c = new Int3(x, y, z);
            bool expected = !w.IsFullSolid(c)
                && Perception.InViewCone(eye, facing, fov, range, Vec3d.CentreOf(c))
                && Perception.CanSeeCell(w, eye, c);
            Assert.Equal(expected, set.Contains(c));
        }

        // The caller-owned overload gives the same cells.
        var into = new HashSet<Int3>();
        Perception.VisibleCells(w, eye, facing, fov, range, into);
        Assert.True(into.SetEquals(cells));
    }

    [Fact]
    public void AGuardInTheHouseSeesTheRoomButNotBehindTheWall()
    {
        var w = DemoWorld.Create();

        // Looking west from the middle of the main room, away from the window.
        var eye = Eye(w, 12, 14);
        var seen = new HashSet<Int3>(Perception.VisibleCells(w, eye, -Math.PI / 2, 2.0, 20));
        Assert.Contains(new Int3(10, 1, 14), seen);  // inside, by the west wall
        Assert.Contains(new Int3(11, 2, 13), seen);
        Assert.DoesNotContain(new Int3(8, 1, 14), seen);  // outside, behind the wall
        Assert.DoesNotContain(new Int3(7, 2, 14), seen);
        Assert.DoesNotContain(new Int3(14, 1, 14), seen); // behind the guard
        Assert.DoesNotContain(new Int3(11, DemoWorld.UpperY, 14), seen); // upstairs

        // Looking south out of the front door: the path outside is seen, the lawn beside it is not.
        var atDoor = Eye(w, 14, 12);
        var standable = new HashSet<Int3>(
            Perception.VisibleCells(w, atDoor, Math.PI, 2.0, 20, VisibleCellFilter.Standable));
        Assert.Contains(new Int3(14, 1, 11), standable);
        Assert.Contains(new Int3(14, 1, 8), standable);
        Assert.DoesNotContain(new Int3(11, 1, 8), standable);
        Assert.DoesNotContain(new Int3(18, 1, 9), standable);
        Assert.All(standable, c => Assert.True(Nav.IsStandable(w, c)));

        // The interior wall hides the side room except through its doorway at z = 12.
        var all = new HashSet<Int3>(Perception.VisibleCells(w, Eye(w, 14, 12), 0, Full, 20));
        Assert.Contains(new Int3(18, 1, 12), all);
        Assert.DoesNotContain(new Int3(18, 1, 10), all);
    }

    // ---- light ----

    [Fact]
    public void LightFallsOffAndIsShadowedByAWall()
    {
        var w = Floor();
        using var light = new LightMap(w, ambient: 10);
        Assert.Equal(10, light.LightAt(new Int3(5, 1, 5)));

        int id = light.AddLight(new Int3(5, 1, 5), radius: 8, intensity: 200);
        byte at0 = light.LightAt(new Int3(5, 1, 5));
        byte at2 = light.LightAt(new Int3(7, 1, 5));
        byte at4 = light.LightAt(new Int3(9, 1, 5));
        Assert.Equal(210, at0);
        Assert.Equal(160, at2);
        Assert.Equal(110, at4);
        Assert.Equal(10, light.LightAt(new Int3(14, 1, 5)));  // beyond the radius
        Assert.Equal(10, light.LightAt(new Int3(5, 0, 5)));   // inside the ground
        Assert.Equal(1, light.Recomputes);

        // A wall between the lamp and x >= 8 puts that side in shadow.
        WallX(w, 8, 0, 23);
        Assert.Equal(160, light.LightAt(new Int3(7, 1, 5)));
        Assert.Equal(10, light.LightAt(new Int3(9, 1, 5)));
        Assert.Equal(10, light.LightAt(new Int3(8, 2, 7)));
        Assert.Equal(2, light.Recomputes);

        // Knock a hole in it: light comes through the hole, and only there.
        w.SetFace(new(8, 1, 5), Axis.X, 0);
        Assert.Equal(110, light.LightAt(new Int3(9, 1, 5)));
        Assert.Equal(10, light.LightAt(new Int3(9, 1, 9)));
        Assert.Equal(3, light.Recomputes);

        // Changes far from the lamp do not disturb it.
        w.SetSolid(new(20, 1, 20), w.Materials.Id("stone"));
        Assert.Equal(110, light.LightAt(new Int3(9, 1, 5)));
        Assert.Equal(3, light.Recomputes);

        Assert.True(light.RemoveLight(id));
        Assert.False(light.RemoveLight(id));
        Assert.Equal(10, light.LightAt(new Int3(5, 1, 5)));
    }

    [Fact]
    public void LightsAddUpAndCanBeMoved()
    {
        var w = Floor();
        using var light = new LightMap(w);
        int a = light.AddLight(new Int3(5, 1, 5), 10, 200);
        light.AddLight(new Int3(7, 1, 5), 10, 200);
        Assert.Equal(255, light.LightAt(new Int3(6, 1, 5))); // 180 + 180, capped
        Assert.Equal(2, light.Count);

        Assert.True(light.MoveLight(a, new Int3(40, 1, 40)));
        Assert.Equal(180, light.LightAt(new Int3(6, 1, 5)));
        Assert.Equal(200, light.LightAt(new Int3(40, 1, 40)));
        Assert.False(light.MoveLight(99, new Int3(0, 1, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => light.AddLight(new Int3(0, 1, 0), LightMap.MaxRadius + 1, 10));
    }

    [Fact]
    public void NoticeabilityDependsOnDistanceAndLight()
    {
        Assert.Equal(1.0, Perception.Noticeability(0, 10, 255), 9);
        Assert.Equal(0.1, Perception.Noticeability(0, 10, 0), 9);
        Assert.Equal(0.75, Perception.Noticeability(5, 10, 255), 9);
        Assert.Equal(0, Perception.Noticeability(10, 10, 255));
        Assert.Equal(0, Perception.Noticeability(12, 10, 255));
        Assert.True(Perception.Noticeability(3, 10, 200) > Perception.Noticeability(6, 10, 200));
        Assert.True(Perception.Noticeability(3, 10, 200) > Perception.Noticeability(3, 10, 40));

        // With the world: a lit intruder is noticed more than one in the dark, and not at all behind a wall.
        var w = Floor();
        using var light = new LightMap(w);
        light.AddLight(new Int3(10, 2, 14), 4, 255);
        var guard = Eye(w, 10, 10);
        var lit = new Vec3d(10.5, 2.0, 14.5);
        var dark = new Vec3d(14.5, 2.0, 10.5);
        double nLit = Perception.Noticeability(w, light, guard, 0, Full, 12, lit);
        double nDark = Perception.Noticeability(w, light, guard, 0, Full, 12, dark);
        Assert.True(nLit > 0.5, $"lit {nLit}");
        Assert.InRange(nDark, 0.01, 0.1);
        Assert.Equal(0, Perception.Noticeability(w, light, guard, Math.PI, Math.PI / 2, 12, lit)); // facing away

        WallZ(w, 12, 0, 23);
        Assert.Equal(0, Perception.Noticeability(w, light, guard, 0, Full, 12, lit));
    }

    // ---- sound ----

    [Fact]
    public void SoundCarriesInTheOpenAndIsBounded()
    {
        var w = Floor(40);
        var src = new Int3(20, 1, 20);
        var field = Sound.EmitSound(w, src, 10);

        Assert.Equal(10, field.At(src), 9);
        Assert.Equal(6, field.At(new Int3(24, 1, 20)), 9);
        Assert.Equal(10 - 3 * 1.415, field.At(new Int3(23, 1, 23)), 9); // diagonal steps, not a detour
        Assert.Equal(0, field.At(new Int3(31, 1, 20)));
        Assert.Equal(0, field.At(new Int3(20, 0, 20))); // the ground
        Assert.Equal(0, field.At(new Int3(200, 1, 20)));

        int count = 0;
        foreach (var (cell, loud) in field.Cells())
        {
            count++;
            Assert.InRange(loud, 0, 10);
            Assert.True(Vec3d.CentreOf(cell).DistanceTo(Vec3d.CentreOf(src)) <= 10 - loud + 1e-9, $"{cell} too loud");
            Assert.False(w.IsFullSolid(cell));
        }
        Assert.True(count > 500);

        // The same thing from a continuous position.
        Assert.Equal(6, Sound.EmitSound(w, new Vec3d(20.3, 1.9, 20.8), 10).At(new Int3(24, 1, 20)), 9);

        // The radius cap bounds even an absurdly loud sound.
        var capped = Sound.EmitSound(w, src, 1000, new SoundSettings { MaxRadius = 6 });
        Assert.True(capped.At(new Int3(26, 1, 20)) > 0);
        Assert.Equal(0, capped.At(new Int3(27, 1, 20)));
    }

    [Fact]
    public void SoundIsLouderThroughADoorThanThroughAWall()
    {
        var w = Floor();
        Room(w, 5, 5, 10, 10);
        // Doorway in the east wall.
        w.SetFace(new(11, 1, 7), Axis.X, 0);
        w.SetFace(new(11, 2, 7), Axis.X, 0);

        var src = new Int3(8, 1, 7);
        var byDoor = new Int3(12, 1, 7);     // 4 m east, through the doorway
        var behindWall = new Int3(4, 1, 7);  // 4 m west, through the wall
        var upstairs = new Int3(8, 4, 7);    // 3 m up, on top of the ceiling

        Assert.Equal(10, Sound.HearingAt(w, src, 14, byDoor), 9);
        Assert.Equal(2, Sound.HearingAt(w, src, 14, behindWall), 9);   // 14 − 4 m − 8 for the wall
        Assert.Equal(0, Sound.HearingAt(w, src, 11, behindWall));      // a quieter sound stays in the room
        Assert.Equal(7, Sound.HearingAt(w, src, 11, byDoor), 9);

        // Round the corner from the door is quieter than in front of it, but louder than through the wall.
        var roundCorner = new Int3(12, 1, 4);
        double corner = Sound.HearingAt(w, src, 14, roundCorner);
        Assert.InRange(corner, 2.1, 9.9);

        // The batch form: who hears it above a threshold, in the order given.
        var listeners = new[] { behindWall, byDoor, new Int3(22, 1, 22), upstairs };
        var hearers = Sound.Hearers(w, src, 14, listeners, threshold: 1.5);
        Assert.Equal(new[] { 0, 1, 3 }, hearers.Select(h => h.Index));
        Assert.Equal(2, hearers[0].Loudness, 9);
        Assert.Equal(10, hearers[1].Loudness, 9);
        // On the roof the sound arrives out of the door and up over the edge, not through the ceiling.
        Assert.InRange(hearers[2].Loudness, 1.5, 9.9);

        // Closing the doorway again leaves only the muffled path.
        w.SetFace(new(11, 1, 7), Axis.X, w.Materials.Id("brick"));
        w.SetFace(new(11, 2, 7), Axis.X, w.Materials.Id("brick"));
        Assert.Equal(2, Sound.HearingAt(w, src, 14, byDoor), 9);
        Assert.Equal(1, Sound.HearingAt(w, src, 14, upstairs), 9);     // 14 − 3 m − 10 for the ceiling
    }

    [Fact]
    public void SoundDoesNotPassThroughThickSolids()
    {
        var w = Floor();
        ushort stone = w.Materials.Id("stone");
        // A vault: solid shell one cell thick around a 3×3×3 chamber.
        w.SetSolidBox(new(9, 1, 9), new(13, 5, 13), stone);
        w.SetSolidBox(new(10, 1, 10), new(12, 3, 12), 0);

        var inside = new Int3(11, 1, 11);
        var outside = new Int3(7, 1, 11);
        Assert.Equal(0, Sound.HearingAt(w, inside, 30, outside));
        Assert.Equal(0, Sound.HearingAt(w, outside, 30, inside));
        Assert.True(Sound.HearingAt(w, inside, 30, new Int3(12, 3, 12)) > 25);

        foreach (var (cell, _) in Sound.EmitSound(w, inside, 30).Cells())
            Assert.True(cell.X is >= 10 and <= 12 && cell.Y is >= 1 and <= 3 && cell.Z is >= 10 and <= 12, $"leaked to {cell}");

        // Breach one block and it gets out.
        w.SetSolid(new(9, 1, 11), 0);
        Assert.True(Sound.HearingAt(w, inside, 30, outside) > 20);
    }

    [Fact]
    public void SingleListenerSearchAgreesWithTheFullField()
    {
        var w = DemoWorld.Create();
        var src = new Int3(13, 1, 12);
        var field = Sound.EmitSound(w, src, 16);
        int heard = 0;
        for (int y = 1; y <= 6; y += 1)
        for (int z = 2; z <= 26; z += 3)
        for (int x = 2; x <= 26; x += 3)
        {
            var c = new Int3(x, y, z);
            double full = field.At(c);
            Assert.Equal(full, Sound.HearingAt(w, src, 16, c));
            if (full > 0) heard++;
        }
        Assert.True(heard > 20);
        // Outside through the open door beats the same distance through the back wall.
        Assert.True(field.At(new Int3(14, 1, 7)) > field.At(new Int3(14, 1, 18)));
    }

    // ---- determinism ----

    [Fact]
    public void PerceptionIsDeterministic()
    {
        static string Run()
        {
            var w = DemoWorld.Create();
            var sb = new System.Text.StringBuilder();

            foreach (var c in Perception.VisibleCells(w, Perception.EyePosition(w, new Int3(13, 1, 12)), 2.4, 1.9, 20))
                sb.Append(c).Append(';');
            sb.Append('|');
            foreach (var c in Perception.VisibleCells(
                         w, Perception.EyePosition(w, new Int3(14, 1, 6)), 0, Full, 14, VisibleCellFilter.Standable))
                sb.Append(c).Append(';');
            sb.Append('|');

            using var light = new LightMap(w, 5);
            light.AddLight(new Int3(13, 2, 12), 9, 220);
            light.AddLight(new Int3(18, 5, 11), 6, 180);
            w.SetFace(new(13, 1, DemoWorld.HouseZ0), Axis.Z, 0);
            for (int y = 1; y <= 6; y++)
            for (int z = 6; z <= 20; z++)
            for (int x = 6; x <= 24; x++)
                sb.Append(light.LightAt(new Int3(x, y, z))).Append(',');
            sb.Append('|');

            foreach (var (cell, loud) in Sound.EmitSound(w, new Int3(13, 1, 12), 18).Cells())
                sb.Append(cell).Append('=').Append(loud.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(';');
            return sb.ToString();
        }

        string first = Run();
        Assert.True(first.Length > 10000);
        Assert.Equal(first, Run());
    }
}

internal static class Vec3dTestExtensions
{
    public static Vec3d With(this Vec3d v, double y) => new(v.X, y, v.Z);
}
