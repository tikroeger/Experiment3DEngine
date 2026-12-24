using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Saves of rides and falls: the loader checks where agents are, and what they have yet to be told is in the file.</summary>
public class MoverLoadTests
{
    /// <summary>At every tick the file loads, says the same again, and now and then is played on beside the game it is of.</summary>
    private static void SavedAtEveryTick(Simulation sim, Func<bool> done, Action<Simulation>? before = null)
    {
        var files = new List<byte[]>();
        while (!done())
        {
            Assert.True(files.Count < 3000, "never ends");
            files.Add(Save(sim));
            before?.Invoke(sim);
            sim.Step();
        }
        Assert.True(files.Count > 40, $"{files.Count}");
        for (int i = 0; i < files.Count; i++)
        {
            var again = Load(files[i]);
            Assert.True(files[i].AsSpan().SequenceEqual(Save(again)), $"file {i} says something else after loading");
            if (i % 9 != 0) continue;
            int until = Math.Min(files.Count - 1, i + 30);
            for (int k = i; k < until; k++) { before?.Invoke(again); again.Step(); }
            Assert.True(files[until].AsSpan().SequenceEqual(Save(again)), $"file {i} went another way");
        }
    }

    /// <summary>One who does not take part keeps the turn busy, so that time passes and the lift moves.</summary>
    private static void Walk(Simulation s)
    {
        if (s.Mode != TimeMode.TurnBased) return;
        var walker = s.Agents[^1];
        if (s.ActiveAgent != walker || walker.ActionPoints < 6) s.EndTurn();
        else if (!walker.Moving) s.OrderMove(walker, walker.Cell.X < 14 ? new(16, 1, 18) : new(12, 1, 18));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARideCanBeSavedAtEveryTick(bool turns)
    {
        var (sim, lift) = Lift();
        var rider = sim.Spawn("rider", new(3, 1, 5));
        sim.Spawn("walker", new(12, 1, 18));
        Assert.True(sim.OrderMove(rider, new(12, 6, 5)));
        if (turns)
        {
            Until(sim, () => lift.Riders.Any()); // nobody sets out on a ride in turns
            sim.EnterTurnMode();
            sim.Movers.GoTo(lift, "up");
        }
        SavedAtEveryTick(sim, () => turns ? lift.CurrentStop == "up" && rider.Cell.Y == 6 : rider.Cell == new Int3(12, 6, 5) && !rider.Moving, Walk);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFallCanBeSavedAtEveryTick(bool turns)
    {
        var w = Floor();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 11, 0), new(8, 11, 8), stone);
        w.SetSolidBox(new(4, 5, 4), new(4, 5, 4), stone); // one of them slides off this
        var sim = new Simulation(w) { Falls = { Enabled = true } };
        var a = sim.Spawn("a", new(2, 12, 2));
        var b = sim.Spawn("b", new(4, 12, 4));
        sim.Spawn("walker", new(12, 1, 18));
        w.Entities.Spawn("chest", new(4, 6, 4));
        sim.OrderMove(b, new(5, 12, 4));
        Run(sim, 8); // on the edge between two cells
        if (turns) sim.EnterTurnMode();
        w.SetSolidBox(new(0, 11, 0), new(8, 11, 8), MaterialTable.Air);
        SavedAtEveryTick(sim, () => sim.Tick > 20 && !sim.Falls.IsFalling(a) && !sim.Falls.IsFalling(b) && a.Cell.Y == 1 && b.Cell.Y < 12, Walk);
    }

    /// <summary>Two floors break under two who are at work: whoever saves when hearing of the first holds the news of the second.</summary>
    [Fact]
    public void AJobEndedByAFallIsToldAfterALoadToo()
    {
        var w = Floor();
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        for (int z = 4; z <= 8; z += 4)
        {
            w.SetSolidBox(new(4, 1, z), new(5, 4, z), stone);
            w.SetFill(new(5, 5, z), snow, 250);
        }
        var sim = new Simulation(w) { Falls = { Enabled = true } };
        var a = sim.Spawn("a", new(4, 5, 4));
        var b = sim.Spawn("b", new(4, 5, 8));
        Assert.True(sim.OrderShovel(a, new(5, 5, 4)));
        Assert.True(sim.OrderShovel(b, new(5, 5, 8)));
        Run(sim, 20);
        Assert.True(a.Work != null && b.Work != null);
        byte[]? file = null;
        var told = new List<string>();
        sim.WorkFailed += (who, job, why) => { told.Add($"{who.Name} {job.Name} {job.Target.Cell} {why}"); file ??= Save(sim); };
        w.SetSolid(new(4, 4, 4), MaterialTable.Air);
        w.SetSolid(new(4, 4, 8), MaterialTable.Air);
        Run(sim, 5);
        Assert.Equal(2, told.Count);
        var again = Load(file!);
        Assert.Equal(file, Save(again));
        var later = new List<string>();
        again.WorkFailed += (who, job, why) => later.Add($"{who.Name} {job.Name} {job.Target.Cell} {why}");
        Run(again, 60);
        Assert.Equal(told.Skip(1), later);
        Assert.DoesNotContain(sim.World.CollectState(), block => block.Key == "simulation.endedjobs");

        // Damaged anywhere, the block is refused or can be played on.
        var blocks = Load(file!).World.CollectState();
        byte[] good = blocks.Single(block => block.Key == "simulation.endedjobs").Bytes;
        int refused = 0;
        for (int i = 0; i <= good.Length; i++)
            foreach (int value in new[] { 0, 1, 2, 127, 128, 255, -1 })
            {
                byte[] bytes = value < 0 || i == good.Length ? good[..Math.Max(0, i - 1)] : (byte[])good.Clone();
                if (bytes.Length == good.Length) bytes[i] = (byte)value;
                byte[] damaged = OldFormats.Write(sim.World, 5, blocks.Select(block => block.Key == "simulation.endedjobs" ? (block.Key, block.Version, bytes) : block).ToArray());
                try { Run(Load(damaged), 3); }
                catch (InvalidDataException) { refused++; }
            }
        Assert.True(refused > good.Length);

        // One who leaves before that takes the news along.
        again = Load(file!);
        later.Clear();
        again.WorkFailed += (who, job, why) => later.Add($"{who.Name} {why}");
        again.Despawn(again.Agents[1]);
        Assert.Equal(Save(again), Save(Load(Save(again))));
        Run(again, 60);
        Assert.Empty(later);
    }
}
