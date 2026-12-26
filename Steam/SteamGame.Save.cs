using Sim;

namespace Steam;

public sealed partial class SteamGame
{
    private const string SaveKey = "steam";

    /// <summary>World, plant, people and clock are saved by whoever they belong to; here is what the game adds: money, customers, drawings.</summary>
    private void SetUpSaving() => World.AttachState(SaveKey, 9, w =>
    {
        w.Write(LevelName);
        w.Write(Level.Edition);
        w.Write((byte)Phase);
        w.Write((byte)((Done ? 1 : 0) | (Helped ? 2 : 0) | (Praised ? 4 : 0)));
        w.Write(_netTick);
        w.Write(_steps);
        foreach (long n in new[] { _atDawn.Held, _atDawn.Fired, _atDawn.Brought, _atDawn.Worked, _atDawn.ToRooms, _atDawn.Vented }) w.Write(n);
        Purse.Write(w);
        foreach (var c in _customers) c.Write(w);
        w.Write(_drawings.Count);
        foreach (string d in _drawings.Order(StringComparer.Ordinal)) w.Write(d);
        w.Write(_workers.Count);
        foreach (var (agent, since) in _workers) { w.Write(agent); w.Write(since); }
        w.Write(_heaterAtDawn);
        w.Write(_waiting ?? "");
        w.Write((byte)((_spat ? 1 : 0) | (_turned ? 2 : 0)));
        w.Write(_listened.Count);
        foreach (string fault in _listened) w.Write(fault);
        w.Write(_cured.Count);
        foreach (var (fault, times) in _cured) { w.Write(fault); w.Write(times); }
        w.Write(_notes.Count);
        foreach (string note in _notes) w.Write(note);
        w.Write(_wishes.Count);
        foreach (var wish in _wishes)
        {
            w.Write((byte)wish.State);
            w.Write(Array.IndexOf(Level.Rushes, wish.Def));
            foreach (long n in new[] { wish.Wanted, wish.Got, wish.Cents, wish.Since }) w.Write(n);
        }
        w.Write(_errands.Count);
        foreach (var (thing, fault, opening) in _errands) { w.Write(thing); w.Write(fault); w.Write(opening); }
        w.Write(_hush.Count);
        foreach (var (fault, until) in _hush) { w.Write(fault); w.Write(until); }
        w.Write(_burnt.Count);
        foreach (var (fire, last) in _burnt.OrderBy(f => f.Key)) { w.Write(fire); w.Write(last); }
    }, (r, version) =>
    {
        if (r.ReadString() is var level && level != LevelName) throw new InvalidDataException($"The save is of another level: {level}");
        // Its plant would stand where this map has other things.
        if (version < 3 || r.ReadInt32() != Level.Edition) throw new InvalidDataException("The save is of an older map of this level; please begin the level again");
        var phase = (SteamPhase)r.ReadByte();
        int flags = r.ReadByte();
        long tick = r.ReadInt64();
        int steps = r.ReadInt32();
        long[] heat = Enumerable.Range(0, 6).Select(_ => r.ReadInt64()).ToArray();
        var purse = Purse.Read(r, version < 6 ? 8 : Enum.GetValues<Entry>().Length); // since version 6 threads break
        var customers = _customers.Select(_ => Steam.Customer.Read(r, version)).ToArray();
        var drawings = List(() => r.ReadString());
        var workers = List(() => (r.ReadInt32(), r.ReadInt32()));
        long heater = r.ReadInt64();
        string waiting = r.ReadString();
        int known = r.ReadByte();
        var listened = List(() => r.ReadString());
        var cured = List(() => (r.ReadString(), r.ReadInt32()));
        var notes = List(() => r.ReadString());
        // Since version 7 there may be several wishes a day; before that there was always exactly one, or an empty one.
        Wish? ReadWish()
        {
            var (state, of, wanted, got, cents) = ((RushState)r.ReadByte(), r.ReadInt32(), r.ReadInt64(), r.ReadInt64(), r.ReadInt64());
            long since = version < 9 ? -1 : r.ReadInt64(); // since version 9 it is known when they asked
            if (!Enum.IsDefined(state) || of < -1 || of >= Level.Rushes.Length || wanted < 0 || got < 0 || cents < 0 || version >= 9 && since is < 0 or > 24 * 3600) throw new InvalidDataException("The save is damaged: a wish");
            return of < 0 ? null : new Wish(Level.Rushes[of]) { State = state, Wanted = wanted, Got = got, Cents = cents, Since = since < 0 ? Level.Rushes[of].AsksAt : since };
        }
        var wishes = version < 7 ? [ReadWish()] : List(ReadWish);
        if (wishes.OfType<Wish>().GroupBy(w => w.Def).Any(g => g.Count() > 1)) throw new InvalidDataException("The save is damaged: wishes");
        // Since version 4 people are sent about.
        var errands = version < 4 ? [] : List(() => new Errand(r.ReadInt32(), r.ReadString(), r.ReadInt32()));
        var hush = version < 4 ? [] : List(() => (r.ReadString(), r.ReadInt64()));
        // Since version 5 it is known which fires have just gone out.
        var burnt = version < 5 ? [] : List(() => (r.ReadInt32(), r.ReadInt64()));
        if (burnt.Select(b => b.Item1).Distinct().Count() < burnt.Count) throw new InvalidDataException("The save is damaged: fires");
        if (errands.Count > MostErrands || errands.Any(e => e.Opening is < 0 or > 1000 || e.Fault != "" && Sim.Machines.Faults.DefOf(e.Fault) == null) || hush.Select(h => h.Item1).Distinct().Count() < hush.Count) throw new InvalidDataException("The save is damaged: errands");
        if (known > 3 || cured.Any(c => c.Item2 < 1) || cured.Select(c => c.Item1).Distinct().Count() < cured.Count) throw new InvalidDataException("The save is damaged: what was learnt");
        if (waiting != "" && Level.Sets.All(s => s.Name != waiting)) throw new InvalidDataException("The save is damaged: what is to be built");
        if (!Enum.IsDefined(phase) || flags > 7 || steps is < 0 or >= StepsASecond || purse.Owed < 0) throw new InvalidDataException("The save is damaged: the day");
        return () =>
        {
            (Phase, Done, Helped, _netTick, _steps) = (phase, (flags & 1) != 0, (flags & 2) != 0, tick, steps);
            Praised = (flags & 5) != 0; // before there were great orders one won a level with such a day
            _atDawn = new(heat[0], heat[1], heat[2], heat[3], heat[4], heat[5]);
            Purse.Restore(purse);
            for (int i = 0; i < customers.Length; i++)
            {
                _customers[i].Restore(customers[i]);
                (_customers[i].Thing, _customers[i].Node) = (null, null);
            }
            _drawings.Clear();
            _drawings.UnionWith(drawings);
            _workers.Clear();
            _workers.AddRange(workers);
            _heaterAtDawn = heater;
            _waiting = waiting == "" ? null : waiting;
            _burnt.Clear();
            _whereTo.Clear();
            _affords = default;
            _sets = default;
            foreach (var (fire, last) in burnt) _burnt.Add(fire, last);
            (_spat, _turned) = ((known & 1) != 0, (known & 2) != 0);
            _listened.Clear();
            _listened.UnionWith(listened);
            _notes.Clear();
            _notes.AddRange(notes);
            _cured.Clear();
            foreach (var (fault, times) in cured) _cured.Add(fault, times);
            _errands.Clear();
            _errands.AddRange(errands);
            foreach (int fire in _burnt.Keys) _whereTo[fire] = StokerIsAway; // not in the save; whoever was away then is mostly still away
            _hush.Clear();
            foreach (var (fault, until) in hush) _hush.Add(fault, until);
            _wishes.Clear();
            _wishes.AddRange(wishes.OfType<Wish>());
        };

        List<T> List<T>(Func<T> read)
        {
            int count = r.ReadInt32();
            if (count is < 0 or > 10_000) throw new InvalidDataException("The save is damaged: a list");
            var list = new List<T>(count);
            for (int i = 0; i < count; i++) list.Add(read());
            return list;
        }
    });

