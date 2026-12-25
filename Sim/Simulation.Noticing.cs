using Sim.Ai;

namespace Sim;

// How easily an agent is seen and heard. Two factors, put together here and nowhere else from
// what the game set on the agent, the gait it is in and what it carries. Everything that
// judges sight or footsteps asks here, so what a view shows is what the NPCs go by. Nothing is
// kept: an item picked up counts from that moment, and there is nothing to save but the agent's own two.
//
// There is no stance (standing, crouching, lying). What it would change for the NPCs is
// these factors and the speed, and that is a gait with a profile; a body that is lower, and so
// hidden by a low wall, would be another shape for sight and navigation and is not covered.
public sealed partial class Simulation
{
    /// <summary>
    /// How easily an agent is seen, 1 being as anybody: <see cref="Agent.Visibility"/> × that of
    /// its gait (<see cref="GaitProfile.VisibilityOf"/>) × <see cref="EntityDef.CarriedVisibility"/>
    /// of everything it has in hand. NPCs multiply the noticeability of the agent with it (up to 1).
    /// </summary>
    public double VisibilityOf(Agent agent)
    {
        double factor = agent.Visibility * (_npcs?.GaitVisibilityOf(agent) ?? 1);
        var held = World.Entities.HeldBy(agent);
        for (int i = 0; i < held.Count; i++) factor = Times(factor, held[i].Def.CarriedVisibility);
        return Times(factor, 1);
    }

    /// <summary>
    /// How loud an agent is in what it does, 1 being as anybody: <see cref="Agent.Loudness"/> ×
    /// <see cref="EntityDef.CarriedLoudness"/> of everything it carries, what is in bags included.
    /// (What its gait does to its steps is in <see cref="Agent.FootstepLoudness"/>.)
    /// </summary>
    public double LoudnessOf(Agent agent) => Times(agent.Loudness, Clatter(World.Entities.HeldBy(agent), 0));

    /// <summary>
    /// How far the agent's footsteps are heard now, in metres of sound reach: <see cref="Agent.FootstepLoudness"/> ×
    /// <see cref="LoudnessOf"/>. What NPCs hear, and what a view shows.
    /// </summary>
    public double FootstepsOf(Agent agent) => agent.LeavesTraces ? agent.FootstepLoudness * LoudnessOf(agent) : 0;

    /// <summary>
    /// A noise an agent makes where it stands, louder or quieter as it is itself
    /// (<see cref="LoudnessOf"/>): forcing a lock, putting down a box. What does not depend on who did it, such as
    /// a coin that lands somewhere, is an <see cref="EmitNoise(Vec3d, double, Agent?, NoiseKind)"/>.
    /// </summary>
    public void MakeNoise(Agent agent, double loudness, NoiseKind kind = NoiseKind.Other) =>
        EmitNoise(BodyOf(agent), loudness > 0 && double.IsFinite(loudness) ? Times(loudness, LoudnessOf(agent)) : loudness, agent, kind);

    /// <summary>Where what an agent does is heard from: a metre above its feet, by the cell it counts as being in while it rides (<see cref="FeetOf"/>).</summary>
    internal Vec3d BodyOf(Agent agent) => FeetOf(agent) is var f ? new Vec3d(f.X, f.Y + HeightOn(agent, 1, LowHands), f.Z) : default;

    private double Clatter(IReadOnlyList<Entity> things, int depth)
    {
        double factor = 1;
        for (int i = 0; i < things.Count; i++)
        {
            factor = Times(factor, things[i].Def.CarriedLoudness);
            if (things[i].Def.IsContainer && depth < EntityStore.MaxNesting) factor = Times(factor, Clatter(World.Entities.ContentsOf(things[i]), depth + 1));
        }
        return factor;
    }

    /// <summary>A product of factors that stays a number, however many there are.</summary>
    private static double Times(double a, double b) => Math.Min(a * b, double.MaxValue);
}
