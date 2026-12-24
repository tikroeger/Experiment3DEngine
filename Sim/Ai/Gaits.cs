namespace Sim.Ai;

/// <summary>How an agent goes about on foot.</summary>
public enum Gait : byte
{
    Walk,
    /// <summary>Faster and louder.</summary>
    Run,
    /// <summary>Slower and quieter.</summary>
    Sneak,
}

/// <summary>
/// One agent's speed (metres per second on clear ground) and footstep loudness (metres of
/// sound reach) in each <see cref="Gait"/>, and how easily it is seen in it.
/// </summary>
public readonly record struct GaitProfile(
    float WalkSpeed, double WalkLoudness, float RunSpeed, double RunLoudness, float SneakSpeed, double SneakLoudness)
{
    /// <summary>Running is this much faster and louder than walking unless a profile says otherwise.</summary>
    public const double RunFactor = 1.6;
    /// <summary>Sneaking is this much slower than walking unless a profile says otherwise.</summary>
    public const double SneakSpeedFactor = 0.5;
    /// <summary>Sneaking is this much quieter than walking unless a profile says otherwise.</summary>
    public const double SneakLoudnessFactor = 0.3;

    /// <summary>
    /// How easily the agent is seen in each gait, a factor as <see cref="Agent.Visibility"/> and on
    /// top of it. 1 unless set: whether sneaking also means keeping low is the game's to say.
    /// </summary>
    public double WalkVisibility { get; init; } = 1;
    /// <inheritdoc cref="WalkVisibility"/>
    public double RunVisibility { get; init; } = 1;
    /// <inheritdoc cref="WalkVisibility"/>
    public double SneakVisibility { get; init; } = 1;

    /// <summary>The usual profile for an agent that walks at a given speed and loudness.</summary>
    public static GaitProfile Around(float walkSpeed, double walkLoudness) => new(
        walkSpeed, walkLoudness,
        (float)(walkSpeed * RunFactor), walkLoudness * RunFactor,
        (float)(walkSpeed * SneakSpeedFactor), walkLoudness * SneakLoudnessFactor);

    public float SpeedOf(Gait gait) => gait switch { Gait.Run => RunSpeed, Gait.Sneak => SneakSpeed, _ => WalkSpeed };
    public double LoudnessOf(Gait gait) => gait switch { Gait.Run => RunLoudness, Gait.Sneak => SneakLoudness, _ => WalkLoudness };
    public double VisibilityOf(Gait gait) => gait switch { Gait.Run => RunVisibility, Gait.Sneak => SneakVisibility, _ => WalkVisibility };

    internal bool Valid =>
        Ok(WalkSpeed) && Ok(RunSpeed) && Ok(SneakSpeed) && WalkSpeed > 0 && RunSpeed > 0 && SneakSpeed > 0
        && Ok(WalkLoudness) && Ok(RunLoudness) && Ok(SneakLoudness)
        && Ok(WalkVisibility) && Ok(RunVisibility) && Ok(SneakVisibility);

    private static bool Ok(double value) => double.IsFinite(value) && value >= 0;
}

// Gaits. Any agent — an NPC or one of the player's — can walk, run or sneak. A gait is
// carried out by setting the agent's Speed and FootstepLoudness from its profile, so the
// rest of the simulation needs to know nothing about it. The director remembers, per agent,
// the gait and the profile, and saves both; an agent nobody ever gave a gait or a profile
// costs nothing and is simply walking.
//
// Who owns Speed and FootstepLoudness:
//   - An agent that was given a profile (SetGaitProfile): the profile, in every gait. Change
//     the profile, not those two, or the next change of gait overwrites them.
//   - An agent without one, while it runs or sneaks: a profile derived from how it walked
//     when it left walking; back at a walk it gets exactly those two values again and the
//     director forgets it. While it walks, Speed and FootstepLoudness are the game's to
//     change (a wound, a heavy load), and the next run starts from what they are then.
//
// Agent.Visibility and Agent.Loudness are the game's in every gait: how easily the agent is
// seen in its gait is not written into them but multiplied with them (Simulation.VisibilityOf).
public sealed partial class NpcDirector
{
    private readonly SortedDictionary<int, (Gait Gait, GaitProfile Profile, bool Own)> _gaits = new();

    /// <summary>The gait an agent is in. <see cref="Gait.Walk"/> for one that was never given another.</summary>
    public Gait GaitOf(Agent agent) => _gaits.TryGetValue(agent.Id, out var entry) ? entry.Gait : Gait.Walk;

