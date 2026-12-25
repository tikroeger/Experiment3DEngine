namespace Sim.Ai;

/// <summary>
/// How an NPC passes on what it knows to be out of order (<see cref="NpcBrain.Expect"/>) to its
/// team. The means can be combined. One that has none of them, <c>new Telling()</c>, is told
/// things but tells nobody itself, unless the game does it for it (<see cref="NpcDirector.Tell"/>).
/// </summary>
public sealed record Telling
{
    /// <summary>The simplest: everybody on the team who is in charge of itself knows at once, wherever it is.</summary>
    public static readonly Telling ByRadio = new() { AtOnce = true };

    /// <summary>Calls out what it finds; team-mates who hear it know.</summary>
    public static Telling ByShout(double loudness = 15) => new() { ShoutLoudness = loudness };

    /// <summary>Tells team-mates it comes near, and hears from them what they know.</summary>
    public static Telling OnMeeting(double metres = 3) => new() { MeetingRange = metres };

    /// <summary>All of the team know the moment this one does.</summary>
    public bool AtOnce { get; init; }

    /// <summary>
    /// On finding something out of order, or in order again, the NPC calls out this loud, in metres of reach (a
    /// <see cref="NoiseKind.Report"/>); whoever of its team hears that knows all this one knows. 0: does not.
    /// </summary>
    public double ShoutLoudness
    {
        get => _shoutLoudness;
        init => _shoutLoudness = Numbers.Loudness(value, nameof(ShoutLoudness));
    }
    private readonly double _shoutLoudness;

    /// <summary>
    /// At every look the NPC exchanges with each team-mate within this many metres, with a
    /// clear line between them, what both of them know. 0: does not.
    /// </summary>
    public double MeetingRange
    {
        get => _meetingRange;
        init => _meetingRange = Numbers.Finite(value, nameof(MeetingRange));
    }
    private readonly double _meetingRange;
}

/// <summary>
/// What an NPC knows about one thing it expects or was told of: is it out of order, and as of when.
/// </summary>
internal sealed class Known(string name)
{
    public string Name { get; } = name;
    public bool Broken;
    /// <summary>
    /// The director's clock when somebody last saw it so, this NPC or whoever the news came from. Of two
    /// who say different things the one who looked later is right. -1: not noted (<see cref="NpcArchetype.Tells"/> is null).
    /// </summary>
    public long Seen = -1;
    /// <summary>
    /// By which light level it is judged (<see cref="NpcBrain.ExpectLight"/>). What is known by
    /// one level says nothing about another, so news of it is not taken over.
    /// </summary>
    public int Level = NoLevel;

    /// <summary>It is not about light.</summary>
    public const int NoLevel = -1;
    /// <summary>From a file that did not say: whatever the game states next is taken to be the same.</summary>
    public const int AnyLevel = -2;
}

// Shared knowledge. Each NPC keeps what it knows for itself, with the time it was seen; telling
// means that the listener takes over whatever is newer than its own. There is no store of the
// team's: what nobody was told nobody knows, and a guard knocked out before it could tell
// takes it along. News that a thing is in order again travels like the news that it is not.
//
// Everything that is told is in place before the first event about it is raised, so a game
// saved in one of the events loses nothing of it. A call is heard by one after the other: a file
// saved while it is being heard says who is still to hear it, as for every noise.
public sealed partial class NpcDirector
{
    /// <summary>
    /// An NPC was told by a team-mate what it did not know: who was told, who told it, the
    /// <see cref="Expectation.Name"/>, and whether it is out of order (true) or in order again
    /// (false). <see cref="ExpectationBroken"/> is not raised for it.
    /// </summary>
    public event Action<Agent, Agent, string, bool>? NewsTold;

    /// <summary>
    /// One NPC tells another all it knows about what is and is not in order: for means of the
    /// game's own (a telephone, a note, a report to the chief). Works wherever both are and whatever state they are in.
    /// Returns how much of it was news. Nothing is told by or to an NPC whose archetype
    /// <see cref="NpcArchetype.Tells"/> is null. A listener who is not in charge of itself just
    /// then knows it, and passes it on over the radio, if it has one, once it is again.
    /// </summary>
    public int Tell(Agent from, Agent to)
    {
        if (from == to || BrainOf(from) is not { Archetype.Tells: not null } teller || BrainOf(to) is not { Archetype.Tells: not null } listener) return 0;
        List<News>? news = null;
        Merge(teller, listener, ref news);
        if (news != null && !listener.Driven) listener.UpToDateWith = null;
        RaiseTold(news);
        return news?.Count ?? 0;
    }

