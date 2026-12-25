namespace Sim;

// Save points. In the middle of a step a game is half done: some have walked and others not, one
// guard has looked and the next has not. A file written there holds a step that has begun, and what
// was left of it is made up for only in part. Between two steps nothing is open. So whoever wants
// to save because something happened asks for the next such moment.
public sealed partial class Simulation
{
    /// <summary>What waits, and the <see cref="World.LoadCount"/> of the game it was asked for in.</summary>
    private Queue<(Action What, int Loads)>? _forSavePoint;
    private bool _stepping, _atSavePoint;

    /// <summary>How many calls to <see cref="AtSavePoint"/> made from within such calls are carried out at one save point.</summary>
    public const int MaxChainedSavePoints = 100;

    /// <summary>
    /// The place to save from an event, a rule, a system or a verb: does something as soon as the
    /// step under way is over, when a saved game goes on exactly as the unbroken one.
    /// <code>sim.Npcs.TargetSpotted += (_, _) =&gt; sim.AtSavePoint(() =&gt; WorldSerializer.Save(sim.World, file));</code>
    /// <para>If nothing is under way it is done at once. Between two steps that is also so in the
    /// handlers of parts whose untold news is in the save (rules kit, scenario, movers, fire). While the
    /// world, its entities, the agents or their turns tell of something the game did there, it is done
    /// as the next step begins, before anything else; if a turn was ended (<see cref="EndTurn"/>), as
    /// soon as the course of turns has gone on, and what fails then comes out of <see cref="EndTurn"/>.</para>
    /// <para>Several asked for in one step are done in that order, each once; they may do anything
    /// but call <see cref="Step"/>, load a file too. What they ask for themselves is done at the
    /// same save point, up to <see cref="MaxChainedSavePoints"/> times; beyond that it is dropped and <see cref="Step"/> throws.
    /// One that throws does not keep the others from their turn; <see cref="Step"/> throws it when all are done.
    /// If a file is loaded, what the game before it had asked for is void.</para>
    /// <para>What waits is the game's code and is in no save: a file written meanwhile, in the
    /// middle of the step, does not know of it.</para>
    /// </summary>
    public void AtSavePoint(Action what)
    {
        ArgumentNullException.ThrowIfNull(what);
        (_forSavePoint ??= new()).Enqueue((what, World.LoadCount));
        ReachSavePoint();
    }

    /// <summary>Is something half done: a step, a turn being passed on, a system, a change of the world or the telling of it?</summary>
    private bool UnderWay => _stepping || _dispatching || _runningSystems || World.UnderWay;

    /// <summary>Does what waits for a save point, if this is one.</summary>
    private void ReachSavePoint()
    {
        List<Exception>? errors = null;
        ReachSavePoint(ref errors);
        World.Throw(errors);
    }

    private void ReachSavePoint(ref List<Exception>? errors)
    {
        if (_forSavePoint is not { Count: > 0 } waiting || _atSavePoint || UnderWay) return;
        int asked = waiting.Count, chained = 0;
        _atSavePoint = true;
        try
        {
            while (waiting.TryDequeue(out var next))
            {
                if (asked > 0) asked--;
                else if (++chained > MaxChainedSavePoints)
                {
                    waiting.Clear();
                    World.Note(new InvalidOperationException($"What is done at a save point has asked for another more than {MaxChainedSavePoints} times"), ref errors);
                    return;
                }
                if (next.Loads != World.LoadCount) continue; // asked for in a game that is gone
                try { next.What(); }
                catch (Exception e) { World.Note(e, ref errors); }
            }
        }
        finally { _atSavePoint = false; }
    }
}
