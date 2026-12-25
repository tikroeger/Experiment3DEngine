using Sim;

namespace Opera;

public sealed partial class OperaGame
{
    private const string SaveKey = "opera";
    private const int SaveVersion = 2;

    /// <summary>
    /// The house, everybody in it, what they carry out and the light are saved by whoever they belong to. This block holds the evening:
    /// where it stands, who sits where, what It is about and the bills.
    /// </summary>
    private void SetUpSaving()
    {
        World.AttachState(SaveKey, SaveVersion, Write, Read);
        World.Loaded += () =>
        {
            FindThings();
            ForgetViews();
        };
    }

    public void Save(Stream stream) => WorldSerializer.Save(World, stream);

    /// <summary>
    /// Goes on from a save. If it is no good this throws an <see cref="InvalidDataException"/> or another
    /// <see cref="IOException"/>, and the game goes on as it was.
    /// </summary>
    public void Load(Stream stream)
    {
        using var before = new MemoryStream();
        Save(before);
        try
        {
            WorldSerializer.LoadInto(World, stream);
        }
        catch (AggregateException e)
        {
            throw GoneBack(e); // it was read and put in place, and then something could not follow
        }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or OutOfMemoryException)
        {
            throw new InvalidDataException("The save is damaged", e); // refused while reading: nothing has changed
        }
        if (Missing() is { } missing) throw GoneBack(new KeyNotFoundException($"There is no '{missing}' in it"));