    /// <summary>How easily an agent is seen for the gait it is in; 1 for one without a profile that says otherwise.</summary>
    internal double GaitVisibilityOf(Agent agent) =>
        _gaits.Count > 0 && _gaits.TryGetValue(agent.Id, out var entry) ? entry.Profile.VisibilityOf(entry.Gait) : 1;

    /// <summary>
    /// An agent's speeds and loudnesses per gait. Unless one was set, it is derived from how
    /// the agent walks (now, or did when it began to run or sneak): running
    /// <see cref="GaitProfile.RunFactor"/> times as fast and loud, sneaking at
    /// <see cref="GaitProfile.SneakSpeedFactor"/> of the speed and
    /// <see cref="GaitProfile.SneakLoudnessFactor"/> of the loudness.
    /// </summary>
    public GaitProfile GaitProfileOf(Agent agent) =>
        _gaits.TryGetValue(agent.Id, out var entry) ? entry.Profile : GaitProfile.Around(agent.Speed, agent.FootstepLoudness);

    /// <summary>
    /// Gives an agent its own speeds and loudnesses per gait and applies the ones for the gait
    /// it is in. From then on its speed and loudness are the profile's, at a walk too.
    /// </summary>
    public void SetGaitProfile(Agent agent, GaitProfile profile)
    {
        Own(agent);
        if (!profile.Valid)
            throw new ArgumentOutOfRangeException(nameof(profile), profile, "Speeds must be finite and above 0, loudnesses and visibilities finite and not negative");
        _gaits[agent.Id] = (GaitOf(agent), profile, true);
        Apply(agent);
    }

    /// <summary>
    /// Puts an agent into a gait: its <see cref="Agent.Speed"/> and
    /// <see cref="Agent.FootstepLoudness"/> become those of its profile for that gait, at once,
    /// also in the middle of a walk. Works for the player's agents as for NPCs. A brain that
    /// sets a gait for a behaviour (<see cref="NpcBrain.SetGait"/>, <see cref="Behaviour.UseGait"/>)
    /// goes back to walking when the behaviour ends. Throws if the agent has no profile and
    /// none can be derived from how it walks (a speed of 0, a loudness that is no number).
    /// </summary>
    public void SetGait(Agent agent, Gait gait)
    {
        if (!TrySetGait(agent, gait))
            throw new InvalidOperationException($"Agent '{agent.Name}' has a speed or footstep loudness no gait can be derived from");
    }

    /// <summary>As <see cref="SetGait"/>, but returns false and changes nothing where that throws for want of a profile.</summary>
    public bool TrySetGait(Agent agent, Gait gait)
    {
        if (gait > Gait.Sneak) throw new ArgumentOutOfRangeException(nameof(gait), gait, "Unknown gait");
        Own(agent);
        if (!_gaits.TryGetValue(agent.Id, out var entry))
        {
            if (gait == Gait.Walk) return true;
            var profile = GaitProfile.Around(agent.Speed, agent.FootstepLoudness);
            // An agent whose own speed is no use as a walking speed gets no gaits.
            if (!profile.Valid) return false;
            entry = (Gait.Walk, profile, false);
        }
        else if (entry.Gait == gait) return true;
        _gaits[agent.Id] = (gait, entry.Profile, entry.Own);
        Apply(agent);
        // Walking again without a profile of its own: its speed and loudness are the game's once more.
        if (gait == Gait.Walk && !entry.Own) _gaits.Remove(agent.Id);
        return true;
    }

    private void Apply(Agent agent)
    {
        var (gait, profile, _) = _gaits[agent.Id];
        agent.Speed = profile.SpeedOf(gait);
        agent.FootstepLoudness = profile.LoudnessOf(gait);
    }
}

public sealed partial class NpcBrain
{
    private bool _gaitSet;

    /// <summary>The gait the NPC is in.</summary>
    public Gait Gait => Director.GaitOf(Agent);

    /// <summary>
    /// Puts the NPC into a gait for as long as the behaviour that is running stays the running
    /// one; when the brain switches to another, the NPC walks again (unless that one asks for
    /// a gait itself). See <see cref="NpcDirector.SetGait"/>.
    /// An agent no gait can be derived for (a speed of 0) stays as it is.
    /// </summary>
    public void SetGait(Gait gait)
    {
        if (Director.TrySetGait(Agent, gait)) _gaitSet = gait != Gait.Walk;
    }

    /// <summary>Back to walking, if this brain was what changed the gait.</summary>
    internal void RestoreGait()
    {
        if (!_gaitSet) return;
        _gaitSet = false;
        if (!Removed || Director.Owns(Agent)) Director.TrySetGait(Agent, Gait.Walk);
    }
}
