using Sim.Scenarios;

namespace Sim;

public sealed partial class Simulation
{
    private Scenario? _scenario;

    /// <summary>
    /// Scenario logic: flags and counters, the scenario clock and its timers, regions,
    /// triggers and objectives (see Sim/Scenario). Created on first use, so a game that
    /// never touches it pays nothing; stepped once per <see cref="Step"/> and saved with the world.
    /// </summary>
    public Scenario Scenario => _scenario ??= new Scenario(this);

    /// <summary>As <see cref="Scenario.HasTag"/>, without making a scenario: with none nobody has a tag but the built-in ones.</summary>
    internal bool HasTag(Agent agent, string tag) => Scenario.BuiltInTag(agent, tag) ?? _scenario?.State.IsTagged(agent.Id, tag) ?? false;
}