    internal readonly record struct News(NpcBrain To, Agent From, string Name, bool Broken);

    private static bool CanBeTold(NpcBrain from, NpcBrain mate) =>
        mate != from && mate.Agent.Team == from.Agent.Team && mate.Archetype.Tells != null;

    /// <summary>The listener takes over what the other has seen, or heard of, later than it has itself.</summary>
    private static void Merge(NpcBrain from, NpcBrain to, ref List<News>? news)
    {
        // Both lists are in order of name.
        var theirs = from.Knowledge;
        for (int i = 0, at = 0; i < theirs.Count; i++)
        {
            var k = theirs[i];
            if (k.Seen < 0) continue;
            if (to.Learn(k, evenIfAsOld: false, ref at)) (news ??= new()).Add(new News(to, from.Agent, k.Name, k.Broken));
        }
    }

    /// <summary>
    /// What an NPC has just seen for itself goes out by the means it has. Changes what others
    /// know, and queues the shout, but raises nothing yet: <see cref="RaiseTold"/> and the noise returned are the caller's to raise.
    /// </summary>
    internal (List<News>? News, Noise? Shout) PassOn(NpcBrain from, Known seen, Int3 cell)
    {
        if (from.Archetype.Tells is not { } by) return default;
        List<News>? news = null;
        if (by.AtOnce)
            foreach (var mate in _brains)
            {
                int at = 0;
                if (Misses(from, mate)) continue;
                if (mate.Learn(seen, evenIfAsOld: true, ref at)) (news ??= new()).Add(new News(mate, from.Agent, seen.Name, seen.Broken));
            }
        if (!(by.ShoutLoudness > 0)) return (news, null);
        var me = from.Agent;
        var shout = new Noise(Sim.EyesOf(me), by.ShoutLoudness, NoiseKind.Report, me, About: cell);
        Enqueue(shout);
        return (news, shout);
    }

    /// <summary>
    /// Is this one not reached by what another says over the radio: of another team, on the
    /// player's side, switched off, away? Then it is no longer up to date with that team, and
    /// catches up at its first look when it is back.
    /// </summary>
    private static bool Misses(NpcBrain from, NpcBrain mate)
    {
        if (CanBeTold(from, mate) && mate.Driven) return false;
        if (mate != from && mate.UpToDateWith == from.Agent.Team) mate.UpToDateWith = null;
        return true;
    }

    /// <summary>
    /// Part of a look: what an NPC hears from its team without anybody having to call out. It
    /// hears all of them before it says anything itself: what it brings may be older than what
    /// the last of them knows, and the first would be left with it.
    /// </summary>
    internal void HearNews(NpcBrain brain)
    {
        if (brain.Archetype.Tells is not { } by) return;
        List<News>? news = null;
        int team = brain.Agent.Team;
        _toTell.Clear();
        if (brain.UpToDateWith != team)
        {
            // New on the team, or was not itself for a while: over the radio it gets, and says, what was missed.
            brain.UpToDateWith = team;
            foreach (var mate in _brains)
            {
                if (by.AtOnce ? Misses(brain, mate) : !CanBeTold(brain, mate) || !mate.Driven) continue;
                if (mate.Archetype.Tells!.AtOnce) Merge(mate, brain, ref news);
                if (by.AtOnce) _toTell.Add(mate);
            }
        }
        if (by.MeetingRange > 0)
            foreach (var mate in _brains)
            {
                if (!CanBeTold(brain, mate) || !mate.Driven || brain.DistanceTo(mate.Agent) > by.MeetingRange) continue;
                if (!Perception.HasLineOfSight(Sim.World, Sim.EyesOf(brain.Agent), Sim.EyesOf(mate.Agent))) continue;
                Merge(mate, brain, ref news);
                _toTell.Add(mate);
            }
        foreach (var mate in _toTell) Merge(brain, mate, ref news); // twice to the same one says nothing new
        _toTell.Clear();
        RaiseTold(news);
    }
    private readonly List<NpcBrain> _toTell = new();

    /// <summary>A team-mate's call: whoever hears it knows what the caller knows.</summary>
    internal void HearReport(NpcBrain brain, in Noise noise, double loudness)
    {
        List<News>? news = null;
        if (noise.Source is { } source && BrainOf(source) is { } teller) Merge(teller, brain, ref news);
        int world = _world;
        RaiseHeard(brain.Agent, noise, loudness);
        if (world == _world) RaiseTold(news);
    }

