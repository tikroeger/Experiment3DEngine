using Sim;
using Sim.Ai;

namespace Opera;

/// <summary>
/// What is seen in the house at this moment, for the picture: how many eyes are on every cell of the floor. The rules do not use it, they ask
/// <see cref="OperaGame.Sees"/> about single places. It works a few people at a time, so when all heads turn it is right again a moment later.
/// </summary>
public sealed class LiveSight(OperaGame game)
{
    private readonly Dictionary<int, (Int3 Cell, double Facing, byte[] View, bool Staff)> _views = new();
    private readonly int[] _count = new int[OperaGame.FloorCells];
    private readonly List<int> _gone = new();
    private readonly HashSet<int> _here = new();

    /// <summary>Goes up when the picture has changed.</summary>
    public int Version { get; private set; }
    public int CountAt(Int3 cell) => OperaGame.FloorIndex(cell) is >= 0 and var i ? _count[i] : 0;

    public void Clear() => _views.Clear();

    /// <summary>Looks through at most so many new pairs of eyes, and counts anew if <paramref name="count"/> is set.</summary>
    public void Update(int most, bool count)
    {
        _here.Clear();
        foreach (var a in game.Sim.Agents)
        {
            if (a.TakenOut || a.Gone || a.Name == "It") continue;
            bool guest = a.Name is "guest" or "patron";
            if (guest && a.Moving) continue; // somebody who looks for a seat sees little of the house
            _here.Add(a.Id);
            if (_views.TryGetValue(a.Id, out var was) && was.Cell == a.Cell && was.Facing == a.Facing) continue;
            if (game.Forecast.KnownView(a.Cell, a.Facing, !guest) is not { } view)
            {
                if (most-- <= 0) continue;
                view = game.Forecast.ViewFrom(a.Cell, a.Facing, !guest);
            }
            _views[a.Id] = (a.Cell, a.Facing, view, !guest);
        }
        if (!count) return;
        foreach (int id in _views.Keys) if (!_here.Contains(id)) _gone.Add(id);
        foreach (int id in _gone) _views.Remove(id);
        _gone.Clear();
        Span<int> now = stackalloc int[OperaGame.FloorCells];
        now.Clear();
        for (int i = 0; i < now.Length; i++)
        {
            var cell = OperaGame.FloorCell(i);
            if (!game.IsInside(cell)) continue;
            int light = game.Sim.Lights.LightAt(cell);
            foreach (var (_, _, view, staff) in _views.Values)
                if (view[i] != 0 && Forecast.Shows(view[i], light, (staff ? OperaGame.StaffEyes : OperaGame.GuestEyes).MinLight)) now[i]++;
        }
        if (now.SequenceEqual(_count)) return;
        now.CopyTo(_count);
        Version++;
    }
}
