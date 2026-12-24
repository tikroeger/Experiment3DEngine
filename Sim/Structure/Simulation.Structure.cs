namespace Sim;

public sealed partial class Simulation
{
    private StructureSim? _structure;

    /// <summary>
    /// Damage, construction and structural support of the world's blocks, walls and floors.
    /// Created on first use, so a game that never touches it pays nothing. From then on it is
    /// a system of the step (<see cref="AddSystem"/>): "structure", in
    /// <see cref="StepPhase.AfterWorld"/> at order 0. So collapses happen on the world's clock,
    /// ten times a second, right after snow, water and gas have moved, and in turn-based mode
    /// never while the player thinks. Debris that falls starts moving on the next world step.
    ///
    /// Its state is saved with the world. After loading a save that used it, touch this
    /// property before the first step (as for any system), or blueprints stay blocked and
    /// collapses do not go on.
    /// </summary>
    public StructureSim Structure => _structure ??= CreateStructure();

    private StructureSim CreateStructure()
    {
        var structure = new StructureSim(World) { CellOccupied = BodyIn };
        AddSystem(StructureSim.StateKey, StepPhase.AfterWorld, 0, _ => structure.Step());
        return structure;
    }

    /// <summary>Is some agent's body in the cell: where it stands or is about to arrive, feet or head?</summary>
    private bool BodyIn(Int3 cell)
    {
        foreach (var agent in _agents)
        {
            if (Covers(agent.Cell, cell)) return true;
            if (agent.Path is { } path && agent.Next < path.Count && Covers(path[agent.Next], cell)) return true;
        }
        return false;

        static bool Covers(Int3 feet, Int3 cell) => feet.X == cell.X && feet.Z == cell.Z && (cell.Y == feet.Y || cell.Y == feet.Y + 1);
    }
}
