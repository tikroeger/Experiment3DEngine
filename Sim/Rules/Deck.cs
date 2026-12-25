namespace Sim.Rules;

/// <summary>How a deck hands out its pieces.</summary>
public enum DrawOrder : byte
{
    /// <summary>A deck of cards: the draw pile has an order, and the top one is drawn.</summary>
    Top,
    /// <summary>A bag: any piece of the draw pile, each equally likely.</summary>
    Random,
}

/// <summary>What a deck does when a draw finds the draw pile empty.</summary>
public enum WhenEmpty : byte
{
    /// <summary>The draw gives nothing.</summary>
    Nothing,
    /// <summary>The discard pile is shuffled into the draw pile, then the draw goes ahead.</summary>
    ShuffleDiscards,
}

/// <summary>Where a piece of a deck is.</summary>
public enum Pile : byte
{
    /// <summary>Waiting to be drawn.</summary>
    Draw,
    /// <summary>Drawn and not yet discarded or returned: a hand, a revealed token.</summary>
    Held,
    Discard,
}

/// <summary>Where in the draw pile a piece goes.</summary>
public enum Place : byte { Top, Bottom, Random }

/// <summary>
/// One card or token: an id unique in its deck, a kind the game gives meaning to, a value,
/// and any number of named whole-number properties. The toolkit attaches no meaning to any of it.
/// </summary>
public sealed class DeckPiece
{
    private readonly List<KeyValuePair<string, long>> _props = new();

    public int Id { get; internal set; }
    public string Kind { get; internal set; } = "";
    public long Value { get; set; }
    public Pile Where { get; internal set; }
    /// <summary>False once the piece has been taken out of its deck, or after a load (ask the deck for the piece by id).</summary>
    public bool InDeck { get; internal set; }
    public IReadOnlyList<KeyValuePair<string, long>> Properties => _props;

    /// <summary>A property, or <paramref name="fallback"/> if the piece has none of that name.</summary>
    public long Get(string key, long fallback = 0)
    {
        foreach (var p in _props)
            if (p.Key == key) return p.Value;
        return fallback;
    }

    public bool Has(string key)
    {
        foreach (var p in _props)
            if (p.Key == key) return true;
        return false;
    }

    public DeckPiece Set(string key, long value)
    {
        if (string.IsNullOrEmpty(key)) throw new ArgumentException("A property needs a name", nameof(key));
        for (int i = 0; i < _props.Count; i++)
            if (_props[i].Key == key)
            {
                _props[i] = new(key, value);
                return this;
            }
        _props.Add(new(key, value));
        return this;
    }

    public override string ToString() => $"{Kind} ({Value})";
}

/// <summary>
/// A deck of cards or a bag of tokens: pieces in a draw pile, held, or discarded, moved about
/// by the game and saved exactly, order included. Create one with <see cref="Chance.CreateDeck"/>.
/// </summary>
public sealed class Deck
{
    private readonly Chance _chance;
    private readonly List<DeckPiece> _draw = new(), _held = new(), _discard = new();
    private int _nextId = 1;
    /// <summary>In a bag, how many pieces at the top of the draw pile have been looked at and so are fixed.</summary>
    private int _known;

    internal Deck(Chance chance, string name, string streamName)
    {
        _chance = chance;
        Name = name;
        StreamName = streamName;
    }

    public string Name { get; private set; }
    /// <summary>The random stream the deck shuffles and draws with.</summary>
    public string StreamName { get; private set; }
    /// <summary>Card deck or bag. Changing it forgets what was peeked at.</summary>
    public DrawOrder Order
    {
        get => _order;
        set
        {
            if (value > DrawOrder.Random) throw new ArgumentOutOfRangeException(nameof(value));
            _order = value;
            _known = 0;
        }
    }
    private DrawOrder _order;
    public WhenEmpty WhenEmpty { get; set; }
    public bool Exists { get; internal set; } = true;

    /// <summary>The draw pile, bottom first; the last one is on top. In a bag the order means nothing except for pieces that were peeked at.</summary>
    public IReadOnlyList<DeckPiece> DrawPile => _draw;
    public IReadOnlyList<DeckPiece> Held => _held;
    /// <summary>The discard pile, oldest first.</summary>
    public IReadOnlyList<DeckPiece> Discards => _discard;
    public int Count => _draw.Count + _held.Count + _discard.Count;

    /// <summary>A piece left the draw pile. Like every event of the kit it is delivered when the operation is complete.</summary>
    public event Action<Deck, DeckPiece>? Drawn;
    /// <summary>The discards were shuffled back into the draw pile.</summary>
    public event Action<Deck>? Reshuffled;

    private RandomStream Stream => _chance.Stream(StreamName);

