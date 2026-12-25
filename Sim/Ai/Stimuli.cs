namespace Sim.Ai;

/// <summary>
/// Something an NPC takes for granted about a place: "this door is shut", "the painting hangs
/// here". See <see cref="NpcBrain.Expect"/>.
/// </summary>
public sealed class Expectation
{
    internal Expectation(string name, Int3 cell, Func<bool> asExpected, double strength, bool inDark)
    {
        Name = name;
        Cell = cell;
        AsExpected = asExpected;
        Strength = strength;
        InDark = inDark;
    }

    /// <summary>Tells this expectation from the NPC's others, and finds its saved state again after loading.</summary>
    public string Name { get; }
    /// <summary>The place the NPC has to see to find out.</summary>
    public Int3 Cell { get; }
    /// <summary>The game's answer to "is it as it should be?". Only asked while the NPC can see <see cref="Cell"/>.</summary>
    public Func<bool> AsExpected { get; }
    /// <summary>How conspicuous a difference is, 0 to 1, as for <see cref="NpcDirector.RaiseStimulus"/>.</summary>
    public double Strength { get; }
    /// <summary>The difference shows however dark it is there: a lamp that is out, a room without light.</summary>
    public bool InDark { get; }
    /// <summary>
    /// The NPC has seen that it is not as expected, and has not seen it put right since. With
    /// <see cref="NpcArchetype.Tells"/>: it knows so, by its own eyes or because it was told.
    /// </summary>
    public bool Noticed => Known.Broken;
    internal Known Known = null!;
    /// <summary>The light level it is judged by (<see cref="NpcBrain.ExpectLight"/>), or <see cref="Known.NoLevel"/>.</summary>
    internal int Level = Known.NoLevel;
}

// Stimuli: things that draw an NPC's attention without being an enemy or a queued noise — a
// door left open, a light switched on, a body, a broken window. The engine knows nothing
// about what they are. A game either raises one when it happens (RaiseStimulus: whoever can
// see or hear the place right then takes an interest) or tells an NPC what it expects
// (NpcBrain.Expect: whenever that NPC later sees the place and it is otherwise, it takes an
// interest). Both end in the brain's Interest, so Investigate responds as to a noise.
public sealed partial class NpcDirector
{
    /// <summary>An NPC noticed a stimulus raised with <see cref="RaiseStimulus"/>: NPC, where, what kind.</summary>
    public event Action<Agent, Int3, InterestKind>? StimulusNoticed;
    /// <summary>An NPC saw that something it expected is not so: NPC, the expectation. Once, until it has seen it put right.</summary>
    public event Action<Agent, Expectation>? ExpectationBroken;

