using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>All that decides where people go, at once: lifts, known traps, leaps, costs of the game's own, doors and jobs, on two floors, in real time and in turns, with saves in between.</summary>
public class WaysTogetherTests
{
    private const int Size = 18;

    private static World Empty() => new(MaterialTables.CreateFlammable(), TrapTests.Defs());

    /// <summary>Ground below, an upper floor from x 8 on with a gap across it at x 12, two lifts in front of it, a wall with doors below, and traps at the lifts, on the way and at the gap.</summary>
    private static Simulation House(int seed)
    {
        var r = new Random(seed);
        var w = Empty();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), stone);
        w.SetSolidBox(new(8, 5, 0), new(Size - 1, 5, Size - 1), stone);
        w.SetSolidBox(new(12, 5, 0), new(12, 5, Size - 1), MaterialTable.Air);
        for (int z = 0; z < Size; z++)
        for (int y = 1; y <= 2; y++)
            if (z is not (3 or 9 or 14)) w.SetFace(new(4, y, z), Axis.X, stone);
        var sim = Ruled(new Simulation(w), seed);
        foreach (int z in new[] { 3, 9 }) sim.Entities.SpawnOnFace("door", new(4, 1, z), Axis.X);
        ushort wood = w.Materials.Id("wood");
        sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(2, 2, wood), new MoverPoint[] { new(new(6, 1, 5), "down"), new(new(6, 6, 5), "up") }) { MaxHoldTicks = 90 });
        sim.Movers.Add(new MoverSpec("bus", MoverBody.Platform(1, 2, wood), new MoverPoint[] { new(new(7, 1, 12), "down", 60), new(new(7, 6, 12), "up", 60) })
            { Schedule = seed % 2 == 0 ? MoverSchedule.OnDemand : MoverSchedule.BackAndForth, MaxHoldTicks = 90 });
        foreach (string at in new[] { "8,6,5", "7,6,5..7,6,6", "7,1,6", "5,1,11..6,1,12", "8,6,13", "10,6,8..11,6,9", "2,1,2..3,1,4" })
        {
            string avoid = r.Next(3) switch { 0 => "never", 1 => "30", _ => "3" };
            sim.Traps.Add(TrapText.ReadTrap($"trap t{sim.Traps.Count} every=1h area={at} avoid={avoid}{(r.Next(2) == 0 ? " hidden=true" : "")}\nnoise 1,1,1 loudness=1\nend", default));
        }
        sim.Entities.Spawn("altar", new(15, 6, 4));
        sim.Entities.Spawn("altar", new(1, 1, 15));
        for (int i = 0; i < 6; i++)
        {
            var a = sim.Spawn("a" + i, new(i < 4 ? 1 : 10, i < 4 ? 1 : 6, 1 + 2 * i));
            a.Team = i % 2;
            a.MaxActionPoints = 30;
            if (i % 3 != 2) a.Leap = new LeapRules { Cost = 3 + i, Points = 4 + i };
        }
        return sim;
    }

    private static uint Hash(params int[] of)
    {
        uint h = 2166136261;
        foreach (int i in of) h = (h ^ (uint)i) * 16777619;
        return h ^ (h >> 13);
    }

    /// <summary>How long the costs stay as they are, in ticks.</summary>
    private const int Epoch = 240;

    /// <summary>The game's own rules, which it sets again after every load; what they say follows from the state of the game.</summary>
    private static Simulation Ruled(Simulation sim, int seed)
    {
        sim.Falls.Enabled = true;
        sim.RoundSettleSteps = 1;
        sim.WayCost = (_, c) => (Hash(seed, c.X / 3, c.Y / 5, c.Z / 3, (int)(sim.Tick / Epoch)) % 9) switch { 0 => float.PositiveInfinity, 1 => 5, _ => 0 };
        return sim;
    }

    private static void Act(Simulation sim, int seed)
    {
        var r = new Random(unchecked(seed * 7919 + (int)sim.Tick));
        Int3 Any() => r.Next(2) == 0 ? new(r.Next(Size), 1, r.Next(Size)) : new(r.Next(8, Size), 6, r.Next(Size));
        var agent = sim.ActiveAgent ?? sim.Agents[r.Next(sim.Agents.Count)];
        var trap = sim.Traps.All.ElementAt(r.Next(sim.Traps.Count));
        switch (r.Next(20))
        {
            case 0: sim.OrderGroupMove(sim.Agents.ToList(), Any()); break;
            case 1 or 2: sim.OrderInteract(agent, sim.Entities.All.Where(e => e.Def.Name == "altar").ElementAt(r.Next(2)), VerbNames.Use); break;
            case 3: sim.Traps.Reveal(trap, agent); break;
            case 4: if (r.Next(2) == 0) sim.Traps.Disarm(trap, agent); else sim.Traps.Arm(trap); break;
            case 5: sim.WayCostsChanged(); break;
            case 6: sim.Stop(agent); break;
            case 7 when r.Next(4) == 0: if (sim.Mode == TimeMode.TurnBased) sim.LeaveTurnMode(); else sim.EnterTurnMode(); break;
            case 8: agent.Leap = agent.Leap == null ? new LeapRules() : null; break;
            case 9:
                var c = new Int3(12, 5, r.Next(Size)); // a plank across the gap, or none any more
                sim.World.SetSolid(c, sim.World.GetSolid(c) == MaterialTable.Air ? sim.World.Materials.Id("wood") : MaterialTable.Air);
                break;
            case 10: sim.Movers.GoTo(sim.Movers.Find("lift")!, r.Next(2) == 0 ? "up" : "down"); break;
            default: sim.OrderMove(agent, Any()); break;
        }
    }

    private static void Watch(Simulation sim, List<string> told)
    {
        sim.Movers.Happened += n => told.Add($"{sim.Tick} mover {n.Kind} {n.Name} {n.Stop} {n.Agent?.Id}");
        sim.Movers.TripFailed += (a, goal, why) => told.Add($"{sim.Tick} trip {a.Id} {goal} {why}");
        sim.WorkFailed += (a, job, why) => told.Add($"{sim.Tick} work {a.Id} {job.Name} {why}");
        sim.Leapt += (a, from, to) => told.Add($"{sim.Tick} leapt {a.Id} {from} {to}");
        sim.Falls.Landed += f => told.Add($"{sim.Tick} fell {f.Agent?.Id} {f.Millimetres}");
        sim.TurnStarted += a => told.Add($"{sim.Tick} turn {a.Id}");
    }

    private static (List<string> Told, byte[] End) Play(int seed, int every, int ticks = 4000)
    {
        var told = new List<string>();
        var sim = House(seed);
        Watch(sim, told);
        long quiet = 0; // since when nothing has changed about what is forbidden
        var steps = new (Int3? To, bool Sent)[sim.Agents.Count]; // the step each is on, and whether it was sent to that very cell when it began it or since
        void Note()
        {
            for (int i = 0; i < steps.Length; i++)
            {
                var a = sim.Agents[i];
                var to = a.Path?[a.Next];
                steps[i] = (to, to != null && (steps[i].To == to && steps[i].Sent || a.Goal == to && sim.Movers.TripOf(a) == null));
            }
        }
        for (int tick = 0; tick < ticks; tick++)
        {
            Note();
            if (tick % 17 == 0)
            {
                int known = Known(sim);
                Act(sim, seed);
                if (Known(sim) != known) quiet = sim.Tick;
            }
            if (sim.Mode == TimeMode.TurnBased && tick % 151 == 0 && !sim.ActionInProgress) sim.EndTurn();
            Note();
            var before = sim.Agents.Select(a => (a.Cell, Next: a.Path?[a.Next], Trip: sim.Movers.TripOf(a)?.Goal, a.Goal)).ToArray();
            sim.Step();
            for (int i = 0; i < before.Length; i++)
            {
                var (a, was) = (sim.Agents[i], before[i]);
                Assert.False(sim.Mode == TimeMode.TurnBased && a.Waiting, $"seed {seed} tick {sim.Tick}: {a.Name} is held back in turns, where steps are paid for");
                if (a.Cell == was.Cell || a.Cell != was.Next || steps[i].Sent || a.Cell == was.Trip) continue;
                // A step begun before the change is finished; two seconds are more than any takes.
                if (sim.Tick % Epoch < 120 || sim.Tick - quiet < 120 || !sim.Shuns(a, a.Cell) || sim.Shuns(a, was.Cell)) continue;
                Assert.Fail($"seed {seed} tick {sim.Tick}: {a.Name} went from {was.Cell} into {a.Cell}, on its way to {was.Trip ?? was.Goal}, {sim.Mode}, {sim.Movers.TripOf(a)?.Stage}");
            }
            if (every == 0 || tick % every != 0) continue;
            byte[] bytes = FlightTests.Bytes(sim.World);
            var world = Empty();
            sim = Ruled(new Simulation(world), seed);
            WorldSerializer.LoadInto(world, new MemoryStream(bytes));
            Watch(sim, told);
            foreach (var a in sim.Agents) sim.PreviewMove(a, new(16, 6, 9), out _); // looking changes nothing
            Assert.Equal(bytes, FlightTests.Bytes(world));
        }
        return (told, FlightTests.Bytes(sim.World));
    }

    private static int Known(Simulation sim)
    {
        var all = new HashCode();
        foreach (var t in sim.Traps.All) { all.Add(t.Dangerous); foreach (var a in sim.Agents) all.Add(sim.Traps.Knows(a, t)); }
        return all.ToHashCode();
    }

    [Theory]
    [InlineData(1), InlineData(2), InlineData(3), InlineData(4), InlineData(5), InlineData(6)]
    public void NobodyGoesWhereTheyNeverGoAndSavesInBetweenChangeNothing(int seed)
    {
        var (whole, broken) = (Play(seed, 0), Play(seed, 11));
        for (int i = 0; i < Math.Min(whole.Told.Count, broken.Told.Count); i++) Assert.Equal(whole.Told[i], broken.Told[i]);
        Assert.Equal(whole.Told.Count, broken.Told.Count);
        Assert.Equal(whole.End, broken.End);
        Assert.Contains(whole.Told, t => t.Contains(" leapt "));
        Assert.Contains(whole.Told, t => t.Contains(" mover Arrived"));
    }
}
