using Sim;
using Sim.Rules;

namespace Tide;

public sealed partial class TideGame
{
    private const string SaveKey = "tide";

    /// <summary>
    /// Nearly everything is saved by whoever it belongs to: the world with its water and things, agents, minds, stats, the
    /// scenario. The game adds how far the tide has come, what became of people, and what was tried and noted down. The
    /// riddle follows from the seed, which the rules toolkit saves.
    /// </summary>
    private void SetUpSaving()
    {
        World.Reloaded += () => Put(new Saved());
        World.AttachState(SaveKey, 1, w =>
        {
            w.Write(_tideTicks);
            foreach (int n in new[] { _level, _leapLeft, _leapt, _ebbed, _nextComes, _called }) w.Write(n);
            w.Write(_ebbing);
            w.Write(_unsettled);
            w.Write(_tried);
            foreach (byte mark in _marks) w.Write(mark);
            w.Write(_strained.Count);
            foreach (var (door, steps) in _strained)
            {
                w.Write(door);
                w.Write(steps);
            }
            w.Write(_dissolving.Count);
            foreach (int id in _dissolving) w.Write(id);
            w.Write(_party.Count);
            foreach (var who in _party)
            {
                w.Write((byte)who.State);
                foreach (int n in new[] { who.CarriedBy, who.Left, who.Used }) w.Write(n);
                w.Write(who.Ran);
            }
        }, (r, _) =>
        {
            var read = Read(r);
            return () => Put(read);
        });
        World.Loaded += () =>
        {
            _oil = Rules.Stats.Get(RuleOwner.Game, "oil");
            Puzzle = MakePuzzle();
        };
    }

    private sealed class Saved
    {
        public long TideTicks;
        public int Level = Units(Tide[0].Level), LeapLeft, Leapt, Ebbed, NextComes = 80 * 60, Called;
        public bool Ebbing, Unsettled = true;
        public ulong Tried;
        public byte[] Marks = new byte[12];
        public List<(int, int)> Strained = new();
        public List<int> Dissolving = new();
        public List<(MemberState State, int CarriedBy, int Left, int Used, bool Ran)> Party = new();
    }

    private Saved Read(BinaryReader r)
    {
        static int Within(int n, int low, int high) => n >= low && n <= high ? n : throw new InvalidDataException("The block of the evening is damaged");
        static bool Flag(BinaryReader r) => Within(r.ReadByte(), 0, 1) == 1;
        const int Long = 1 << 28;
        var s = new Saved { TideTicks = r.ReadInt64() };
        if (s.TideTicks is < 0 or > 1L << 40) throw new InvalidDataException("The block of the evening is damaged");
        s.Level = Within(r.ReadInt32(), -Metre, 40 * Metre);
        s.LeapLeft = Within(r.ReadInt32(), 0, Long);
        s.Leapt = Within(r.ReadInt32(), 0, Long);
        s.Ebbed = Within(r.ReadInt32(), 0, Long);
        s.NextComes = Within(r.ReadInt32(), -Long, Long);
        s.Called = Within(r.ReadInt32(), 0, Answer.Count);
        s.Ebbing = Flag(r);
        s.Unsettled = Flag(r);
        s.Tried = r.ReadUInt64();
        for (int i = 0; i < s.Marks.Length; i++) s.Marks[i] = (byte)Within(r.ReadByte(), 0, 2);
        for (int i = 0, n = Within(r.ReadInt32(), 0, 100); i < n; i++) s.Strained.Add((Within(r.ReadInt32(), 0, int.MaxValue), Within(r.ReadInt32(), 0, Long)));
        for (int i = 0, n = Within(r.ReadInt32(), 0, 100); i < n; i++) s.Dissolving.Add(Within(r.ReadInt32(), 0, int.MaxValue));
        if (r.ReadInt32() != _party.Count) throw new InvalidDataException("The save is of another party");
        for (int i = 0; i < _party.Count; i++)
        {
            var state = (MemberState)Within(r.ReadByte(), 0, (int)MemberState.Away);
            s.Party.Add((state, Within(r.ReadInt32(), -1, _party.Count - 1), Within(r.ReadInt32(), -Long, Long), Within(r.ReadInt32(), -Long, Long), Flag(r)));
        }
        return s;
    }

    private void Put(Saved s)
    {
        (_tideTicks, _level, _leapLeft, _leapt, _ebbed, _nextComes, _called) = (s.TideTicks, s.Level, s.LeapLeft, s.Leapt, s.Ebbed, s.NextComes, s.Called);
        (_ebbing, _unsettled, _tried) = (s.Ebbing, s.Unsettled, s.Tried);
        s.Marks.CopyTo(_marks, 0);
        _strained.Clear();
        foreach (var (door, steps) in s.Strained) _strained[door] = steps;
        _dissolving.Clear();
        _dissolving.AddRange(s.Dissolving);
        foreach (var who in _party)
        {
            var p = who.Index < s.Party.Count ? s.Party[who.Index] : (MemberState.Well, -1, 0, 0, false);
            (who.State, who.CarriedBy, who.Left, who.Used, who.Ran) = p;
        }
    }

    public void Save(Stream stream) => WorldSerializer.Save(World, stream);

    /// <summary>
    /// Goes on from a save. If it is no good this throws an <see cref="InvalidDataException"/> or another
    /// <see cref="IOException"/>, whatever is wrong with it, and the game goes on as it was.
    /// </summary>
    public void Load(Stream stream)
    {
        using var before = new MemoryStream();
        Save(before);
        try
        {
            WorldSerializer.LoadInto(World, stream);
            // A sound file, but not one of this game.
            if (!_party.All(m => Sim.AgentById(m.Index) != null)) throw new AggregateException("There is no party in it");
        }
        catch (AggregateException e)
        {
            // It was read and put in place, and then something could not follow: back to where we were.
            before.Position = 0;
            WorldSerializer.LoadInto(World, before);
            throw new InvalidDataException("The save could not be gone on from", e);
        }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or OutOfMemoryException)
        {
            throw new InvalidDataException("The save is damaged", e); // refused while reading: nothing has changed
        }
    }
}
