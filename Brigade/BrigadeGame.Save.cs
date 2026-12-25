using System.Text;
using Sim;
using Sim.Rules;

namespace Brigade;

public sealed partial class BrigadeGame
{
    private const string SaveKey = "brigade";
    private const int SaveVersion = 2; // 2: where somebody is said to be
    private const uint FileMark = 0x31475242; // "BRG1"

    /// <summary>
    /// The engine saves what is its own: the house, fire, smoke, agents, the pools and the dice. The game adds who
    /// is in which state and at what, the hose, and what has been said. What follows from the call and its seed
    /// (<see cref="Setup"/>) is made anew and not saved.
    /// </summary>
    private void SetUpSaving()
    {
        World.AttachState(SaveKey, SaveVersion, WriteState, ReadState);
        World.Loaded += () =>
        {
            IndexNames();
            _dangerFire = -1;
            _mind = Rules.Chance.Stream("minds");
            _embers = Rules.Chance.Stream("embers");
            _tank = Rules.Stats.Get(RuleOwner.Game, "tank");
            _bodies.Clear();
            foreach (var p in _people)
            {
                var owner = RuleOwner.Of(p.Agent);
                _bodies.Add((Rules.Stats.Get(owner, "health"), Rules.Stats.Get(owner, "breath"), Rules.Stats.Get(owner, "life"), Rules.Stats.Find(owner, "mask")));
            }
        };
    }

    private void WriteState(BinaryWriter w)
    {
        w.Write(_people.Count);
        foreach (var p in _people)
        {
            w.Write((byte)p.State);
            w.Write((byte)p.Task.Kind); Write(w, p.Task.Cell); w.Write(p.Task.Target); w.Write(p.Task.Zone);
            Write(w, p.Path);
            w.Write(p.Busy); w.Write(p.BusyOf); w.Write(p.Feeling); w.Write(p.FeltDoor);
            w.Write(p.Crawls); w.Write(p.ShutsDoors); w.Write(p.Leader); w.Write(p.Carrying); w.Write(p.DoorBehind);
            w.Write(p.Found); w.Write(p.Reported); w.Write(p.Waits); w.Write(p.SeenAt); w.Write(p.CalledAt); w.Write(p.HeardAt);
            w.Write(p.SaidAt != null); Write(w, p.SaidAt ?? default);
        }
        w.Write(_notices.Count);
        foreach (var n in _notices) { w.Write(n.Tick); w.Write(n.Text); Write(w, n.At); w.Write(n.Bad); }
        w.Write(_searched.Count);
        foreach (string room in _searched) w.Write(room);
        w.Write(_creaking.Count);
        foreach (var piece in _creaking) { Write(w, piece.Cell); w.Write((byte)piece.Part); }
        Write(w, _hose);
        w.Write(_holder); w.Write(_helper);
        w.Write(SprayAt != null); Write(w, SprayAt ?? default);
        w.Write(SprayHits != null); Write(w, SprayHits ?? default);
        w.Write(OnHydrant); w.Write(PutOut);
        w.Write(_soaked.Count);
        foreach (int cell in _soaked) w.Write(cell);
        w.Write(_burntOut.Count);
        foreach (string room in _burntOut) w.Write(room);
        w.Write(Standing); w.Write(_quiet);
        w.Write(Result != null);
        if (Result is { } e)
        {
            w.Write(e.Title); w.Write(e.Why);
            foreach (int n in new[] { e.Saved, e.People, e.CrewLost, e.Standing, e.Soaked, e.Points, e.Best, e.Seconds }) w.Write(n);
        }
        WriteStory(w);
    }