    /// <summary>
    /// Something happens at a cell that NPCs may notice, now. Every NPC whose brain is in
    /// charge and that can see the cell — inside its view wedge and range (or very near), with
    /// a clear line to it, and conspicuous enough for the light there:
    /// <paramref name="strength"/> × noticeability ≥ <see cref="SenseConfig.StimulusThreshold"/>
    /// — takes it as its <see cref="NpcBrain.Interest"/>, of the <paramref name="kind"/> given.
    /// Unless <paramref name="sightRequired"/>, hearing it will do as well: then
    /// <paramref name="strength"/> also counts as a loudness in metres of reach, carried
    /// through the world as a noise's is.
    ///
    /// For sight, <paramref name="strength"/> is how conspicuous the thing is, 0 to 1 (more
    /// counts as 1). An NPC that knows of an enemy has other worries and ignores it, as do the
    /// <paramref name="source"/> itself and its allies. Every stimulus is news, also at the
    /// place of an earlier one. Returns how many NPCs took an interest.
    /// Nothing is saved: who does not notice it now never will (see
    /// <see cref="NpcBrain.Expect"/> for things that stay to be found).
    ///
    /// Raised from a handler of <see cref="StimulusNoticed"/> (whoever sees the body points it
    /// out to the others), a stimulus waits until the one being passed round has been: it is
    /// raised straight after, and this call returns 0. At most <see cref="MaxChainedStimuli"/>
    /// follow one stimulus in that way; any more are dropped, and what an NPC has noticed since
    /// the first of them it does not notice again when it is pointed out once more.
    /// </summary>
    public int RaiseStimulus(Int3 cell, InterestKind kind, double strength, bool sightRequired, Agent? source = null)
    {
        if (kind > NpcBrain.LastInterestKind) throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind of interest");
        if (double.IsNaN(strength) || double.IsPositiveInfinity(strength))
            throw new ArgumentOutOfRangeException(nameof(strength), strength, "A stimulus's strength must be a finite number");
        if (!(strength > 0)) return 0;
        if (_raising)
        {
            if (_chained < MaxChainedStimuli)
            {
                _chained++;
                _stimuli.Enqueue((cell, kind, strength, sightRequired, source, _world));
            }
            return 0;
        }

        _raising = true;
        _chained = 0;
        _noticedInChain.Clear();
        try
        {
            int noticed = PassRound(cell, kind, strength, sightRequired, source);
            // What handlers raised meanwhile, in the order they did. Those raised before a
            // handler loaded a file belong to the game that is gone; those raised after it are the new game's.
            while (_stimuli.Count > 0)
            {
                var next = _stimuli.Dequeue();
                if (next.World == _world) PassRound(next.Cell, next.Kind, next.Strength, next.SightRequired, next.Source);
            }
            return noticed;
        }
        finally
        {
            _stimuli.Clear();
            _noticedInChain.Clear();
            _raising = false;
        }
    }

    /// <summary>How many stimuli raised by handlers of <see cref="StimulusNoticed"/> may follow the one that set them off.</summary>
    public const int MaxChainedStimuli = 32;

    private readonly Queue<(Int3 Cell, InterestKind Kind, double Strength, bool SightRequired, Agent? Source, int World)> _stimuli = new();
    // Who has noticed what since the stimulus that set the chain off: the same thing pointed out again is not news.
    private readonly HashSet<(NpcBrain, Int3, InterestKind)> _noticedInChain = new();
    private bool _raising;
    private int _chained;

    private int PassRound(Int3 cell, InterestKind kind, double strength, bool sightRequired, Agent? source)
    {
        Resolve(must: false);
        int world = _world;
        int noticed = 0;
        _sound.Forget();
        var visit = _brains.ToArray(); // handlers may add and remove brains
        foreach (var brain in visit)
        {
            if (world != _world) break; // a handler loaded a file
            if (brain.Removed || !brain.Driven || brain.Threat != null) continue;
            if (_noticedInChain.Contains((brain, cell, kind))) continue; // pointed out to it a moment ago
            if (source != null && (source == brain.Agent || Sim.Factions.Get(brain.Agent.Team, source.Team) == Relation.Ally)) continue;

            bool notices = brain.Sees(cell, strength);
            if (!notices && !sightRequired)
            {
                var ear = brain.Agent.Cell + Int3.Up;
                double dx = ear.X - cell.X, dy = ear.Y - cell.Y, dz = ear.Z - cell.Z;
                double reach = strength - brain.Senses.HearingThreshold;
                if (reach > 0 && dx * dx + dy * dy + dz * dz < reach * reach)
                {
                    SoundSearches++;
                    notices = _sound.At(Sim.World, cell, strength, ear, SoundSettings) > brain.Senses.HearingThreshold;
                }
            }
            if (!notices) continue;

            noticed++;
            _noticedInChain.Add((brain, cell, kind));
            brain.TakeInterest(cell, kind, source);
            using (Sim.World.Telling()) StimulusNoticed?.Invoke(brain.Agent, cell, kind);
            if (!brain.Removed) RefreshAlert(brain);
        }
        return noticed;
    }

