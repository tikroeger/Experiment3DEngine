using Sim;
using Sim.Ai;
using Sim.Rules;

namespace Heist;

public sealed partial class HeistGame
{
    private const string SaveKey = "heist";
    /// <summary>What the rules look for by name; without it there is no evening to go on with.</summary>
    private static readonly string[] Needed = ["crown", "crown_case", "van", "fuse_box", "strongroom_key", "opal", "idol", "bust"];

    /// <summary>
    /// Nearly everything is saved by whoever it belongs to: the world with its things, agents, guards'
    /// minds, stats, the scenario. The game adds where a coin in the air is going and who has been warned.
    /// </summary>
    private void SetUpSaving()
    {
        World.Reloaded += () =>
        {
            foreach (var who in _crew) (who.CoinTarget, who.Warned) = (null, false);
        };
        // Version 2 adds who had a turn since being recognised. Up to it the block said who was caught; now their agents do.
        var caughtOldWay = new List<CrewMember>();
        World.AttachState(SaveKey, 3, w =>
        {
            w.Write(_crew.Count);
            foreach (var who in _crew)
            {
                w.Write(who.CoinTarget != null);
                var c = who.CoinTarget ?? default;
                w.Write(c.X);
                w.Write(c.Y);
                w.Write(c.Z);
                w.Write(who.Warned);
            }
        }, (r, version) =>
        {
            if (r.ReadInt32() != _crew.Count) throw new InvalidDataException("The save is of another crew");
            var read = _crew.Select(_ =>
            {
                bool caught = version < 3 && r.ReadBoolean(), throwing = r.ReadBoolean();
                var c = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
                return (caught, target: throwing ? c : (Int3?)null, warned: version < 2 || r.ReadBoolean());
            }).ToArray();
            return () =>
            {
                foreach (var who in _crew) (_, who.CoinTarget, who.Warned) = read[who.Index];
                caughtOldWay.AddRange(_crew.Where(c => read[c.Index].caught));
            };
        });
        World.Loaded += () =>
        {
            foreach (var who in caughtOldWay)
            {
                // They were kept in a gap of the hedge, on a team of their own.
                (who.Agent.Team, who.Agent.CanWork) = (Factions.Player, true);
                Sim.TakeOut(who.Agent);
            }
            caughtOldWay.Clear();
            _alarm = Rules.Stats.Get(RuleOwner.Game, "alarm");
            StateExpectations();
        };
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
        }
        catch (AggregateException e)
        {
            throw GoneBack(e); // it was read and put in place, and then something could not follow
        }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or OutOfMemoryException)
        {
            throw new InvalidDataException("The save is damaged", e); // refused while reading: nothing has changed
        }
        string? missing = _crew.FirstOrDefault(who => Sim.Agents.Count <= who.Index || who.Agent.Name != who.Name)?.Name ?? Needed.FirstOrDefault(name => Story.FindEntity(name) == null);
        if (missing != null) throw GoneBack(new KeyNotFoundException($"There is no '{missing}' in it"));

        InvalidDataException GoneBack(Exception why)
        {
            before.Position = 0;
            WorldSerializer.LoadInto(World, before);
            return new InvalidDataException("The save could not be gone on from", why);
        }
    }
}
