namespace Sim;

public sealed partial class Simulation
{
    private StructureSim? _structure;

    /// <summary>
    /// Damage, construction and structural support of the world's blocks, walls and floors.
    /// Created on first use, so a game that never touches it pays nothing. From then on it is
    /// a system of the step: "structure", in <see cref="StepPhase.AfterWorld"/> at order 0,
    /// ahead of any system a game adds there. So collapses happen on the world's clock, ten
    /// times a second, right after snow, water and gas have moved, and in turn-based mode
    /// never while the player thinks. Debris that falls starts moving on the next world step.
    ///
    /// Its state is saved with the world, and a file that holds it brings the system back by
    /// itself: loading such a file, or making a simulation on a world loaded from one, creates
    /// it, at the same place in the step. A game need not mention it after a load.
    /// </summary>
    public StructureSim Structure => _structure ??= CreateStructure();

    private StructureSim CreateStructure()
    {
        var structure = new StructureSim(World) { CellOccupied = BodyIn, CellSwept = c => _movers?.Sweeps(c) == true };
        structure.BlastSpread = centre =>
        {
            _hazards?.Blast(structure, centre);
            GasFire?.Blast(structure, centre);
        };
        structure.CameDown = (from, size) => _hazards?.CameDown(from, size);
        AddEngineSystem(StructureSim.StateKey, StepPhase.AfterWorld, 0, rank: 0, _ => structure.Step());
        LinkBlasts(structure, _networks);
        return structure;
    }

    /// <summary>Is some agent's body in the cell: where it stands or is about to arrive, feet or head?</summary>
    private bool BodyIn(Int3 cell)
    {
        foreach (var agent in _agents)
        {
            if (!agent.InTheWay) continue;
            if (Covers(agent, agent.Cell)) return true;
            if (agent.Path is { } path && agent.Next < path.Count && Covers(agent, path[agent.Next])) return true;
        }
        return false;

        bool Covers(Agent who, Int3 feet) => feet.X == cell.X && feet.Z == cell.Z && (cell.Y == feet.Y || cell.Y == feet.Y + 1 && !Nav.LiesLow(World, feet, who));
    }
}
