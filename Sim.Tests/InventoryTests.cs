using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

public class InventoryTests
{
    [Fact]
    public void AnAgentWalksToAnItemPicksItUpAndDropsItElsewhere()
    {
        var w = Floor();
        var sim = NewSim(w);
        var agent = sim.Spawn("a", new(2, 1, 2));
        var coin = w.Entities.Spawn("coin", new(8, 1, 2))!;
        var moved = new List<string>();
        w.Entities.Moved += e => moved.Add($"{e.Def.Name}:{e.Placement}");

        Assert.Equal(InteractResult.OutOfReach, sim.Interact(agent, coin, VerbNames.Take));
        Assert.True(sim.OrderInteract(agent, coin, VerbNames.Take));
        Assert.Same(coin, agent.InteractTarget);
        Assert.Equal(VerbNames.Take, agent.InteractVerb);
        Settle(sim);

        Assert.Equal(EntityPlacement.Held, coin.Placement);
        Assert.Equal(agent.Id, coin.HolderId);
        Assert.Equal(new[] { coin }, w.Entities.HeldBy(agent));
        Assert.Empty(w.Entities.At(new(8, 1, 2)));
        Assert.Null(agent.InteractTarget);
        // It stopped as soon as the coin was in reach: beside it.
        Assert.Equal(new Int3(7, 1, 2), agent.Cell);

        Assert.True(sim.OrderMove(agent, new(4, 1, 6)));
        Settle(sim);
        Assert.True(sim.Drop(agent, coin));
        Assert.Equal(EntityPlacement.Cells, coin.Placement);
        Assert.Equal(new Int3(4, 1, 6), coin.Cell);
        Assert.Equal(new[] { coin }, w.Entities.At(new(4, 1, 6)));
        Assert.Empty(w.Entities.HeldBy(agent));
        Assert.False(sim.Drop(agent, coin)); // not in hand any more
        Assert.Equal(new[] { "coin:Held", "coin:Cells" }, moved);

        // An item on the floor is in nobody's way.
        Assert.Null(w.Blockers);
        Assert.True(Nav.IsStandable(w, coin.Cell));
    }

    [Fact]
    public void CarryingIsLimitedBySlotsAndByWeight()
    {
        var w = Floor();
        var sim = NewSim(w);
        var agent = sim.Spawn("a", new(2, 1, 2));
        agent.CarrySlots = 3;
        agent.CarryCapacity = 26;

        var anvil = w.Entities.Spawn("anvil", new(3, 1, 2))!;
        var coins = Enumerable.Range(0, 4).Select(_ => w.Entities.Spawn("coin", new(2, 1, 3))!).ToList();

        Assert.Equal(InteractResult.Done, sim.Interact(agent, anvil, VerbNames.Take)); // 25
        Assert.Equal(InteractResult.Done, sim.Interact(agent, coins[0], VerbNames.Take)); // 26
        Assert.Equal(26, w.Entities.CarriedWeight(agent));
        Assert.False(w.Entities.CanCarry(agent, coins[1]));
        Assert.Equal(InteractResult.Refused, sim.Interact(agent, coins[1], VerbNames.Take)); // too heavy
        Assert.Equal(EntityPlacement.Cells, coins[1].Placement);

        Assert.True(sim.Drop(agent, anvil));
        Assert.Equal(InteractResult.Done, sim.Interact(agent, coins[1], VerbNames.Take));
        Assert.Equal(InteractResult.Done, sim.Interact(agent, coins[2], VerbNames.Take));
        Assert.Equal(InteractResult.Refused, sim.Interact(agent, coins[3], VerbNames.Take)); // hands full
        Assert.Equal(3, w.Entities.HeldBy(agent).Count);

        // What cannot be carried at all stays where it is.
        var altar = w.Entities.Spawn("altar", new(1, 1, 2))!;
        Assert.False(w.Entities.GiveTo(agent, altar));
    }

    [Fact]
    public void GivingNeedsTheOtherToBeBesideAndAbleToCarryIt()
    {
        var w = Walled();
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(5, 1, 5));
        var b = sim.Spawn("b", new(5, 1, 6));
        var far = sim.Spawn("far", new(5, 1, 9));
        var beyondWall = sim.Spawn("wall", new(WallX, 1, 9));
        var atWall = sim.Spawn("atWall", new(WallX - 1, 1, 9));
        var coin = w.Entities.Create("coin");
        Assert.True(w.Entities.GiveTo(a, coin));