    internal void RaiseTold(List<News>? news)
    {
        if (news == null) return;
        int world = _world;
        foreach (var (to, from, name, broken) in news)
        {
            if (world != _world) return; // a handler loaded a file
            using (Sim.World.Telling()) if (!to.Removed) NewsTold?.Invoke(to.Agent, from, name, broken);
        }
    }

    internal int WorldSerial => _world;
}

public sealed partial class NpcBrain
{
    /// <summary>What the NPC knows about things it expects, or was told of, in order of name.</summary>
    private readonly List<Known> _known = new();
    internal IReadOnlyList<Known> Knowledge => _known;

    /// <summary>The team whose news it has kept up with; null when it may have missed something (<see cref="Telling.AtOnce"/>).</summary>
    internal int? UpToDateWith;

    /// <summary>
    /// Does the NPC know that something is out of order: has it noticed it itself, or was it told?
    /// By the <see cref="Expectation.Name"/>, which need not be one it was given itself.
    /// </summary>
    public bool KnowsBroken(string name)
    {
        int i = IndexOfKnown(name);
        return i >= 0 && _known[i].Broken;
    }

    /// <summary>Place of a name in the list, or ~ of where it belongs.</summary>
    private int IndexOfKnown(string name, int from = 0)
    {
        int low = from, high = _known.Count - 1;
        while (low <= high)
        {
            int mid = (low + high) >> 1, order = string.CompareOrdinal(_known[mid].Name, name);
            if (order == 0) return mid;
            if (order < 0) low = mid + 1; else high = mid - 1;
        }
        return ~low;
    }

    private Known KnownOf(string name, int from = 0) => KnownOf(name, from, out _);

    private Known KnownOf(string name, int from, out int at)
    {
        at = IndexOfKnown(name, from);
        if (at >= 0) return _known[at];
        at = ~at;
        var known = new Known(name);
        _known.Insert(at, known);
        return known;
    }

    /// <summary>
    /// What is known under a name, for an expectation that goes by this level. What was known
    /// by another level is forgotten: it is no answer to what is asked now.
    /// </summary>
    private Known KnownBy(string name, int level)
    {
        var known = KnownOf(name);
        if (known.Level != level && known.Level != Known.AnyLevel) (known.Broken, known.Seen) = (false, -1);
        known.Level = level;
        return known;
    }

    /// <summary>Takes over what somebody else has seen, if it is newer. True if that makes a difference. <paramref name="at"/>: where in the list to look from, for names in order.</summary>
    internal bool Learn(Known theirs, bool evenIfAsOld, ref int at)
    {
        int count = _known.Count;
        var mine = KnownOf(theirs.Name, at, out at);
        if (_known.Count > count || mine.Level == Known.AnyLevel) mine.Level = theirs.Level;
        else if (mine.Level != theirs.Level && theirs.Level != Known.AnyLevel) return false; // it judges by something else
        if (evenIfAsOld ? theirs.Seen < mine.Seen : theirs.Seen <= mine.Seen) return false;
        bool news = mine.Broken != theirs.Broken;
        (mine.Broken, mine.Seen) = (theirs.Broken, theirs.Seen);
        return news;
    }

    /// <summary>Forgets all of it; the expectations themselves stay.</summary>
    private void ForgetKnowledge()
    {
        _known.Clear();
        UpToDateWith = null;
        foreach (var e in _expectations) e.Known = KnownBy(e.Name, e.Level);
    }

    /// <summary>What a save has to hold of it: whatever is known to be out of order, or as of when it was seen in order.</summary>
    internal List<(string Name, bool Broken, long Seen, int Level)> KnowledgeToSave()
    {
        var list = new List<(string, bool, long, int)>();
        foreach (var k in _known)
            if (k.Broken || k.Seen >= 0) list.Add((k.Name, k.Broken, k.Seen, k.Level));
        return list;
    }

    internal void RestoreKnowledge(List<(string Name, bool Broken, long Seen, int Level)> saved, int? upToDateWith)
    {
        ForgetKnowledge();
        foreach (var (name, broken, seen, level) in saved)
        {
            var k = KnownOf(name);
            (k.Broken, k.Seen, k.Level) = (broken, seen, level);
        }
        UpToDateWith = upToDateWith;
    }
}
