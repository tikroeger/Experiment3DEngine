namespace Sim.Tests;

public class AllocationsTests
{
    private static object? _kept;

    [Fact]
    public void WhatAllocatesIsFoundAndWhatDoesNotIsNothing()
    {
        int runs = 0;
        Assert.InRange(Allocations.Of(() => { runs++; _kept = new byte[100]; }), 100, 200);
        Assert.Equal(5, runs);
        Assert.Equal(0, Allocations.Of(() => runs++));
    }
}
