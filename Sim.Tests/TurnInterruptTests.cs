using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Loads and failures in systems while turns are ending.</summary>
public class TurnInterruptTests
{
    private static readonly StepPhase[] Phases = { StepPhase.BeforeAgents, StepPhase.AfterAgents, StepPhase.AfterWorld };

    [Fact]
    public void AFailureWhileTheRoundEndsLeavesASaveThatLoadsAndGoesOn()
    {
        foreach (int throws in new[] { 1, 2, 3 })
        foreach (var phase in Phases)
        {
            var s = new Simulation(Floor());
            s.Spawn("a", new(3, 1, 3));
            s.Spawn("b", new(5, 1, 3));
            bool armed = false;
            s.AddSystem("x", phase, 0, _ => { if (armed) throw new ApplicationException(); });
            s.EnterTurnMode();
            s.EndTurn();
            armed = true;
            Assert.Throws<ApplicationException>(s.EndTurn);
            for (int i = 1; i < throws; i++) Assert.Throws<ApplicationException>(s.Step);
            armed = false;
            var again = Load(Save(s));
            Assert.Equal(Save(s), Save(again));
            s.Step();
            again.Step();
            Assert.Equal(2, s.Round);
            Assert.NotNull(s.ActiveAgent);
            Assert.Equal(Save(s), Save(again));
        }
    }

    [Fact]
    public void ASaveWhileARoundOfNobodySettlesLoads()
    {
        var s = new Simulation(Floor());
        var a = s.Spawn("a", new(3, 1, 3));
        s.EnterTurnMode();
        s.TakeOut(a);
        Assert.Null(s.ActiveAgent);
        byte[]? file = null;
        s.AddSystem("save", StepPhase.AfterAgents, 50, _ => file = Save(s));
        s.EndTurn();
        Assert.NotNull(file);
        Load(file);
        var again = Load(Save(s));
        Assert.True(s.BringBack(a) && again.BringBack(again.Agents[0]));
        s.EndTurn();
        again.EndTurn();
        Assert.Same(a, s.ActiveAgent);
        Assert.Equal(Save(s), Save(again));
    }

    [Fact]
    public void TurnsEndedBeforeALoadInThePhaseAreDropped()
    {
        foreach (var phase in Phases)
        foreach (bool endFirst in new[] { true, false })
        foreach (bool settle in new[] { false, true })
        foreach (int ends in new[] { 1, 3 })
        {
            string what = $"{phase}, end first {endFirst}, settling {settle}, {ends} ends";
            var from = new Simulation(Floor());
            for (int i = 0; i < 3; i++) from.Spawn("f" + i, new(3 + i, 1, 3));
            from.EnterTurnMode();
            from.EndTurn();
            byte[] file = Save(from);

            var s = new Simulation(Floor());
            for (int i = 0; i < 2; i++) s.Spawn("a" + i, new(8 + i, 1, 3));
            s.EnterTurnMode();
            bool armed = false;
            int after = 0;
            void End() { if (armed) for (int i = 0; i < ends; i++) s.EndTurn(); }
            void LoadFile()
            {
                if (!armed) return;
                armed = false;
                WorldSerializer.LoadInto(s.World, new MemoryStream(file));
            }
            if (endFirst)
            {
                s.AddSystem("end", phase, 1, _ => End());
                s.AddSystem("load", phase, 2, _ => LoadFile());
            }
            else s.AddSystem("load", phase, 1, _ => { End(); LoadFile(); });
            s.AddSystem("after", phase, 9, _ => { if (Save(s).SequenceEqual(file)) after++; });

            if (settle)
            {
                s.EndTurn();
                armed = true;
                s.EndTurn();
            }
            else
            {
                s.OrderMove(s.ActiveAgent!, new(12, 1, 12));
                armed = true;
                for (int i = 0; i < 12 && armed; i++) s.Step();
            }
            Assert.False(armed, what);
            Assert.True(Save(s).SequenceEqual(file), what + ": not what the file says");
            Assert.True(after == 0, what + ": a system of the step before ran on in the world of the file");
            s.Step();
            s.EndTurn();
            from.Step();
            from.EndTurn();
            Assert.True(Save(s).SequenceEqual(Save(from)), what + ": goes on another way");
        }
    }
}
