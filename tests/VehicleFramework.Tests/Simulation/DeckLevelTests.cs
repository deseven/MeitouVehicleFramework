using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Decks of several levels (<see cref="DeckDefinition.Levels"/>): a passenger sent to another level walks there by the stairs, on a standing
/// vehicle and on a moving one, rides along on every level, is thrown by the tilt from every level and stands on its level's own floor; a deck of
/// one level is carried as before.
/// </summary>
public class DeckLevelTests
{
    /// <summary>
    /// How near its goal a passenger must stop (units: the deck's arrival distance and a little).
    /// </summary>
    const float Near = 1;

    internal static CharacterCold Cold(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Cold(slot)!;
    }

    internal static Vector3 Position(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Previous[slot].Position;
    }

    internal static Vector3 World(Vehicle v, Vector3 local) => v.Position + Vector3.Transform(local, v.Rotation);

    /// <summary>
    /// A character put at <paramref name="local"/> of vehicle <paramref name="id"/>'s space, taken aboard there over the next tick.
    /// </summary>
    internal static CharacterId Aboard(SimWorld sim, VehicleId id, Vector3 local)
    {
        var who = sim.AddCharacter(0, -200);
        sim.InTick(world =>
        {
            Assert.True(world.Characters.TryResolveNext(who, out int slot));
            world.Characters.Next[slot].Position = World(sim.Get(id), local);
        });
        sim.Run(1);
        Assert.NotNull(Cold(sim, who).Deck);
        return who;
    }

    /// <summary>
    /// A move order to <paramref name="who"/> to the point <paramref name="local"/> of vehicle <paramref name="id"/>'s space where the vehicle is
    /// now.
    /// </summary>
    internal static void Order(SimWorld sim, CharacterId who, VehicleId id, Vector3 local)
    {
        var at = World(sim.Get(id), local);
        sim.Send(tick => new MoveOrder([who], at) { Tick = tick });
    }

    /// <summary>
    /// Runs ticks until <paramref name="who"/> stands still on level <paramref name="level"/> (at most <paramref name="seconds"/>), noting whether it
    /// was ever on the stairs between the two levels' heights; true when it got there.
    /// </summary>
    static bool WalkTo(SimWorld sim, CharacterId who, int level, float seconds, out bool climbed)
    {
        climbed = false;
        int ticks = (int)MathF.Ceiling(seconds / sim.World.TickSeconds);
        for (int t = 0; t < ticks; t++)
        {
            sim.Run(1);
            var place = Cold(sim, who).Deck!;
            climbed |= place.Stairs >= 0 && place.Local.Y > TestVehicles.HoldHeight + 1 && place.Local.Y < TestVehicles.DeckHeight - 1;
            if (place is { Goal: null, Stairs: < 0 } && place.Level == level) return true;
        }

        return false;
    }

    /// <summary>
    /// Asserts that <paramref name="who"/> stands on vehicle <paramref name="id"/>'s level <paramref name="level"/> at (x, z) of
    /// <paramref name="local"/>, on its level's carrier, where the vehicle has that place in the world.
    /// </summary>
    static void At(SimWorld sim, CharacterId who, VehicleId id, int level, Vector3 local)
    {
        var v = sim.Get(id);
        var place = Cold(sim, who).Deck!;
        Assert.Equal(level, place.Level);
        Assert.Equal(id.LevelCarrier(level), place.Carrier);
        Assert.Equal(v.Definition.Deck!.HeightOf(level)!.Value, place.Local.Y, 0.01f);
        Assert.True(Vector2.Distance(new(place.Local.X, place.Local.Z), new(local.X, local.Z)) < Near, $"stopped at {place.Local}, sent to {local}");
        Assert.True(Vector3.Distance(Position(sim, who), World(v, place.Local)) < Near, "not where the vehicle carries its place");
    }

    static readonly Vector3 OnDeck = new(0, TestVehicles.DeckHeight, -6), InHold = new(-1, TestVehicles.HoldHeight, 7),
        BackOnDeck = new(1, TestVehicles.DeckHeight, -9);

