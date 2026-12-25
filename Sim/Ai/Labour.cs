namespace Sim.Ai;

/// <summary>
/// Works with the others of the <see cref="Crew"/> it is enlisted in, whenever there is something to do: carries goods, supplies and builds plans.
/// Whatever scores higher interrupts it, and it goes on afterwards.
/// </summary>
public sealed class Labour : Behaviour
{
    public Labour() { Priority = 5; }

    public override double Score(NpcBrain brain) => brain.Sim.CrewIfAny?.HasWork(brain.Agent) == true ? Priority : 0;

    public override void Update(NpcBrain brain, double dt)
    {
        if (brain.Sim.CrewIfAny is { } crew) crew.Work(brain.Agent);
    }
}