    internal void RaiseExpectationBroken(Agent npc, Expectation expectation) { using (Sim.World.Telling()) ExpectationBroken?.Invoke(npc, expectation); }
}

public sealed partial class NpcBrain
{
    private readonly List<Expectation> _expectations = new();
    // What it knows about them is kept by name in _known (Telling.cs), also for names that a
    // loaded save or a team-mate brought and the game has not stated (yet).

    public IReadOnlyList<Expectation> Expectations => _expectations;

    /// <summary>
    /// How noticeable a place is to this NPC right now, 0 to 1: inside its view wedge and range
    /// (or very near), with a clear line to the cell, scaled by distance and by the light there.
    /// </summary>
    public double NoticeabilityOf(Int3 cell) => NoticeabilityOf(cell, inDark: false);

    /// <param name="inDark">Whether the place shows however dark it is: as if it lay in full light.</param>
    private double NoticeabilityOf(Int3 cell, bool inDark)
    {
        var cfg = Senses;
        var eye = Sim.EyesOf(Agent);
        var point = Vec3d.CentreOf(cell);
        double dx = point.X - eye.X, dy = point.Y - eye.Y, dz = point.Z - eye.Z;
        double d2 = dx * dx + dy * dy + dz * dz;
        if (d2 >= cfg.ViewRange * cfg.ViewRange) return 0;
        bool near = d2 <= cfg.ProximityRange * cfg.ProximityRange;
        if (!Perception.InViewCone(eye, Agent.Facing, near ? 2 * Math.PI : cfg.FovRadians, cfg.ViewRange, point)) return 0;
        if (!Perception.CanSeeCell(World, eye, cell)) return 0;
        byte light = inDark ? (byte)255 : Director.Light?.LightAt(cell) ?? 255;
        if (light < cfg.MinLight && !near) return 0;
        return Perception.Noticeability(Math.Sqrt(d2), cfg.ViewRange, light, cfg.DarkNoticeability);
    }

    /// <summary>Does something of the given conspicuousness (0 to 1) at a cell catch this NPC's eye?</summary>
    internal bool Sees(Int3 cell, double strength, bool inDark = false)
    {
        double n = NoticeabilityOf(cell, inDark);
        return n > 0 && Math.Min(strength, 1) * n >= Senses.StimulusThreshold;
    }

    /// <summary>
    /// Tells the NPC how a place should be. From now on, whenever it looks and can see
    /// <paramref name="cell"/> (as for <see cref="NpcDirector.RaiseStimulus"/>, with
    /// <paramref name="strength"/> as the conspicuousness of a difference), it asks
    /// <paramref name="asExpected"/>; the first time the answer is no it takes the cell as its
    /// <see cref="Interest"/> (kind <see cref="InterestKind.Oddity"/>) and
    /// <see cref="NpcDirector.ExpectationBroken"/> is raised. It does not do so again until it
    /// has seen the place as expected in between. The function is the game's: a door's state,
    /// a flag, whether an object is where it belongs.
    ///
    /// NPCs of a team that share what they know (<see cref="NpcArchetype.Tells"/>) go by the
    /// <paramref name="name"/>: the same name has to mean the same thing to all of them.
    /// Whoever was told takes no interest and raises nothing on seeing it.
    ///
    /// Stating an expectation again under the same <paramref name="name"/> replaces it and
    /// keeps what the NPC had noticed. Functions cannot be saved: after loading, state the
    /// expectations again before the first step — what each NPC had already noticed is in the
    /// save and is found again by name, which must therefore be well-formed text. An
    /// expectation stated during a look (by a handler of <see cref="NpcDirector.ExpectationBroken"/>,
    /// say) is first checked at the next look.
    /// </summary>
    /// <param name="inDark">
    /// The difference shows however dark the place is, from as far as in full light: a lamp
    /// that is out, a window without a light behind it. For how light a place is, see <see cref="ExpectLight"/>.
    /// </param>
    public Expectation Expect(string name, Int3 cell, Func<bool> asExpected, double strength = 1, bool inDark = false) =>
        Expect(name, cell, asExpected, strength, inDark, Known.NoLevel);

