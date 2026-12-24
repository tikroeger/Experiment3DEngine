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

    /// <summary>How much energy the rest of the work should take, with a margin; at most a full bar.</summary>
    private static double EnergyToFinish(SnowDayGame game, Job? job) =>
        Math.Min(game.MaxEnergy, (ScoopsToFinish(game, job) + 1) * game.ScoopCost);

    /// <summary>Whether there is time to dig out, do the job and still catch the first bus, counting rests.</summary>
    private static bool CanFinish(SnowDayGame game, Job job)
    {
        double scoops = ScoopsToFinish(game, job);
        double digging = scoops * game.Dad.ShovelSeconds * SnowDayGame.MinutesPerSecond;
        double resting = Math.Max(0, scoops * game.ScoopCost - game.Energy) / SnowDayGame.RestPerMinute;
        const double walking = 15;
        if (game.Weekend) return game.Clock + digging + resting + walking < SnowDayGame.TooLate - 30;
        return game.Clock + digging + resting + walking < LeaveJobAt;
    }

    private static double ScoopsToFinish(SnowDayGame game, Job? job)
    {
        var cells = new HashSet<Int3>(job?.Place ?? []);
        if (Nav.FindPath(game.World, game.Level.Bed, game.Level.BusStop, ignoreFill: true) is { } route) cells.UnionWith(route);
        double scoops = 0;
        foreach (var cell in cells)
        {
            if (Nav.IsStandable(game.World, cell, wadeBonus: game.Dad.WadeBonus)) continue;
            int depth = game.World.GetFill(cell).Amt + game.World.GetFill(cell + Int3.Up).Amt;
            scoops += Math.Ceiling(depth * 1.2 / game.Dad.ShovelSize);
        }
        return scoops;
    }

    /// <summary>When to drop an unfinished job and run for the bus.</summary>
    private const int LeaveJobAt = SnowDayGame.WorkStart - 12;

    /// <summary>
    /// Gives Dad a new order if he has nothing to do. Call once per tick before
    /// <see cref="SnowDayGame.Step"/>. With <paramref name="jobs"/> he takes the jobs he
    /// can finish in time and does them before going to the bus.
    /// </summary>
    public static void Act(SnowDayGame game, bool jobs = false)
    {
        var dad = game.Dad;
        if (game.Phase != Phase.Morning || dad.Moving || dad.ShovelTarget != null) return;

        // Planning is costly. If the last look gave nothing to do (resting, or no way to
        // carry on), nothing much will have changed a tick later: look twice a second.
        if (game.Sim.Tick < game.BotLooksAgainAt) return;
        Decide(game, jobs);
        if (!dad.Moving && dad.ShovelTarget == null) game.BotLooksAgainAt = game.Sim.Tick + 30;
    }

    private static void Decide(SnowDayGame game, bool jobs)
    {
        var dad = game.Dad;
        Job? job = null;
        if (jobs && (game.Weekend || game.Clock < LeaveJobAt))
        {
            foreach (var offer in game.Board.Jobs)
                if (offer.State == JobState.Offered && CanFinish(game, offer)) game.Board.Accept(offer);
            job = game.Board.Jobs.FirstOrDefault(j => j.State == JobState.Accepted);
        }

        bool tired = game.Energy < game.ScoopCost;
        if (tired || (game.Resting && game.Energy < EnergyToFinish(game, job)))
        {
            // Out of breath: go back in and wait by the fire.
            if (!game.Level.IsIndoors(dad.Cell)) game.Sim.OrderMove(dad, game.Level.Bed);
            return;
        }

        if (job != null)
        {
            foreach (var cell in job.Place)
            {
                if (job.IsCellDone(cell)) continue;
                if (!Dig(game, cell)) DigTowards(game, cell);
                return;
            }
            return; // finished: the board will notice in a moment
        }

        if (game.Weekend) game.CallItADay();
        else if (!game.Sim.OrderMove(dad, game.Level.BusStop)) DigTowards(game, game.Level.BusStop);
    }

    /// <summary>
    /// No way through yet: finds the route there would be without snow, and digs out the
    /// first cell of it that is too deep to walk.
    /// </summary>
    private static void DigTowards(SnowDayGame game, Int3 goal)
    {
        var world = game.World;
        var dad = game.Dad;
        var route = Nav.FindPath(world, dad.Cell, goal, ignoreFill: true);
        if (route == null) return;
        Span<Int3> blockers = stackalloc Int3[3];
        for (int i = 1; i < route.Count; i++)
        {
            var from = route[i - 1];
            if (Nav.CanStep(world, from, route[i], wadeBonus: dad.WadeBonus)) continue;

            // Something on this step is too deep: the cell itself or, on a diagonal
            // step, one of the two cells around the corner.
            blockers[0] = route[i];
            blockers[1] = new Int3(route[i].X, from.Y, from.Z);
            blockers[2] = new Int3(from.X, from.Y, route[i].Z);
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
        if (dad.X != game.Level.FrontDoor.X || dad.Z > game.Level.FrontDoor.Z) return;
        game.ThrowSalt(dad.X, dad.Z - SnowDayGame.SaltReach);
    }
}
