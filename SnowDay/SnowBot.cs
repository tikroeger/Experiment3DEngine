using Sim;

namespace SnowDay;

/// <summary>
/// A simple automatic player: digs the cheapest way to the bus stop and walks it,
/// resting indoors when out of energy. Used to test that a day can be completed
/// and to demonstrate the game without input.
/// </summary>
public static class SnowBot
{
    /// <summary>
    /// Orders the snow in a column to be shovelled, if there is any in the way: from the
    /// bottom, where scoops are full and the rest drops down, or else from the top.
    /// </summary>
    private static bool Dig(SnowDayGame game, Int3 cell)
    {
        var world = game.World;
        if (world.GetFill(cell).Amt == 0) return false;
        if (game.Sim.OrderShovel(game.Dad, cell)) return true;
        var top = cell;
        while (world.GetFill(top + Int3.Up).Amt > 0) top += Int3.Up;
        return game.Sim.OrderShovel(game.Dad, top);
    }

    /// <summary>How much energy the rest of the way should take, with a margin; at most a full bar.</summary>
    private static double EnergyToFinish(SnowDayGame game)
    {
        var route = Nav.FindPath(game.World, SnowLevel.Bed, SnowLevel.BusStop, ignoreFill: true);
        if (route == null) return game.MaxEnergy;
        double scoops = 0;
        foreach (var cell in route)
        {
            if (Nav.IsStandable(game.World, cell, wadeBonus: game.Dad.WadeBonus)) continue;
            int depth = game.World.GetFill(cell).Amt + game.World.GetFill(cell + Int3.Up).Amt;
            scoops += Math.Ceiling(depth * 1.2 / game.Dad.ShovelSize);
        }
        return Math.Min(game.MaxEnergy, (scoops + 1) * game.ScoopCost);
    }

    /// <summary>Gives Dad a new order if he has nothing to do. Call once per tick before <see cref="SnowDayGame.Step"/>.</summary>
    public static void Act(SnowDayGame game)
    {
        var dad = game.Dad;
        if (game.Phase != Phase.Morning || dad.Moving || dad.ShovelTarget != null) return;

        // While resting nothing changes quickly; planning the route is costly, so look only twice a second.
        if (game.Resting && game.Sim.Tick % 30 != 0) return;

        var world = game.World;
        bool tired = game.Energy < game.ScoopCost;
        if (tired || (game.Resting && game.Energy < EnergyToFinish(game)))
        {
            // Out of breath: go back in and wait by the fire.
            if (!SnowLevel.IsIndoors(dad.Cell)) game.Sim.OrderMove(dad, SnowLevel.Bed);
            return;
        }

        if (game.Sim.OrderMove(dad, SnowLevel.BusStop)) return;

        // No way through yet: find the route there would be without snow, and
        // dig out the first cell of it that is too deep to walk.
        var route = Nav.FindPath(world, dad.Cell, SnowLevel.BusStop, ignoreFill: true);
        if (route == null) return;
        for (int i = 1; i < route.Count; i++)
        {
            var from = route[i - 1];
            if (Nav.CanStep(world, from, route[i], wadeBonus: dad.WadeBonus)) continue;

            // Something on this step is too deep: the cell itself or, on a diagonal
            // step, one of the two cells around the corner.
            Span<Int3> blockers = stackalloc[] { route[i], new Int3(route[i].X, from.Y, from.Z), new Int3(from.X, from.Y, route[i].Z) };
            foreach (var cell in blockers)
                if (!Nav.IsStandable(world, cell, wadeBonus: dad.WadeBonus) && Dig(game, cell)) return;

            // Cannot reach it from here: walk as far along the route as possible first.
            if (i > 1) game.Sim.OrderMove(dad, from);
            return;
        }
    }

    /// <summary>
    /// Also puts salt and snow blower to use: a bag of salt on the way ahead as soon as Dad is
    /// at the door, and the blower once the neighbours are up. Call after <see cref="Act"/>.
    /// </summary>
    public static void UseGadgets(SnowDayGame game)
    {
        if (game.Phase != Phase.Morning) return;
        if (!game.UsingBlower && game.Fuel > 0 && game.Clock >= SnowDayGame.QuietUntil) game.UseBlower(true);
        if (game.Salt == 0 || game.Salted.Count > 0) return;
        var dad = game.Dad.Cell;
        if (dad.X != SnowLevel.DoorX || dad.Z > SnowLevel.HouseZ0) return;
        game.ThrowSalt(dad.X, dad.Z - SnowDayGame.SaltReach);
    }
}