    private Expectation Expect(string name, Int3 cell, Func<bool> asExpected, double strength, bool inDark, int level)
    {
        Numbers.Name(name, nameof(name));
        ArgumentNullException.ThrowIfNull(asExpected);
        if (double.IsNaN(strength)) throw new ArgumentOutOfRangeException(nameof(strength), strength, "Must be a number");
        var expectation = new Expectation(name, cell, asExpected, strength, inDark) { Known = KnownBy(name, level), Level = level };
        for (int i = 0; i < _expectations.Count; i++)
        {
            if (_expectations[i].Name != name) continue;
            _expectations[i] = expectation;
            return expectation;
        }
        _expectations.Add(expectation);
        return expectation;
    }

    /// <summary>The light level a lit room is expected to have at least (<see cref="ExpectLight"/>), of 255.</summary>
    public const byte LitLevel = 64;

    /// <summary>
    /// Tells the NPC that a place should be lit: an <see cref="Expect"/> like any other (found
    /// once, told to the team, stated again after loading) that is broken while the light at <paramref name="cell"/>
    /// is below <paramref name="atLeast"/>. That it is dark there is seen from as far as anything in full light, given a clear line.
    ///
    /// What counts is how light the place is of itself: lights that somebody carries do not
    /// (<see cref="LightMap.FixedLightAt"/>), or a guard's own lantern would hide from it that the lamps are
    /// out. Take an open cell under the lamp or in the middle of the room; inside a solid one it is always dark.
    /// Without a light map (<see cref="NpcDirector.Light"/>) every place is lit.
    ///
    /// Guards of a team may be given different levels under one name: what is too dark for one
    /// is not for the other, so they go by their own eyes there and tell only those of the same level.
    /// </summary>
    public Expectation ExpectLight(string name, Int3 cell, byte atLeast = LitLevel, double strength = 1) =>
        Expect(name, cell, () => (Director.Light?.FixedLightAt(cell) ?? 255) >= atLeast, strength, inDark: true, level: atLeast);

    /// <summary>Drops an expectation. Returns false if there was none of that name.</summary>
    public bool StopExpecting(string name)
    {
        int known = IndexOfKnown(name);
        if (known >= 0) _known.RemoveAt(known);
        return _expectations.RemoveAll(e => e.Name == name) > 0;
    }

    /// <summary>Part of every look: compares what the NPC sees with what it expects.</summary>
    private void CheckExpectations()
    {
        // Those there are now: what a handler states meanwhile waits for the next look.
        int count = _expectations.Count, epoch = _epoch;
        for (int i = 0; i < count && i < _expectations.Count; i++)
        {
            var e = _expectations[i];
            if (!Sees(e.Cell, e.Strength, e.InDark)) continue;
            bool asExpected = e.AsExpected();
            if (Interrupted(epoch)) return; // the game's function reset, removed or took over the brain
            var known = e.Known;
            if (Archetype.Tells != null) known.Seen = Director.Clock;
            if (known.Broken != asExpected) continue; // as it knew
            // All that follows from it is in place before anybody hears of it.
            known.Broken = !asExpected;
            if (!asExpected) SetInterest(e.Cell, InterestKind.Oddity);
            var (told, shout) = Director.PassOn(this, known, e.Cell);
            int world = Director.WorldSerial;
            if (!asExpected) Director.RaiseExpectationBroken(Agent, e);
            if (world != Director.WorldSerial) return;
            if (shout is { } noise && !Agent.Gone) Sim.RaiseNoise(noise);
            if (world != Director.WorldSerial) return;
            Director.RaiseTold(told);
            if (Interrupted(epoch)) return; // what is found is told, but this one looks no further
        }
    }
}
