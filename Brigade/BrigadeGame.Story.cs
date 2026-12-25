using Sim;

namespace Brigade;

public enum WishKind : byte { Order, Halt, Water, ShutDoors, LeaveDoors, EndCall }

/// <summary>An order that was written down instead of being carried out, see <see cref="BrigadeGame.Dictation"/>.</summary>
/// <param name="Task">For <see cref="WishKind.Water"/> its cell is where the water is to go, and its target -1 if the nozzle is to be shut.</param>
public readonly record struct Wish(Person? Who, WishKind Kind, PersonTask Task = default);

// What is told about a call when it is over: the moments that mattered, with their time, and what made the difference. Nothing here
// changes how a call goes.
public sealed partial class BrigadeGame
{
    private readonly List<Notice> _story = new();
    private readonly SortedSet<string> _told = new(StringComparer.Ordinal);
    private int _openSteps, _openBlindSteps;

    /// <summary>The moments that mattered, oldest first. Unlike <see cref="Notices"/> all are kept, and people the crew never found are in it.</summary>
    public IReadOnlyList<Notice> Story => _story;
    /// <summary>For how many seconds the door of a flat that burnt stood open to the stairs; and for how many of them the hatch above was shut.</summary>
    public int OpenSeconds => _openSteps / 10;
    public int OpenBlindSeconds => _openBlindSteps / 10;

    private void Remember(string text, Int3 at, bool bad = false)
    {
        if (_story.Count < 500) _story.Add(new(Sim.Tick, text, at, bad));
    }

    private void RememberOnce(string key, string text, Int3 at, bool bad = false)
    {
        if (_told.Add(key)) Remember(text, at, bad);
    }

    /// <summary>The seconds since the engine came at which something of the story happened.</summary>
    public double SecondsOf(Notice notice) => (notice.Tick - Sim.Tick) * Simulation.TickSeconds + Seconds;

    /// <summary>Ten times a second, after everything else has happened.</summary>
    private void KeepTheStory()
    {
        bool hatch = Find("skylight") is not { IsOpen: false };
        if (hatch && Find("skylight") is { } open) RememberOnce("hatch", "The hatch over the stairs was opened", open.Cell);
        if (OnHydrant) RememberOnce("hydrant", "Water came from the hydrant", Pump);
        // Once a second is enough for the doors.
        if (WorldSteps % 10 != 0) return;
        bool any = false;
        foreach (string flat in Setup.Families.Keys)
        {
            if (Find(flat + "_door") is { IsOpen: false } || !BurnsIn(flat)) continue;
            any = true;
            RememberOnce(flat, $"The burning flat stood open to the stairs, {CallSetup.FlatLabel(flat)}", World.Zones[flat].Bounds.Min, bad: true);
        }
        if (any) _openSteps += 10;
        if (any && !hatch) _openBlindSteps += 10;
        foreach (string room in _burntOut)
        {
            string flat = room[..room.IndexOf('_')];
            RememberOnce("burnt " + flat, $"It burnt out, {CallSetup.FlatLabel(flat)}", World.Zones[room].Bounds.Min, bad: true);
        }
    }

    /// <summary>Does something more than embers burn in a flat?</summary>
    private bool BurnsIn(string flat)
    {
        var zone = World.Zones[flat];
        foreach (var fire in Sim.Fire.Fires) if (!fire.Choked && zone.Contains(fire.Cell)) return true;
        return false;
    }

    /// <summary>What made the difference tonight, as advice for the next try; "" if there is nothing to be said.</summary>
    public string Lesson
    {
        get
        {
            if (Result is not { } r) return "";
            var dead = Residents.Where(p => p.State == PersonState.Dead).ToList();
            int missed = Residents.Count(p => p.State != PersonState.Safe && !p.Found && !p.Reported);
            if (r.CrewLost > 0) return "Nobody of the crew has to die: below a third of their breath, or of their health, get them out (L). At the engine both come back.";
            if (r.Saved == r.People) return r.Standing >= 80 ? "" : "Everybody lives. More of the house stands if the hose reaches the fire sooner, with a second one to help and the hydrant connected.";
            if (OpenBlindSeconds > 45) return $"The burning flat stood open to the stairs for {Time(OpenBlindSeconds)} while the hatch was shut: that fills the stairs with smoke from above. Hatch first (O), then the door.";
            if (OpenSeconds > 120 && dead.Any(p => p.HarmedBy == HarmKind.Smoke)) return $"The burning flat stood open to the stairs for {Time(OpenSeconds)}. Shut, its door holds the smoke back while the others are fetched.";
            if (missed > 0) return $"{(missed == 1 ? "One" : missed)} of them nobody knew of. The neighbours do not know everybody: search every room (F).";
            return "They were known to be there and nobody came in time. Magda and Finn can each fetch somebody; begin with those above the fire.";

            static string Time(int seconds) => $"{seconds / 60}:{seconds % 60:00} minutes";
        }
    }

    private void WriteStory(BinaryWriter w)
    {
        w.Write(_story.Count);
        foreach (var n in _story) { w.Write(n.Tick); w.Write(n.Text); Write(w, n.At); w.Write(n.Bad); }
        w.Write(_told.Count);
        foreach (string key in _told) w.Write(key);
        w.Write(_openSteps); w.Write(_openBlindSteps);
        foreach (var p in _people) w.Write((byte)p.HarmedBy);
    }

    private Action ReadStory(BinaryReader r)
    {
        var story = Many(r, 500, () => new Notice(r.ReadInt64(), r.ReadString(), ReadCell(r), r.ReadBoolean()));
        var told = Many(r, 1000, r.ReadString);
        int open = Number(r.ReadInt32(), 0, int.MaxValue), blind = Number(r.ReadInt32(), 0, open);
        var harmed = _people.Select(_ => (HarmKind)Number(r.ReadByte(), 0, (int)HarmKind.Blow)).ToList();
        return () =>
        {
            Refill(_story, story);
            Refill(_told, told);
            (_openSteps, _openBlindSteps) = (open, blind);
            for (int i = 0; i < harmed.Count; i++) _people[i].HarmedBy = harmed[i];
        };
    }
}
