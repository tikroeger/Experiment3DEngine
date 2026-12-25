using Sim;

namespace Tomb;

public sealed partial class TombGame
{
    private const string SaveKey = "tomb";
    /// <summary>What the rules look for by name; without it there is no day to go on with.</summary>
    private static readonly string[] Needed = ["heart", "heart_stand", "camel", "slab", "hall_plate"];

    /// <summary>Nearly everything is saved by whoever it belongs to: the world with its things and traps, agents, the scenario. The game adds the wounds.</summary>
    private void SetUpSaving() => World.AttachState(SaveKey, 1, w =>
    {
        w.Write(_wounds);
        w.Write(_party.Count);
        foreach (var who in _party)
        {
            w.Write(who.Hearts);
            w.Write(who.Running);
            w.Write(who.SafeUntil);
            w.Write(who.RestsSince);
            w.Write(who.ChokesSince);
        }
    }, (r, _) =>
    {
        int wounds = r.ReadInt32();
        if (r.ReadInt32() != _party.Count) throw new InvalidDataException("The save is of another party");
        var read = _party.Select(_ => (Hearts: r.ReadInt32(), Running: r.ReadBoolean(), Safe: r.ReadInt64(), Rests: r.ReadInt64(), Chokes: r.ReadInt64())).ToArray();
        if (wounds < 0 || read.Any(p => p.Hearts is < 0 or > Explorer.MaxHearts)) throw new InvalidDataException("The save is damaged: hearts");
        return () =>
        {
            _wounds = wounds;
            foreach (var who in _party)
            {
                (who.Hearts, who.Running, who.SafeUntil, who.RestsSince, who.ChokesSince) = read[who.Index];
                who.Then = null;
            }
        };
    });

    public void Save(Stream stream) => WorldSerializer.Save(World, stream);

    /// <summary>
    /// Goes on from a save. If it is no good this throws an <see cref="InvalidDataException"/> or another
    /// <see cref="IOException"/>, whatever is wrong with it, and the game goes on as it was.
    /// </summary>
    public void Load(Stream stream)
    {
        using var before = new MemoryStream();
        Save(before);
        try { WorldSerializer.LoadInto(World, stream); }
        catch (AggregateException e) { throw GoneBack(e); }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or OutOfMemoryException)
        {
            throw new InvalidDataException("The save is damaged", e); // refused while reading: nothing has changed
        }
        string? missing = _party.FirstOrDefault(who => Sim.AgentById(who.Index)?.Name != who.Name)?.Name ?? Needed.FirstOrDefault(name => Story.FindEntity(name) == null);
        if (missing != null) throw GoneBack(new KeyNotFoundException($"There is no '{missing}' in it"));

        InvalidDataException GoneBack(Exception why)
        {
            before.Position = 0;
            WorldSerializer.LoadInto(World, before);
            return new InvalidDataException("The save could not be gone on from", why);
        }
    }
}
