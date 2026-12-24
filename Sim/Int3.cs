namespace Sim;

/// <summary>Integer cell coordinate. Y is up; one cell is a 1 m cube.</summary>
public readonly record struct Int3(int X, int Y, int Z)
{
    public static readonly Int3 Zero = new(0, 0, 0);
    public static readonly Int3 Up = new(0, 1, 0);
    public static readonly Int3 Down = new(0, -1, 0);

    // Cells are the key of nearly every lookup in the simulation, so hashing is kept cheap.
    public bool Equals(Int3 other) => X == other.X && Y == other.Y && Z == other.Z;
    public override int GetHashCode() => unchecked(X * 73856093 ^ Y * 19349663 ^ Z * 83492791);

    public static Int3 operator +(Int3 a, Int3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Int3 operator -(Int3 a, Int3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
}
