namespace Sim;

// Low places: a cell one can lie in, with something right above it - a duct, the bilge under the plates of an engine room, the space under a large machine. Nobody
// gets into them but who may crawl (Agent.Crawl), and for the others nothing about them is ever asked.
public static partial class Nav
{
    /// <summary>Is there ground in a cell and room for somebody on hands and knees, but not for one who stands?</summary>
    public static bool IsCrawlway(World w, Int3 c) =>
        w.GetSolid(c) == MaterialTable.Air && !(w.Blockers is { } blockers && blockers.BlocksCellMovement(c)) && !OnStairs(w, c) && Supported(w, c) && !BodyFits(w, c + Int3.Up);

    // How much of somebody there is in a cell: whoever asks where a body is asks these.

    /// <summary>Would somebody be on hands and knees in a cell, and so in no other than that? Also under a hatch that is shut right over it.</summary>
    internal static bool LiesLow(World w, Int3 c, Agent? who) =>
        who?.Crawl != null && who.Spirit == null && (IsCrawlway(w, c) || w.Blockers != null && w.Entities.FaceBlocksMovement(c + Int3.Up, Axis.Y) && !IsPerch(w, c) && !IsSlab(w, c));

    /// <summary>The cell somebody's head is in who has their feet in this one.</summary>
    internal static Int3 HeadIn(World w, Int3 feet, Agent? who) => LiesLow(w, feet, who) ? feet : feet + Int3.Up;

    /// <summary>What keeps somebody from crawling with what they carry.</summary>
    internal static Reason WhyNotCrawl(World w, Agent mover) => mover.Crawl is { } rules ? WhyNotWith(w, rules, mover) : Reason.CannotCrawl;

    /// <summary>Is a step one into, within or out of a low place, for somebody to whom that is something else than a wall?</summary>
    private static bool IsLowStep(World w, Int3 a, Int3 b, Agent? mover) => mover?.Crawl != null && mover.Spirit == null && (IsCrawlway(w, a) || IsCrawlway(w, b));

    /// <summary>
    /// <see cref="CanStep"/> for such a step: squarely only, as high as any other, and only what is at the height of the opening is in the way. Whoever is in there already gets on and
    /// out again with whatever they have.
    /// </summary>
    private static bool Crawls(World w, Int3 a, Int3 b, bool ignoreFill, int wadeBonus, Agent mover)
    {
        if ((a.X == b.X) == (a.Z == b.Z)) return false;
        if (!IsStandable(w, a, ignoreFill: true, mover: mover) || !IsStandable(w, b, ignoreFill, wadeBonus, mover)) return false;
        if (!IsCrawlway(w, a) && !WhyNotCrawl(w, mover).IsNone) return false;
        if (!(GetsOnOrOff(w, a, b, mover) ?? Math.Abs(FeetHeight(w, b) - FeetHeight(w, a)) <= MaxStep + 0.001f)) return false;
        int high = Math.Max(a.Y, b.Y);
        for (int y = LowestLevel(w, a, b); y <= high; y++)
            if (w.WallBetween(new Int3(a.X, y, a.Z), new Int3(b.X, y, b.Z))) return false;
        if (w.Blockers != null && !Portal(w, a, b, mover, out _, out _)) return false;
        return a.Y == b.Y || BodyFits(w, (a.Y < b.Y ? a : b) with { Y = high });
    }

    /// <summary>The highest level at which something on a face is in the way of a step: that of the head, or in a low place of the body.</summary>
    internal static int HighestLevel(World w, Int3 a, Int3 b, Agent? mover) => Math.Max(a.Y, b.Y) + (IsLowStep(w, a, b, mover) ? 0 : 1);
}

public sealed partial class Simulation
{
    /// <summary>Height of the eyes, of the hands and of the highest point of one who crawls, above the ground, in metres.</summary>
    internal const double LowEyes = 0.6, LowHands = 0.4, LowBack = 0.8;

    /// <summary>What keeps somebody from getting into a low place with what they carry now; <see cref="Reason.None"/> if nothing does, or if one can stand there.</summary>
    public Reason WhyNotCrawl(Agent agent, Int3 cell) =>
        agent.Gone ? Reason.AgentAway : agent.Spirit == null && Nav.IsCrawlway(World, cell) ? Nav.WhyNotCrawl(World, agent) : Reason.None;

    /// <summary>Is somebody on hands and knees?</summary>
    public bool IsCrawling(Agent agent) => Nav.LiesLow(World, agent.Cell, agent);

    /// <summary>The cell an agent's head is in: the one above its feet or, while it crawls, the same.</summary>
    public Int3 HeadOf(Agent agent) => Nav.HeadIn(World, agent.Cell, agent);

    /// <summary>A height above the feet of one who stands, or the one that goes with it while the agent crawls.</summary>
    internal double HeightOn(Agent agent, double standing, double low) => IsCrawling(agent) ? low : standing;

    private const string CrawlsKey = "simulation.crawls";

    private void AttachCrawls()
    {
        World.Reloaded += () => { foreach (var a in _agents) a.Crawl = null; };
        World.AttachOptionalState(CrawlsKey, 1,
            w =>
            {
                int count = 0;
                foreach (var a in _agents) if (a.Crawl != null) count++;
                if (count == 0) return;
                w.Write(count);
                foreach (var a in _agents)
                {
                    if (a.Crawl is not { } rules) continue;
                    w.Write(a.Id);
                    w.Write(rules.Cost); w.Write(rules.Points); w.Write(rules.MostWeight); w.Write(rules.Slopes);
                }
            },
            (r, _) =>
            {
                var read = new List<(int Agent, ClimbRules Rules)>();
                for (int n = ReadCount(r, 1); n > 0; n--)
                {
                    int id = r.ReadInt32();
                    if (id < 0 || read.Count > 0 && id <= read[^1].Agent) throw Damaged("who can crawl");
                    try { read.Add((id, new ClimbRules { Cost = r.ReadSingle(), Points = r.ReadInt32(), MostWeight = r.ReadDouble(), Slopes = r.ReadBoolean() })); }
                    catch (ArgumentOutOfRangeException) { throw Damaged("how somebody crawls"); }
                }
                // The agents are in place by now: their key comes first.
                return () => { foreach (var (id, rules) in read) if (AgentById(id) is { } agent) agent.Crawl = rules; };
            });
    }
}
