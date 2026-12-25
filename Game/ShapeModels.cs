using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>
/// A plain model for things that are no boxes (<see cref="EntityDef.Shape"/>) and have none of their own: as few blocks as fill their cells, darker where they stand, with a
/// yellow plate at every place where they are worked at (<see cref="EntityDef.WorkPlaces"/>).
/// </summary>
public static class ShapeModels
{
    private const float Gap = 0.05f;

    public static readonly EntityModel Blocks = new(shape =>
    {
        var b = new ModelBuilder();
        var def = shape.Def;
        var color = shape.Tint ?? new Color(0.36f, 0.42f, 0.40f);
        Material body = b.Paint(color, 0.6f), foot = b.Paint(color.Darkened(0.35f), 0.8f), sign = b.Paint(new Color(0.80f, 0.62f, 0.18f), 0.6f);
        var feet = new HashSet<Int3>(def.Foundation ?? new List<Int3>());
        // Counted from the lowest corner; the origin of the model is in the middle of the footprint.
        Vector3 At(float x, float y, float z) => new(x - def.Size.X / 2f, y, z - def.Size.Z / 2f);

        foreach (var (low, high) in Boxes(def.Shape!, feet))
        {
            var size = new Vector3(high.X - low.X + 1, high.Y - low.Y + 1, high.Z - low.Z + 1);
            b.Add(ModelKit.Box(feet.Contains(low) ? foot : body, size - Vector3.One * Gap, 0.06f), At(low.X + size.X / 2, low.Y + size.Y / 2, low.Z + size.Z / 2));
        }
        var cells = new HashSet<Int3>(def.Shape!);
        foreach (var place in def.WorkPlaces)
            foreach (var d in new Int3[] { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1) })
            {
                if (cells.Contains(place.At + d)) continue;
                var plate = new Vector3(d.X == 0 ? 0.36f : 0.05f, 0.36f, d.Z == 0 ? 0.36f : 0.05f);
                b.Add(ModelKit.Box(sign, plate, 0.01f), At(place.At.X + 0.5f + d.X * 0.5f, place.At.Y + 0.6f, place.At.Z + 0.5f + d.Z * 0.5f));
            }
        var node = b.Build("Blocks");
        if (shape.Variant is 1) node.Rotation = new Vector3(0, Mathf.Pi, 0);
        return node;
    }) { Variant = (e, _) => e.Rotation & 1 };

    /// <summary>The cells as boxes: each begins at the first cell that is left and grows along x, then z, then up, as far as all of it is there and of one kind.</summary>
    private static List<(Int3 Low, Int3 High)> Boxes(IReadOnlyList<Int3> shape, HashSet<Int3> feet)
    {
        var left = new HashSet<Int3>(shape);
        var order = new List<Int3>(shape);
        order.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.X.CompareTo(b.X));
        var boxes = new List<(Int3, Int3)>();
        foreach (var low in order)
        {
            if (!left.Contains(low)) continue;
            bool foot = feet.Contains(low);
            var high = low;
            foreach (var way in new Int3[] { new(1, 0, 0), new(0, 0, 1), new(0, 1, 0) })
                while (All(low, high + way)) high += way;
            Each(low, high, c => { left.Remove(c); return true; });
            boxes.Add((low, high));

            bool All(Int3 from, Int3 to) => Each(from, to, c => left.Contains(c) && feet.Contains(c) == foot);
        }
        return boxes;
    }

    private static bool Each(Int3 from, Int3 to, System.Func<Int3, bool> with)
    {
        for (int y = from.Y; y <= to.Y; y++)
            for (int z = from.Z; z <= to.Z; z++)
                for (int x = from.X; x <= to.X; x++)
                    if (!with(new(x, y, z))) return false;
        return true;
    }
}