    public void Save(Stream stream) => WorldSerializer.Save(World, stream);

    /// <summary>
    /// Goes on from a save. If it is no good this throws an <see cref="InvalidDataException"/> or another
    /// <see cref="IOException"/>, whatever is wrong with it, and the game goes on as it was.
    /// </summary>
    public void Load(Stream stream)
    {
        int? trapped = Find("trap")?.Rotation;
        using var before = new MemoryStream();
        Save(before);
        try { WorldSerializer.LoadInto(World, stream); }
        catch (AggregateException e) { throw GoneBack(e); }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or OutOfMemoryException)
        {
            throw new InvalidDataException("The save is damaged", e); // refused while reading: nothing has changed
        }
        string? missing = _customers.Select(c => c.Name).Append("coal").FirstOrDefault(name => Find(name) == null);
        if (missing != null) throw GoneBack(new KeyNotFoundException($"There is no '{missing}' in it"));
        // In the first saves of this map the trap stood with its back to the pipe, which then filled with water in three days.
        if (trapped is { } right && Find("trap") is { } trap && trap.Rotation != right) World.Entities.PlaceInCells(trap, trap.Cell, right);
        Sim.Networks.LoadPendingState();

        InvalidDataException GoneBack(Exception why)
        {
            before.Position = 0;
            WorldSerializer.LoadInto(World, before);
            return new InvalidDataException("The save could not be gone on from", why);
        }
    }
}