    /// <summary>
    /// Makes a new piece and puts it in a pile. In the draw pile of a deck it goes on top unless
    /// <paramref name="place"/> says otherwise. A bag has no order: the piece simply goes in,
    /// and only an explicit <see cref="Place.Top"/> makes it the one known to come next.
    /// </summary>
    public DeckPiece Add(string kind, long value = 0, Pile pile = Pile.Draw, Place? place = null)
    {
        if (place > Place.Random) throw new ArgumentOutOfRangeException(nameof(place));
        if (string.IsNullOrEmpty(kind)) throw new ArgumentException("A piece needs a kind", nameof(kind));
        if (pile > Pile.Discard) throw new ArgumentOutOfRangeException(nameof(pile));
        var piece = new DeckPiece { Id = _nextId++, Kind = kind, Value = value, InDeck = true };
        Put(piece, pile, place ?? (Order == DrawOrder.Random ? Place.Random : Place.Top));
        return piece;
    }

    /// <summary>Adds several pieces of one kind to the draw pile.</summary>
    public Deck AddCopies(string kind, long value, int count)
    {
        for (int i = 0; i < count; i++) Add(kind, value);
        return this;
    }

    private void Put(DeckPiece piece, Pile pile, Place place)
    {
        piece.Where = pile;
        if (pile == Pile.Held) _held.Add(piece);
        else if (pile == Pile.Discard) _discard.Add(piece);
        else if (Order == DrawOrder.Random)
        {
            // A bag has no order, except that a piece put on top is known to come next.
            if (place == Place.Top) { _draw.Add(piece); _known++; }
            else _draw.Insert(0, piece);
        }
        else if (place == Place.Top) _draw.Add(piece);
        else if (place == Place.Bottom) _draw.Insert(0, piece);
        else _draw.Insert(Stream.Next(_draw.Count + 1), piece);
    }

    private bool Take(DeckPiece piece)
    {
        if (!piece.InDeck) return false;
        if (piece.Where == Pile.Held) return _held.Remove(piece);
        if (piece.Where == Pile.Discard) return _discard.Remove(piece);
        int at = _draw.IndexOf(piece);
        if (at < 0) return false;
        if (at >= _draw.Count - _known) _known--;
        _draw.RemoveAt(at);
        return true;
    }

    /// <summary>Takes a piece out of the deck for good, wherever it is.</summary>
    public bool Remove(DeckPiece piece)
    {
        if (!Take(piece)) return false;
        piece.InDeck = false;
        return true;
    }

    /// <summary>The piece with that id, or null.</summary>
    public DeckPiece? Find(int id)
    {
        foreach (var p in _draw) if (p.Id == id) return p;
        foreach (var p in _held) if (p.Id == id) return p;
        foreach (var p in _discard) if (p.Id == id) return p;
        return null;
    }

    /// <summary>
    /// Draws one piece: it leaves the draw pile and is <see cref="Pile.Held"/> until the game
    /// discards or returns it. Null if there is nothing to draw.
    /// </summary>
    public DeckPiece? Draw()
    {
        using var _ = _chance.Kit.Begin();
        if (_draw.Count == 0 && WhenEmpty == WhenEmpty.ShuffleDiscards && _discard.Count > 0) ShuffleDiscardsIn();
        if (_draw.Count == 0) return null;
        int at = _draw.Count - 1;
        if (Order == DrawOrder.Random)
        {
            if (_known > 0) _known--;
            else at = Stream.Next(_draw.Count);
        }
        var piece = _draw[at];
        _draw.RemoveAt(at);
        piece.Where = Pile.Held;
        _held.Add(piece);
        if (Drawn != null) _chance.Kit.Post(new(RulesKit.Ev.Drawn, null, null, this, piece, 0, 0, 0));
        return piece;
    }

    /// <summary>Draws up to <paramref name="count"/> pieces into a list. Returns how many came.</summary>
    public int Draw(int count, List<DeckPiece> into)
    {
        using var _ = _chance.Kit.Begin();
        int n = 0;
        for (; n < count && Draw() is { } piece; n++) into.Add(piece);
        return n;
    }

    /// <summary>
    /// The next <paramref name="count"/> pieces that will be drawn, first to come first, without
    /// drawing them. In a bag this decides them: what was seen is what will come.
    /// </summary>
    public List<DeckPiece> Peek(int count)
    {
        count = Math.Min(count, _draw.Count);
        if (Order == DrawOrder.Random)
            while (_known < count)
            {
                int at = Stream.Next(_draw.Count - _known);
                var piece = _draw[at];
                _draw.RemoveAt(at);
                _draw.Insert(_draw.Count - _known, piece);
                _known++;
            }
        var list = new List<DeckPiece>(Math.Max(count, 0));
        for (int i = 0; i < count; i++) list.Add(_draw[_draw.Count - 1 - i]);
        return list;
    }

    /// <summary>Moves a piece from the draw pile or from being held onto the discard pile.</summary>
    public bool Discard(DeckPiece piece)
    {
        if (piece.Where == Pile.Discard || !Take(piece)) return false;
        Put(piece, Pile.Discard, Place.Top);
        return true;
    }

    /// <summary>Discards everything held.</summary>
    public void DiscardHeld()
    {
        foreach (var piece in _held)
        {
            piece.Where = Pile.Discard;
            _discard.Add(piece);
        }
        _held.Clear();
    }