    private Action ReadState(BinaryReader r, int version)
    {
        if (r.ReadInt32() != _people.Count) throw new InvalidDataException("The save is of another household");
        var set = new List<Action>();
        foreach (var p in _people)
        {
            var state = (PersonState)Number(r.ReadByte(), 0, (int)PersonState.Dead);
            var task = new PersonTask((TaskKind)Number(r.ReadByte(), 0, (int)TaskKind.Help), ReadCell(r), r.ReadInt32(), r.ReadString());
            if (task.Kind is TaskKind.Take or TaskKind.Help) Number(task.Target, 0, _people.Count - 1);
            if (task.Kind == TaskKind.Search && !World.Zones.Has(task.Zone)) throw new InvalidDataException("The save names a room that is not there");
            var path = ReadCells(r);
            int busy = Number(r.ReadInt32(), 0, 100_000), busyOf = Number(r.ReadInt32(), 0, 100_000);
            bool feeling = r.ReadBoolean();
            int felt = r.ReadInt32();
            bool crawls = r.ReadBoolean(), shuts = r.ReadBoolean();
            int leader = Someone(r), carrying = Someone(r), behind = r.ReadInt32();
            bool found = r.ReadBoolean(), reported = r.ReadBoolean(), waits = r.ReadBoolean();
            long seen = r.ReadInt64(), called = r.ReadInt64(), heard = r.ReadInt64();
            bool isSaid = version >= 2 && r.ReadBoolean();
            var said = version >= 2 ? ReadCell(r) : default;
            if (state == PersonState.Carried && leader < 0) throw new InvalidDataException("The save has somebody carried by nobody");
            set.Add(() =>
            {
                (p.State, p.Task, p.Path) = (state, task, path);
                (p.Busy, p.BusyOf, p.Feeling, p.FeltDoor) = (busy, busyOf, feeling, felt);
                (p.Crawls, p.ShutsDoors, p.Leader, p.Carrying, p.DoorBehind) = (crawls, shuts, leader, carrying, behind);
                (p.Found, p.Reported, p.Waits, p.SeenAt, p.CalledAt, p.HeardAt) = (found, reported, waits, seen, called, heard);
                p.SaidAt = isSaid ? said : null;
            });
        }
        var notices = Many(r, 100, () => new Notice(r.ReadInt64(), r.ReadString(), ReadCell(r), r.ReadBoolean()));
        var searched = Many(r, 1000, r.ReadString);
        var creaking = Many(r, 100_000, () => new Piece(ReadCell(r), (PiecePart)Number(r.ReadByte(), 0, 3)));
        var hose = ReadCells(r);
        if (hose.Count == 0) throw new InvalidDataException("The save has no hose");
        int holder = Someone(r), helper = Someone(r);
        bool sprays = r.ReadBoolean();
        var at = ReadCell(r);
        bool hits = r.ReadBoolean();
        var where = ReadCell(r);
        bool hydrant = r.ReadBoolean();
        int putOut = r.ReadInt32();
        var soaked = Many(r, 1_000_000, r.ReadInt32);
        var burnt = Many(r, 1000, r.ReadString);
        int standing = Number(r.ReadInt32(), 0, 100), quiet = r.ReadInt32();
        CallResult? result = null;
        if (r.ReadBoolean())
            result = new(r.ReadString(), r.ReadString(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        var story = ReadStory(r);
        return () =>
        {
            foreach (var one in set) one();
            story();
            Refill(_notices, notices);
            Refill(_searched, searched);
            Refill(_creaking, creaking);
            Refill(_hose, hose);
            Refill(_soaked, soaked);
            Refill(_burntOut, burnt);
            (_holder, _helper, SprayAt, SprayHits) = (holder, helper, sprays ? at : null, hits ? where : null);
            (OnHydrant, PutOut, Standing, _quiet, Result) = (hydrant, putOut, standing, quiet, result);
        };
    }

    private static void Refill<T>(ICollection<T> into, List<T> from)
    {
        into.Clear();
        foreach (var item in from) into.Add(item);
    }

    private static int Number(int value, int min, int max) => value >= min && value <= max ? value : throw new InvalidDataException("The save is damaged: a number is out of range");
    private int Someone(BinaryReader r) => Number(r.ReadInt32(), -1, _people.Count - 1);

    private static List<T> Many<T>(BinaryReader r, int atMost, Func<T> read)
    {
        int count = Number(r.ReadInt32(), 0, atMost);
        var list = new List<T>(Math.Min(count, 1024));
        for (int i = 0; i < count; i++) list.Add(read());
        return list;
    }

    private static void Write(BinaryWriter w, Int3 c) { w.Write(c.X); w.Write(c.Y); w.Write(c.Z); }
    private static void Write(BinaryWriter w, List<Int3> cells) { w.Write(cells.Count); foreach (var c in cells) Write(w, c); }
    private static Int3 ReadCell(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
    private static List<Int3> ReadCells(BinaryReader r) => Many(r, 100_000, () => ReadCell(r));

    /// <summary>Which call and which night it is, and then the world.</summary>
    public void Save(Stream stream)
    {
        using (var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(FileMark);
            w.Write(Options.Call);
            w.Write(Options.Seed);
            w.Write(Options.Residents);
            w.Write(Options.Fire);
        }
        WorldSerializer.Save(World, stream);
    }

    private static BrigadeOptions ReadHeader(Stream stream)
    {
        using var r = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        try
        {
            if (r.ReadUInt32() != FileMark) throw new InvalidDataException("This is not a save of this game");
            return new BrigadeOptions { Call = r.ReadString(), Seed = r.ReadUInt64(), Residents = r.ReadBoolean(), Fire = r.ReadBoolean() };
        }
        catch (Exception e) when (e is FormatException or ArgumentException) { throw new InvalidDataException("The save is damaged", e); }
    }

    /// <summary>A new game from a save of any call.</summary>
    public static BrigadeGame Open(Stream stream)
    {
        var options = ReadHeader(stream);
        if (CallBook.Load().Calls.All(c => c.Name != options.Call)) throw new InvalidDataException($"The save is of a call that is not known: {options.Call}");
        var game = new BrigadeGame(options, forSave: true);
        game.LoadWorld(stream);
        return game;
    }

    /// <summary>
    /// Goes on from a save of the same call and night. If it is no good, or of another one (see <see cref="Open"/>), this
    /// throws an <see cref="InvalidDataException"/> or another <see cref="IOException"/>, and the game goes on as it was.
    /// </summary>
    public void Load(Stream stream)
    {
        var options = ReadHeader(stream);
        if (options != Options) throw new InvalidDataException("The save is of another call");
        using var before = new MemoryStream();
        WorldSerializer.Save(World, before);
        try { LoadWorld(stream); }
        catch (InvalidDataException e) when (e.InnerException is AggregateException)
        {
            before.Position = 0;
            WorldSerializer.LoadInto(World, before);
            throw;
        }
    }

    private void LoadWorld(Stream stream)
    {
        try { WorldSerializer.LoadInto(World, stream); }
        catch (AggregateException e) { throw new InvalidDataException("The save could not be gone on from", e); }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or OutOfMemoryException) { throw new InvalidDataException("The save is damaged", e); }
    }
}