        InvalidDataException GoneBack(Exception why)
        {
            before.Position = 0;
            WorldSerializer.LoadInto(World, before);
            return new InvalidDataException("The save could not be gone on from", why);
        }
    }

    /// <summary>What the rules cannot do without and a file lacks.</summary>
    private string? Missing()
    {
        foreach (var w in Weak.All) if (w.Key != Weak.Singer && ThingOf(w.Key) == null) return w.Key;
        foreach (var r in Relic.All) if (!_relics.ContainsKey(r.Key)) return r.Key;
        foreach (int id in _hands.Select(h => h.AgentId).Append(_singerId).Concat(_shades.Select(x => x.AgentId)).Concat(_guests.Select(g => g.AgentId)).Concat(_ushers.Select(u => u.AgentId)))
            if (Sim.AgentById(id) == null) return $"agent {id}";
        return _shades.Any(x => x.Lamp >= 0 && World.Entities.Get(x.Lamp) == null) ? "lamp" : null;
    }

    // ---- the block ----

    private static void Write(BinaryWriter w, Int3 c)
    {
        w.Write(c.X); w.Write(c.Y); w.Write(c.Z);
    }
    private static Int3 Cell(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());

    private static void Write(BinaryWriter w, IReadOnlyCollection<string> texts)
    {
        w.Write(texts.Count);
        foreach (string t in texts) w.Write(t);
    }

    private static List<T> Many<T>(BinaryReader r, Func<BinaryReader, T> one)
    {
        int n = r.ReadInt32();
        if (n is < 0 or > 10000) throw new InvalidDataException("A number in the save is damaged");
        var list = new List<T>(n);
        for (int i = 0; i < n; i++) list.Add(one(r));
        return list;
    }

    private static T Named<T>(IEnumerable<T> all, Func<T, string> name, string wanted) where T : class =>
        all.FirstOrDefault(x => name(x) == wanted) ?? throw new InvalidDataException($"The save speaks of '{wanted}', which this version does not know");

    private static T Kind<T>(BinaryReader r) where T : struct, Enum
    {
        var value = (T)Enum.ToObject(typeof(T), r.ReadByte());
        return Enum.IsDefined(value) ? value : throw new InvalidDataException("A kind in the save is damaged");
    }

    private void Write(BinaryWriter w)
    {
        w.Write(Seed);
        w.Write((byte)Phase); w.Write((byte)Ending); w.Write((byte)EveningIndex); w.Write((byte)HouseLight);
        w.Write(Money); w.Write(Reputation); w.Write(_notToUndo);
        w.Write(_patronLost); w.Write(_singerScared); w.Write(_sated);
        w.Write((byte)Part); w.Write(PartTicks); w.Write(Applause); w.Write(Spares);
        w.Write(_guests.Count);
        foreach (var g in _guests)
        {
            w.Write(g.AgentId); Write(w, g.Seat); w.Write(g.Price); w.Write(g.Patron); w.Write(g.Fright);
            w.Write(g.Seated); w.Write(g.Leaving); w.Write(g.Gone); w.Write(g.Turned);
        }
        w.Write(_ushers.Count);
        foreach (var u in _ushers)
        {
            w.Write(u.AgentId); w.Write(u.Facing); w.Write(u.Fright); w.Write(u.Leaving); w.Write(u.Gone);
        }
        w.Write(_coming.Count);
        foreach (var (seat, price, patron) in _coming)
        {
            Write(w, seat); w.Write(price); w.Write(patron);
        }
        w.Write(_cues.Count);
        foreach (var c in _cues)
        {
            w.Write(c.Thing); w.Write(c.From); w.Write(c.Until); w.Write(c.Done); w.Write(c.Over);
        }
        _rig.Save(w);
        Write(w, _noise.Cell); w.Write(_noise.GuestsUntil); w.Write(_noise.StaffUntil); w.Write(_noise.Reach);
        w.Write(_lime.Light); Write(w, _lime.Cell); w.Write(_lime.Until); w.Write(_lime.Next);
        w.Write(_singerId);
        foreach (var h in _hands)
        {
            w.Write(h.AgentId); w.Write((byte)h.Task); w.Write(h.Thing); w.Write(h.LampId); Write(w, h.Target); w.Write(h.Done); w.Write(h.Looks); w.Write(h.HasLook); w.Write(h.Mends);
        }
        foreach (var s in _shades)
        {
            w.Write(s.AgentId); w.Write(s.X); w.Write(s.Z); w.Write((byte)s.Doing); w.Write(s.Target); w.Write(s.Lamp); w.Write(s.Timer); w.Write(s.SeenFor);
            w.Write(s.ThrowAt.HasValue); Write(w, s.ThrowAt ?? default);
        }
        w.Write(_voiceNext); w.Write(_glimpseNext); w.Write(_loomTicks); w.Write(_bound); w.Write(_eyesOnIt); w.Write(_alsoStirs);
        w.Write(_begun.Count);
        foreach (var (key, b) in _begun)
        {
            w.Write(key); w.Write(b.Ticks); w.Write(b.Last); w.Write(b.NotBefore);
        }
        w.Write(Purpose.Key); w.Write(Heart.Key); w.Write(Finding);
        Write(w, Suspected); Write(w, Hints); Write(w, _ruledOut);
        w.Write(_bill != null);
        if (_bill != null) Write(w, _bill);
        w.Write(_bills.Count);
        foreach (var b in _bills) Write(w, b);
    }

    private Action Read(BinaryReader r, int version)
    {
        ulong seed = r.ReadUInt64();
        var (phase, ending, evening, light) = (Kind<Phase>(r), Kind<Ending>(r), r.ReadByte(), Kind<HouseLight>(r));
        if (evening >= Evening.All.Count) throw new InvalidDataException("The save is of an evening there is none of");
        var (money, reputation, notToUndo) = (r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        var (patronLost, scared, sated) = (r.ReadBoolean(), r.ReadBoolean(), r.ReadBoolean());
        var (part, partTicks, applause, spares) = (Kind<Part>(r), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        var guests = Many(r, r => new Guest
        {
            AgentId = r.ReadInt32(), Seat = Cell(r), Price = r.ReadInt32(), Patron = r.ReadBoolean(), Fright = r.ReadInt32(),
            Seated = r.ReadBoolean(), Leaving = r.ReadBoolean(), Gone = r.ReadBoolean(), Turned = r.ReadDouble(),
        });
        var ushers = Many(r, r => new Usher { AgentId = r.ReadInt32(), Facing = r.ReadDouble(), Fright = r.ReadInt32(), Leaving = r.ReadBoolean(), Gone = r.ReadBoolean() });
        var coming = Many(r, r => (Cell(r), r.ReadInt32(), r.ReadBoolean()));
        var cues = Many(r, r => new Cue { Thing = Named(Weak.All, x => x.Key, r.ReadString()).Key, From = r.ReadInt32(), Until = r.ReadInt32(), Done = r.ReadInt32(), Over = r.ReadBoolean() });
        var rig = LightRig.Read(r);
        var noise = (Cell(r), r.ReadInt64(), r.ReadInt64(), r.ReadInt32());
        var lime = (r.ReadInt32(), Cell(r), r.ReadInt64(), r.ReadInt64());
        int singer = r.ReadInt32();
        var hands = _hands.Select(_ => (Id: r.ReadInt32(), Task: Kind<HandTask>(r), Thing: r.ReadString(), Lamp: r.ReadInt32(), Target: Cell(r), Done: r.ReadInt32(), Looks: r.ReadDouble(), HasLook: r.ReadBoolean(),
            Mends: version < 2 || r.ReadBoolean())).ToArray(); // before version 2 whoever stood at a broken thing mended it
        foreach (var h in hands) if (h.Task == HandTask.Tend) Named(Weak.All, x => x.Key, h.Thing);
        var shades = _shades.Select(s => ReadShade(r, s.Index)).ToArray();
        var (voiceNext, glimpseNext, loom, bound, eyes, alsoStirs) = (r.ReadInt64(), r.ReadInt64(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadString());
        var begun = Many(r, r => (Key: r.ReadString(), Is: new Begun { Ticks = r.ReadInt32(), Last = r.ReadInt64(), NotBefore = r.ReadInt64() }));
        var purpose = Named(Plot.All, p => p.Key, r.ReadString());
        var heart = Named(Relic.All, x => x.Key, r.ReadString());
        string finding = r.ReadString();
        var suspected = Many(r, r => Named(Plot.All, p => p.Key, r.ReadString()).Key);
        var hints = Many(r, r => r.ReadString());
        var ruledOut = Many(r, r => Named(Relic.All, x => x.Key, r.ReadString()).Key);
        var bill = r.ReadBoolean() ? ReadBill(r) : null;
        if (phase == Phase.Show && bill == null) throw new InvalidDataException("The save lacks the bill of the evening");
        var bills = Many(r, ReadBill);
        if (phase == Phase.Bill && bills.Count == 0) throw new InvalidDataException("The save lacks the bills");
        return () =>
        {
            (Seed, Phase, Ending, EveningIndex, HouseLight) = (seed, phase, ending, evening, light);
            (Money, Reputation, _notToUndo) = (money, reputation, notToUndo);
            (_patronLost, _singerScared, _sated) = (patronLost, scared, sated);
            (Part, PartTicks, Applause, Spares) = (part, partTicks, applause, spares);
            Fill(_guests, guests); Fill(_ushers, ushers); Fill(_coming, coming); Fill(_cues, cues);
            (_rig, _noise, _lime, _singerId) = (rig, noise, lime, singer);
            for (int i = 0; i < _hands.Length; i++)
                (_hands[i].AgentId, _hands[i].Task, _hands[i].Thing, _hands[i].LampId, _hands[i].Target, _hands[i].Done, _hands[i].Looks, _hands[i].HasLook, _hands[i].Mends) = hands[i];
            for (int i = 0; i < _shades.Length; i++) _shades[i] = shades[i];
            (_voiceNext, _glimpseNext, _loomTicks, _bound, _eyesOnIt, _alsoStirs) = (voiceNext, glimpseNext, loom, bound, eyes, alsoStirs);
            _begun.Clear();
            foreach (var (key, b) in begun) _begun[key] = b;
            (Purpose, Heart, Finding, Suspected, Hints) = (purpose, heart, finding, suspected, hints);
            Fill(_ruledOut, ruledOut);
            _bill = bill;
            Fill(_bills, bills);
        };

        static void Fill<T>(List<T> list, List<T> with)
        {
            list.Clear();
            list.AddRange(with);
        }
    }

    private static Shade ReadShade(BinaryReader r, int index)
    {
        var s = new Shade { Index = index, AgentId = r.ReadInt32(), X = r.ReadDouble(), Z = r.ReadDouble(), Doing = Kind<Doing>(r), Target = r.ReadString(), Lamp = r.ReadInt32(), Timer = r.ReadInt32(), SeenFor = r.ReadInt32() };
        bool throws = r.ReadBoolean();
        var at = Cell(r);
        s.ThrowAt = throws ? at : null;
        if (!double.IsFinite(s.X) || !double.IsFinite(s.Z)) throw new InvalidDataException("A place in the save is damaged");
        if (s.Target.Length > 0) Named(Weak.All, x => x.Key, s.Target);
        else if (s.Doing == Doing.Work || s.Doing == Doing.Drift && s.Lamp < 0) throw new InvalidDataException("The save lacks what It is about");
        return s;
    }

    private static void Write(BinaryWriter w, Bill b)
    {
        foreach (int n in new[]
        {
            b.Evening, b.Seats, b.Came, b.Fled, b.Before, b.After, b.Tickets, b.Subsidy, b.Rent, b.Wages, b.Gas, b.Repairs, b.Applause,
            b.ReputationBefore, b.ReputationAfter, b.Deeds, b.Foiled, b.Snuffed, b.Mishaps, b.Glimpsed,
        }) w.Write(n);
        w.Write(b.Purposed); w.Write(b.Purpose); w.Write(b.Headline); w.Write(b.Report);
    }

    private static Bill ReadBill(BinaryReader r) => new()
    {
        Evening = r.ReadInt32(), Seats = r.ReadInt32(), Came = r.ReadInt32(), Fled = r.ReadInt32(), Before = r.ReadInt32(), After = r.ReadInt32(),
        Tickets = r.ReadInt32(), Subsidy = r.ReadInt32(), Rent = r.ReadInt32(), Wages = r.ReadInt32(), Gas = r.ReadInt32(), Repairs = r.ReadInt32(), Applause = r.ReadInt32(),
        ReputationBefore = r.ReadInt32(), ReputationAfter = r.ReadInt32(), Deeds = r.ReadInt32(), Foiled = r.ReadInt32(), Snuffed = r.ReadInt32(), Mishaps = r.ReadInt32(), Glimpsed = r.ReadInt32(),
        Purposed = r.ReadBoolean(), Purpose = r.ReadString(), Headline = r.ReadString(), Report = r.ReadString(),
    };
}