    [Fact]
    public void APassengerWalksDownTheStairsToAPointInTheHoldAndBackUpOnAStandingTruck()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);
        var who = Aboard(sim, id, OnDeck);
        At(sim, who, id, 0, OnDeck);

        Order(sim, who, id, InHold);
        Assert.True(WalkTo(sim, who, TestVehicles.Hold, 30, out bool down), "never got to the hold");
        Assert.True(down, "got to the hold without going along the stairs");
        At(sim, who, id, TestVehicles.Hold, InHold);
        Assert.Equal([TestVehicles.Hold], sim.Vehicles.View(sim.World, id)!.AboardLevels);

        Order(sim, who, id, BackOnDeck);
        Assert.True(WalkTo(sim, who, 0, 30, out bool up), "never got back to the deck");
        Assert.True(up, "got to the deck without going along the stairs");
        At(sim, who, id, 0, BackOnDeck);
        Assert.Equal([0], sim.Vehicles.View(sim.World, id)!.AboardLevels);
    }

    [Fact]
    public void APassengerWalksDownToTheHoldAndBackUpWhileTheTruckDrivesAndRidesAlongOnBoth()
    {
        const float Moving = 20;
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);
        var who = Aboard(sim, id, OnDeck);
        var driver = sim.AddCharacter(-40, 0);
        Assert.True(sim.Seat(id, driver));
        sim.Vehicles.DriveTo(id, new Vector3(0, SimWorld.Ground, 3000));
        sim.RunSeconds(4);
        Assert.True(sim.Get(id).GroundSpeed > Moving, $"the truck is not under way ({sim.Get(id).GroundSpeed:0.0})");

        Order(sim, who, id, InHold);
        Assert.True(WalkTo(sim, who, TestVehicles.Hold, 30, out bool down), "never got to the hold");
        Assert.True(down, "got to the hold without going along the stairs");
        Assert.True(sim.Get(id).GroundSpeed > Moving, "the truck stopped on the way");
        At(sim, who, id, TestVehicles.Hold, InHold);

        // Carried along in the hold.
        var before = Cold(sim, who).Deck!.Local;
        sim.RunSeconds(1);
        At(sim, who, id, TestVehicles.Hold, before);

        Order(sim, who, id, BackOnDeck);
        Assert.True(WalkTo(sim, who, 0, 30, out bool up), "never got back to the deck");
        Assert.True(up, "got to the deck without going along the stairs");
        Assert.True(sim.Get(id).GroundSpeed > Moving, "the truck stopped on the way");
        At(sim, who, id, 0, BackOnDeck);
    }

    [Fact]
    public void AMoveOrderGoesToTheLevelNearestTheTargetsHeight()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);
        var who = Aboard(sim, id, OnDeck);

        // Over the hold and the deck both: a target nearer the deck's height stays on the deck.
        Order(sim, who, id, InHold with { Y = TestVehicles.DeckHeight - 4 });
        Assert.True(WalkTo(sim, who, 0, 30, out bool climbed));
        Assert.False(climbed);
        At(sim, who, id, 0, InHold);
    }

    [Fact]
    public void TheTiltThrowsPassengersFromTheHoldToo()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);
        var below = Aboard(sim, id, InHold);
        At(sim, who: below, id, TestVehicles.Hold, InHold);

        var v = sim.Get(id);
        var rolled = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1) * v.Rotation;
        sim.Send(tick => new PlaceVehicle(id, v.Position, rolled) { Tick = tick });
        sim.Run(1);

        // Thrown: held at its place until its ragdoll starts (the test's characters have no body to knock out, so it is let go the next tick).
        Assert.True(Cold(sim, below).Deck?.Thrown, "the tilt did not throw the passenger in the hold");
        sim.Run(1);
        Assert.Null(Cold(sim, below).Deck);
    }

    [Fact]
    public void EachLevelIsAFloorOfItsOwnClosedWithTheDeckAndOpenWithIt()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);

        var floors = sim.World.CarrierSpaces.Floors;
        Assert.Equal(2, floors.Count);
        Assert.Equal([id.Carrier, id.LevelCarrier(TestVehicles.Hold)], floors.Select(f => f.Carrier));
        Assert.Equal([TestVehicles.DeckHeight, TestVehicles.HoldHeight], floors.Select(f => f.Height));
        Assert.All(floors, f => Assert.True(f.Closed));

        sim.Send(tick => new RampOrder(id, true) { Tick = tick });
        sim.RunSeconds(TestVehicles.HoldTruckDefinition.Ramp!.Seconds + 1);
        Assert.All(sim.World.CarrierSpaces.Floors, f => Assert.False(f.Closed));
    }

    [Fact]
    public void APassengerInTheHoldStaysAboardWhileTheDeckIsOpen()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);
        var below = Aboard(sim, id, InHold);

        sim.Send(tick => new RampOrder(id, true) { Tick = tick });
        sim.RunSeconds(TestVehicles.HoldTruckDefinition.Ramp!.Seconds + 2);

        Assert.True(sim.Get(id).RampLowered >= 1);
        At(sim, below, id, TestVehicles.Hold, InHold);
    }

    [Fact]
    public void ADeckOfOneLevelCarriesItsPassengersOnTheVehiclesOwnFloorAsBefore()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.DeckTruck);
        sim.RunSeconds(2);
        var who = Aboard(sim, id, OnDeck);
        At(sim, who, id, 0, OnDeck);

        Order(sim, who, id, BackOnDeck);
        sim.RunSeconds(10);

        At(sim, who, id, 0, BackOnDeck);
        Assert.Equal(id.Carrier, Cold(sim, who).Deck!.Carrier);
        var floor = Assert.Single(sim.World.CarrierSpaces.Floors);
        Assert.Equal(id.Carrier, floor.Carrier);
        var view = sim.Vehicles.View(sim.World, id)!;
        Assert.Empty(view.AboardLevels);
        Assert.Equal(0, view.LevelOf(who));

        // A target beside the deck, or far under it, is off it: dropped, as before.
        Order(sim, who, id, new Vector3(20, TestVehicles.DeckHeight, 0));
        sim.RunSeconds(3);
        Order(sim, who, id, OnDeck with { Y = TestVehicles.DeckHeight - 25 });
        sim.RunSeconds(3);
        At(sim, who, id, 0, BackOnDeck);
    }
}