    /// <summary>
    /// Puts a held or discarded piece back into the draw pile, or moves one that is in the
    /// draw pile already (search the deck for a card and put it on top).
    /// </summary>
    public bool Return(DeckPiece piece, Place place = Place.Random)
    {
        if (place > Place.Random || !Take(piece)) return false;
        Put(piece, Pile.Draw, place);
        return true;
    }

    /// <summary>Shuffles the draw pile. In a bag this only forgets what was peeked at.</summary>
    public void Shuffle()
    {
        _known = 0;
        if (Order == DrawOrder.Top) Stream.Shuffle(_draw);
    }

    /// <summary>Moves the whole discard pile into the draw pile and shuffles it.</summary>
    public void ShuffleDiscardsIn()
    {
        using var _ = _chance.Kit.Begin();
        foreach (var piece in _discard) piece.Where = Pile.Draw;
        _draw.InsertRange(0, _discard);
        _discard.Clear();
        Shuffle();
        if (Reshuffled != null) _chance.Kit.Post(new(RulesKit.Ev.Reshuffled, null, null, this, null, 0, 0, 0));
    }

    internal void Raise(in RulesKit.Pending e)
    {
        if (e.Kind == RulesKit.Ev.Drawn) Drawn?.Invoke(this, e.Piece!);
        else Reshuffled?.Invoke(this);
    }

    /// <summary>A deck that is no longer the kit's, for an event about it that is still to be delivered.</summary>
    internal static Deck Detached(Chance chance, string name) => new(chance, name, "deck:" + name) { Exists = false };

    internal static void WritePiece(BinaryWriter w, DeckPiece p)
    {
        w.Write(p.Id); w.Write(p.Kind); w.Write(p.Value);
        w.Write(p.Properties.Count);
        foreach (var (key, value) in p.Properties) { w.Write(key); w.Write(value); }
    }

    internal static DeckPiece ReadPiece(BinaryReader r)
    {
        var p = new DeckPiece { Id = r.ReadInt32(), Kind = RulesKit.ReadName(r), Value = r.ReadInt64() };
        int props = RulesKit.ReadCount(r, 9);
        for (int n = 0; n < props; n++)
        {
            string key = RulesKit.ReadName(r);
            if (p.Has(key)) throw new InvalidDataException("A piece has a property twice");
            p.Set(key, r.ReadInt64());
        }
        return p;
    }

    // ---- saving ----

    internal void Save(BinaryWriter w)
    {
        w.Write(Name); w.Write(StreamName);
        w.Write((byte)Order); w.Write((byte)WhenEmpty);
        w.Write(_nextId); w.Write(_known);
        foreach (var pile in new[] { _draw, _held, _discard })
        {
            w.Write(pile.Count);
            foreach (var p in pile) WritePiece(w, p);
        }
    }

    internal static Deck Read(Chance chance, BinaryReader r)
    {
        var deck = new Deck(chance, RulesKit.ReadName(r), RulesKit.ReadName(r));
        byte order = r.ReadByte(), whenEmpty = r.ReadByte();
        if (order > (byte)DrawOrder.Random || whenEmpty > (byte)WhenEmpty.ShuffleDiscards) throw new InvalidDataException("Unknown deck rule");
        deck._order = (DrawOrder)order;
        deck.WhenEmpty = (WhenEmpty)whenEmpty;
        deck._nextId = r.ReadInt32();
        deck._known = r.ReadInt32();
        var ids = new HashSet<int>();
        var piles = new[] { deck._draw, deck._held, deck._discard };
        for (int k = 0; k < piles.Length; k++)
        {
            int count = RulesKit.ReadCount(r, 17);
            for (int i = 0; i < count; i++)
            {
                var p = ReadPiece(r);
                p.Where = (Pile)k;
                p.InDeck = true;
                if (p.Id < 1 || p.Id >= deck._nextId || !ids.Add(p.Id)) throw new InvalidDataException($"A piece of deck '{deck.Name}' has a bad id");
                piles[k].Add(p);
            }
        }
        if (deck._nextId < 1 || deck._known < 0 || deck._known > deck._draw.Count || (deck.Order == DrawOrder.Top && deck._known != 0))
            throw new InvalidDataException($"Deck '{deck.Name}' is damaged");
        return deck;
    }

    /// <summary>Dropped by a load: no longer a deck of the kit, and empty.</summary>
    internal void Drop()
    {
        Exists = false;
        foreach (var pile in new[] { _draw, _held, _discard })
        {
            foreach (var p in pile) p.InDeck = false;
            pile.Clear();
        }
        _known = 0;
        _nextId = 1;
    }

    internal void CopyFrom(Deck o)
    {
        foreach (var pile in new[] { _draw, _held, _discard })
        {
            foreach (var p in pile) p.InDeck = false;
            pile.Clear();
        }
        Name = o.Name; StreamName = o.StreamName; _order = o._order; WhenEmpty = o.WhenEmpty;
        _nextId = o._nextId; _known = o._known; Exists = true;
        _draw.AddRange(o._draw); _held.AddRange(o._held); _discard.AddRange(o._discard);
    }
}
