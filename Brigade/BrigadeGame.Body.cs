using Sim;
using Sim.Rules;

namespace Brigade;

// Breath and health. Both are pools of the rules toolkit, from 0 to 100. Smoke takes breath, fresh air gives it back; without
// breath health goes, and heat and flames take it as well. Without health one lies down, and what is left then is
// "life": that goes too, more slowly, until somebody carries one out.
public sealed partial class BrigadeGame
{
    private readonly List<(Stat Health, Stat Breath, Stat Life, Stat? Mask)> _bodies = new();

    private void SetUpBody(Person p)
    {
        var owner = RuleOwner.Of(p.Agent);
        var hundred = Fixed.Of(100);
        _bodies.Add((Rules.Stats.DefinePool(owner, "health", hundred), Rules.Stats.DefinePool(owner, "breath", hundred), Rules.Stats.DefinePool(owner, "life", hundred),
            p.Profile is { Mask: > 0 } trained ? Rules.Stats.DefinePool(owner, "mask", Fixed.Of(trained.Mask)) : null));
    }

    private static int Whole(Stat pool) => (int)Fixed.Whole(pool.Current);
    public int Health(Person p) => Whole(_bodies[p.Id].Health);
    public int Breath(Person p) => Whole(_bodies[p.Id].Breath);
    public int Life(Person p) => Whole(_bodies[p.Id].Life);
    /// <summary>Seconds left in the mask; 0 for those without one.</summary>
    public int Mask(Person p) => _bodies[p.Id].Mask is { } mask ? Whole(mask) : 0;

    /// <summary>What the smoke somebody breathes takes, in hundredths of a point of breath for a tenth of a second.</summary>
    private static int SmokeTakes(Person p, int smoke)
    {
        // In thick smoke the crew has 20 seconds: they breathe through a wet cloth and know how. A child has 10.
        int full = p.Kind switch { PersonKind.Crew => 50, PersonKind.Adult => 80, _ => 100 };
        return Math.Max(1, full * Math.Min(90, smoke - 20) / 90);
    }

    /// <summary>Ten times a second: what the place somebody is in does to them.</summary>
    private void Suffer(Person p)
    {
        if (p.Out) return;
        var (health, breath, life, mask) = _bodies[p.Id];
        var cell = p.State == PersonState.Carried ? _people[p.Leader].Cell : p.Cell;
        var here = DangerAt(cell);
        bool low = p.State == PersonState.Down || p.Crawls;
        int smoke = low ? here.Low : here.Smoke;

        // In hundredths of a point for a tenth of a second: ten times as many are a point a second.
        long harm = 0;
        if (smoke >= 40)
        {
            if (mask is { IsEmpty: false } && p.OnFeet) Rules.Stats.Change(mask, -Fixed.One / 10);
            else Rules.Stats.Change(breath, -Fixed.One * SmokeTakes(p, smoke) / 100);
        }
        else Rules.Stats.Change(breath, Fixed.One * 9 / 10);
        if (breath.IsEmpty) harm += p.IsCrew ? 60 : 100;
        (long worst, var by) = (harm, HarmKind.Smoke);

        int bears = p.IsCrew ? 140 : 110;
        int hot = low ? (here.Hot + (int)World.GetTemperature(cell)) / 2 : here.Hot; // near the floor it is cooler
        long heat = hot > bears ? Math.Min(300, (hot - bears) * (p.IsCrew ? 7 : 10) / 10) : 0, flames = Math.Min(4, (int)here.Flames) * (p.IsCrew ? 25 : 45);
        if (heat > worst) (worst, by) = (heat, HarmKind.Heat);
        if (flames > worst) by = HarmKind.Flames;
        harm += heat + flames;

        if (harm > 0) Harm(p, Fixed.One * harm / 100, by);
        else if (p.IsCrew && p.OnFeet && Outside(cell)) Rest(p, health, mask);
        if (p.State is PersonState.Down or PersonState.Carried && harm == 0 && !breath.IsEmpty && p.IsCrew && Outside(cell)) Rules.Stats.Change(life, Fixed.One / 10);
    }

    /// <summary>At the engine there is water, a blanket, and air for the mask.</summary>
    private void Rest(Person p, Stat health, Stat? mask)
    {
        if (!Near(p.Cell, Pump, 3)) return;
        if (health.Current < Fixed.Of(80)) Rules.Stats.Change(health, Fixed.One * 2 / 10);
        if (mask is { IsFull: false }) Rules.Stats.Change(mask, Fixed.One * 12 / 10);
    }

    /// <summary>A blow, a fall: so many points at once.</summary>
    private void Hurt(Person p, int points) => Harm(p, Fixed.Of(points), HarmKind.Blow);

    private void Harm(Person p, long amount, HarmKind by)
    {
        if (p.Out) return;
        p.HarmedBy = by;
        var (health, _, life, _) = _bodies[p.Id];
        if (!health.IsEmpty)
        {
            Rules.Stats.Change(health, -amount);
            if (health.IsEmpty && p.State != PersonState.Carried) Collapse(p);
            return;
        }
        // One who lies there holds out about three times as long as one who still fights.
        Rules.Stats.Change(life, -amount / 3);
        if (life.IsEmpty) Die(p);
    }

    private void Collapse(Person p)
    {
        if (p.Carrying >= 0) PutDown(p);
        if (Holder == p) DropNozzle();
        if (Helper == p) Helper = null;
        foreach (var other in _people) if (other.Leader == p.Id) other.Leader = -1;
        p.State = PersonState.Down;
        p.Leader = -1;
        (p.Task, p.Busy, p.Feeling, p.DoorBehind, p.Crawls) = (PersonTask.None, 0, false, -1, false);
        p.Path.Clear();
        Sim.Stop(p.Agent);
        if (p.IsCrew)
        {
            Tell($"{p.Name} is down! {Capital(PlaceLabel(p.Cell))}", p.Cell, bad: true);
            Remember($"{p.Name} went down, {PlaceLabel(p.Cell)}: {Cause(p)}", p.Cell, bad: true);
        }
        else if (WorldSteps - p.SeenAt < 5 && p.SeenAt >= 0) Tell($"{p.Name} has collapsed", p.Cell, bad: true);
    }

    private void Die(Person p)
    {
        if (p.State == PersonState.Carried)
        {
            var carrier = _people[p.Leader];
            PutDown(carrier);
        }
        p.State = PersonState.Dead;
        Remember($"{p.FullName} died, {PlaceLabel(p.Cell)}: {Cause(p)}", p.Cell, bad: true);
        if (p.IsCrew) Tell($"{p.Name} is dead.", p.Cell, bad: true);
        else if (p.Found) Tell($"{p.FullName} is dead.", p.Cell, bad: true);
    }

    /// <summary>What somebody was hurt by last, in words.</summary>
    public static string Cause(Person p) => p.HarmedBy switch
    {
        HarmKind.Smoke => "smoke",
        HarmKind.Heat => "the heat",
        HarmKind.Flames => "the flames",
        HarmKind.Blow => "a fall or a blow",
        _ => "nobody knows of what",
    };

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