        Assert.False(sim.Give(a, far, coin));
        Assert.False(sim.Give(b, a, coin)); // b does not have it
        b.CarrySlots = 0;
        Assert.False(sim.Give(a, b, coin));
        b.CarrySlots = 8;
        Assert.True(sim.Give(a, b, coin));
        Assert.Equal(new[] { coin }, w.Entities.HeldBy(b));
        Assert.Empty(w.Entities.HeldBy(a));

        // Not through a wall.
        Assert.True(w.Entities.GiveTo(atWall, coin));
        Assert.False(sim.Give(atWall, beyondWall, coin));
    }

    [Fact]
    public void ThingsGoIntoAndOutOfContainersWithinTheirLimits()
    {
        var w = Floor();
        var sim = NewSim(w);
        var agent = sim.Spawn("a", new(2, 1, 2));
        var chest = w.Entities.Spawn("chest", new(3, 1, 2))!;
        var coin = w.Entities.Create("coin");
        w.Entities.GiveTo(agent, coin);

        // A closed chest takes and gives nothing.
        Assert.Equal(InteractResult.Refused, sim.Interact(agent, chest, VerbNames.Put, coin));
        Assert.Equal(InteractResult.Done, sim.Interact(agent, chest, VerbNames.Open));
        Assert.Equal(InteractResult.Done, sim.Interact(agent, chest, VerbNames.Put, coin));
        Assert.Equal(EntityPlacement.Contained, coin.Placement);
        Assert.Same(chest, w.Entities.ContainerOf(coin));
        Assert.Equal(new[] { coin }, w.Entities.ContentsOf(chest));
        Assert.Empty(w.Entities.HeldBy(agent));
        Assert.Equal(1, w.Entities.ContentWeight(chest));

        // Somebody else's coin cannot be put in by this agent.
        var other = sim.Spawn("b", new(8, 1, 8));
        var theirs = w.Entities.Create("coin");
        w.Entities.GiveTo(other, theirs);
        Assert.Equal(InteractResult.Refused, sim.Interact(agent, chest, VerbNames.Put, theirs));

        Assert.Equal(InteractResult.Done, sim.Interact(agent, chest, VerbNames.Close));
        Assert.Equal(InteractResult.Refused, sim.Interact(agent, coin, VerbNames.Take));
        Assert.Equal(InteractResult.Done, sim.Interact(agent, chest, VerbNames.Open));
        // The coin inside is reached by reaching the chest.
        Assert.True(sim.CanReach(agent, coin));
        Assert.False(sim.CanReach(other, coin));
        Assert.Equal(InteractResult.Done, sim.Interact(agent, coin, VerbNames.Take));
        Assert.Equal(new[] { coin }, w.Entities.HeldBy(agent));
        Assert.Empty(w.Entities.ContentsOf(chest));
    }

    [Fact]
    public void ContainerLimitsCountSlotsAndTheWeightOfWhatIsInsideWhatIsInside()
    {
        var w = Floor();
        var store = w.Entities;
        var bag = store.Spawn("bag", new(2, 1, 2))!; // 3 slots, holds 5
        var coins = Enumerable.Range(0, 6).Select(_ => store.Create("coin")).ToList();

        Assert.True(store.PutInto(bag, coins[0]));
        Assert.True(store.PutInto(bag, coins[1]));
        Assert.True(store.PutInto(bag, coins[2]));
        Assert.False(store.PutInto(bag, coins[3])); // no slot left
        Assert.Equal(4, store.WeightOf(bag)); // itself and three coins

        // A bag in a bag: its content counts towards the outer bag's weight limit.
        var inner = store.Create("bag");
        store.PutInto(inner, coins[3]);
        store.PutInto(inner, coins[4]);
        store.PutInto(inner, coins[5]);
        store.Unplace(coins[2]);
        Assert.False(store.PutInto(bag, inner)); // 2 + 4 is more than 5
        store.Unplace(coins[5]);
        store.Unplace(coins[4]);
        Assert.True(store.PutInto(bag, inner)); // 2 + 2
        Assert.Equal(5, store.WeightOf(bag));
        Assert.False(store.PutInto(bag, coins[4])); // would be 5 + 1 inside... slots are full as well
        Assert.Same(bag, store.Outermost(coins[3]));

        // Never into itself, directly or in a circle.
        Assert.False(store.PutInto(bag, bag));
        Assert.False(store.PutInto(inner, bag));
        // Not into something that is no container, and nothing that cannot be carried.
        Assert.False(store.PutInto(coins[0], coins[4]));
        Assert.False(store.PutInto(bag, store.Create("altar")));

        // An agent carrying the bag carries all of it, and may take things out of it freely.
        var sim = NewSim(w);
        var agent = sim.Spawn("a", new(2, 1, 3));
        agent.CarryCapacity = 5;
        Assert.True(store.GiveTo(agent, bag));
        Assert.Equal(5, store.CarriedWeight(agent));
        Assert.Equal(agent.Id, store.CarrierOf(coins[3]));
        Assert.True(sim.CanReach(agent, coins[0]));
        Assert.Equal(InteractResult.Done, sim.Interact(agent, coins[0], VerbNames.Take));
        Assert.Equal(5, store.CarriedWeight(agent));
        Assert.Equal(new[] { bag, coins[0] }, store.HeldBy(agent));

        // Removing a container removes what is in it.
        int before = store.Count;
        Assert.True(store.Remove(bag));
        Assert.Equal(before - 4, store.Count); // bag, coin, inner bag, its coin
        Assert.False(coins[3].Alive);
        Assert.True(coins[0].Alive);
    }

    [Fact]
    public void APaintingIsTakenOnlyFromTheSideOfTheWallItHangsOn()
    {
        var w = Walled();
        var sim = NewSim(w);
        // On the west side of the wall, at chest height.
        var painting = w.Entities.SpawnOnFace("painting", new(WallX, 2, 8), Axis.X, FaceSide.Negative)!;
        var wrongSide = sim.Spawn("east", new(WallX, 1, 8));
        var thief = sim.Spawn("west", new(3, 1, 8));

        Assert.False(sim.CanReach(wrongSide, painting));
        Assert.Equal(InteractResult.OutOfReach, sim.Interact(wrongSide, painting, VerbNames.Take));
        Assert.Equal(5000, painting.Get("value").AsNumber);

        Assert.True(sim.OrderInteract(thief, painting, VerbNames.Take));
        Settle(sim);
        Assert.Equal(new Int3(WallX - 1, 1, 8), thief.Cell);
        Assert.Equal(Math.PI / 2, thief.Facing, 6); // facing the wall, +X
        Assert.Equal(new[] { painting }, w.Entities.HeldBy(thief));
        Assert.Empty(w.Entities.OnFace(new(WallX, 2, 8), Axis.X));

        // Dropped, it lies on the floor as an item; hung again, it is back on a face.
        Assert.True(sim.Drop(thief, painting));
        Assert.Equal(EntityPlacement.Cells, painting.Placement);
        Assert.True(w.Entities.PlaceOnFace(painting, new(WallX, 2, 9), Axis.X, FaceSide.Negative));
        Assert.Equal(new[] { painting }, w.Entities.OnFace(new(WallX, 2, 9), Axis.X));
    }

    [Fact]
    public void NothingIsReachedThroughAWallOrAClosedDoor()
    {
        var w = Walled();
        var door = Door(w);
        var sim = NewSim(w);
        var coin = w.Entities.Spawn("coin", new(WallX, 1, DoorZ))!; // just inside the door
        var beyondWall = w.Entities.Spawn("coin", new(WallX, 1, 9))!;
        var agent = sim.Spawn("a", new(WallX - 1, 1, DoorZ));
        var other = sim.Spawn("b", new(WallX - 1, 1, 9));

        Assert.False(sim.CanReach(other, beyondWall));
        Assert.False(sim.CanReach(agent, coin));
        door.Set(StateKeys.Open, true);
        Assert.True(sim.CanReach(agent, coin));
    }

    [Fact]
    public void InTurnModeHandlingItemsCostsActionPoints()
    {
        var w = Floor();
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(2, 1, 2));
        var b = sim.Spawn("b", new(2, 1, 3));
        var coin = w.Entities.Spawn("coin", new(3, 1, 2))!;
        sim.EnterTurnMode();
        Assert.Same(a, sim.ActiveAgent);

        Assert.Equal(InteractResult.NotYourTurn, sim.Interact(b, coin, VerbNames.Take));
        Assert.Equal(InteractResult.Done, sim.Interact(a, coin, VerbNames.Take)); // 1
        Assert.Equal(11, a.ActionPoints);
        Assert.True(sim.Give(a, b, coin)); // 1
        Assert.Equal(10, a.ActionPoints);
        Assert.False(sim.Drop(b, coin)); // not b's turn
        sim.EndTurn();
        Assert.True(sim.Drop(b, coin));
        Assert.Equal(11, b.ActionPoints);
    }
}
